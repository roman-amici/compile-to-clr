using Tern.Syntax;

namespace Tern.Tests;

[TestClass]
public sealed class ScannerTests
{
    private static List<Token> Scan(string source, out DiagnosticBag diagnostics)
    {
        diagnostics = new DiagnosticBag();
        return new Scanner(source, diagnostics).ScanTokens();
    }

    [TestMethod]
    public void ScansOperatorsGreedily()
    {
        var tokens = Scan(">>>= >>= >> > >= <<= << ++ += && &= || |=", out var diagnostics);
        Assert.IsFalse(diagnostics.HasErrors);
        CollectionAssert.AreEqual(
            new[]
            {
                TokenType.GreaterGreaterGreaterEqual, TokenType.GreaterGreaterEqual, TokenType.GreaterGreater,
                TokenType.Greater, TokenType.GreaterEqual, TokenType.LessLessEqual, TokenType.LessLess,
                TokenType.PlusPlus, TokenType.PlusEqual, TokenType.AmpAmp, TokenType.AmpEqual,
                TokenType.PipePipe, TokenType.PipeEqual, TokenType.Eof,
            },
            tokens.Select(t => t.Type).ToArray());
    }

    [TestMethod]
    public void ScansNumberLiterals()
    {
        var tokens = Scan("42 7L 0xFF 1.5 2e3 3.0e-2", out var diagnostics);
        Assert.IsFalse(diagnostics.HasErrors);
        Assert.AreEqual(TokenType.IntLiteral, tokens[0].Type);
        Assert.AreEqual(42UL, tokens[0].Literal);
        Assert.AreEqual(TokenType.LongLiteral, tokens[1].Type);
        Assert.AreEqual(7UL, tokens[1].Literal);
        Assert.AreEqual(255UL, tokens[2].Literal);
        Assert.IsTrue(tokens[2].IsHex);
        Assert.AreEqual(1.5, tokens[3].Literal);
        Assert.AreEqual(2000.0, tokens[4].Literal);
        Assert.AreEqual(0.03, tokens[5].Literal);
    }

    [TestMethod]
    public void TracksLinesAndColumns()
    {
        var tokens = Scan("var x\n  = 1;", out _);
        Assert.AreEqual((1, 1), (tokens[0].Line, tokens[0].Column));
        Assert.AreEqual((1, 5), (tokens[1].Line, tokens[1].Column));
        Assert.AreEqual((2, 3), (tokens[2].Line, tokens[2].Column));
        Assert.AreEqual((2, 5), (tokens[3].Line, tokens[3].Column));
    }

    [TestMethod]
    public void DecodesEscapes()
    {
        var tokens = Scan(@"""a\tb\nA"" '\''", out var diagnostics);
        Assert.IsFalse(diagnostics.HasErrors);
        Assert.AreEqual("a\tb\nA", tokens[0].Literal);
        Assert.AreEqual('\'', tokens[1].Literal);
    }

    [TestMethod]
    public void MethodCallOnIntegerIsNotADouble()
    {
        // "1.x" must scan as 1 . x, not as a malformed double.
        var tokens = Scan("1.x", out _);
        Assert.AreEqual(TokenType.IntLiteral, tokens[0].Type);
        Assert.AreEqual(TokenType.Dot, tokens[1].Type);
    }
}
