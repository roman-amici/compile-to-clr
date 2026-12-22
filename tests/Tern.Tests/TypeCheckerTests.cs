using Tern.Semantics;

namespace Tern.Tests;

/// <summary>Checks the shape of the bound tree, which is the contract for back ends.</summary>
[TestClass]
public sealed class TypeCheckerTests
{
    private static BoundProgram Check(string source)
    {
        var compilation = Compilation.Compile(source);
        Assert.IsTrue(compilation.Success, string.Join("\n", compilation.Diagnostics.Items));
        return compilation.Program!;
    }

    private static BoundExpr FirstExpression(FunctionLikeSymbol function) =>
        ((BoundExpressionStatement)function.Body!.Statements[0]).Expression;

    [TestMethod]
    public void ImplicitFieldAccessBecomesThisAccess()
    {
        var program = Check("class C { var x: int; fun get(): int { return x; } } fun main(): void {}");
        var method = program.Types.Single().Methods.Single();
        var ret = (BoundReturn)method.Body!.Statements[0];
        var field = (BoundFieldAccess)ret.Value!;
        Assert.IsInstanceOfType<BoundThis>(field.Receiver);
        Assert.AreEqual("x", field.Field.Name);
    }

    [TestMethod]
    public void StringConcatenationConvertsOperandsExplicitly()
    {
        var program = Check("""fun main(): void { "n=" + 1; }""");
        var concat = (BoundBinary)FirstExpression(program.Main!);
        Assert.AreEqual(BinaryOperatorKind.StringConcat, concat.Operator);
        var conversion = (BoundBuiltinCall)concat.Right;
        Assert.AreEqual(typeof(Convert), conversion.Method.DeclaringType);
        Assert.AreEqual(typeof(int), conversion.Method.GetParameters()[0].ParameterType);
    }

    [TestMethod]
    public void BuiltinCallsResolveToUniqueOverloadSymbols()
    {
        var program = Check("""fun main(): void { println(1); println(2); println("s"); }""");
        var calls = program.Main!.Body!.Statements
            .Select(s => (BoundBuiltinCall)((BoundExpressionStatement)s).Expression).ToList();

        Assert.AreSame(calls[0].Builtin, calls[1].Builtin);
        Assert.AreNotSame(calls[0].Builtin, calls[2].Builtin);

        var println = calls[0].Builtin;
        Assert.AreEqual("System.Console", println.AssemblyName);
        Assert.AreEqual("System", println.Namespace);
        Assert.AreEqual("Console", println.TypeName);
        Assert.AreEqual("WriteLine", println.MetadataName);
        CollectionAssert.AreEqual(new[] { TypeSymbol.Int }, println.SignatureParameterTypes.ToArray());
    }

    [TestMethod]
    public void IntLiteralIsRetypedForLongContext()
    {
        var program = Check("fun main(): void { var x: long = 5; }");
        var decl = (BoundVariableDeclaration)program.Main!.Body!.Statements[0];
        var literal = (BoundLiteral)decl.Initializer!;
        Assert.AreEqual(TypeSymbol.Long, literal.Type);
        Assert.AreEqual(5L, literal.Value);
    }

    [TestMethod]
    public void VirtualAndSuperCallsAreDistinguished()
    {
        var program = Check("""
            class A { virtual fun m(): void {} }
            class B : A { override fun m(): void { super.m(); } }
            fun main(): void { var a: A = B(); a.m(); }
            """);
        var b = program.Types.Single(t => t.Name == "B");
        var superCall = (BoundMethodCall)FirstExpression(b.Methods.Single());
        Assert.IsFalse(superCall.IsVirtualCall);
        Assert.AreEqual("A", superCall.Method.DeclaringType.Name);

        var call = (BoundMethodCall)((BoundExpressionStatement)program.Main!.Body!.Statements[1]).Expression;
        Assert.IsTrue(call.IsVirtualCall);
        Assert.AreSame(program.Types.Single(t => t.Name == "A").Methods.Single(), b.Methods.Single().OverriddenMethod);
    }

    [TestMethod]
    public void TypesAreOrderedBaseFirst()
    {
        var program = Check("class C : B {} class B : A {} class A {} fun main(): void {}");
        CollectionAssert.AreEqual(new[] { "A", "B", "C" }, program.Types.Select(t => t.Name).ToArray());
    }

    [TestMethod]
    public void LocalsGetUniqueSlots()
    {
        var program = Check("fun main(): void { { var a = 1; } { var a = 2; } var b = 3; }");
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, program.Main!.Locals.Select(l => l.Index).ToArray());
    }

    [TestMethod]
    public void ConstructorChainsToBase()
    {
        var program = Check("""
            class A { init(x: int) {} }
            class B : A { init() { super.init(42); } }
            fun main(): void {}
            """);
        var aCtor = program.Types.Single(t => t.Name == "A").Constructor!;
        var ctor = program.Types.Single(t => t.Name == "B").Constructor!;
        Assert.AreSame(aCtor, ctor.BaseConstructor);

        // super.init(42) becomes the first (and here only) statement of the body.
        var baseCall = (BoundBaseConstructorCall)ctor.Body!.Statements.Single();
        Assert.AreSame(aCtor, baseCall.Constructor);
        Assert.AreEqual(42, ((BoundLiteral)baseCall.Arguments.Single()).Value);
    }

    [TestMethod]
    public void ImplicitConstructorHasBodyThatCallsBase()
    {
        var program = Check("""
            class A { init() { var x = 1; } }
            class B : A {}
            fun main(): void {}
            """);
        var ctor = program.Types.Single(t => t.Name == "B").Constructor!;
        Assert.IsTrue(ctor.IsImplicit);
        var baseCall = (BoundBaseConstructorCall)ctor.Body!.Statements.Single();
        Assert.AreSame(program.Types.Single(t => t.Name == "A").Constructor, baseCall.Constructor);
        Assert.IsEmpty(baseCall.Arguments);
    }

    [TestMethod]
    public void ClassWithoutBaseChainsToObjectConstructor()
    {
        var program = Check("""
            class Implicit {}
            class Explicit { var n: int; init(n: int) { this.n = n; } }
            fun main(): void {}
            """);
        foreach (var type in program.Types)
        {
            var ctor = type.Constructor!;
            Assert.AreSame(ConstructorSymbol.Object, ctor.BaseConstructor, type.Name);
            var baseCall = (BoundBaseConstructorCall)ctor.Body!.Statements[0];
            Assert.AreSame(ConstructorSymbol.Object, baseCall.Constructor, type.Name);
        }
        Assert.IsTrue(ConstructorSymbol.Object.IsObjectConstructor);
        Assert.IsFalse(ConstructorSymbol.Object.IsImplicit);
        Assert.AreSame(TypeSymbol.Object, ConstructorSymbol.Object.DeclaringType);
    }

    [TestMethod]
    public void StructConstructorHasNoBaseCall()
    {
        var program = Check("""
            struct P { var x: int; init(x: int) { this.x = x; } }
            struct Q { var y: int; }
            fun main(): void {}
            """);
        var ctor = program.Types.Single(t => t.Name == "P").Constructor!;
        Assert.IsNull(ctor.BaseConstructor);
        Assert.IsFalse(ctor.Body!.Statements.OfType<BoundBaseConstructorCall>().Any());
        Assert.IsNull(program.Types.Single(t => t.Name == "Q").Constructor); // Q() is still the zero value
    }
}
