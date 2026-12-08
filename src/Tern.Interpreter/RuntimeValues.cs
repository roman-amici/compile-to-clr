using Tern.Semantics;

namespace Tern.Interpreter;

// Runtime representation of Tern values inside the interpreter:
//
//   int, long, double, bool, char, string  →  the corresponding boxed CLR value
//   nil                                    →  null
//   class instance                         →  ClassInstance
//   struct value                           →  StructValue (copied on every read from a storage location)
//   array                                  →  ArrayValue

/// <summary>An instance of a user class. Fields are stored in a flat array indexed by <see cref="FieldSymbol.Index"/>.</summary>
public sealed class ClassInstance
{
    public ClassInstance(NamedTypeSymbol type)
    {
        Type = type;
        Fields = new object?[type.FieldCount];
        foreach (var field in type.AllFields) Fields[field.Index] = Values.Default(field.Type);
    }

    public NamedTypeSymbol Type { get; }
    public object?[] Fields { get; }

    /// <summary>Matches what <c>System.Object.ToString</c> returns for a compiled class with no namespace.</summary>
    public override string ToString() => Type.Name;
}

/// <summary>
/// A struct value. Every storage location (variable, field, array element) owns its own
/// <see cref="StructValue"/>; reads from a location produce a <see cref="Copy"/>.
/// </summary>
public sealed class StructValue
{
    public StructValue(NamedTypeSymbol type)
    {
        Type = type;
        Fields = new object?[type.FieldCount];
        foreach (var field in type.Fields) Fields[field.Index] = Values.Default(field.Type);
    }

    private StructValue(NamedTypeSymbol type, object?[] fields)
    {
        Type = type;
        Fields = fields;
    }

    public NamedTypeSymbol Type { get; }
    public object?[] Fields { get; }

    /// <summary>A deep copy: nested struct fields are copied too, references are shared.</summary>
    public StructValue Copy()
    {
        var fields = new object?[Fields.Length];
        for (int i = 0; i < fields.Length; i++)
        {
            fields[i] = Fields[i] is StructValue s ? s.Copy() : Fields[i];
        }
        return new StructValue(Type, fields);
    }

    public override string ToString() => Type.Name;
}

public sealed class ArrayValue
{
    public ArrayValue(ArrayTypeSymbol type, int length)
    {
        if (length < 0) throw new OverflowException("Arithmetic operation resulted in an overflow.");
        Type = type;
        Items = new object?[length];
        for (int i = 0; i < length; i++) Items[i] = Values.Default(type.ElementType);
    }

    public ArrayValue(ArrayTypeSymbol type, object?[] items)
    {
        Type = type;
        Items = items;
    }

    public ArrayTypeSymbol Type { get; }
    public object?[] Items { get; }

    /// <summary>Matches <c>System.Object.ToString</c> on a CLR array, e.g. <c>System.Int32[]</c>.</summary>
    public override string ToString() => ClrName(Type);

    private static string ClrName(TypeSymbol type) => type switch
    {
        ArrayTypeSymbol a => ClrName(a.ElementType) + "[]",
        PrimitiveTypeSymbol p => p.ClrType!.FullName!,
        _ => type.Name,
    };
}

public static class Values
{
    /// <summary>The zero value of a type: what fields, array elements and uninitialized variables start as.</summary>
    public static object? Default(TypeSymbol type)
    {
        if (type == TypeSymbol.Int) return 0;
        if (type == TypeSymbol.Long) return 0L;
        if (type == TypeSymbol.Double) return 0.0;
        if (type == TypeSymbol.Bool) return false;
        if (type == TypeSymbol.Char) return '\0';
        if (type is NamedTypeSymbol { IsStruct: true } s) return new StructValue(s);
        return null;
    }
}

/// <summary>
/// A CLR exception raised while running a Tern program, with the Tern source line.
/// <see cref="Exception.InnerException"/> is the real exception (e.g. <c>DivideByZeroException</c>),
/// which is the same exception type a compiled program would throw.
/// </summary>
public sealed class TernRuntimeException(Exception inner, int line)
    : Exception($"{inner.GetType().FullName}: {inner.Message}", inner)
{
    public int Line { get; } = line;

    /// <summary>The CLR exception type name, e.g. <c>System.NullReferenceException</c>.</summary>
    public string ExceptionType => InnerException!.GetType().FullName!;
}
