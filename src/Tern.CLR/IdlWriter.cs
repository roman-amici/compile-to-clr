using System.Globalization;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Tern.Semantics;
using Tern.Syntax;

namespace Tern.CLR;


public struct MethodReference
{
    public required FunctionReference FunctionDefinition { get; init; }
    public required bool IsInstance { get; init; }
}

public struct FunctionReference
{
    public required BaseTypeReference ClassName { get; init; }
    public required string FunctionName { get; init; }
    public required TypeReference ReturnType { get; init; }
    public required TypeReference[] ParameterTypes { get; init; }
}

public enum TypeKind
{
    Primitive,
    Class,
    Struct
}

public abstract class TypeReference
{

    public override string ToString()
    {
        var sw = new StringWriter();
        WriteTypeReference(sw);

        return sw.ToString();
    }

    public abstract void WriteTypeReference(TextWriter writer);
    public abstract void WriteTypeName(TextWriter writer);
}

public class BaseTypeReference : TypeReference
{
    public required string AssemblyName { get; init; }
    public required string Namespace { get; init; }
    public required string TypeName { get; init; }
    public required TypeKind Kind { get; init; }

    public override void WriteTypeName(TextWriter writer)
    {
        writer.WriteBaseTypeName(this);
    }

    public override void WriteTypeReference(TextWriter writer)
    {
        writer.WriteBaseTypeReference(this);
    }
}

public class ArrayTypeReference : TypeReference
{
    public required TypeReference ElementType { get; set; }

    public override void WriteTypeName(TextWriter writer)
    {
        // This should never apply to array types?
        writer.WriteArrayTypeReference(this);
    }

    public override void WriteTypeReference(TextWriter writer)
    {
        writer.WriteArrayTypeReference(this);
    }
}

public struct FieldReference
{
    public required TypeReference TypeReference { get; init; }
    public required string FieldName { get; init; }
}

/// <summary>References shared by every writer for one program. Add new program-wide lookups here.</summary>
public class GlobalState
{
    public Dictionary<MethodSymbol, MethodReference> MethodNames { get; } = new();
    public Dictionary<FieldSymbol, FieldReference> FieldNames { get; } = new();
    public Dictionary<FunctionLikeSymbol, FunctionReference> FunctionNames { get; } = new();
    public Dictionary<TypeSymbol, BaseTypeReference> TypeNames { get; } = new();
    // Built-in static functions like Print.
    public Dictionary<BuiltinMethodSymbol, FunctionReference> BuiltinStatics { get; } = new();

    // Methods of builtin types like string.length.
    public Dictionary<BuiltinMethodSymbol, MethodReference> BuiltinMethods { get; } = new();

    public TypeReference GetTypeReference(TypeSymbol sym)
    {
        if (sym is ArrayTypeSymbol arr)
        {
            return new ArrayTypeReference()
            {
                ElementType = GetTypeReference(arr.ElementType)
            };
        }

        return TypeNames[sym];
    }
}

public abstract class IdlWriter
{
    protected IdlWriter(IdlWriter parent)
    {
        GlobalState = parent.GlobalState;
        Writer = parent.Writer;
    }

    protected IdlWriter(TextWriter writer)
    {
        GlobalState = new GlobalState();
        Writer = writer;
    }

    public GlobalState GlobalState { get; }

    public TextWriter Writer { get; protected init; }
}

// Keep this as a reference type so that we can easily pass it to children in a mutable manner
public class FunctionBodyState
{
    // Potentially remapped if inside an instance method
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

        return local.Index;
    }
}

/// <summary>Writes the body of one function: its statements and expressions.</summary>
public class FunctionWriter : IdlWriter, IBoundExprVisitor<object?>, IBoundStmtVisitor<object?>
{
    public FunctionWriter(IdlWriter parent, TextWriter buffer) : base(parent)
    {
        Writer = buffer;
    }

    public FunctionBodyState FunctionState { get; } = new();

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

    // ---------------------------------------------------------------------------------
    // Expressions
    // ---------------------------------------------------------------------------------

    // Length already pushed onto the stack.
    private void NewArray(ArrayTypeSymbol arrayType)
    {
        Writer.Write("newarr ");
        GlobalState.GetTypeReference(arrayType).WriteTypeName(Writer);

        // Length popped, new array pushed. No net stack change
    }

    public object? VisitArrayCreation(BoundArrayCreation expr)
    {
        expr.Length.Accept(this);
        NewArray(expr.ArrayType);

        return null;
    }

    // Assumes array ref and index already on the stack
    private void LoadArrayElement(TypeSymbol elementType)
    {
        Writer.Write("ldelem ");
        GlobalState.GetTypeReference(elementType).WriteTypeReference(Writer);

        // Pop array ref, index, push array element
        FunctionState.CurrentStackDepth--;

        Writer.WriteLine();
    }

    // Assumes arrayRef, index, and value are on the stack
    private void SetArrayElement(TypeSymbol elementType)
    {
        Writer.Write("stelem ");
        GlobalState.GetTypeReference(elementType).WriteTypeReference(Writer);
        Writer.WriteLine();

        // Pop array ref, index, value
        FunctionState.CurrentStackDepth -= 3;
    }

    public object? VisitArrayElement(BoundArrayElement expr)
    {
        expr.Array.Accept(this);
        expr.Index.Accept(this);

        // Passes the element type, not the array type
        LoadArrayElement(expr.Type);

        return null;
    }

    public object? VisitArrayLength(BoundArrayLength expr)
    {
        expr.Array.Accept(this);
        Writer.WriteLine("ldlen");

        // Pop array ref, push len, no net change

        // Length is uint, convert to int.
        Writer.WriteLine("conv.i4");

        return null;
    }

    public object? VisitArrayLiteral(BoundArrayLiteral expr)
    {
        LoadConstant(expr.Elements.Count);
        NewArray(expr.ArrayType);

        // Array literal on the stack from new array

        for (var i = 0; i < expr.Elements.Count; i++)
        {
            // Need a second copy to keep the return element.
            Dup();

            LoadConstant(i);
            expr.Elements[i].Accept(this);
            SetArrayElement(expr.Elements[i].Type);
        }

        return null;
    }

    public object? VisitAssignment(BoundAssignment expr)
    {
        if (expr.Target is BoundVariable variable)
        {
            expr.Value.Accept(this);
            SetVariable(variable.Variable, true);
        }
        else if (expr.Target is BoundFieldAccess fieldAccess)
        {
            fieldAccess.Receiver.Accept(this);
            expr.Value.Accept(this);

            SetField(fieldAccess);
        }
        else
        {
            throw new NotImplementedException();
        }

        return null;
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
        var depthBefore = FunctionState.CurrentStackDepth;

        FunctionReference func;
        bool callVirt = false;
        if (expr.Receiver != null)
        {
            // Push method reference or "this" to the stack
            expr.Receiver.Accept(this);
            var method = GlobalState.BuiltinMethods[expr.Builtin];
            func = method.FunctionDefinition;

            if (expr.Receiver.Type.IsReferenceType)
            {
                callVirt = true;
            }
        }
        else
        {
            func = GlobalState.BuiltinStatics[expr.Builtin];
        }

        // TODO: unify with call expr

        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }

        if (callVirt)
        {
            Writer.Write("callvirt ");
        }
        else
        {
            Writer.Write("call ");
        }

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
        // Reference should have been pushed already if necessary

        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }
        FunctionState.CurrentStackDepth = depthBefore;
        if (expr.Function.ReturnType != TypeSymbol.Void)
        {
            FunctionState.CurrentStackDepth++;
        }

        if (expr.Type.IsReferenceType)
        {
            Writer.Write("callvirt ");
        }
        else
        {
            Writer.Write("call ");
        }

        var func = GlobalState.FunctionNames[expr.Function];
        Writer.WriteFunctionReference(func);
        Writer.Write(Environment.NewLine);

        return null;
    }

    private void LoadConstant(int value)
    {
        Writer.WriteLoadConstant(value);
        FunctionState.CurrentStackDepth++;
    }

    private void LoadConstant(double value)
    {
        Writer.WriteLoadConstant(value);
        FunctionState.CurrentStackDepth++;
    }

    public object? VisitCompoundAssignment(BoundCompoundAssignment expr)
    {
        if (expr.Target is BoundFieldAccess fa)
        {
            // Push the reference on the stack
            fa.Receiver.Accept(this);
        }

        // Push the current value onto the stack
        expr.Target.Accept(this);

        // Push the update value onto the stack
        expr.Value.Accept(this);

        WriteOperator(expr.Operator);

        if (expr.Target is BoundVariable ident)
        {
            SetVariable(ident.Variable, true);
        }
        else if (expr.Target is BoundFieldAccess fieldAccess)
        {
            SetField(fieldAccess);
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

    private void LoadField(BoundFieldAccess expr)
    {
        expr.Receiver.Accept(this);
        Writer.Write("ldfld ");

        var fieldType = GlobalState.GetTypeReference(expr.Type);
        fieldType.WriteTypeReference(Writer);

        Writer.Write(" ");

        var fieldName = GlobalState.FieldNames[expr.Field];
        Writer.WriteFieldReference(fieldName);
        Writer.WriteLine();

        // Pop the receiver, push the value. No stack change.
    }

    private void SetField(BoundFieldAccess expr)
    {
        // Assumes the value  and receiver are already on the stack
        Writer.Write("stfld ");

        var fieldType = GlobalState.GetTypeReference(expr.Type);
        fieldType.WriteTypeReference(Writer);

        Writer.Write(" ");

        var fieldName = GlobalState.FieldNames[expr.Field];
        Writer.WriteFieldReference(fieldName);
        Writer.WriteLine();

        // Pop receiver and value
        FunctionState.CurrentStackDepth -= 2;

        // Reload the field since this is an expression statement
        LoadField(expr);
    }

    public object? VisitFieldAccess(BoundFieldAccess expr)
    {
        LoadField(expr);

        return null;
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
            var slot = FunctionState.ParameterSlots[arg];
            SetArg(slot);

            if (pushResult)
            {
                LoadArg(slot);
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

        if (expr.Target is BoundFieldAccess field)
        {
            // Push ref on the stack
            field.Receiver.Accept(this);

            // TODO: Handle prefix for fields
        }
        else
        {
            if (!expr.IsPrefix)
            {
                Dup();
            }
        }
        expr.Target.Accept(this);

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
        else if (expr.Target is BoundFieldAccess fieldAccess)
        {
            SetField(fieldAccess);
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

        if (expr.Type == TypeSymbol.Double)
        {
            LoadConstant((double)expr.Value!);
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
        var depthBefore = FunctionState.CurrentStackDepth;
        expr.Receiver.Accept(this);

        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }

        Writer.Write("callvirt instance ");

        var method = GlobalState.MethodNames[expr.Method];
        Writer.WriteFunctionReference(method.FunctionDefinition);
        Writer.WriteLine();

        FunctionState.CurrentStackDepth = depthBefore;
        if (expr.Method.ReturnType != TypeSymbol.Void)
        {
            FunctionState.CurrentStackDepth++;
        }

        return null;
    }

    public object? VisitObjectCreation(BoundObjectCreation expr)
    {
        var before = FunctionState.CurrentStackDepth;
        foreach (var arg in expr.Arguments)
        {
            arg.Accept(this);
        }

        var function = GlobalState.FunctionNames[expr.Constructor!];
        Writer.Write("newobj instance ");
        Writer.WriteFunctionReference(function);
        Writer.WriteLine();

        // Created object is pushed onto the stack
        FunctionState.CurrentStackDepth = before + 1;

        return null;
    }

    public object? VisitThis(BoundThis expr)
    {
        LoadArg(0);

        return null;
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
            var slot = FunctionState.ParameterSlots[param];
            LoadArg(slot);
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

    // ---------------------------------------------------------------------------------
    // Statements
    // ---------------------------------------------------------------------------------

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
        var label = FunctionState.LoopLabels[stmt.Target];
        Writer.WriteBranch(label);

        return null;
    }

    public object? VisitContinue(BoundContinue stmt)
    {
        var label = FunctionState.LoopLabels[stmt.Target];
        Writer.WriteBranch(label);

        return null;
    }

    public object? VisitDoWhile(BoundDoWhile stmt)
    {
        var conditionLabel = FunctionState.AddLoopLabel(stmt.ContinueLabel, "BRANCH_DO_CONDITION");
        var endLabel = FunctionState.AddLoopLabel(stmt.BreakLabel, "BRANCH_DO_END");

        var startLabel = FunctionState.NextLabel("DO_START");
        Writer.WriteLabel(startLabel);
        stmt.Body.Accept(this);
        Writer.WriteLabel(conditionLabel);
        stmt.Condition.Accept(this);
        BrTrue(startLabel);
        Writer.WriteLabel(endLabel);

        return null;
    }

    public void VisitExpressionStatement(BoundExpr expr)
    {
        expr.Accept(this);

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

        stmt.Condition?.Accept(this);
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

        stmt.Condition.Accept(this);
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
        if (stmt.Value != null)
        {
            stmt.Value.Accept(this);
            FunctionState.CurrentStackDepth--;
        }

        Writer.WriteLine("ret");

        return null;
    }

    public object? VisitSwitch(BoundSwitch stmt)
    {
        throw new NotImplementedException();
    }

    public object? VisitBaseConstructorCall(BoundBaseConstructorCall stmt)
    {
        var before = FunctionState.CurrentStackDepth;
        LoadArg(0);
        foreach (var arg in stmt.Arguments)
        {
            arg.Accept(this);
        }
        Writer.Write("call instance ");

        var func = GlobalState.FunctionNames[stmt.Constructor];
        Writer.WriteFunctionReference(func);
        Writer.WriteLine();

        FunctionState.CurrentStackDepth = before;

        return null;
    }

    public object? VisitVariableDeclaration(BoundVariableDeclaration stmt)
    {
        var slot = FunctionState.AddLocal(stmt.Local);

        if (stmt.Initializer != null)
        {
            stmt.Initializer.Accept(this);
            SetLocal(slot);
        }

        return null;
    }

    public object? VisitWhile(BoundWhile stmt)
    {
        var conditionLabel = FunctionState.AddLoopLabel(stmt.ContinueLabel, "BRANCH_WHILE_CONDITION");
        var endLabel = FunctionState.AddLoopLabel(stmt.BreakLabel, "BRANCH_WHILE_END");

        Writer.WriteLabel(conditionLabel);
        stmt.Condition.Accept(this);
        BrFalse(endLabel);
        stmt.Body.Accept(this);
        Writer.WriteLabel(endLabel);

        return null;
    }
}

public class ProgramWriter : IdlWriter
{
    private BoundProgram Program { get; }

    private static BaseTypeReference ProgramType = new BaseTypeReference()
    {
        AssemblyName = string.Empty,
        Namespace = string.Empty,
        TypeName = "Program",
        Kind = TypeKind.Primitive,
    };

    public static void WriteProgram(BoundProgram program, TextWriter writer)
    {
        _ = new ProgramWriter(program, writer);
    }

    private ProgramWriter(BoundProgram program, TextWriter writer) : base(writer)
    {
        Program = program;

        ResolveDefinitions();
        WriteAssembly();
    }

    private void ResolveTypes()
    {
        GlobalState.TypeNames.Add(TypeSymbol.Int, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "int32",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.String, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "string",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.Void, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "void",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.Object, new BaseTypeReference
        {
            AssemblyName = "System.Runtime",
            Namespace = "System",
            TypeName = "Object",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.Bool, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "bool",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.Char, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "char",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.Double, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "float64",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.Long, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "int64",
            Kind = TypeKind.Primitive
        });

        GlobalState.TypeNames.Add(TypeSymbol.Null, new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = "null",
            Kind = TypeKind.Primitive
        });

        GlobalState.FunctionNames.Add(ConstructorSymbol.Object, new FunctionReference()
        {
            ClassName = GlobalState.TypeNames[TypeSymbol.Object],
            FunctionName = ".ctor",
            ParameterTypes = [],
            ReturnType = GlobalState.TypeNames[TypeSymbol.Void]
        });

        foreach (var @class in Program.Types.Where(x => x.IsClass))
        {
            ResolveClass(@class);
        }
    }

    private void ResolveClass(NamedTypeSymbol @class)
    {
        var classRef = new BaseTypeReference
        {
            AssemblyName = string.Empty,
            Namespace = string.Empty,
            TypeName = @class.Name,
            Kind = TypeKind.Class
        };
        GlobalState.TypeNames.Add(@class, classRef);

        foreach (var @field in @class.Fields)
        {
            GlobalState.FieldNames.Add(@field, new FieldReference
            {
                TypeReference = classRef,
                FieldName = @field.Name
            });
        }

        GlobalState.FunctionNames.Add(@class.Constructor!, new FunctionReference()
        {
            ClassName = classRef,
            FunctionName = ".ctor",
            ParameterTypes = @class.Constructor!.Parameters
                .Select(x => GlobalState.GetTypeReference(x.Type))
                .ToArray(),
            ReturnType = GlobalState.GetTypeReference(@class.Constructor!.ReturnType),
        });

        foreach (var method in @class.Methods)
        {
            GlobalState.MethodNames.Add(method, new MethodReference()
            {
                FunctionDefinition = new FunctionReference
                {
                    ClassName = classRef,
                    FunctionName = method.Name,
                    ReturnType = GlobalState.GetTypeReference(method.ReturnType),
                    ParameterTypes = method.Parameters
                .Select(x => GlobalState.GetTypeReference(x.Type))
                .ToArray()
                },
                IsInstance = true
            });
        }
    }

    private void ResolveBuiltinFunctions()
    {
        foreach (var builtin in Builtins.All)
        {
            foreach (var overload in builtin.Overloads)
            {
                if (overload.ReceiverType != null)
                {
                    GlobalState.BuiltinMethods.Add(overload, new MethodReference
                    {
                        FunctionDefinition = new FunctionReference()
                        {
                            ClassName = new BaseTypeReference
                            {
                                AssemblyName = overload.AssemblyName,
                                Namespace = overload.Namespace,
                                TypeName = overload.TypeName,
                                Kind = TypeKind.Primitive
                            },
                            FunctionName = overload.MetadataName,
                            ParameterTypes = overload.SignatureParameterTypes
                                            .Select(x => GlobalState.GetTypeReference(x))
                                            .ToArray(),
                            ReturnType = GlobalState.GetTypeReference(overload.ReturnType)
                        },
                        IsInstance = overload.IsInstance
                    });
                }
                else
                {
                    GlobalState.BuiltinStatics.Add(overload, new FunctionReference
                    {
                        ClassName = new BaseTypeReference
                        {
                            AssemblyName = overload.AssemblyName,
                            Namespace = overload.Namespace,
                            TypeName = overload.TypeName,
                            Kind = TypeKind.Primitive
                        },
                        FunctionName = overload.MetadataName,
                        ParameterTypes = overload.SignatureParameterTypes
                                            .Select(x => GlobalState.GetTypeReference(x))
                                            .ToArray(),
                        ReturnType = GlobalState.GetTypeReference(overload.ReturnType)
                    });
                }
            }
        }
    }

    private void ResolveStaticFunctions()
    {
        foreach (var func in Program.Functions)
        {
            GlobalState.FunctionNames.Add(func, new FunctionReference
            {
                ClassName = ProgramType,
                FunctionName = func.Name,
                ReturnType = GlobalState.GetTypeReference(func.ReturnType),
                ParameterTypes = func.Parameters
                    .Select(x => GlobalState.GetTypeReference(x.Type))
                    .ToArray()
            });
        }
    }

    private void ResolveDefinitions()
    {
        ResolveTypes();
        ResolveBuiltinFunctions();
        ResolveStaticFunctions();
    }

    private void WriteType(TypeSymbol type)
    {
        var typeName = GlobalState.GetTypeReference(type);
        typeName.WriteTypeReference(Writer);
    }

    private void WriteVariableList(IEnumerable<VariableSymbol> variables)
    {
        Writer.Write("(");
        Writer.Write(string.Join(",", variables.Select(x => $"{GlobalState.GetTypeReference(x.Type)} {x.Name}")));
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

            WriteInnerFunction(function, false);

            Writer.WriteLine("}");
        }
    }

    private void WriteField(FieldSymbol field)
    {
        Writer.Write(".field public ");
        GlobalState.GetTypeReference(field.Type).WriteTypeReference(Writer);
        Writer.WriteLine($" {field.Name}");
    }

    private void WriteClasses()
    {
        foreach (var @class in Program.Types.Where(x => x.IsClass))
        {
            Writer.WriteLine($".class public auto ansi beforefieldinit {@class.Name}");
            Writer.WriteLine("extends ");
            if (@class.BaseType == null)
            {
                GlobalState.GetTypeReference(TypeSymbol.Object).WriteTypeName(Writer);
            }
            else
            {
                GlobalState.GetTypeReference(@class.BaseType).WriteTypeName(Writer);
            }
            Writer.WriteLine();
            Writer.WriteLine("{");

            foreach (var field in @class.Fields)
            {
                WriteField(field);
            }

            WriteConstructor(@class.Constructor!);

            foreach (var method in @class.Methods)
            {
                WriteMethod(method);
            }

            Writer.WriteLine("}");
        }
    }

    private void WriteMethod(MethodSymbol method)
    {
        Writer.Write($".method public hidebysig ");
        if (method.IsVirtual)
        {
            Writer.Write("virtual newslot ");
        }
        else if (method.IsOverride)
        {
            Writer.Write("virtual ");
        }

        Writer.Write("instance ");

        WriteType(method.ReturnType);
        Writer.Write(" ");
        Writer.Write(method.Name);
        WriteVariableList(method.Parameters);
        Writer.WriteLine(" cil managed");

        Writer.WriteLine();

        Writer.WriteLine("{");

        WriteInnerFunction(method, true);

        Writer.WriteLine("");
        Writer.WriteLine("}");
    }

    private void WriteConstructor(ConstructorSymbol constructor)
    {
        Writer.Write(".method public hidebysig specialname rtspecialname instance void .ctor");

        WriteVariableList(constructor.Parameters);
        Writer.WriteLine(" cil managed");
        Writer.WriteLine("{");

        WriteInnerFunction(constructor, true);

        Writer.WriteLine("}");
    }

    private void WriteInnerFunction(FunctionLikeSymbol function, bool isInstance)
    {
        if (function.Body != null)
        {
            var functionBuffer = new StringWriter();
            var block = new FunctionWriter(this, functionBuffer);

            foreach (var arg in function.Parameters)
            {
                block.FunctionState.ParameterSlots[arg] = isInstance ? arg.Index + 1 : arg.Index;
            }

            function.Body.Accept(block);

            if (function.ReturnType == TypeSymbol.Void && block.FunctionState.CurrentStackDepth != 0)
            {
                throw new InvalidOperationException($"{function.Name}: Stack should be 0, instead was {block.FunctionState.CurrentStackDepth}");
            }

            var maxStack = block.FunctionState.MaxStackDepth;
            Writer.WriteLine($".maxstack {maxStack}");
            Writer.Write(".locals init ");
            WriteVariableList(block.FunctionState.Locals);
            Writer.Write(Environment.NewLine);

            Writer.Write(functionBuffer);
        }

        if (function.ReturnType == TypeSymbol.Void)
        {
            Writer.WriteLine("ret");
        }
    }

    private void WriteAssembly()
    {
        Writer.WriteExtern("System.Runtime");
        Writer.WriteExtern("System.Console");

        Writer.WriteLine(".assembly ProgramIL {}");
        Writer.WriteLine(".module ProgramIL.dll");

        Writer.WriteLine(".class public auto ansi abstract sealed beforefieldinit ");
        ProgramType.WriteTypeReference(Writer);
        Writer.WriteLine(" extends ");

        GlobalState.GetTypeReference(TypeSymbol.Object).WriteTypeName(Writer);
        Writer.WriteLine("{");
        WriteStaticFunctions();
        Writer.WriteLine("}");

        WriteClasses();
    }
}
