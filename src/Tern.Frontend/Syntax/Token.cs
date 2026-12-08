namespace Tern.Syntax;

public enum TokenType
{
    // Punctuation
    LeftParen, RightParen, LeftBrace, RightBrace, LeftBracket, RightBracket,
    Comma, Dot, Semicolon, Colon, Question, Tilde,

    // Operators
    Plus, PlusPlus, PlusEqual,
    Minus, MinusMinus, MinusEqual,
    Star, StarEqual,
    Slash, SlashEqual,
    Percent, PercentEqual,
    Bang, BangEqual,
    Equal, EqualEqual,
    Greater, GreaterEqual, GreaterGreater, GreaterGreaterEqual, GreaterGreaterGreater, GreaterGreaterGreaterEqual,
    Less, LessEqual, LessLess, LessLessEqual,
    Amp, AmpAmp, AmpEqual,
    Pipe, PipePipe, PipeEqual,
    Caret, CaretEqual,

    // Literals
    Identifier, StringLiteral, CharLiteral, IntLiteral, LongLiteral, DoubleLiteral,

    // Keywords
    As, Bool, Break, Case, Char, Class, Continue, Default, Do, Double, Else, False, For, Fun,
    If, Int, Is, Long, New, Nil, Override, Return, String, Struct, Super, Switch, This, True,
    Var, Virtual, Void, While,

    Eof,
}

/// <summary>
/// A lexical token. <see cref="Literal"/> holds the decoded value for literal tokens:
/// <c>string</c> for strings, <c>char</c> for chars, <c>ulong</c> for integer literals
/// (the magnitude; range checking happens in the type checker) and <c>double</c> for doubles.
/// </summary>
public sealed record Token(TokenType Type, string Lexeme, object? Literal, int Line, int Column)
{
    /// <summary>True for integer literals written in hexadecimal (they may use all 32/64 bits).</summary>
    public bool IsHex => Lexeme.StartsWith("0x", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Type} '{Lexeme}' {Literal}";
}
