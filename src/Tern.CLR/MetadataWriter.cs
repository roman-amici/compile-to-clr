namespace Tern.CLR;

public static class MetadataWriter
{
    public static void WriteAdd(this TextWriter writer)
    {
        writer.WriteLine("add");
    }

    public static void WriteSub(this TextWriter writer)
    {
        writer.WriteLine("sub");
    }

    public static void WriteTypeReference(this TextWriter writer, TypeReference reference)
    {
        if (!string.IsNullOrEmpty(reference.AssemblyName))
        {
            writer.Write($"[{reference.AssemblyName}]");
        }
        if (!string.IsNullOrEmpty(reference.Namespace))
        {
            writer.Write($"{reference.Namespace}.");
        }

        writer.Write(reference.TypeName);

    }

    public static void WriteFunctionReference(this TextWriter writer, FunctionReference reference)
    {
        writer.WriteTypeReference(reference.ReturnType);
        writer.Write(" ");
        writer.WriteTypeReference(reference.StaticClass);
        writer.Write("::");
        writer.Write(reference.FunctionName);
        writer.Write("(");

        if (reference.ParameterTypes.Length > 0)
        {
            writer.WriteTypeReference(reference.ParameterTypes[0]);
        }

        foreach (var typeRef in reference.ParameterTypes.Skip(1))
        {
            writer.Write(",");
            writer.WriteTypeReference(typeRef);
        }
        writer.Write(")");
    }

    public static void WriteLoadConstant(this TextWriter writer, string typeSymbol, string value)
    {
        writer.WriteLine($"ldc.{typeSymbol}.{value}");
    }

    public static void WriteLoadString(this TextWriter writer, string innerStr)
    {
        writer.WriteLine($"ldstr \"{innerStr}\"");
    }

    public static void WriteExtern(this TextWriter writer, string assemblyName)
    {
        writer.WriteLine($".assembly extern {assemblyName} {{}}");
    }

    public static void WriteLoadArg(this TextWriter writer, int slot)
    {
        writer.WriteLine($"ldarg.{slot}");
    }

    public static void WriteLoadLocal(this TextWriter writer, int slot)
    {
        writer.WriteLine($"ldloc.{slot}");
    }


}