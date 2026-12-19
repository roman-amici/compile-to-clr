using System.Linq.Expressions;
using System.Numerics;
using System.Reflection.Metadata;
using System.Text.RegularExpressions;
using Tern.Semantics;

namespace Tern.CLR;

public struct MethodReference
{
    public required string Namespace { get; init; }
    public required string MethodName { get; init; }
}

public struct FunctionReference
{
    public required string Namespace { get; init; }
    public required string FunctionName { get; init; }
}

public struct TypeReference
{
    public required string Namespace { get; init; }
    public required string TypeName { get; set; }
}

public class ExpressionWriter : IBoundExprVisitor<object?>
{
    // TODO: Base class which holds global state
    public required Dictionary<MethodSymbol, MethodReference> MethodNames { get; init; }
    public required Dictionary<FunctionSymbol, FunctionReference> FunctionNames { get; init; }
    public required Dictionary<TypeSymbol, TypeReference> TypeNames { get; init; }
    public required Dictionary<Type, FunctionReference> BuiltinStatic { get; init; }

    public required TextWriter Writer { get; init; }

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

        var func = BuiltinStatic[expr.Method.DeclaringType!];

        // TODO: Remove duplication with regular call

        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }

        Writer.Write("call ");

        WriteType(expr.Type);
        Writer.Write(" ");

        Writer.WriteFunctionReference(func);

        if (expr.Arguments.Count == 0)
        {
            Writer.Write("()");
        }
        else if (expr.Arguments.Count == 1)
        {
            Writer.Write("(");
            WriteType(expr.Arguments[0].Type);
        }
        else
        {
            Writer.Write("(");
            for (var i = 0; i < expr.Arguments.Count - 1; i++)
            {
                WriteType(expr.Arguments[0].Type);
                Writer.Write(",");
            }

            WriteType(expr.Arguments[expr.Arguments.Count - 1].Type);
        }
        Writer.Write(")");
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
        WriteType(expr.Type);
        Writer.Write(" ");

        Writer.WriteFunctionReference(func);

        if (expr.Arguments.Count == 0)
        {
            Writer.Write("()");
        }
        else if (expr.Arguments.Count == 1)
        {
            Writer.Write("(");
            WriteType(expr.Arguments[0].Type);
        }
        else
        {
            Writer.Write("(");
            for (var i = 0; i < expr.Arguments.Count - 1; i++)
            {
                WriteType(expr.Arguments[0].Type);
                Writer.Write(",");
            }

            WriteType(expr.Arguments[expr.Arguments.Count - 1].Type);
            Writer.Write(")");
        }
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

public class StatementWriter : IBoundStmtVisitor<object?>
{
    public required Dictionary<MethodSymbol, MethodReference> MethodNames { get; init; }
    public required Dictionary<FunctionSymbol, FunctionReference> FunctionNames { get; init; }
    public required Dictionary<TypeSymbol, TypeReference> TypeNames { get; init; }
    public required Dictionary<Type, FunctionReference> BuiltinStatic { get; init; }

    public required TextWriter Writer { get; init; }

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
        var visitor = new ExpressionWriter()
        {
            Writer = Writer,
            FunctionNames = FunctionNames,
            MethodNames = MethodNames,
            TypeNames = TypeNames,
            BuiltinStatic = BuiltinStatic,
        };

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
        var visitor = new ExpressionWriter()
        {
            Writer = Writer,
            FunctionNames = FunctionNames,
            MethodNames = MethodNames,
            TypeNames = TypeNames,
            BuiltinStatic = BuiltinStatic,
        };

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

public class ProgramWriter
{
    private Dictionary<MethodSymbol, MethodReference> MethodNames { get; } = new();
    private Dictionary<FunctionSymbol, FunctionReference> FunctionNames { get; } = new();
    private Dictionary<TypeSymbol, TypeReference> TypeNames { get; } = new();
    private Dictionary<Type, FunctionReference> BuiltinStatic { get; } = new();

    private TextWriter Writer { get; }

    private BoundProgram Program { get; }

    public static void WriteProgram(BoundProgram program, TextWriter writer)
    {
        _ = new ProgramWriter(program, writer);
    }

    private void AddTypes()
    {
        TypeNames.Add(TypeSymbol.Int, new TypeReference
        {
            Namespace = string.Empty,
            TypeName = "int32"
        });
        TypeNames.Add(TypeSymbol.String, new TypeReference
        {
            Namespace = string.Empty,
            TypeName = "string"
        });
        TypeNames.Add(TypeSymbol.Void, new TypeReference
        {
            Namespace = string.Empty,
            TypeName = "void"
        });

        foreach (var type in Program.Types)
        {
            // TODO: Add non-builtin types
        }
    }

    private void AddBuiltinFunctions()
    {
        BuiltinStatic.Add(typeof(Console), new FunctionReference
        {
            FunctionName = "WriteLine",
            Namespace = "System.Console"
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

            var block = new StatementWriter()
            {
                Writer = Writer,
                BuiltinStatic = BuiltinStatic,
                FunctionNames = FunctionNames,
                MethodNames = MethodNames,
                TypeNames = TypeNames
            };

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
        Writer.WriteLine("extends [System.Runtime]System.Object");
        Writer.WriteLine("{");
        WriteStaticMethods();
        Writer.WriteLine("}");
    }

    private ProgramWriter(BoundProgram program, TextWriter writer)
    {
        Writer = writer;
        Program = program;

        AddDefinitions();

        WriteAssembly();
    }
}
