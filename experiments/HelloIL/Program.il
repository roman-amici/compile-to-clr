// Assemblies we reference. The runtime binds these by name.
.assembly extern System.Runtime {}
.assembly extern System.Console {}

// The assembly we are defining.
.assembly HelloIL {}
.module HelloIL.dll

.class public auto ansi abstract sealed beforefieldinit Program
       extends [System.Runtime]System.Object
{
  .method public hidebysig static void Main() cil managed
  {
    .entrypoint
    .maxstack 8

    ldstr "Hello from IL!"
    call void [System.Console]System.Console::WriteLine(string)

    // 2 + 3, printed as an int
    ldc.i4.2
    ldc.i4.3
    add
    call void [System.Console]System.Console::WriteLine(int32)

    ret
  }
}
