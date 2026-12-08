# Tern

A small statically typed language for .NET, with a hand-written front end (scanner, parser and
type checker) and a tree-walking reference interpreter. The structure follows
*Crafting Interpreters*. The point of the project is to add a back end that compiles Tern to IL.

```
class Animal {
    var name: string;
    init(name: string) { this.name = name; }
    virtual fun sound(): string { return "..."; }
}

class Dog : Animal {
    init(name: string) { super.init(name); }
    override fun sound(): string { return "woof"; }
}

struct Point {
    var x: int;
    var y: int;
    fun moveBy(dx: int) { x += dx; }
}

fun main(): void {
    var a: Animal = Dog("rex");
    println(a.name + " says " + a.sound());

    var p: Point;
    var q = p;          // structs are copied
    q.moveBy(5);
    println(p.x + " " + q.x);   // 0 5

    var squares = new int[5];
    for (var i = 0; i < squares.length; i++) squares[i] = i * i;
}
```

See [SPEC.md](SPEC.md) for the language definition and how each construct maps onto the CLR.

## Building and running

Requires the .NET 10 SDK. No dependencies except MSTest, which only the tests use.

```bash
dotnet build
```

```bash
dotnet run --project src/Tern.Cli -- run examples/hello.tern
```

```bash
dotnet test
```

The CLI (`tern`) has four commands:

| Command                  | What it does                                            |
|--------------------------|---------------------------------------------------------|
| `tern run file.tern`     | type-check and interpret (also the default: `tern file.tern`) |
| `tern check file.tern`   | type-check only                                         |
| `tern tokens file.tern`  | dump the token stream                                   |
| `tern ast file.tern`     | dump the type-checked bound tree                        |

Exit codes follow the book: 65 for compile errors, 70 for runtime errors.

## Layout

```
src/
  Tern.Frontend/          everything a back end needs
    Syntax/
      Token.cs            token types
      Scanner.cs          source → tokens
      Expr.cs, Stmt.cs    untyped syntax tree (visitor pattern, as in the book)
      Parser.cs           recursive descent; the grammar is in the class comment
    Semantics/
      Symbols.cs          types, fields, methods, constructors, locals, parameters, globals
      Builtins.cs         built-in functions → BCL MethodInfos
      TypeChecker*.cs     name resolution + type checking: syntax tree → bound tree
      BoundTree.cs        the typed, fully resolved tree (the back-end contract)
      BoundTreePrinter.cs debugging dump used by `tern ast`
    Compilation.cs        runs scanner → parser → type checker
    Diagnostics.cs
  Tern.Interpreter/       tree-walking interpreter over the bound tree (the reference semantics)
  Tern.Cli/               the `tern` command
tests/
  programs/               golden test programs (shared by every back end)
  Tern.Tests/             MSTest: golden runner + unit tests
```

## Pipeline

```
source ──Scanner──▶ tokens ──Parser──▶ syntax tree ──TypeChecker──▶ bound tree ──▶ Interpreter
                                                                                └─▶ (your IL compiler)
```

The main difference from the book is the **bound tree**. The book's `Resolver` annotates the syntax tree
with scope distances. Here, `TypeChecker` produces a separate tree (`BoundTree.cs`) in which:

- every name is resolved to a symbol (`LocalSymbol`, `ParameterSymbol`, `GlobalSymbol`, `FieldSymbol`,
  `MethodSymbol`, …), and every expression has a `TypeSymbol`;
- implicit things are explicit. An unqualified field becomes `BoundFieldAccess(BoundThis, field)`;
  `"n=" + 1` becomes `StringConcat("n=", Convert.ToString(1))`; int literals used as longs or doubles
  are re-typed; and a constructor's `super.init(...)` becomes `ConstructorSymbol.BaseConstructor` plus
  its arguments;
- operator kinds name the exact operation (`StringEqual` vs `ReferenceEqual` vs numeric `Equal`), and
  `BoundBinary.OperandType` gives the operand type;
- method calls say whether they dispatch virtually (`BoundMethodCall.IsVirtualCall`); built-ins carry
  the BCL `MethodInfo` to call;
- `break`/`continue` point at `BoundLabel` objects owned by their loop or switch, so each label can
  map to an IL label;
- every local in a function has a unique slot (`FunctionLikeSymbol.Locals`), which maps to IL locals.

A back end only needs `Compilation.Compile(source)`. If `Success` is true, it walks
`Program.Types` (ordered base-first), `Program.Globals` (in initialization order), `Program.Functions`
and `Program.Main`. Function, method and constructor bodies are on the symbols (`.Body`).
`BoundFacts.IsStorageLocation` says when a struct expression can be addressed in place (`ldloca`,
`ldflda`, `ldelema`).

`tern ast` prints the bound tree, which is useful when writing an emitter:

```
function main(): void
  local #0 i: int
  Block
    For [break=for_break_1 continue=for_continue_2]
      initializer:
        Declare local #0 i: int
          Literal 0 : int
      condition:
        Binary Less (int) : bool
          Variable local #0 i : int
          Literal 3 : int
      increment:
        PostIncrement : int
          Variable local #0 i : int
      Block
        ExpressionStatement
          BuiltinCall System.Console.Write(Int32) : void
            Variable local #0 i : int
```

## Tests

`tests/programs/**/*.tern` are golden tests. Expectations are written as comments:

```
println(1 + 2);         // expect: 3
var x: int = "s";       // error: Cannot convert from 'string' to 'int'.
println(1 / zero);      // runtime error: System.DivideByZeroException
var line = readLine();  // stdin: 21
```

- `expect:` lines are matched in order against standard output.
- If a file has `error:` lines, it must fail to compile with exactly those errors, each on its line.
- `runtime error:` names the CLR exception type, and the line it must be reported on.

`TestProgram.cs` parses these comments and doesn't depend on the interpreter, so a compiler test suite
can run the same programs: compile, run the produced assembly, and compare.
