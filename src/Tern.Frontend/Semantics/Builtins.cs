using System.Reflection;

namespace Tern.Semantics;

/// <summary>
/// One concrete signature of a built-in function, bound to the BCL method that implements it.
/// When <see cref="IsInstance"/> is true the first Tern argument is the receiver
/// (e.g. <c>substring(s, 1, 2)</c> calls <c>s.Substring(1, 2)</c>).
/// </summary>
public sealed class BuiltinOverload
{
    internal BuiltinOverload(MethodInfo method, IReadOnlyList<TypeSymbol> parameterTypes, TypeSymbol returnType)
    {
        Method = method;
        ParameterTypes = parameterTypes;
        ReturnType = returnType;
    }

    public MethodInfo Method { get; }
    public bool IsInstance => !Method.IsStatic;

    /// <summary>Tern parameter types, including the receiver for instance methods.</summary>
    public IReadOnlyList<TypeSymbol> ParameterTypes { get; }

    public TypeSymbol ReturnType { get; }

    public override string ToString() => $"{Method.DeclaringType!.FullName}.{Method.Name}";
}

public sealed class BuiltinFunction
{
    internal BuiltinFunction(string name) => Name = name;

    public string Name { get; }
    public List<BuiltinOverload> Overloads { get; } = new();
}

/// <summary>The fixed set of built-in functions and the BCL methods they map to.</summary>
public static class Builtins
{
    private static readonly Dictionary<string, BuiltinFunction> Functions = new();

    public static IEnumerable<BuiltinFunction> All => Functions.Values;

    public static BuiltinFunction? Lookup(string name) => Functions.GetValueOrDefault(name);

    /// <summary><c>System.String.get_Length</c>, used for <c>s.length</c>.</summary>
    public static readonly MethodInfo StringLength = typeof(string).GetProperty(nameof(string.Length))!.GetMethod!;

    /// <summary><c>System.String.get_Chars(int)</c>, used for <c>s[i]</c>.</summary>
    public static readonly MethodInfo StringChars = typeof(string).GetProperty("Chars")!.GetMethod!;

    /// <summary><c>System.String.Concat(string, string)</c>, used for <c>+</c> on strings.</summary>
    public static readonly MethodInfo StringConcat =
        typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;

    /// <summary><c>System.String.op_Equality(string, string)</c>, used for <c>==</c> on strings.</summary>
    public static readonly MethodInfo StringEquals =
        typeof(string).GetMethod("op_Equality", [typeof(string), typeof(string)])!;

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
        bool isInstance = parameters.Length > 0 && parameters[0] == TypeSymbol.String && declaringType == typeof(string);
        var clrParameters = parameters.Skip(isInstance ? 1 : 0).Select(p => ((PrimitiveTypeSymbol)p).ClrType!).ToArray();
        var flags = BindingFlags.Public | (isInstance ? BindingFlags.Instance : BindingFlags.Static);
        var method = declaringType.GetMethod(methodName, flags, clrParameters)
                     ?? throw new InvalidOperationException($"Missing BCL method {declaringType}.{methodName}");

        if (!Functions.TryGetValue(name, out var function))
        {
            function = new BuiltinFunction(name);
            Functions[name] = function;
        }
        function.Overloads.Add(new BuiltinOverload(method, parameters, returnType));
    }
}
