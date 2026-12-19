using System.Globalization;
using Tern;
using Tern.CLR;
using Tern.Interpreter;
using Tern.Semantics;

// Exit codes follow Crafting Interpreters (sysexits.h).
const int ExitUsage = 64;
const int ExitCompileError = 65;
const int ExitRuntimeError = 70;
const int ExitIoError = 74;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string command;
string path;
switch (args)
{
    case [var file] when file.EndsWith(".tern", StringComparison.OrdinalIgnoreCase):
        command = "run";
        path = file;
        break;
    case [var cmd, var file]:
        command = cmd;
        path = file;
        break;
    default:
        PrintUsage();
        return ExitUsage;
}

string source;
try
{
    source = File.ReadAllText(path);
}
catch (IOException ex)
{
    Console.Error.WriteLine($"Could not read '{path}': {ex.Message}");
    return ExitIoError;
}

var compilation = Compilation.Compile(source);

if (command == "tokens")
{
    foreach (var token in compilation.Tokens) Console.WriteLine($"{token.Line,4}:{token.Column,-3} {token}");
    return ReportDiagnostics() ? ExitCompileError : 0;
}

if (ReportDiagnostics()) return ExitCompileError;

switch (command)
{
    case "check":
        return 0;

    case "ast":
        Console.Write(BoundTreePrinter.Print(compilation.Program!));
        return 0;

    case "run":
        var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = false };
        try
        {
            return Interpreter.RunOnLargeStack(() =>
                new Interpreter(compilation.Program!, stdout, Console.In).Run());
        }
        catch (TernRuntimeException ex)
        {
            stdout.Flush();
            Console.Error.WriteLine($"{path}({ex.Line}): runtime error: {ex.Message}");
            return ExitRuntimeError;
        }

    case "clr":
        var programOut = new StreamWriter(Console.OpenStandardOutput());

        ProgramWriter.WriteProgram(compilation.Program!, programOut);
        programOut.Flush();

        return 0;

    default:
        PrintUsage();
        return ExitUsage;
}

bool ReportDiagnostics()
{
    foreach (var d in compilation.Diagnostics.Items)
    {
        Console.Error.WriteLine($"{path}({d.Line},{d.Column}): error: {d.Message}");
    }
    return compilation.Diagnostics.HasErrors;
}

static void PrintUsage()
{
    Console.Error.WriteLine("""
        Usage: tern [command] <file.tern>

        Commands:
          run     Type-check and interpret the program (default)
          check   Type-check only
          tokens  Print the token stream
          ast     Print the type-checked (bound) tree
          clr     Print the .il output for the program
        """);
}
