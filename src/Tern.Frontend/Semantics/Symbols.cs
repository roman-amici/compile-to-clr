using Tern.Syntax;

namespace Tern.Semantics;

public abstract class Symbol
{
    protected Symbol(string name) => Name = name;

    public string Name { get; }

    public override string ToString() => Name;
}

// =====================================================================================
// Types
// =====================================================================================

/// <summary>
/// A Tern type. Types are compared by reference: every distinct type has exactly one symbol
/// (array types are interned through <see cref="ArrayTypeSymbol.Get"/>).
/// </summary>
public abstract class TypeSymbol : Symbol
{
    protected TypeSymbol(string name) : base(name) { }

    public static readonly PrimitiveTypeSymbol Int = new("int", typeof(int));
    public static readonly PrimitiveTypeSymbol Long = new("long", typeof(long));
    public static readonly PrimitiveTypeSymbol Double = new("double", typeof(double));
    public static readonly PrimitiveTypeSymbol Bool = new("bool", typeof(bool));
    public static readonly PrimitiveTypeSymbol Char = new("char", typeof(char));
    public static readonly PrimitiveTypeSymbol String = new("string", typeof(string));
    public static readonly PrimitiveTypeSymbol Void = new("void", typeof(void));

    /// <summary>
    /// <c>System.Object</c>. Not nameable in Tern source; it only appears as a parameter type of
    /// built-in functions such as <c>print(object)</c>, which accept any reference type.
    /// </summary>
    public static readonly PrimitiveTypeSymbol Object = new("object", typeof(object));

    /// <summary>The type of the <c>nil</c> literal. Converts implicitly to any reference type.</summary>
    public static readonly PrimitiveTypeSymbol Null = new("nil", null);

    /// <summary>Produced after a type error, to suppress cascading errors.</summary>
    public static readonly PrimitiveTypeSymbol Error = new("?", null);

    /// <summary>True for value types: the numeric primitives, bool, char and user structs.</summary>
    public virtual bool IsValueType => false;

    /// <summary>True if values of this type are object references (may be <c>nil</c>).</summary>
    public virtual bool IsReferenceType => false;

    public bool IsNumeric => this == Int || this == Long || this == Double;
    public bool IsIntegral => this == Int || this == Long;
    public bool IsError => this == Error;
}

/// <summary>A built-in type that maps directly onto a BCL type.</summary>
public sealed class PrimitiveTypeSymbol : TypeSymbol
{
    internal PrimitiveTypeSymbol(string name, Type? clrType) : base(name) => ClrType = clrType;

    /// <summary>The BCL type this maps to (<c>int</c> → <c>System.Int32</c>, …). Null for nil/error.</summary>
    public Type? ClrType { get; }

    public override bool IsValueType => ClrType is { IsValueType: true } && ClrType != typeof(void);
    public override bool IsReferenceType => ClrType == typeof(string) || ClrType == typeof(object);
}

/// <summary>A single-dimensional, zero-based array (a CLR "SZArray").</summary>
public sealed class ArrayTypeSymbol : TypeSymbol
{
    private static readonly Dictionary<TypeSymbol, ArrayTypeSymbol> Cache = new();
    private static readonly object CacheLock = new();

    private ArrayTypeSymbol(TypeSymbol elementType) : base(elementType.Name + "[]") => ElementType = elementType;

    public TypeSymbol ElementType { get; }

    public override bool IsReferenceType => true;

    public static ArrayTypeSymbol Get(TypeSymbol elementType)
    {
        lock (CacheLock)
        {
            if (!Cache.TryGetValue(elementType, out var array))
            {
                array = new ArrayTypeSymbol(elementType);
                Cache[elementType] = array;
            }
            return array;
        }
    }
}

/// <summary>A user-declared class or struct.</summary>
public sealed class NamedTypeSymbol : TypeSymbol
{
    internal NamedTypeSymbol(Stmt.Class declaration) : base(declaration.Name.Lexeme)
    {
        Declaration = declaration;
        IsStruct = declaration.IsStruct;
    }

    public Stmt.Class Declaration { get; }

    public bool IsStruct { get; }
    public bool IsClass => !IsStruct;

    public override bool IsValueType => IsStruct;
    public override bool IsReferenceType => IsClass;

    /// <summary>The base class, or null if the class derives directly from <c>System.Object</c> (or is a struct).</summary>
    public NamedTypeSymbol? BaseType { get; internal set; }

    /// <summary>Fields declared by this type itself, in declaration order.</summary>
    public List<FieldSymbol> Fields { get; } = new();

    /// <summary>Methods declared by this type itself, in declaration order.</summary>
    public List<MethodSymbol> Methods { get; } = new();

    /// <summary>
    /// The constructor. Every class has one: if the source declares no <c>init</c>, a
    /// parameterless one is synthesized (<see cref="ConstructorSymbol.IsImplicit"/>).
    /// Structs only have one if they declare <c>init</c> (which must take parameters);
    /// <c>S()</c> on a struct always produces the zero-initialized default value.
    /// </summary>
    public ConstructorSymbol? Constructor { get; internal set; }

    /// <summary>Total number of instance fields including inherited ones (interpreter layout).</summary>
    public int FieldCount { get; internal set; }

    /// <summary>All fields including inherited ones, base class fields first.</summary>
    public IEnumerable<FieldSymbol> AllFields => (BaseType?.AllFields ?? []).Concat(Fields);

    public bool IsSubclassOf(NamedTypeSymbol other)
    {
        for (var t = BaseType; t != null; t = t.BaseType)
        {
            if (t == other) return true;
        }
        return false;
    }

    /// <summary>Looks a field up in this type and its base classes.</summary>
    public FieldSymbol? LookupField(string name)
    {
        for (NamedTypeSymbol? t = this; t != null; t = t.BaseType)
        {
            var field = t.Fields.FirstOrDefault(f => f.Name == name);
            if (field != null) return field;
        }
        return null;
    }

    /// <summary>Looks a method up in this type and its base classes (most-derived first).</summary>
    public MethodSymbol? LookupMethod(string name)
    {
        for (NamedTypeSymbol? t = this; t != null; t = t.BaseType)
        {
            var method = t.Methods.FirstOrDefault(m => m.Name == name);
            if (method != null) return method;
        }
        return null;
    }
}

// =====================================================================================
// Members
// =====================================================================================

public sealed class FieldSymbol : Symbol
{
    internal FieldSymbol(string name, TypeSymbol type, NamedTypeSymbol declaringType, int index) : base(name)
    {
        Type = type;
        DeclaringType = declaringType;
        Index = index;
    }

    public TypeSymbol Type { get; }
    public NamedTypeSymbol DeclaringType { get; }

    /// <summary>
    /// Slot of this field in the flattened layout of the declaring type (inherited fields come first).
    /// Used by the interpreter; a compiler can ignore it.
    /// </summary>
    public int Index { get; }
}

/// <summary>Common base for everything with parameters and a body.</summary>
public abstract class FunctionLikeSymbol : Symbol
{
    protected FunctionLikeSymbol(string name) : base(name) { }

    public List<ParameterSymbol> Parameters { get; } = new();
    public TypeSymbol ReturnType { get; internal set; } = TypeSymbol.Void;

    /// <summary>
    /// Every local variable declared anywhere in the body, each with a unique
    /// <see cref="LocalSymbol.Index"/>. Maps one-to-one onto IL locals.
    /// </summary>
    public List<LocalSymbol> Locals { get; } = new();

    /// <summary>The type-checked body. Set by the type checker.</summary>
    public BoundBlock? Body { get; internal set; }

    public override string ToString() =>
        $"{Name}({string.Join(", ", Parameters.Select(p => $"{p.Name}: {p.Type}"))}): {ReturnType}";
}

/// <summary>A top-level function. Compiles naturally to a static method.</summary>
public sealed class FunctionSymbol : FunctionLikeSymbol
{
    internal FunctionSymbol(Stmt.Function declaration) : base(declaration.Name.Lexeme) => Declaration = declaration;

    public Stmt.Function Declaration { get; }
}

public sealed class MethodSymbol : FunctionLikeSymbol
{
    internal MethodSymbol(Stmt.Function declaration, NamedTypeSymbol declaringType) : base(declaration.Name.Lexeme)
    {
        Declaration = declaration;
        DeclaringType = declaringType;
    }

    public Stmt.Function Declaration { get; }
    public NamedTypeSymbol DeclaringType { get; }

    /// <summary>Declared with <c>virtual</c>: introduces a new virtual slot (IL: <c>virtual newslot</c>).</summary>
    public bool IsVirtual { get; internal set; }

    /// <summary>Declared with <c>override</c>: reuses the slot of <see cref="OverriddenMethod"/> (IL: <c>virtual</c>, no <c>newslot</c>).</summary>
    public bool IsOverride { get; internal set; }

    /// <summary>The base-class method this overrides, if <see cref="IsOverride"/>.</summary>
    public MethodSymbol? OverriddenMethod { get; internal set; }

    /// <summary>True if calls to this method dispatch on the runtime type (it is virtual or an override).</summary>
    public bool IsDispatchedVirtually => IsVirtual || IsOverride;

    public override string ToString() => $"{DeclaringType.Name}.{base.ToString()}";
}

public sealed class ConstructorSymbol : FunctionLikeSymbol
{
    internal ConstructorSymbol(NamedTypeSymbol declaringType, Stmt.Function? declaration) : base("init")
    {
        DeclaringType = declaringType;
        Declaration = declaration;
    }

    private ConstructorSymbol(TypeSymbol declaringType) : base("init") => DeclaringType = declaringType;

    /// <summary>
    /// <c>System.Object..ctor()</c>: the base constructor of every class without a base class.
    /// It has no parameters and no <see cref="FunctionLikeSymbol.Body"/>; calling it does nothing
    /// observable, so the interpreter skips it, and a compiler emits a call to the BCL constructor.
    /// </summary>
    public static readonly ConstructorSymbol Object = new(TypeSymbol.Object);

    /// <summary>The type this constructs: a <see cref="NamedTypeSymbol"/>, or <see cref="TypeSymbol.Object"/> for <see cref="Object"/>.</summary>
    public TypeSymbol DeclaringType { get; }

    /// <summary>The <c>init</c> declaration, or null if this constructor was synthesized (or is <see cref="Object"/>).</summary>
    public Stmt.Function? Declaration { get; }

    public bool IsObjectConstructor => ReferenceEquals(this, Object);

    /// <summary>True for a parameterless constructor synthesized because the class declares no <c>init</c>.</summary>
    public bool IsImplicit => Declaration == null && !IsObjectConstructor;

    /// <summary>
    /// For classes: the constructor this one chains to: the base class's constructor, or
    /// <see cref="Object"/> if there is no base class. Never null for a class constructor; null for
    /// struct constructors and for <see cref="Object"/> itself.
    /// The call itself is the first statement of <see cref="FunctionLikeSymbol.Body"/>, a
    /// <see cref="BoundBaseConstructorCall"/>.
    /// </summary>
    public ConstructorSymbol? BaseConstructor { get; internal set; }

    public override string ToString() => $"{DeclaringType.Name}.{base.ToString()}";
}

// =====================================================================================
// Variables
// =====================================================================================

public abstract class VariableSymbol : Symbol
{
    protected VariableSymbol(string name, TypeSymbol type) : base(name) => Type = type;

    public TypeSymbol Type { get; }
}

/// <summary>A local variable. <see cref="Index"/> is unique within its function.</summary>
public sealed class LocalSymbol : VariableSymbol
{
    internal LocalSymbol(string name, TypeSymbol type, int index) : base(name, type) => Index = index;

    public int Index { get; }
}

/// <summary>A parameter. <see cref="Index"/> is 0-based and does not count <c>this</c>.</summary>
public sealed class ParameterSymbol : VariableSymbol
{
    internal ParameterSymbol(string name, TypeSymbol type, int index) : base(name, type) => Index = index;

    public int Index { get; }
}

/// <summary>A top-level variable. Compiles naturally to a static field.</summary>
public sealed class GlobalSymbol : VariableSymbol
{
    internal GlobalSymbol(string name, TypeSymbol type, int index) : base(name, type) => Index = index;

    /// <summary>Declaration order; global initializers run in this order before <c>main</c>.</summary>
    public int Index { get; }
}
