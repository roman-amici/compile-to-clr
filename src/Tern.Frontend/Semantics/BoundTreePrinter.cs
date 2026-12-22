using System.Globalization;
using System.Text;

namespace Tern.Semantics;

/// <summary>Renders a bound program as an indented tree, for debugging the front end or a back end.</summary>
public sealed class BoundTreePrinter : IBoundExprVisitor<object?>, IBoundStmtVisitor<object?>
{
    private readonly StringBuilder _sb = new();
    private int _indent;

    public static string Print(BoundProgram program)
    {
        var p = new BoundTreePrinter();
        p.PrintProgram(program);
        return p._sb.ToString();
    }

    private void PrintProgram(BoundProgram program)
    {
        foreach (var g in program.Globals)
        {
            Line($"global {g.Global.Name}: {g.Global.Type}");
            if (g.Value != null) Child(g.Value);
        }

        foreach (var type in program.Types)
        {
            string kind = type.IsStruct ? "struct" : "class";
            Line($"{kind} {type.Name}" + (type.BaseType != null ? $" : {type.BaseType.Name}" : ""));
            _indent++;
            foreach (var f in type.Fields) Line($"field {f.Name}: {f.Type}");
            if (type.Constructor is { } ctor)
            {
                string chain = ctor.BaseConstructor != null ? $" -> {ctor.BaseConstructor}" : "";
                Function((ctor.IsImplicit ? "implicit " : "") + "ctor " + ctor + chain, ctor);
            }
            foreach (var m in type.Methods)
            {
                string mods = m.IsVirtual ? "virtual " : m.IsOverride ? "override " : "";
                Function($"{mods}method {m}", m);
            }
            _indent--;
        }

        foreach (var f in program.Functions) Function($"function {f}", f);
    }

    private void Function(string header, FunctionLikeSymbol f)
    {
        Line(header);
        _indent++;
        foreach (var p in f.Parameters) Line($"param #{p.Index} {p.Name}: {p.Type}");
        foreach (var l in f.Locals) Line($"local #{l.Index} {l.Name}: {l.Type}");
        f.Body?.Accept(this);
        _indent--;
    }

    private void Line(string text) => _sb.Append(' ', _indent * 2).Append(text).Append('\n');

    private void Child(BoundStmt stmt, string? label = null)
    {
        _indent++;
        if (label != null)
        {
            Line(label + ":");
            _indent++;
        }
        stmt.Accept(this);
        if (label != null) _indent--;
        _indent--;
    }

    private void Child(BoundExpr expr, string? label = null)
    {
        _indent++;
        if (label != null)
        {
            Line(label + ":");
            _indent++;
        }
        expr.Accept(this);
        if (label != null) _indent--;
        _indent--;
    }

    private object? Node(BoundExpr expr, string text, params BoundExpr?[] children)
    {
        Line($"{text} : {expr.Type}");
        foreach (var c in children)
        {
            if (c != null) Child(c);
        }
        return null;
    }

    private static string Literal(object? value) => value switch
    {
        null => "nil",
        string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"",
        char c => $"'{c}'",
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()!,
    };

    private static string VariableKind(VariableSymbol v) => v switch
    {
        LocalSymbol l => $"local #{l.Index}",
        ParameterSymbol p => $"param #{p.Index}",
        GlobalSymbol => "global",
        _ => "?",
    };

    // Expressions

    public object? VisitLiteral(BoundLiteral expr) => Node(expr, $"Literal {Literal(expr.Value)}");
    public object? VisitVariable(BoundVariable expr) => Node(expr, $"Variable {VariableKind(expr.Variable)} {expr.Variable.Name}");
    public object? VisitThis(BoundThis expr) => Node(expr, "This");
    public object? VisitFieldAccess(BoundFieldAccess expr) =>
        Node(expr, $"Field {expr.Field.DeclaringType.Name}.{expr.Field.Name}", expr.Receiver);
    public object? VisitArrayElement(BoundArrayElement expr) => Node(expr, "ArrayElement", expr.Array, expr.Index);
    public object? VisitArrayLength(BoundArrayLength expr) => Node(expr, "ArrayLength", expr.Array);
    public object? VisitAssignment(BoundAssignment expr) => Node(expr, "Assign", expr.Target, expr.Value);
    public object? VisitCompoundAssignment(BoundCompoundAssignment expr) =>
        Node(expr, $"CompoundAssign {expr.Operator}", expr.Target, expr.Value);
    public object? VisitIncrement(BoundIncrement expr) =>
        Node(expr, $"{(expr.IsPrefix ? "Pre" : "Post")}{(expr.IsIncrement ? "Increment" : "Decrement")}", expr.Target);
    public object? VisitUnary(BoundUnary expr) => Node(expr, $"Unary {expr.Operator}", expr.Operand);
    public object? VisitBinary(BoundBinary expr) =>
        Node(expr, $"Binary {expr.Operator} ({expr.OperandType})", expr.Left, expr.Right);
    public object? VisitLogical(BoundLogical expr) => Node(expr, expr.IsAnd ? "LogicalAnd" : "LogicalOr", expr.Left, expr.Right);
    public object? VisitConditional(BoundConditional expr) => Node(expr, "Conditional", expr.Condition, expr.Then, expr.Else);
    public object? VisitConversion(BoundConversion expr) => Node(expr, $"Conversion {expr.Kind}", expr.Operand);
    public object? VisitTypeTest(BoundTypeTest expr) => Node(expr, $"TypeTest {expr.TargetType.Name}", expr.Operand);
    public object? VisitCall(BoundCall expr) => Node(expr, $"Call {expr.Function.Name}", [.. expr.Arguments]);
    public object? VisitMethodCall(BoundMethodCall expr) => Node(expr,
        $"{(expr.IsVirtualCall ? "VirtualCall" : "Call")} {expr.Method.DeclaringType.Name}.{expr.Method.Name}",
        [expr.Receiver, .. expr.Arguments]);
    public object? VisitBuiltinCall(BoundBuiltinCall expr)
    {
        var parameters = string.Join(", ", expr.Method.GetParameters().Select(p => p.ParameterType.Name));
        return Node(expr, $"BuiltinCall {expr.Method.DeclaringType!.FullName}.{expr.Method.Name}({parameters})",
            [expr.Receiver, .. expr.Arguments]);
    }
    public object? VisitObjectCreation(BoundObjectCreation expr) =>
        Node(expr, expr.Constructor == null ? $"DefaultValue {expr.NamedType.Name}" : $"New {expr.NamedType.Name}",
            [.. expr.Arguments]);
    public object? VisitArrayCreation(BoundArrayCreation expr) => Node(expr, "NewArray", expr.Length);
    public object? VisitArrayLiteral(BoundArrayLiteral expr) => Node(expr, "ArrayLiteral", [.. expr.Elements]);
    public object? VisitError(BoundError expr) => Node(expr, "Error");

    // Statements

    public object? VisitBlock(BoundBlock stmt)
    {
        Line("Block");
        foreach (var s in stmt.Statements) Child(s);
        return null;
    }

    public object? VisitExpressionStatement(BoundExpressionStatement stmt)
    {
        Line("ExpressionStatement");
        Child(stmt.Expression);
        return null;
    }

    public object? VisitBaseConstructorCall(BoundBaseConstructorCall stmt)
    {
        Line($"BaseConstructorCall {stmt.Constructor}");
        foreach (var arg in stmt.Arguments) Child(arg);
        return null;
    }

    public object? VisitVariableDeclaration(BoundVariableDeclaration stmt)
    {
        Line($"Declare local #{stmt.Local.Index} {stmt.Local.Name}: {stmt.Local.Type}");
        if (stmt.Initializer != null) Child(stmt.Initializer);
        return null;
    }

    public object? VisitIf(BoundIf stmt)
    {
        Line("If");
        Child(stmt.Condition, "condition");
        Child(stmt.Then, "then");
        if (stmt.Else != null) Child(stmt.Else, "else");
        return null;
    }

    public object? VisitWhile(BoundWhile stmt)
    {
        Line($"While [break={stmt.BreakLabel} continue={stmt.ContinueLabel}]");
        Child(stmt.Condition, "condition");
        Child(stmt.Body);
        return null;
    }

    public object? VisitDoWhile(BoundDoWhile stmt)
    {
        Line($"DoWhile [break={stmt.BreakLabel} continue={stmt.ContinueLabel}]");
        Child(stmt.Body);
        Child(stmt.Condition, "condition");
        return null;
    }

    public object? VisitFor(BoundFor stmt)
    {
        Line($"For [break={stmt.BreakLabel} continue={stmt.ContinueLabel}]");
        if (stmt.Initializer != null) Child(stmt.Initializer, "initializer");
        if (stmt.Condition != null) Child(stmt.Condition, "condition");
        if (stmt.Increment != null) Child(stmt.Increment, "increment");
        Child(stmt.Body);
        return null;
    }

    public object? VisitBreak(BoundBreak stmt)
    {
        Line($"Break -> {stmt.Target}");
        return null;
    }

    public object? VisitContinue(BoundContinue stmt)
    {
        Line($"Continue -> {stmt.Target}");
        return null;
    }

    public object? VisitReturn(BoundReturn stmt)
    {
        Line("Return");
        if (stmt.Value != null) Child(stmt.Value);
        return null;
    }

    public object? VisitSwitch(BoundSwitch stmt)
    {
        Line($"Switch [break={stmt.BreakLabel}]");
        Child(stmt.Subject, "subject");
        foreach (var section in stmt.Sections)
        {
            var labels = section.Values.Select(Literal).ToList();
            if (section.IsDefault) labels.Add("default");
            Child(section.Body, $"case {string.Join(", ", labels)}");
        }
        return null;
    }
}
