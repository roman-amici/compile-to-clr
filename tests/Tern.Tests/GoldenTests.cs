using System.Globalization;
using System.Text;
using Tern.Interpreter;

namespace Tern.Tests;

[TestClass]
public sealed class GoldenTests
{
    public static IEnumerable<object[]> Programs => TestProgram.All().Select(p => new object[] { p });

    [TestMethod]
    [DynamicData(nameof(Programs))]
    public void Run(string relativePath)
    {
        var test = TestProgram.Load(Path.Combine(TestProgram.ProgramsDirectory, relativePath));
        var compilation = Compilation.Compile(test.Source);

        var actualErrors = compilation.Diagnostics.Items.Select(d => $"line {d.Line}: {d.Message}").ToList();
        if (test.ExpectedErrors.Count > 0)
        {
            var expectedErrors = test.ExpectedErrors.Select(e => $"line {e.Line}: {e.Message}").ToList();
            CollectionAssert.AreEquivalent(expectedErrors, actualErrors,
                "Compile errors differ.\nExpected:\n  " + string.Join("\n  ", expectedErrors) +
                "\nActual:\n  " + string.Join("\n  ", actualErrors));
            return;
        }

        Assert.IsTrue(compilation.Success, "Unexpected compile errors:\n  " + string.Join("\n  ", actualErrors));

        var output = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var input = new StringReader(string.Join("\n", test.Input));
        TernRuntimeException? runtimeError = null;

        Interpreter.Interpreter.RunOnLargeStack(() =>
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            try
            {
                new Interpreter.Interpreter(compilation.Program!, output, input).Run();
            }
            catch (TernRuntimeException ex)
            {
                runtimeError = ex;
            }
            return 0;
        });

        var actualOutput = output.ToString().Split('\n').ToList();
        if (actualOutput[^1] == "") actualOutput.RemoveAt(actualOutput.Count - 1);

        Assert.AreEqual(Join(test.ExpectedOutput), Join(actualOutput), "Output differs.");

        if (test.ExpectedRuntimeError is { } expected)
        {
            Assert.IsNotNull(runtimeError, $"Expected runtime error {expected.ExceptionType}.");
            Assert.AreEqual(expected.ExceptionType, runtimeError.ExceptionType);
            Assert.AreEqual(expected.Line, runtimeError.Line, "Runtime error reported on the wrong line.");
        }
        else if (runtimeError != null)
        {
            Assert.Fail($"Unexpected runtime error on line {runtimeError.Line}: {runtimeError.Message}");
        }
    }

    private static string Join(IEnumerable<string> lines)
    {
        var sb = new StringBuilder();
        foreach (var line in lines) sb.Append(line).Append('\n');
        return sb.ToString();
    }
}
