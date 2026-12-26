namespace Tern.CLR;

public static class MetadataWriter
{
    public static void WriteBrTrue(this TextWriter writer, string label)
    {
        writer.WriteLine($"brtrue {label}");
    }

    public static void WriteBrFalse(this TextWriter writer, string label)
    {
        writer.WriteLine($"brfalse {label}");
    }

    public static void WriteAdd(this TextWriter writer)
    {
        writer.WriteLine("add");
    }

    public static void WriteBranch(this TextWriter writer, string label)
    {
        writer.WriteLine($"br {label}");
    }

    public static void WritePop(this TextWriter writer)
    {
        writer.WriteLine("pop");
    }

    public static void WriteSub(this TextWriter writer)
    {
        writer.WriteLine("sub");
    }

    public static void WriteMul(this TextWriter writer)
    {
        writer.WriteLine("mul");
    }

    public static void WriteDiv(this TextWriter writer)
    {
        writer.WriteLine("div");
    }

    public static void WriteRemainder(this TextWriter writer)
    {
        writer.WriteLine("rem");
    }

    public static void WriteEq(this TextWriter writer)
    {
        writer.WriteLine("ceq");
    }

    public static void WriteNotEqual(this TextWriter writer)
    {
        writer.WriteEq();
        writer.WriteNot();
    }

    public static void WriteGt(this TextWriter writer)
    {
        writer.WriteLine("cgt");
    }

    public static void WriteGtEq(this TextWriter writer)
    {
        writer.WriteLt();
        writer.WriteNot();
    }

    public static void WriteLt(this TextWriter writer)
    {
        writer.WriteLine("clt");
    }

    public static void WriteLtEq(this TextWriter writer)
    {
        writer.WriteGt();
        writer.WriteNot();
    }

    public static void WriteNot(this TextWriter writer)
    {
        writer.WriteFalse();
        writer.WriteEq();
    }

    public static void WriteNeg(this TextWriter writer)
    {
        writer.WriteLine("neg");
    }

    // For indirect type references (e.g. 'extends' and method calls)
    public static void WriteBaseTypeReference(this TextWriter writer, BaseTypeReference reference)
    {
        if (reference.Kind == TypeKind.Class)
        {
            writer.Write(" class ");
        }

        else if (reference.Kind == TypeKind.Struct)
        {
            writer.Write(" valuetype ");
        }

        writer.WriteBaseTypeName(reference);
    }

    public static void WriteArrayTypeReference(this TextWriter writer, ArrayTypeReference arrayRef)
    {
        arrayRef.ElementType.WriteTypeReference(writer);
        writer.Write("[]");
    }

    // For direct type references (e.g. in locals, field definitions)
    public static void WriteBaseTypeName(this TextWriter writer, BaseTypeReference reference)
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
        reference.ReturnType.WriteTypeReference(writer);
        writer.Write(" ");
        // Use typename for function calls
        writer.WriteBaseTypeName(reference.ClassName);
        writer.Write("::");
        writer.Write(reference.FunctionName);
        writer.Write("(");

        if (reference.ParameterTypes.Length > 0)
        {
            reference.ParameterTypes[0].WriteTypeReference(writer);
        }

        foreach (var typeRef in reference.ParameterTypes.Skip(1))
        {
            writer.Write(",");
            typeRef.WriteTypeReference(writer);
        }
        writer.Write(")");
    }

    public static void WriteFieldReference(this TextWriter writer, FieldReference fieldReference)
    {
        // Use typename, not type ref
        fieldReference.TypeReference.WriteTypeName(writer);
        writer.Write("::");
        writer.Write(fieldReference.FieldName);
    }

    public static void WriteLoadConstant(this TextWriter writer, int value)
    {
        if (value >= 0 && value <= 4)
        {
            writer.WriteLine($"ldc.i4.{value}");
        }
        else
        {
            writer.WriteLine($"ldc.i4 {value}");
        }
    }

    public static void WriteLoadConstant(this TextWriter writer, double value)
    {
        writer.WriteLine($"ldc.r8 {value}");
    }

    public static void WriteDup(this TextWriter writer)
    {
        writer.WriteLine("dup");
    }

    public static void WriteTrue(this TextWriter writer)
    {
        writer.WriteLoadConstant(1);
    }

    public static void WriteFalse(this TextWriter writer)
    {
        writer.WriteLoadConstant(0);
    }

    public static void WriteLabel(this TextWriter writer, string label)
    {
        writer.WriteLine($"{label}:");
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
        if (slot < 4)
        {
            writer.WriteLine($"ldarg.{slot}");
        }
        else if (slot < 255)
        {
            writer.WriteLine($"ldarg.s {slot}");
        }
        else
        {
            writer.WriteLine($"ldarg {slot}");
        }
    }

    public static void WriteSetArg(this TextWriter writer, int slot)
    {
        if (slot < 4)
        {
            writer.WriteLine($"starg.{slot}");
        }
        else if (slot < 255)
        {
            writer.WriteLine($"starg.s {slot}");
        }
        else
        {
            writer.WriteLine($"starg {slot}");
        }
    }

    public static void WriteLoadLocal(this TextWriter writer, int slot)
    {
        if (slot < 4)
        {
            writer.WriteLine($"ldloc.{slot}");
        }
        else if (slot < 255)
        {
            writer.WriteLine($"ldloc.s {slot}");
        }
        else
        {
            writer.WriteLine($"ldloc {slot}");
        }
    }

    public static void WriteSetLocal(this TextWriter writer, int slot)
    {
        if (slot < 4)
        {
            writer.WriteLine($"stloc.{slot}");
        }
        else if (slot < 255)
        {
            writer.WriteLine($"stloc.s {slot}");
        }
        else
        {
            writer.WriteLine($"stloc {slot}");
        }
    }


}