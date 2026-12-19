using System.Numerics;

namespace Tern.CLR;

public abstract class IdlMetadata;

public class AssemblyData : IdlMetadata
{
    public List<string> ExternalAssemblyReferences { get; } = new();

    public required string AssemblyName { get; init; }
    public required string ModuleName { get; init; }

    public List<ClassMetadata> Classes { get; } = new();
}

public enum ClassAttribute
{
    Auto,
    Ansi,
    Abstract,
    Sealed,
    beforefieldinit,

    // Etc
}

public enum Visibility
{
    Public,
    Private,
    Family,
    FamilyOrAssembly,
    Assembly
}

public class ClassMetadata : IdlMetadata
{
    public required string ClassName { get; init; }
    public required string ClassExtensionName { get; init; }
    public required Visibility Visibility { get; init; }
    public List<ClassAttribute> Attributes { get; init; } = new();

    public required List<MethodMetadata> Methods { get; init; } = new();

}


public enum MethodAttributes
{
    HideBySig,
    Static,
    Cil,
    Managed
}

public class MethodMetadata : IdlMetadata
{
    public required string MethodName { get; init; }
    public required Visibility Visibility { get; init; }
    public required string ReturnType { get; init; }

    public List<IdlOp> Body { get; } = new();
}

public class BlockMetadata : IdlMetadata
{
    public List<IdlOp> Body { get; } = new();
}

public class OpList : IdlMetadata
{
    public List<IdlOp> Body { get; } = new();
}

public abstract class IdlOp : IdlMetadata
{
    public abstract void Write(StringWriter writer);
}

public class Ldstr : IdlOp
{
    public required string StringLoad { get; init; }
    public override void Write(StringWriter writer)
    {
        writer.WriteLine($"ldstr \"{StringLoad}\"");
    }
}

public class Call : IdlOp
{
    public required string ReturnType { get; init; }
    public required string MethodName { get; init; }
    public List<string> ArgumentTypes { get; } = new();

    public override void Write(StringWriter writer)
    {
        writer.WriteLine($"call {ReturnType} {MethodName}({string.Join(',', ArgumentTypes)})");
    }
}

public abstract class LoadConstant<T> : IdlOp where T : INumber<T>
{

    public required T ConstantValue { get; init; }
    public abstract string Identifier { get; }

    public override void Write(StringWriter writer)
    {
        writer.WriteLine($"ldc.{Identifier}.{ConstantValue}");
    }
}

public class LoadConstantI4 : LoadConstant<int>
{
    public override string Identifier => "i4";
}

public class AddOp : IdlOp
{
    public override void Write(StringWriter writer)
    {
        writer.Write("add");
    }
}

public class RetOp : IdlOp
{
    public override void Write(StringWriter writer)
    {
        writer.Write("ret");
    }
}