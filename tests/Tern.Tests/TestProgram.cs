using System.Text.RegularExpressions;

namespace Tern.Tests;

/// <summary>
/// The expectations embedded in a golden test program, as comments:
/// <list type="bullet">
/// <item><c>// expect: text</c> — the next line of standard output.</item>
/// <item><c>// error: message</c> — a compile error with exactly this message is reported on this line.
///   If any are present the program must fail to compile with exactly these errors.</item>
/// <item><c>// runtime error: System.SomeException</c> — the program throws this CLR exception on this line
///   (after producing the expected output).</item>
/// <item><c>// stdin: text</c> — a line of standard input.</item>
/// </list>
/// This class does not depend on the interpreter, so a compiler's test suite can reuse it.
/// </summary>
public sealed partial class TestProgram
{
    public required string Path { get; init; }
    public required string Source { get; init; }
    public List<string> ExpectedOutput { get; } = new();
    public List<(int Line, string Message)> ExpectedErrors { get; } = new();
    public (int Line, string ExceptionType)? ExpectedRuntimeError { get; set; }
    public List<string> Input { get; } = new();

    [GeneratedRegex(@"// (expect|error|runtime error|stdin): ?(.*)$")]
    private static partial Regex ExpectationPattern();

    public static TestProgram Load(string path)
    {
        var source = File.ReadAllText(path);
        var program = new TestProgram { Path = path, Source = source };

        var lines = source.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var match = ExpectationPattern().Match(lines[i].TrimEnd('\r'));
            if (!match.Success) continue;

            string text = match.Groups[2].Value;
            switch (match.Groups[1].Value)
            {
                case "expect": program.ExpectedOutput.Add(text); break;
                case "error": program.ExpectedErrors.Add((i + 1, text)); break;
                case "runtime error": program.ExpectedRuntimeError = (i + 1, text); break;
                case "stdin": program.Input.Add(text); break;
            }
        }
        return program;
    }

    /// <summary>The directory holding the golden programs (copied next to the test assembly).</summary>
    public static string ProgramsDirectory => System.IO.Path.Combine(AppContext.BaseDirectory, "programs");

    /// <summary>Every golden program, as paths relative to <see cref="ProgramsDirectory"/>.</summary>
    public static IEnumerable<string> All() =>
        Directory.EnumerateFiles(ProgramsDirectory, "*.tern", SearchOption.AllDirectories)
            .Select(p => System.IO.Path.GetRelativePath(ProgramsDirectory, p).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);
}
