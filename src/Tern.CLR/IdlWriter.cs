using System.Reflection.Metadata;
using Tern.Semantics;

namespace Tern.CLR;

public struct MethodReference
{
    FunctionReference FunctionDefinition { get; init; }
    // Other stuff
}

public struct FunctionReference
{
    public required TypeReference StaticClass { get; init; }
    public required string FunctionName { get; init; }
    public required TypeReference ReturnType { get; init; }
    public required TypeReference[] ParameterTypes { get; init; }
}

public struct TypeReference
{
    public required string AssemblyName { get; init; }
    public required string Namespace { get; init; }
    public required string TypeName { get; set; }
}

public abstract class IdlWriter
{
    protected IdlWriter(IdlWriter parent)
    {
        MethodNames = parent.MethodNames;
        FunctionNames = parent.FunctionNames;
        TypeNames = parent.TypeNames;
        BuiltinStatics = parent.BuiltinStatics;
        Writer = parent.Writer;
    }

    protected IdlWriter(TextWriter writer)
    {
        MethodNames = [];
        FunctionNames = [];
        TypeNames = [];
        BuiltinStatics = [];
        Writer = writer;
    }

    // All global references
    public Dictionary<MethodSymbol, MethodReference> MethodNames { get; }
    public Dictionary<FunctionSymbol, FunctionReference> FunctionNames { get; }
    public Dictionary<TypeSymbol, TypeReference> TypeNames { get; }
    public Dictionary<Type, FunctionReference> BuiltinStatics { get; }

    public TextWriter Writer { get; }


}

public class ExpressionWriter : IdlWriter, IBoundExprVisitor<object?>
{
    public ExpressionWriter(IdlWriter parent) : base(parent)
    {
    }

    public object? VisitArrayCreation(BoundArrayCreation expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitArrayElement(BoundArrayElement expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitArrayLength(BoundArrayLength expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitArrayLiteral(BoundArrayLiteral expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitAssignment(BoundAssignment expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitBinary(BoundBinary expr)
    {
        switch (expr.Operator)
        {
            case BinaryOperatorKind.Add:
                expr.Left.Accept(this);
                expr.Right.Accept(this);
                Writer.WriteAdd();

                break;
        }

        return null;
    }

    public object? VisitBuiltinCall(BoundBuiltinCall expr)
    {
        // TODO: deal with non-static (method like) functions
        if (expr.Receiver != null)
        {
            throw new NotImplementedException("Method builtins not accepted");
        }

        var func = BuiltinStatics[expr.Method.DeclaringType!];

        // TODO: Remove duplication with regular call

        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }

        Writer.Write("call ");

        Writer.WriteFunctionReference(func);
        Writer.Write(Environment.NewLine);

        return null;
    }

    private void WriteType(TypeSymbol type)
    {
        var typeName = TypeNames[type];
        Writer.WriteTypeReference(typeName);
    }

    public object? VisitCall(BoundCall expr)
    {
        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }

        Writer.Write("call ");
        var func = FunctionNames[expr.Function];
        Writer.WriteFunctionReference(func);
        Writer.Write(Environment.NewLine);

        return null;
    }

    public object? VisitCompoundAssignment(BoundCompoundAssignment expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitConditional(BoundConditional expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitConversion(BoundConversion expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitError(BoundError expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitFieldAccess(BoundFieldAccess expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitIncrement(BoundIncrement expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitLiteral(BoundLiteral expr)
    {
        if (expr.Value is null)
        {
            throw new InvalidOperationException("Value shouldn't be null?");
        }

        if (expr.Type == TypeSymbol.Int)
        {
            Writer.WriteLoadConstant("i4", expr.Value!.ToString()!);
            return null;
        }
        if (expr.Type == TypeSymbol.String)
        {
            Writer.WriteLoadString(expr.Value!.ToString()!);
            return null;
        }

        throw new NotImplementedException();
    }

    public object? VisitLogical(BoundLogical expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitMethodCall(BoundMethodCall expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitObjectCreation(BoundObjectCreation expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitThis(BoundThis expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitTypeTest(BoundTypeTest expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitUnary(BoundUnary expr)
    {
        throw new NotImplementedException();
    }

    public object? VisitVariable(BoundVariable expr)
    {
        throw new NotImplementedException();
    }
}

public class StatementWriter : IdlWriter, IBoundStmtVisitor<object?>
{
    public StatementWriter(IdlWriter parent) : base(parent)
    {
    }

    public object? VisitBlock(BoundBlock stmt)
    {
        // TODO: Open brace?

        foreach (var inner in stmt.Statements)
        {
            inner.Accept(this);
        }

        return null;
    }

    public object? VisitBreak(BoundBreak stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitContinue(BoundContinue stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitDoWhile(BoundDoWhile stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitExpressionStatement(BoundExpressionStatement stmt)
    {
        var visitor = new ExpressionWriter(this);

        stmt.Expression.Accept(visitor);

        return null;
    }

    public object? VisitFor(BoundFor stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitIf(BoundIf stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitReturn(BoundReturn stmt)
    {
        var visitor = new ExpressionWriter(this);

        if (stmt.Value != null)
        {
            stmt.Value.Accept(visitor);
        }

        Writer.WriteLine("ret");

        return null;
    }

    public object? VisitSwitch(BoundSwitch stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitVariableDeclaration(BoundVariableDeclaration stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitWhile(BoundWhile stmt)
    {
        throw new NotImplementedException();
    }
}

public class ProgramWriter : IdlWriter
{
    private BoundProgram Program { get; }

    public static void WriteProgram(BoundProgram program, TextWriter writer)
    {
        _ = new ProgramWriter(program, writer);
    }

    private ProgramWriter(BoundProgram program, TextWriter writer) : base(writer)
    {
        Program = program;

        AddDefinitions();
        WriteAssembly();
    }

    private void AddTypes()
    {
        TypeNames.Add(TypeSymbol.Int, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "int32"
        });

        TypeNames.Add(TypeSymbol.String, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "string"
        });

        TypeNames.Add(TypeSymbol.Void, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "void"
        });

        TypeNames.Add(TypeSymbol.Object, new TypeReference
        {
            AssemblyName = "System.Runtime",
            Namespace = "System",
            TypeName = "Object"
        });

        foreach (var type in Program.Types)
        {
            // TODO: Add non-builtin types
        }
    }

    private void AddBuiltinFunctions()
    {
        BuiltinStatics.Add(typeof(Console), new FunctionReference
        {
            StaticClass = new TypeReference
            {
                AssemblyName = "System.Console",
                Namespace = "System",
                TypeName = "Console"
            },
            FunctionName = "WriteLine",
            ReturnType = TypeNames[TypeSymbol.Void],
            ParameterTypes = [
                TypeNames[TypeSymbol.String]
            ]
        });

    }

    private void AddDefinitions()
    {
        AddTypes();
        AddBuiltinFunctions();
    }

    private void WriteType(TypeSymbol type)
    {
        var typeName = TypeNames[type];
        Writer.WriteTypeReference(typeName);
    }

    private void WriteStaticMethods()
    {
        foreach (var function in Program.Functions)
        {
            Writer.Write(".method public hidebysig static ");
            WriteType(function.ReturnType);
            Writer.Write(" ");
            Writer.Write(function.Name);
            Writer.Write("(");
            foreach (var argument in function.Parameters)
            {
                // TODO: Write arguments
            }
            Writer.Write(")");
            Writer.Write(" cil managed");

            Writer.Write(Environment.NewLine);

            Writer.WriteLine("{");
            if (function == Program.Main)
            {
                Writer.WriteLine(".entrypoint");
                Writer.WriteLine(".maxstack 8");
            }

            var block = new StatementWriter(this);

            if (function.Body != null)
            {
                function.Body.Accept(block);

            }

            // TODO: Potentially a double ret
            Writer.WriteLine("ret");

            Writer.WriteLine("}");

        }

    }

    private void WriteAssembly()
    {
        Writer.WriteExtern("System.Runtime");
        Writer.WriteExtern("System.Console");

        Writer.WriteLine(".assembly ProgramIL {}");
        Writer.WriteLine(".module ProgramIL.dll");

        Writer.WriteLine(".class public auto ansi abstract sealed beforefieldinit Program");
        Writer.WriteLine("extends ");
        Writer.WriteTypeReference(TypeNames[TypeSymbol.Object]);
        Writer.WriteLine("{");
        WriteStaticMethods();
        Writer.WriteLine("}");
    }
}
