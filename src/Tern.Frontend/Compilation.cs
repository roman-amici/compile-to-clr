using Tern.Semantics;
using Tern.Syntax;

namespace Tern;

/// <summary>The result of running the front end (scanner → parser → type checker) over a source file.</summary>
public sealed class Compilation
{
    private Compilation(List<Token> tokens, List<Stmt> syntax, BoundProgram? program, DiagnosticBag diagnostics)
    {
        Tokens = tokens;
        Syntax = syntax;
        Program = program;
        Diagnostics = diagnostics;
    }

    public List<Token> Tokens { get; }
    public List<Stmt> Syntax { get; }

    /// <summary>The type-checked program. Only valid to run or compile when <see cref="Success"/> is true.</summary>
    public BoundProgram? Program { get; }

    public DiagnosticBag Diagnostics { get; }
    public bool Success => !Diagnostics.HasErrors && Program?.Main != null;

    public static Compilation Compile(string source)
    {
        var diagnostics = new DiagnosticBag();
        var tokens = new Scanner(source, diagnostics).ScanTokens();
        var syntax = new Parser(tokens, diagnostics).Parse();

        // Type-check even after syntax errors, to report as many errors as possible at once.
        var program = TypeChecker.Check(syntax, diagnostics);
        return new Compilation(tokens, syntax, program, diagnostics);
    }
}
