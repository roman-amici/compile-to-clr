namespace Tern;

/// <summary>A compile-time error with a source position.</summary>
public sealed record Diagnostic(int Line, int Column, string Message)
{
    public override string ToString() => $"[line {Line}:{Column}] Error: {Message}";
}

/// <summary>Collects diagnostics produced by the scanner, parser and type checker.</summary>
public sealed class DiagnosticBag
{
    private readonly List<Diagnostic> _items = new();

    public IReadOnlyList<Diagnostic> Items => _items;
    public bool HasErrors => _items.Count > 0;

    public void Report(int line, int column, string message) => _items.Add(new Diagnostic(line, column, message));

    public void Report(Syntax.Token token, string message) => Report(token.Line, token.Column, message);
}
