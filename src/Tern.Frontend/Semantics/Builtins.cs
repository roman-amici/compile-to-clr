using System.Reflection;

namespace Tern.Semantics;

/// <summary>
/// One concrete BCL method that Tern code can call: a single overload of a built-in function
/// (<c>println(int)</c>), or an intrinsic the type checker lowers to a call (<c>s.length</c>,
/// <c>s[i]</c>, the <c>Convert.ToString</c> inserted for string concatenation).
/// <para>
/// Each one is created once, so symbols compare by reference and can be used as dictionary keys,
/// like <see cref="FunctionSymbol"/>. The metadata properties (<see cref="AssemblyName"/>,
/// <see cref="Namespace"/>, <see cref="TypeName"/>, <see cref="MetadataName"/>) give everything a
/// compiler needs to emit a member reference; <see cref="Method"/> is for the interpreter.
/// </para>
/// When <see cref="IsInstance"/> is true the first Tern argument is the receiver
/// (e.g. <c>substring(s, 1, 2)</c> calls <c>s.Substring(1, 2)</c>).
/// </summary>
public sealed class BuiltinMethodSymbol : Symbol
{
    internal BuiltinMethodSymbol(string name, MethodInfo method, string assemblyName,
        IReadOnlyList<TypeSymbol> parameterTypes, TypeSymbol returnType)
        : base(name)
    {
        Method = method;
        AssemblyName = assemblyName;
        ParameterTypes = parameterTypes;
        ReturnType = returnType;
    }

    /// <summary>The reflected method, for invoking it directly (the tree-walk interpreter).</summary>
    public MethodInfo Method { get; }

    /// <summary>
    /// The reference (contract) assembly that declares the type, e.g. <c>System.Runtime</c> or
    /// <c>System.Console</c>. This is the name to use in <c>.assembly extern</c> and in
    /// <c>[...]</c>; it is not <c>Method.DeclaringType.Assembly</c>, which is the implementation
    /// assembly (<c>System.Private.CoreLib</c> for most of these).
    /// </summary>
    public string AssemblyName { get; }

    /// <summary>Namespace of the declaring type, e.g. <c>System</c>.</summary>
    public string Namespace => Method.DeclaringType!.Namespace ?? "";

    /// <summary>Simple name of the declaring type, e.g. <c>Console</c>.</summary>
    public string TypeName => Method.DeclaringType!.Name;

    /// <summary>The method's name in metadata, e.g. <c>WriteLine</c> or <c>get_Length</c>.</summary>
    public string MetadataName => Method.Name;

    public bool IsInstance => !Method.IsStatic;

    /// <summary>Tern parameter types, including the receiver for instance methods. Used for overload resolution.</summary>
    public IReadOnlyList<TypeSymbol> ParameterTypes { get; }

    /// <summary>The receiver's type for instance methods; null for static ones.</summary>
    public TypeSymbol? ReceiverType => IsInstance ? ParameterTypes[0] : null;

    /// <summary>The parameters of the CLR method signature: <see cref="ParameterTypes"/> without the receiver.</summary>
    public IReadOnlyList<TypeSymbol> SignatureParameterTypes => IsInstance ? ParameterTypes.Skip(1).ToList() : ParameterTypes;

    public TypeSymbol ReturnType { get; }

    public override string ToString() =>
        $"[{AssemblyName}]{Namespace}.{TypeName}::{MetadataName}({string.Join(", ", SignatureParameterTypes)}): {ReturnType}";
}

public sealed class BuiltinFunction
{
    internal BuiltinFunction(string name) => Name = name;

    public string Name { get; }
    public List<BuiltinMethodSymbol> Overloads { get; } = new();
}

/// <summary>The fixed set of built-in functions and the BCL methods they map to.</summary>
public static class Builtins
{
    private static readonly Dictionary<string, BuiltinFunction> Functions = new();

    /// <summary>Reference assembly for each BCL type used here. Anything not listed is in System.Runtime.</summary>
    private static readonly Dictionary<Type, string> ContractAssemblies = new()
    {
        [typeof(Console)] = "System.Console",
    };

    public static IEnumerable<BuiltinFunction> All => Functions.Values;

    public static BuiltinFunction? Lookup(string name) => Functions.GetValueOrDefault(name);

    /// <summary><c>System.String.get_Length</c>, used for <c>s.length</c>.</summary>
    public static readonly BuiltinMethodSymbol StringLength =
        Create("length", typeof(string), "get_Length", TypeSymbol.Int, TypeSymbol.String);

    /// <summary><c>System.String.get_Chars(int)</c>, used for <c>s[i]</c>.</summary>
    public static readonly BuiltinMethodSymbol StringChars =
        Create("[]", typeof(string), "get_Chars", TypeSymbol.Char, TypeSymbol.String, TypeSymbol.Int);

    private static readonly TypeSymbol[] ConvertibleToString =
    [
        TypeSymbol.Int, TypeSymbol.Long, TypeSymbol.Double, TypeSymbol.Bool, TypeSymbol.Char,
        TypeSymbol.String, TypeSymbol.Object,
    ];

    static Builtins()
    {
        // Console output. print(object) accepts any class instance or array.
        foreach (var t in ConvertibleToString)
        {
            Add("print", typeof(Console), nameof(Console.Write), TypeSymbol.Void, t);
            Add("println", typeof(Console), nameof(Console.WriteLine), TypeSymbol.Void, t);
        }
        Add("println", typeof(Console), nameof(Console.WriteLine), TypeSymbol.Void);
        Add("readLine", typeof(Console), nameof(Console.ReadLine), TypeSymbol.String);

        // Conversions to and from strings.
        foreach (var t in ConvertibleToString)
        {
            Add("toString", typeof(Convert), nameof(Convert.ToString), TypeSymbol.String, t);
        }
        Add("parseInt", typeof(int), nameof(int.Parse), TypeSymbol.Int, TypeSymbol.String);
        Add("parseLong", typeof(long), nameof(long.Parse), TypeSymbol.Long, TypeSymbol.String);
        Add("parseDouble", typeof(double), nameof(double.Parse), TypeSymbol.Double, TypeSymbol.String);

        // Strings.
        Add("substring", typeof(string), nameof(string.Substring), TypeSymbol.String,
            TypeSymbol.String, TypeSymbol.Int, TypeSymbol.Int);

        // Math.
        Add("sqrt", typeof(Math), nameof(Math.Sqrt), TypeSymbol.Double, TypeSymbol.Double);
        Add("pow", typeof(Math), nameof(Math.Pow), TypeSymbol.Double, TypeSymbol.Double, TypeSymbol.Double);
        Add("floor", typeof(Math), nameof(Math.Floor), TypeSymbol.Double, TypeSymbol.Double);
        Add("ceil", typeof(Math), nameof(Math.Ceiling), TypeSymbol.Double, TypeSymbol.Double);
        foreach (var t in new[] { TypeSymbol.Int, TypeSymbol.Long, TypeSymbol.Double })
        {
            Add("abs", typeof(Math), nameof(Math.Abs), t, t);
            Add("min", typeof(Math), nameof(Math.Min), t, t, t);
            Add("max", typeof(Math), nameof(Math.Max), t, t, t);
        }

        // Environment.
        Add("clock", typeof(Environment), "get_" + nameof(Environment.TickCount64), TypeSymbol.Long);
        Add("exit", typeof(Environment), nameof(Environment.Exit), TypeSymbol.Void, TypeSymbol.Int);
    }

    private static void Add(string name, Type declaringType, string methodName, TypeSymbol returnType,
        params TypeSymbol[] parameters)
    {
        if (!Functions.TryGetValue(name, out var function))
        {
            function = new BuiltinFunction(name);
            Functions[name] = function;
        }
        function.Overloads.Add(Create(name, declaringType, methodName, returnType, parameters));
    }

    /// <summary>
    /// Resolves the BCL method for a Tern signature. A method on <c>string</c> whose first Tern
    /// parameter is a string is treated as an instance method on that receiver.
    /// </summary>
    private static BuiltinMethodSymbol Create(string name, Type declaringType, string methodName,
        TypeSymbol returnType, params TypeSymbol[] parameters)
    {
        bool isInstance = parameters.Length > 0 && parameters[0] == TypeSymbol.String && declaringType == typeof(string);
        var clrParameters = parameters.Skip(isInstance ? 1 : 0).Select(p => ((PrimitiveTypeSymbol)p).ClrType!).ToArray();
        var flags = BindingFlags.Public | (isInstance ? BindingFlags.Instance : BindingFlags.Static);
        var method = declaringType.GetMethod(methodName, flags, clrParameters)
                     ?? throw new InvalidOperationException($"Missing BCL method {declaringType}.{methodName}");

        var assembly = ContractAssemblies.GetValueOrDefault(declaringType, "System.Runtime");
        return new BuiltinMethodSymbol(name, method, assembly, parameters, returnType);
    }
}
