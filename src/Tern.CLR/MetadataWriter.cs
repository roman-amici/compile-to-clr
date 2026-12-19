namespace Tern.CLR;

public static class MetadataWriter
{
    public static void WriteAdd(this TextWriter writer)
    {
        writer.WriteLine("add");
    }

    public static void WriteTypeReference(this TextWriter writer, TypeReference reference)
    {
        if (!string.IsNullOrEmpty(reference.Namespace))
        {
            writer.Write($"{reference.Namespace}.{reference.TypeName}");
        }
        else
        {
            writer.Write(reference.TypeName);
        }
    }

    public static void WriteFunctionReference(this TextWriter writer, FunctionReference reference)
    {
        if (!string.IsNullOrEmpty(reference.Namespace))
        {
            writer.Write($"[{reference.Namespace}]{reference.Namespace}::{reference.FunctionName}");
        }
        else
        {
            writer.Write(reference.FunctionName);
        }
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

}