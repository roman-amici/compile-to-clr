using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Text;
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

    public override string ToString()
    {
        var sw = new StringWriter();
        sw.WriteTypeReference(this);

        return sw.ToString();
    }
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
    public Dictionary<BuiltinMethodSymbol, FunctionReference> BuiltinStatics { get; }

    public TextWriter Writer { get; protected init; }
}

// Keep this as a reference type so that we can easily pass it to children in a mutable manner
public class FunctionBodyState
{
    public Dictionary<VariableSymbol, int> LocalSlots { get; } = new();
    public Dictionary<VariableSymbol, int> ParameterSlots { get; } = new();
    public Dictionary<BoundLabel, string> LoopLabels { get; } = new();

    public int MaxStackDepth { get; set; }
    public int CurrentStackDepth
    {
        get => field;
        set
        {
            field = value;
            if (field < 0)
            {
                throw new InvalidOperationException("Stack depth is less than 0");
            }
            MaxStackDepth = Math.Max(MaxStackDepth, field);
        }
    }

    // In the order they appear
    public List<LocalSymbol> Locals { get; } = new();

    private int labelIndex;
    public int NextLabelIndex()
    {
        return labelIndex++;
    }

    public string AddLoopLabel(BoundLabel label, string prefix)
    {
        var ilLabel = NextLabel(prefix);
        LoopLabels.Add(label, prefix);

        return ilLabel;
    }

    public string NextLabel(string prefix)
    {
        return $"{prefix}_{NextLabelIndex()}";
    }

    internal int AddLocal(LocalSymbol local)
    {
        Locals.Add(local);
        LocalSlots.Add(local, local.Index);

        return local.Index;
    }
}

public abstract class FunctionBodyWriter : IdlWriter
{
    protected FunctionBodyWriter(FunctionBodyWriter parent) : base(parent)
    {
        FunctionState = parent.FunctionState;
    }

    protected FunctionBodyWriter(IdlWriter parent) : base(parent)
    {
        FunctionState = new FunctionBodyState();
    }

    // Presented in the order they appear
    public FunctionBodyState FunctionState { get; }

    public void Pop()
    {
        Writer.WritePop();
        FunctionState.CurrentStackDepth--;
    }

    public void BrFalse(string label)
    {
        Writer.WriteBrFalse(label);
        FunctionState.CurrentStackDepth--;
    }

    public void BrTrue(string label)
    {
        Writer.WriteBrTrue(label);
        FunctionState.CurrentStackDepth--;
    }

    public void SetLocal(int slot)
    {
        Writer.WriteSetLocal(slot);
        FunctionState.CurrentStackDepth--;
    }

    public void SetArg(int slot)
    {
        Writer.WriteSetArg(slot);
        FunctionState.CurrentStackDepth--;
    }

    public void LoadArg(int index)
    {
        Writer.WriteLoadArg(index);
        FunctionState.CurrentStackDepth++;
    }

    public void LoadLocal(int index)
    {
        Writer.WriteLoadLocal(index);
        FunctionState.CurrentStackDepth++;
    }
}

public class ExpressionWriter : FunctionBodyWriter, IBoundExprVisitor<object?>
{
    public ExpressionWriter(FunctionBodyWriter parent) : base(parent)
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
        expr.Value.Accept(this);

        if (expr.Target is BoundVariable variable)
        {
            SetVariable(variable.Variable, true);
        }

        throw new NotImplementedException();
    }

    public object? VisitBinary(BoundBinary expr)
    {
        // Update max depth by 2, end with two values on the stack
        expr.Left.Accept(this);
        expr.Right.Accept(this);

        WriteOperator(expr.Operator);

        return null;
    }

    public object? VisitBuiltinCall(BoundBuiltinCall expr)
    {
        // TODO: deal with non-static (method like) functions
        if (expr.Receiver != null)
        {
            throw new NotImplementedException("Method builtins not accepted");
        }

        var func = BuiltinStatics[expr.Builtin];

        // TODO: unify with call expr
        var depthBefore = FunctionState.CurrentStackDepth;
        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }

        Writer.Write("call ");

        Writer.WriteFunctionReference(func);
        Writer.Write(Environment.NewLine);
        FunctionState.CurrentStackDepth = depthBefore;
        if (expr.Type != TypeSymbol.Void)
        {
            FunctionState.CurrentStackDepth++;
        }

        return null;
    }

    public object? VisitCall(BoundCall expr)
    {
        var depthBefore = FunctionState.CurrentStackDepth;
        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }
        FunctionState.CurrentStackDepth = depthBefore;
        if (expr.Function.ReturnType != TypeSymbol.Void)
        {
            FunctionState.CurrentStackDepth++;
        }

        Writer.Write("call ");
        var func = FunctionNames[expr.Function];
        Writer.WriteFunctionReference(func);
        Writer.Write(Environment.NewLine);

        return null;
    }

    private void LoadConstant(int value)
    {
        Writer.WriteLoadConstant(value);
        FunctionState.CurrentStackDepth++;
    }

    public object? VisitCompoundAssignment(BoundCompoundAssignment expr)
    {
        expr.Target.Accept(this);
        expr.Value.Accept(this);

        WriteOperator(expr.Operator);

        if (expr.Target is BoundVariable ident)
        {
            SetVariable(ident.Variable, true);
        }
        else
        {
            throw new NotImplementedException();
        }

        return null;
    }

    private void WriteOperator(BinaryOperatorKind op)
    {
        switch (op)
        {
            case BinaryOperatorKind.Add:
                // TODO: Concat behavior
                Writer.WriteAdd();

                break;
            case BinaryOperatorKind.Subtract:
                Writer.WriteSub();
                break;

            case BinaryOperatorKind.Multiply:
                Writer.WriteMul();
                break;

            case BinaryOperatorKind.Divide:
                Writer.WriteDiv();
                break;

            case BinaryOperatorKind.Remainder:
                Writer.WriteRemainder();
                break;

            case BinaryOperatorKind.Equal:
                Writer.WriteEq();
                break;

            case BinaryOperatorKind.NotEqual:
                Writer.WriteNotEqual();
                break;

            case BinaryOperatorKind.Greater:
                Writer.WriteGt();
                break;

            case BinaryOperatorKind.GreaterOrEqual:
                Writer.WriteGtEq();
                break;

            case BinaryOperatorKind.Less:
                Writer.WriteLt();
                break;

            case BinaryOperatorKind.LessOrEqual:
                Writer.WriteLtEq();
                break;

            default:
                throw new NotImplementedException();
        }

        // End with one value on the stack
        FunctionState.CurrentStackDepth--;
    }

    public object? VisitConditional(BoundConditional expr)
    {
        var falseBranch = $"BRANCH_FALSE_{FunctionState.NextLabelIndex()}";

        expr.Condition.Accept(this);
        BrFalse(falseBranch);
        expr.Then.Accept(this);
        Writer.WriteLabel(falseBranch);
        expr.Else.Accept(this);

        return null;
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

    private void SetVariable(VariableSymbol variable, bool pushResult)
    {
        if (variable is LocalSymbol local)
        {
            SetLocal(local.Index);

            if (pushResult)
            {
                LoadLocal(local.Index);
            }

        }
        else if (variable is ParameterSymbol arg)
        {
            SetArg(arg.Index);

            if (pushResult)
            {
                LoadArg(arg.Index);
            }
        }
        else
        {
            throw new NotImplementedException();
        }
    }

    private void Dup()
    {
        Writer.WriteDup();
        FunctionState.CurrentStackDepth++;
    }

    public object? VisitIncrement(BoundIncrement expr)
    {
        expr.Target.Accept(this);
        if (!expr.IsPrefix)
        {
            Dup();
        }

        LoadConstant(1);

        if (expr.IsIncrement)
        {
            Writer.WriteAdd();
            FunctionState.CurrentStackDepth--;
        }
        else
        {
            Writer.WriteSub();
            FunctionState.CurrentStackDepth--;
        }

        if (expr.Target is BoundVariable ident)
        {
            SetVariable(ident.Variable, expr.IsPrefix);
        }
        else
        {
            throw new NotImplementedException();
        }

        return null;
    }

    public object? VisitLiteral(BoundLiteral expr)
    {
        if (expr.Value is null)
        {
            throw new InvalidOperationException("Value shouldn't be null?");
        }

        if (expr.Type == TypeSymbol.Int)
        {
            LoadConstant((int)expr.Value!);
            return null;
        }

        if (expr.Type == TypeSymbol.String)
        {
            Writer.WriteLoadString(expr.Value!.ToString()!);
            FunctionState.CurrentStackDepth++;
            return null;
        }

        throw new NotImplementedException();
    }

    public object? VisitLogical(BoundLogical expr)
    {
        if (expr.IsAnd)
        {
            var falseLabel = $"BRANCH_AND_FALSE_{FunctionState.NextLabelIndex()}";
            expr.Left.Accept(this);
            BrFalse(falseLabel);
            expr.Right.Accept(this);
            Writer.WriteLabel(falseLabel);
            // Branch pops, so put "false" back on the stack
            Writer.WriteFalse();
        }
        else
        {
            var trueLabel = $"BRANCH_OR_TRUE_{FunctionState.NextLabelIndex()}";
            expr.Left.Accept(this);
            BrTrue(trueLabel);
            expr.Right.Accept(this);
            Writer.WriteLabel(trueLabel);
            // Branch pops, so put "true" back on the stack
            Writer.WriteTrue();
        }

        // True or False left on the stack
        FunctionState.CurrentStackDepth--;

        return null;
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
        expr.Operand.Accept(this);
        switch (expr.Operator)
        {
            case UnaryOperatorKind.Negate:
                Writer.WriteNeg();
                break;
            case UnaryOperatorKind.LogicalNot:
                // Logical not pushed 0 to the stack
                FunctionState.CurrentStackDepth++;
                FunctionState.CurrentStackDepth--;
                Writer.WriteNot();
                break;
            default:
                throw new NotImplementedException();
        }

        return null;
    }

    public object? VisitVariable(BoundVariable expr)
    {
        if (expr.Variable is ParameterSymbol param)
        {
            LoadArg(param.Index);
        }
        else if (expr.Variable is LocalSymbol local)
        {
            LoadLocal(local.Index);
        }
        else
        {
            throw new NotImplementedException();
        }

        return null;
    }
}

public class StatementWriter : FunctionBodyWriter, IBoundStmtVisitor<object?>
{
    public StatementWriter(FunctionBodyWriter parent) : base(parent)
    {
    }

    public StatementWriter(IdlWriter parent, IEnumerable<ParameterSymbol> parameters, TextWriter buffer) : base(parent)
    {
        Writer = buffer;
    }

    public object? VisitBlock(BoundBlock stmt)
    {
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

    public void VisitExpressionStatement(BoundExpr expr)
    {
        var visitor = new ExpressionWriter(this);

        expr.Accept(visitor);

        if (expr.Type != TypeSymbol.Void)
        {
            Pop();
        }
    }

    public object? VisitExpressionStatement(BoundExpressionStatement stmt)
    {
        VisitExpressionStatement(stmt.Expression);

        return null;
    }

    public object? VisitFor(BoundFor stmt)
    {
        stmt.Initializer?.Accept(this);
        var endLabel = FunctionState.AddLoopLabel(stmt.BreakLabel, "FOR_END");
        var incrementLabel = FunctionState.AddLoopLabel(stmt.ContinueLabel, "FOR_INCREMENT");
        var conditionLabel = FunctionState.NextLabel("FOR_CONDITION");
        Writer.WriteLabel(conditionLabel);

        var exprWriter = new ExpressionWriter(this);
        stmt.Condition?.Accept(exprWriter);
        BrFalse(endLabel);
        stmt.Body.Accept(this);

        Writer.WriteLabel(incrementLabel);

        if (stmt.Increment != null)
        {
            VisitExpressionStatement(stmt.Increment);
        }

        Writer.WriteBranch(conditionLabel);
        Writer.WriteLabel(endLabel);

        return null;
    }

    public object? VisitIf(BoundIf stmt)
    {
        var elseBranch = $"BRANCH_ELSE_{FunctionState.NextLabelIndex()}";

        var exprResolver = new ExpressionWriter(this);
        stmt.Condition.Accept(exprResolver);
        BrFalse(elseBranch);
        stmt.Then.Accept(this);

        Writer.WriteLabel(elseBranch);
        if (stmt.Else != null)
        {
            stmt.Else.Accept(this);
        }

        return null;
    }

    public object? VisitReturn(BoundReturn stmt)
    {
        var visitor = new ExpressionWriter(this);

        if (stmt.Value != null)
        {
            stmt.Value.Accept(visitor);
            FunctionState.CurrentStackDepth--;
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
        var slot = FunctionState.AddLocal(stmt.Local);

        if (stmt.Initializer != null)
        {
            var expr = new ExpressionWriter(this);
            stmt.Initializer.Accept(expr);
            SetLocal(slot);
        }

        return null;
    }

    public object? VisitWhile(BoundWhile stmt)
    {
        throw new NotImplementedException();
    }
}

public class ProgramWriter : IdlWriter
{
    private BoundProgram Program { get; }

    private static TypeReference ProgramType = new TypeReference()
    {
        AssemblyName = string.Empty,
        Namespace = string.Empty,
        TypeName = "Program"
    };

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

        TypeNames.Add(TypeSymbol.Bool, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "bool"
        });

        TypeNames.Add(TypeSymbol.Char, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "char"
        });

        TypeNames.Add(TypeSymbol.Double, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "double"
        });

        TypeNames.Add(TypeSymbol.Long, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "long"
        });

        TypeNames.Add(TypeSymbol.Null, new TypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "null"
        });

        foreach (var type in Program.Types)
        {
            // TODO: Add non-builtin types
        }
    }

    private void AddBuiltinFunctions()
    {
        foreach (var builtin in Builtins.All)
        {
            foreach (var overload in builtin.Overloads)
            {
                if (overload.ReceiverType != null)
                {
                    continue;
                }

                BuiltinStatics.Add(overload, new FunctionReference
                {
                    StaticClass = new TypeReference
                    {
                        AssemblyName = overload.AssemblyName,
                        Namespace = overload.Namespace,
                        TypeName = overload.TypeName,
                    },
                    FunctionName = overload.MetadataName,
                    ParameterTypes = overload.SignatureParameterTypes
                        .Select(x => TypeNames[x])
                        .ToArray(),
                    ReturnType = TypeNames[overload.ReturnType]
                });
            }
        }
    }

    private void AddStaticFunctions()
    {
        foreach (var func in Program.Functions)
        {
            FunctionNames.Add(func, new FunctionReference
            {
                StaticClass = ProgramType,
                FunctionName = func.Name,
                ReturnType = TypeNames[func.ReturnType],
                ParameterTypes = func.Parameters
                    .Select(x => TypeNames[x.Type])
                    .ToArray()
            });
        }
    }

    private void AddDefinitions()
    {
        AddTypes();
        AddBuiltinFunctions();
        AddStaticFunctions();
    }

    private void WriteType(TypeSymbol type)
    {
        var typeName = TypeNames[type];
        Writer.WriteTypeReference(typeName);
    }

    private void WriteVariableList(IEnumerable<VariableSymbol> variables)
    {
        Writer.Write("(");
        Writer.Write(string.Join(",", variables.Select(x => $"{TypeNames[x.Type]} {x.Name}")));
        Writer.Write(")");
    }

    private void WriteStaticFunctions()
    {
        foreach (var function in Program.Functions)
        {
            Writer.Write(".method public hidebysig static ");
            WriteType(function.ReturnType);
            Writer.Write(" ");
            Writer.Write(function.Name);
            WriteVariableList(function.Parameters);
            Writer.Write(" cil managed");

            Writer.Write(Environment.NewLine);

            Writer.WriteLine("{");
            if (function == Program.Main)
            {
                Writer.WriteLine(".entrypoint");
            }

            if (function.Body != null)
            {
                var functionBuffer = new StringWriter();
                var block = new StatementWriter(this, function.Parameters, functionBuffer);

                function.Body.Accept(block);

                if (function.ReturnType == TypeSymbol.Void && block.FunctionState.CurrentStackDepth != 0)
                {
                    throw new InvalidOperationException($"{function.Name}: Stack should be 0, instead was {block.FunctionState.CurrentStackDepth}");
                }

                Writer.WriteLine($".maxstack {block.FunctionState.MaxStackDepth}");
                Writer.Write(".locals init ");
                WriteVariableList(block.FunctionState.Locals);
                Writer.Write(Environment.NewLine);

                Writer.Write(functionBuffer);
            }

            if (function.ReturnType == TypeSymbol.Void)
            {
                Writer.WriteLine("ret");
            }

            Writer.WriteLine("}");
        }
    }

    private void WriteAssembly()
    {
        Writer.WriteExtern("System.Runtime");
        Writer.WriteExtern("System.Console");

        Writer.WriteLine(".assembly ProgramIL {}");
        Writer.WriteLine(".module ProgramIL.dll");

        Writer.WriteLine(".class public auto ansi abstract sealed beforefieldinit ");
        Writer.WriteTypeReference(ProgramType);
        Writer.WriteLine(" extends ");
        Writer.WriteTypeReference(TypeNames[TypeSymbol.Object]);
        Writer.WriteLine("{");
        WriteStaticFunctions();
        Writer.WriteLine("}");
    }
}
