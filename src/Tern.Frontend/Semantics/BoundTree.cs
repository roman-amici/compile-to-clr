using System.Reflection;

namespace Tern.Semantics;

// The bound tree is the output of the type checker and the input to the interpreter (and to a
// compiler). Every name is resolved to a symbol, every expression has a type, and every implicit
// operation is made explicit:
//
//   * an unqualified field or method name inside a method becomes a field access / method call on `this`;
//   * `"a" + 1` becomes StringConcat("a", toString(1)) with an explicit BoundBuiltinCall;
//   * integer literals used where a long/double is expected are re-typed as long/double literals;
//   * operator kinds say exactly which operation runs (string equality vs reference equality, etc).
//
// Implicit reference conversions (Circle → Shape, nil → Shape) are NOT represented, because they
// need no code; an explicit `x as Shape` produces a BoundConversion with ConversionKind.Upcast.

public abstract class BoundNode
{
    protected BoundNode(int line) => Line = line;

    /// <summary>Source line, for runtime error messages and debug info.</summary>
    public int Line { get; }
}

// =====================================================================================
// Expressions
// =====================================================================================

public abstract class BoundExpr : BoundNode
{
    protected BoundExpr(int line) : base(line) { }

    public abstract TypeSymbol Type { get; }
    public abstract R Accept<R>(IBoundExprVisitor<R> visitor);
}

public interface IBoundExprVisitor<R>
{
    R VisitLiteral(BoundLiteral expr);
    R VisitVariable(BoundVariable expr);
    R VisitThis(BoundThis expr);
    R VisitFieldAccess(BoundFieldAccess expr);
    R VisitArrayElement(BoundArrayElement expr);
    R VisitArrayLength(BoundArrayLength expr);
    R VisitAssignment(BoundAssignment expr);
    R VisitCompoundAssignment(BoundCompoundAssignment expr);
    R VisitIncrement(BoundIncrement expr);
    R VisitUnary(BoundUnary expr);
    R VisitBinary(BoundBinary expr);
    R VisitLogical(BoundLogical expr);
    R VisitConditional(BoundConditional expr);
    R VisitConversion(BoundConversion expr);
    R VisitTypeTest(BoundTypeTest expr);
    R VisitCall(BoundCall expr);
    R VisitMethodCall(BoundMethodCall expr);
    R VisitBuiltinCall(BoundBuiltinCall expr);
    R VisitObjectCreation(BoundObjectCreation expr);
    R VisitArrayCreation(BoundArrayCreation expr);
    R VisitArrayLiteral(BoundArrayLiteral expr);
    R VisitError(BoundError expr);
}

/// <summary>
/// A constant. <see cref="Value"/> is an <c>int</c>, <c>long</c>, <c>double</c>, <c>bool</c>,
/// <c>char</c>, <c>string</c>, or null (for <c>nil</c>, whose type is <see cref="TypeSymbol.Null"/>).
/// </summary>
public sealed class BoundLiteral(int line, object? value, TypeSymbol type) : BoundExpr(line)
{
    public object? Value { get; } = value;
    public override TypeSymbol Type { get; } = type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitLiteral(this);
}

/// <summary>A read of a local, parameter or global. Also used as an assignment target.</summary>
public sealed class BoundVariable(int line, VariableSymbol variable) : BoundExpr(line)
{
    public VariableSymbol Variable { get; } = variable;
    public override TypeSymbol Type => Variable.Type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitVariable(this);
}

/// <summary><c>this</c> (explicit or implicit). For a struct method this is a reference to the struct.</summary>
public sealed class BoundThis(int line, NamedTypeSymbol type) : BoundExpr(line)
{
    public override TypeSymbol Type { get; } = type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitThis(this);
}

/// <summary>
/// <c>receiver.field</c>. When the receiver is a struct and a storage location
/// (see <see cref="BoundFacts.IsStorageLocation"/>), the access is in place (IL: <c>ldflda</c> chains).
/// </summary>
public sealed class BoundFieldAccess(int line, BoundExpr receiver, FieldSymbol field) : BoundExpr(line)
{
    public BoundExpr Receiver { get; } = receiver;
    public FieldSymbol Field { get; } = field;
    public override TypeSymbol Type => Field.Type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitFieldAccess(this);
}

/// <summary><c>array[index]</c> (IL: <c>ldelem</c>/<c>stelem</c>/<c>ldelema</c>).</summary>
public sealed class BoundArrayElement(int line, BoundExpr array, BoundExpr index) : BoundExpr(line)
{
    public BoundExpr Array { get; } = array;
    public BoundExpr Index { get; } = index;
    public override TypeSymbol Type => ((ArrayTypeSymbol)Array.Type).ElementType;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitArrayElement(this);
}

/// <summary><c>array.length</c> (IL: <c>ldlen; conv.i4</c>).</summary>
public sealed class BoundArrayLength(int line, BoundExpr array) : BoundExpr(line)
{
    public BoundExpr Array { get; } = array;
    public override TypeSymbol Type => TypeSymbol.Int;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitArrayLength(this);
}

/// <summary>
/// <c>target = value</c>. <see cref="Target"/> is a <see cref="BoundVariable"/>, <see cref="BoundFieldAccess"/>
/// or <see cref="BoundArrayElement"/>. The expression's value is the assigned value.
/// </summary>
public sealed class BoundAssignment(int line, BoundExpr target, BoundExpr value) : BoundExpr(line)
{
    public BoundExpr Target { get; } = target;
    public BoundExpr Value { get; } = value;
    public override TypeSymbol Type => Target.Type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitAssignment(this);
}

/// <summary>
/// <c>target op= value</c>: computes <c>target op value</c> and stores it back, evaluating the parts of
/// <see cref="Target"/> (receiver, array, index) only once. <see cref="Value"/> has already been converted
/// (for string <c>+=</c> it is a string; for shifts it is an int).
/// </summary>
public sealed class BoundCompoundAssignment(int line, BoundExpr target, BinaryOperatorKind op, BoundExpr value)
    : BoundExpr(line)
{
    public BoundExpr Target { get; } = target;
    public BinaryOperatorKind Operator { get; } = op;
    public BoundExpr Value { get; } = value;
    public override TypeSymbol Type => Target.Type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitCompoundAssignment(this);
}

/// <summary>
/// <c>++x</c>, <c>x++</c>, <c>--x</c>, <c>x--</c> on an int, long or double storage location.
/// Prefix forms yield the new value, postfix forms the old value.
/// </summary>
public sealed class BoundIncrement(int line, BoundExpr target, bool isIncrement, bool isPrefix) : BoundExpr(line)
{
    public BoundExpr Target { get; } = target;
    public bool IsIncrement { get; } = isIncrement;
    public bool IsPrefix { get; } = isPrefix;
    public override TypeSymbol Type => Target.Type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitIncrement(this);
}

public enum UnaryOperatorKind
{
    /// <summary><c>-x</c> on int, long or double (IL: <c>neg</c>).</summary>
    Negate,

    /// <summary><c>!x</c> on bool (IL: <c>ldc.i4.0; ceq</c>).</summary>
    LogicalNot,

    /// <summary><c>~x</c> on int or long (IL: <c>not</c>).</summary>
    BitwiseNot,
}

public sealed class BoundUnary(int line, UnaryOperatorKind op, BoundExpr operand) : BoundExpr(line)
{
    public UnaryOperatorKind Operator { get; } = op;
    public BoundExpr Operand { get; } = operand;
    public override TypeSymbol Type => Operator == UnaryOperatorKind.LogicalNot ? TypeSymbol.Bool : Operand.Type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitUnary(this);
}

public enum BinaryOperatorKind
{
    // Arithmetic on int, long, double (both operands the same type). Integer overflow wraps.
    Add, Subtract, Multiply, Divide, Remainder,

    // Bitwise on int, long, or (non-short-circuiting) bool.
    BitwiseAnd, BitwiseOr, BitwiseXor,

    // Shifts: left operand int or long, right operand always int. The count is masked
    // (& 31 for int, & 63 for long) like C#.
    LeftShift, RightShift, UnsignedRightShift,

    // Comparisons on int, long, double, char (both operands the same type), result bool.
    Less, LessOrEqual, Greater, GreaterOrEqual,

    // Value equality on int, long, double, bool, char (both operands the same type).
    Equal, NotEqual,

    // String operations (both operands string): String.Concat(string, string) and String.op_Equality.
    StringConcat, StringEqual, StringNotEqual,

    // Reference identity on classes, arrays and nil (IL: ceq on references).
    ReferenceEqual, ReferenceNotEqual,
}

public sealed class BoundBinary(int line, BoundExpr left, BinaryOperatorKind op, BoundExpr right, TypeSymbol type)
    : BoundExpr(line)
{
    public BoundExpr Left { get; } = left;
    public BinaryOperatorKind Operator { get; } = op;
    public BoundExpr Right { get; } = right;
    public override TypeSymbol Type { get; } = type;

    /// <summary>The type the operation is performed on (the left operand's type).</summary>
    public TypeSymbol OperandType => Left.Type;

    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitBinary(this);
}

/// <summary>Short-circuiting <c>&amp;&amp;</c> (when <see cref="IsAnd"/>) or <c>||</c> on bools.</summary>
public sealed class BoundLogical(int line, BoundExpr left, bool isAnd, BoundExpr right) : BoundExpr(line)
{
    public BoundExpr Left { get; } = left;
    public bool IsAnd { get; } = isAnd;
    public BoundExpr Right { get; } = right;
    public override TypeSymbol Type => TypeSymbol.Bool;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitLogical(this);
}

public sealed class BoundConditional(int line, BoundExpr condition, BoundExpr thenExpr, BoundExpr elseExpr, TypeSymbol type)
    : BoundExpr(line)
{
    public BoundExpr Condition { get; } = condition;
    public BoundExpr Then { get; } = thenExpr;
    public BoundExpr Else { get; } = elseExpr;
    public override TypeSymbol Type { get; } = type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitConditional(this);
}

public enum ConversionKind
{
    /// <summary>Between int, long, double and char (IL: <c>conv.*</c>, unchecked).</summary>
    Numeric,

    /// <summary>Class to one of its base classes, or nil to a reference type. No code needed.</summary>
    Upcast,

    /// <summary>Class to a derived class; throws <c>InvalidCastException</c> on failure (IL: <c>castclass</c>).</summary>
    Downcast,
}

/// <summary>An explicit <c>expr as Type</c>.</summary>
public sealed class BoundConversion(int line, BoundExpr operand, TypeSymbol type, ConversionKind kind) : BoundExpr(line)
{
    public BoundExpr Operand { get; } = operand;
    public override TypeSymbol Type { get; } = type;
    public ConversionKind Kind { get; } = kind;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitConversion(this);
}

/// <summary><c>expr is Class</c>; false for nil (IL: <c>isinst; ldnull; cgt.un</c>).</summary>
public sealed class BoundTypeTest(int line, BoundExpr operand, NamedTypeSymbol targetType) : BoundExpr(line)
{
    public BoundExpr Operand { get; } = operand;
    public NamedTypeSymbol TargetType { get; } = targetType;
    public override TypeSymbol Type => TypeSymbol.Bool;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitTypeTest(this);
}

/// <summary>A call to a top-level function.</summary>
public sealed class BoundCall(int line, FunctionSymbol function, List<BoundExpr> arguments) : BoundExpr(line)
{
    public FunctionSymbol Function { get; } = function;
    public List<BoundExpr> Arguments { get; } = arguments;
    public override TypeSymbol Type => Function.ReturnType;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitCall(this);
}

/// <summary>
/// A call to a user method. <see cref="IsVirtualCall"/> is true when the call dispatches on the
/// runtime type of the receiver (virtual/override method, not called through <c>super</c>).
/// Calls on a class receiver should null-check the receiver even when not virtual
/// (IL: use <c>callvirt</c> for every class instance call, like C#).
/// </summary>
public sealed class BoundMethodCall(int line, BoundExpr receiver, MethodSymbol method, List<BoundExpr> arguments,
    bool isVirtualCall) : BoundExpr(line)
{
    public BoundExpr Receiver { get; } = receiver;
    public MethodSymbol Method { get; } = method;
    public List<BoundExpr> Arguments { get; } = arguments;
    public bool IsVirtualCall { get; } = isVirtualCall;
    public override TypeSymbol Type => Method.ReturnType;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitMethodCall(this);
}

/// <summary>
/// A call to a BCL method: a built-in function, <c>s.length</c>, <c>s[i]</c>, or an implicit
/// <c>Convert.ToString</c> inserted for string concatenation. <see cref="Receiver"/> is set for
/// instance methods (always a string).
/// </summary>
public sealed class BoundBuiltinCall(int line, BuiltinMethodSymbol builtin, BoundExpr? receiver, List<BoundExpr> arguments,
    TypeSymbol type) : BoundExpr(line)
{
    /// <summary>The exact overload chosen by the type checker. Unique per BCL method; usable as a key.</summary>
    public BuiltinMethodSymbol Builtin { get; } = builtin;

    /// <summary>Shortcut for <c>Builtin.Method</c>, for reflection-based callers.</summary>
    public MethodInfo Method => Builtin.Method;
    public BoundExpr? Receiver { get; } = receiver;
    public List<BoundExpr> Arguments { get; } = arguments;
    public override TypeSymbol Type { get; } = type;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitBuiltinCall(this);
}

/// <summary>
/// <c>T(args)</c>. For a class: allocate and run <see cref="Constructor"/> (IL: <c>newobj</c>).
/// For a struct: when <see cref="Constructor"/> is null the result is the zero value (IL: <c>initobj</c>);
/// otherwise the constructor runs on a zeroed value.
/// </summary>
public sealed class BoundObjectCreation(int line, NamedTypeSymbol type, ConstructorSymbol? constructor,
    List<BoundExpr> arguments) : BoundExpr(line)
{
    public override TypeSymbol Type => NamedType;
    public NamedTypeSymbol NamedType { get; } = type;
    public ConstructorSymbol? Constructor { get; } = constructor;
    public List<BoundExpr> Arguments { get; } = arguments;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitObjectCreation(this);
}

/// <summary><c>new T[length]</c>: every element has its default value (IL: <c>newarr</c>).</summary>
public sealed class BoundArrayCreation(int line, ArrayTypeSymbol type, BoundExpr length) : BoundExpr(line)
{
    public override TypeSymbol Type => ArrayType;
    public ArrayTypeSymbol ArrayType { get; } = type;
    public BoundExpr Length { get; } = length;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitArrayCreation(this);
}

/// <summary><c>[a, b, c]</c>: a new array initialized with the elements, in order.</summary>
public sealed class BoundArrayLiteral(int line, ArrayTypeSymbol type, List<BoundExpr> elements) : BoundExpr(line)
{
    public override TypeSymbol Type => ArrayType;
    public ArrayTypeSymbol ArrayType { get; } = type;
    public List<BoundExpr> Elements { get; } = elements;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitArrayLiteral(this);
}

/// <summary>Placeholder for an expression that failed to type-check. Never present in a program without errors.</summary>
public sealed class BoundError(int line) : BoundExpr(line)
{
    public override TypeSymbol Type => TypeSymbol.Error;
    public override R Accept<R>(IBoundExprVisitor<R> visitor) => visitor.VisitError(this);
}

// =====================================================================================
// Statements
// =====================================================================================

/// <summary>
/// The target of a <c>break</c> or <c>continue</c>. Each loop owns a break and a continue label,
/// each switch a break label; a compiler can map each one to an IL label.
/// </summary>
public sealed class BoundLabel(string name)
{
    public string Name { get; } = name;
    public override string ToString() => Name;
}

public abstract class BoundStmt : BoundNode
{
    protected BoundStmt(int line) : base(line) { }

    public abstract R Accept<R>(IBoundStmtVisitor<R> visitor);
}

public interface IBoundStmtVisitor<R>
{
    R VisitBlock(BoundBlock stmt);
    R VisitExpressionStatement(BoundExpressionStatement stmt);
    R VisitVariableDeclaration(BoundVariableDeclaration stmt);
    R VisitIf(BoundIf stmt);
    R VisitWhile(BoundWhile stmt);
    R VisitDoWhile(BoundDoWhile stmt);
    R VisitFor(BoundFor stmt);
    R VisitBreak(BoundBreak stmt);
    R VisitContinue(BoundContinue stmt);
    R VisitReturn(BoundReturn stmt);
    R VisitSwitch(BoundSwitch stmt);
    R VisitBaseConstructorCall(BoundBaseConstructorCall stmt);
}

/// <summary>
/// Runs the base constructor on <c>this</c>: <c>super.init(args)</c>, or the call inserted when a class
/// constructor (including a synthesized one) has none. Always the first statement of a class
/// constructor's body, and appears nowhere else. <see cref="Constructor"/> is
/// <see cref="ConstructorSymbol.Object"/> for a class without a base class.
/// (IL: <c>ldarg.0</c>, the arguments, <c>call instance void Base::.ctor(...)</c>.)
/// </summary>
public sealed class BoundBaseConstructorCall(int line, ConstructorSymbol constructor, List<BoundExpr> arguments)
    : BoundStmt(line)
{
    public ConstructorSymbol Constructor { get; } = constructor;
    public List<BoundExpr> Arguments { get; } = arguments;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitBaseConstructorCall(this);
}

public sealed class BoundBlock(int line, List<BoundStmt> statements) : BoundStmt(line)
{
    public List<BoundStmt> Statements { get; } = statements;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitBlock(this);
}

/// <summary>An expression evaluated for its side effects; a non-void result is discarded (IL: <c>pop</c>).</summary>
public sealed class BoundExpressionStatement(int line, BoundExpr expression) : BoundStmt(line)
{
    public BoundExpr Expression { get; } = expression;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitExpressionStatement(this);
}

/// <summary>
/// Declares a local. With no <see cref="Initializer"/> the local is (re)set to its type's default
/// value each time the declaration executes, e.g. on every loop iteration.
/// </summary>
public sealed class BoundVariableDeclaration(int line, LocalSymbol local, BoundExpr? initializer) : BoundStmt(line)
{
    public LocalSymbol Local { get; } = local;
    public BoundExpr? Initializer { get; } = initializer;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitVariableDeclaration(this);
}

public sealed class BoundIf(int line, BoundExpr condition, BoundStmt then, BoundStmt? elseStmt) : BoundStmt(line)
{
    public BoundExpr Condition { get; } = condition;
    public BoundStmt Then { get; } = then;
    public BoundStmt? Else { get; } = elseStmt;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitIf(this);
}

public abstract class BoundLoop(int line, BoundLabel breakLabel, BoundLabel continueLabel) : BoundStmt(line)
{
    public BoundLabel BreakLabel { get; } = breakLabel;
    public BoundLabel ContinueLabel { get; } = continueLabel;
}

public sealed class BoundWhile(int line, BoundExpr condition, BoundStmt body, BoundLabel breakLabel,
    BoundLabel continueLabel) : BoundLoop(line, breakLabel, continueLabel)
{
    public BoundExpr Condition { get; } = condition;
    public BoundStmt Body { get; } = body;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitWhile(this);
}

/// <summary>A do-while loop. <c>continue</c> jumps to the condition.</summary>
public sealed class BoundDoWhile(int line, BoundStmt body, BoundExpr condition, BoundLabel breakLabel,
    BoundLabel continueLabel) : BoundLoop(line, breakLabel, continueLabel)
{
    public BoundStmt Body { get; } = body;
    public BoundExpr Condition { get; } = condition;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitDoWhile(this);
}

/// <summary>
/// A for loop. A missing condition means "true". <c>continue</c> jumps to <see cref="Increment"/>.
/// Variables declared in <see cref="Initializer"/> are scoped to the loop.
/// </summary>
public sealed class BoundFor(int line, BoundStmt? initializer, BoundExpr? condition, BoundExpr? increment,
    BoundStmt body, BoundLabel breakLabel, BoundLabel continueLabel) : BoundLoop(line, breakLabel, continueLabel)
{
    public BoundStmt? Initializer { get; } = initializer;
    public BoundExpr? Condition { get; } = condition;
    public BoundExpr? Increment { get; } = increment;
    public BoundStmt Body { get; } = body;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitFor(this);
}

/// <summary>Exits the innermost enclosing loop or switch.</summary>
public sealed class BoundBreak(int line, BoundLabel target) : BoundStmt(line)
{
    public BoundLabel Target { get; } = target;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitBreak(this);
}

/// <summary>Continues the innermost enclosing loop (switches are skipped over).</summary>
public sealed class BoundContinue(int line, BoundLabel target) : BoundStmt(line)
{
    public BoundLabel Target { get; } = target;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitContinue(this);
}

public sealed class BoundReturn(int line, BoundExpr? value) : BoundStmt(line)
{
    public BoundExpr? Value { get; } = value;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitReturn(this);
}

/// <summary>
/// A <c>case</c> (or <c>default</c>, when <see cref="IsDefault"/>) section. <see cref="Values"/> are the
/// constant labels, boxed values of the switch's type (int, long, char or string).
/// </summary>
public sealed class BoundSwitchSection(List<object> values, bool isDefault, BoundBlock body)
{
    public List<object> Values { get; } = values;
    public bool IsDefault { get; } = isDefault;
    public BoundBlock Body { get; } = body;
}

/// <summary>
/// A switch over an int, long, char or string. Sections never fall through: after a section's body
/// runs, control continues after the switch. <c>break</c> inside a section exits the switch.
/// Strings are compared with String.op_Equality.
/// </summary>
public sealed class BoundSwitch(int line, BoundExpr subject, List<BoundSwitchSection> sections, BoundLabel breakLabel)
    : BoundStmt(line)
{
    public BoundExpr Subject { get; } = subject;
    public List<BoundSwitchSection> Sections { get; } = sections;
    public BoundLabel BreakLabel { get; } = breakLabel;
    public override R Accept<R>(IBoundStmtVisitor<R> visitor) => visitor.VisitSwitch(this);
}

// =====================================================================================
// Program
// =====================================================================================

public sealed class BoundGlobalInitializer(GlobalSymbol global, BoundExpr? value)
{
    public GlobalSymbol Global { get; } = global;

    /// <summary>The initializer, or null if the global starts with its default value.</summary>
    public BoundExpr? Value { get; } = value;
}

/// <summary>A fully type-checked program. Function, method and constructor bodies hang off their symbols.</summary>
public sealed class BoundProgram
{
    internal BoundProgram(List<NamedTypeSymbol> types, List<FunctionSymbol> functions,
        List<BoundGlobalInitializer> globals, FunctionSymbol? main)
    {
        Types = types;
        Functions = functions;
        Globals = globals;
        Main = main;
    }

    /// <summary>All classes and structs, ordered so base classes come before derived classes.</summary>
    public List<NamedTypeSymbol> Types { get; }

    public List<FunctionSymbol> Functions { get; }

    /// <summary>Globals in declaration order; initializers run in this order before <see cref="Main"/>.</summary>
    public List<BoundGlobalInitializer> Globals { get; }

    /// <summary>The entry point, <c>fun main(): void</c>. Null only if there were errors.</summary>
    public FunctionSymbol? Main { get; }
}

/// <summary>Facts about bound expressions that both the checker and back ends need.</summary>
public static class BoundFacts
{
    /// <summary>
    /// True if the expression denotes a storage location (a variable, a field of a storage location
    /// or of a class instance, an array element, or <c>this</c>) rather than a temporary value.
    /// Struct fields can only be assigned through storage locations, and method calls on a struct
    /// storage location mutate it in place (IL: pass its address).
    /// </summary>
    public static bool IsStorageLocation(BoundExpr expr) => expr switch
    {
        BoundVariable => true,
        BoundThis => true,
        BoundArrayElement => true,
        BoundFieldAccess f => f.Receiver.Type.IsReferenceType || IsStorageLocation(f.Receiver),
        _ => false,
    };
}
