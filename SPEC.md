# Tern language specification

Tern is a small, statically typed, imperative language with classes, single inheritance and value
types (structs). It is designed to be compiled to .NET IL: every construct has a direct CLR equivalent,
and this document notes that mapping wherever it isn't obvious.

The tree-walking interpreter in `src/Tern.Interpreter` is the **reference implementation**: a compiled
program must print the same output and throw the same CLR exception types.

## Lexical structure

- Comments: `// to end of line` and `/* block */` (block comments do not nest).
- Identifiers: `[A-Za-z_][A-Za-z0-9_]*`.
- Keywords: `as bool break case char class continue default do double else false for fun if int is
  long new nil override return string struct super switch this true var virtual void while`.
  (`init` is not a keyword; it names a constructor inside a class body.)
- Integer literals: `123` (int), `123L` (long), hex `0xFF` / `0xFFL`. A hex literal may use all 32 (or 64)
  bits, so `0xFFFFFFFF` is the int `-1`. A decimal literal must fit, except that `-2147483648` and
  `-9223372036854775808L` are allowed.
- Double literals: `1.5`, `2e10`, `3.0e-2`. A digit is required on both sides of the `.`.
- Char literals: `'a'`. String literals: `"text"` (no raw newlines).
  Escapes in both: `\n \t \r \0 \\ \' \" \uXXXX`.

## Types

| Tern            | CLR                 | Default value   | Notes                                   |
|-----------------|---------------------|-----------------|-----------------------------------------|
| `int`           | `System.Int32`      | `0`             |                                         |
| `long`          | `System.Int64`      | `0L`            |                                         |
| `double`        | `System.Double`     | `0.0`           |                                         |
| `bool`          | `System.Boolean`    | `false`         |                                         |
| `char`          | `System.Char`       | `'\0'`          | UTF-16 code unit                        |
| `string`        | `System.String`     | `nil`           | reference type, immutable               |
| `void`          | `System.Void`       | n/a             | return type only                        |
| `T[]`           | `T[]` (SZ array)    | `nil`           | reference type; jagged arrays `T[][]`   |
| `class C`       | a class deriving from `System.Object` (or its base class) | `nil` | reference type |
| `struct S`      | a value type (`System.ValueType`) | all fields zero | no inheritance, no boxing   |

`nil` has its own type, which converts implicitly to any reference type (class, array, string).

### Conversions

Implicit conversions (no code needed):

- identity;
- `nil` → any reference type;
- class → any of its base classes (an upcast).

There are **no implicit numeric conversions**. The one convenience is that an **int literal adapts** to
`long` or `double` where one is required: `var x: long = 5`, `d * 2`, `sqrt(2)`, `case 1:` in a long
switch. The type checker rewrites such literals, so back ends only ever see correctly typed constants.

Explicit conversions use `expr as T`:

| From → To                                  | Behaviour                         | IL                     |
|--------------------------------------------|-----------------------------------|------------------------|
| between `int`, `long`, `double`, `char`    | unchecked (truncating/saturating) | `conv.i4/i8/r8/u2`     |
| class → base class                         | always succeeds                   | nothing                |
| class → derived class                      | `InvalidCastException` on failure | `castclass`            |
| `nil` → reference type                     | gives `nil`                       | nothing                |

`expr is C` tests whether a class instance is a `C` (false for `nil`). IL: `isinst C; ldnull; cgt.un`.

There are no conversions involving `bool` or `string`. Use `toString(x)` and `parseInt(s)` and friends.

## Program structure

A program is a sequence of top-level declarations:

```
var counter: int = 0;               // global variable
fun main(): void { ... }            // function
class Name : Base { ... }           // class
struct Name { ... }                 // struct
```

- Top-level statements are not allowed. Execution starts at `fun main(): void`, which takes no parameters.
- All top-level names share one namespace, and may not reuse built-in function names.
- Declarations may be used before they appear in the file, except that a **global initializer** may
  only refer to globals declared earlier. Globals are initialized in declaration order before `main`
  runs. A compiler can emit them as static fields initialized at the start of `Main`, or in a `.cctor`.
- Functions compile naturally to static methods on a generated class.

## Variables and scopes

```
var a: int = 1;     // type and initializer
var b = 2;          // type inferred from the initializer (not allowed for nil)
var c: double;      // default value
```

- Locals are block scoped. Shadowing a variable from an *enclosing* scope is allowed; redeclaring in the
  same scope is an error. A local cannot be read in its own initializer.
- A declaration without an initializer resets the variable to its default value each time it executes
  (for example, on every loop iteration).
- The body of an `if`, `else` or loop cannot be a bare declaration.
- The type checker gives every local in a function a unique slot (`LocalSymbol.Index`), which maps
  directly to an IL local.

## Functions

```
fun add(a: int, b: int): int { return a + b; }
fun log(msg: string) { println(msg); }     // return type defaults to void
```

- Parameters are passed by value (structs are copied) and can be assigned.
- There is no overloading. Functions are not values (no delegates or closures yet).
- A non-void function must return on every path. The check is conservative: it understands `if`/`else`,
  `switch` with a `default`, and loops whose condition is literally `true` (with no `break`).

## Classes

```
class Animal {
    var name: string;                       // fields: no initializers
    init(name: string) { this.name = name; } // constructor (at most one)
    virtual fun sound(): string { return "..."; }
    fun speak(): string { return name + " says " + sound(); }
}

class Dog : Animal {
    init(name: string) { super.init(name); }
    override fun sound(): string { return "woof"; }
}

var d = Dog("rex");          // construction looks like a call (IL: newobj)
```

- Single inheritance. A class without a base derives from `System.Object`.
- All members are public. There are no static members, interfaces or abstract classes.
- Fields start at their default values. Field names may not repeat a member of the class or a base class.
- **Constructors**: a class has at most one `init`. If it declares none, a parameterless constructor is
  synthesized. `super.init(args)` may only appear as the first statement of `init`. Without it, the
  base class's constructor is called with no arguments, which is an error if it takes parameters.
  The arguments to `super.init` cannot use `this` (or implicit members). A bare `return;` is allowed.
- **Methods**: `virtual` introduces a virtual method (IL: `virtual newslot`). `override` overrides a
  virtual or override method from a base class, with an identical signature (IL: `virtual`, reusing
  the slot). A method that is neither cannot share a name with a base-class method; there is no hiding.
- `super.m(...)` calls the base implementation non-virtually (IL: `call`).
- Calls to `virtual`/`override` methods dispatch on the runtime type (IL: `callvirt`). Calls to
  non-virtual methods on a class receiver should still null-check the receiver (IL: `callvirt`, as C#
  does). Virtual calls made from a base constructor dispatch to the override, as in C#.
- Inside methods, unqualified names resolve in this order: locals and parameters, then fields and methods
  of the class (including inherited ones), then globals and functions. So a parameter can shadow a field;
  use `this.x` to reach the field.
- `==` and `!=` on class instances compare references. Printing an instance prints its class name
  (`System.Object.ToString`).

## Structs

```
struct Point {
    var x: int;
    var y: int;
    init(x: int, y: int) { this.x = x; this.y = y; }   // optional; must take parameters
    fun moveBy(dx: int) { x += dx; }
}

var p = Point(1, 2);   // runs init on a zeroed value
var z = Point();       // always the zero value (IL: initobj)
```

Structs are value types:

- Assignment, argument passing, returning and array literals **copy** the whole value, including nested
  structs.
- Structs cannot inherit, have `virtual`/`override` methods, be `nil`, be compared with `==`, be
  printed or concatenated, or be passed where a reference type is expected. There is no boxing.
- A struct cannot contain itself by value, directly or through other struct fields.
- **Storage locations vs temporaries.** A *storage location* is a variable, parameter, global, array
  element, `this`, a field of a class instance, or a field of a storage location (see
  `BoundFacts.IsStorageLocation`).
  - Field assignment (`p.x = 1`, `a[i].pos.x = 1`, `obj.pt.x = 1`) and method calls (`p.moveBy(1)`)
    on a storage location work **in place** (IL: take its address with `ldloca`/`ldflda`/`ldelema`, then
    `stfld`/`call`).
  - Assigning a field of a temporary (`makePoint().x = 1`) is a compile error. Calling a method on a
    temporary is allowed; it operates on a copy that is then discarded (IL: store to a temp local, then
    take its address).
- Inside a struct method, `this` refers to the struct itself, so mutations stick (IL: `this` is a managed
  pointer). `return this;` returns a copy.

## Arrays

```
var a = new int[10];        // all elements default (IL: newarr)
var b = [1, 2, 3];          // element type from the first element; later elements convert to it
var g = new int[3][];       // jagged: an int[][] of length 3, elements nil
a[0] = 5;  a.length;        // IL: stelem / ldelem / ldlen; conv.i4
```

- Indices are `int`. Out-of-range access throws `IndexOutOfRangeException`. A negative length throws
  `OverflowException`.
- Arrays are references: `==` compares identity, and they can be `nil`.
- No array covariance: a `Circle[]` is not a `Shape[]`.
- An empty literal `[]` is an error; use `new T[0]`.
- Printing an array prints its CLR type name, e.g. `System.Int32[]`.

## Statements

- `if (cond) stmt else stmt`, `while (cond) stmt`, `do stmt while (cond);`,
  `for (init; cond; increment) stmt`, where every clause is optional and the initializer may be a
  `var` declaration scoped to the loop.
- Conditions must be `bool`.
- `break` exits the innermost loop or switch. `continue` continues the innermost loop: in a `for` it
  runs the increment, in a `do-while` it checks the condition. Inside a switch, `continue` applies to the
  enclosing loop.
- `return expr;` / `return;`.
- Any expression can be used as a statement; its value is discarded (IL: `pop` unless void).

### switch

```
switch (value) {
    case 1, 2: println("small");     // several labels per section
    case 3:    println("three");
               if (x) break;          // break leaves the switch
               println("more");
    default:   println("other");
}
```

- The value must be `int`, `long`, `char` or `string`. Labels must be literal constants of that type
  (int literals adapt to long; negative numbers are fine). Duplicate labels are an error. At most one `default`.
- **No fallthrough** and no `break` needed: after a section runs, control continues after the switch.
- Each section has its own scope.
- Strings compare with `String.op_Equality`. A `nil` string matches no case.
- IL: a jump table (`switch` opcode) or a chain of compares.

## Expressions and operators

Precedence, from lowest to highest:

| Level          | Operators                                         | Associativity |
|----------------|---------------------------------------------------|---------------|
| assignment     | `= += -= *= /= %= &= |= ^= <<= >>= >>>=`          | right         |
| conditional    | `?:`                                              | right         |
| logical or     | `||`                                              | left          |
| logical and    | `&&`                                              | left          |
| bitwise or     | `|`                                               | left          |
| bitwise xor    | `^`                                               | left          |
| bitwise and    | `&`                                               | left          |
| equality       | `== !=`                                           | left          |
| comparison     | `< <= > >=`                                       | left          |
| type test      | `is`                                              | left          |
| shift          | `<< >> >>>`                                       | left          |
| additive       | `+ -`                                             | left          |
| multiplicative | `* / %`                                           | left          |
| cast           | `as`                                              | left          |
| unary          | `! - ~ ++ --` (prefix)                            | right         |
| postfix        | `++ --` (postfix)                                 | left          |
| call/member    | `f()` `a.b` `a[i]`                                | left          |

Note that `as` binds tighter than `*` (as in Rust and Kotlin, unlike C#): `x as double / 2` means
`(x as double) / 2`, and `-x as long` means `(-x) as long`.

Operands are always evaluated left to right. Typing rules:

- **Arithmetic** `+ - * / %`: both operands `int`, both `long` or both `double`, giving that type.
  Integer overflow wraps. Integer `/` and `%` by zero throw `DivideByZeroException`, and
  `int.MinValue / -1` throws `OverflowException` (IL `div`/`rem` behave this way).
- **String concatenation**: `+` where either side is a `string`. The other side may be any primitive,
  class, array or `nil`. The type checker wraps it in `Convert.ToString(...)` and the operation is
  `String.Concat(string, string)`. `nil` concatenates as `""`. Compound `s += x` works the same way.
- **Bitwise** `& | ^`: both `int` or both `long`; or both `bool`, which does *not* short-circuit.
  `~` on `int`/`long`.
- **Shifts** `<< >> >>>`: left `int` or `long`, right `int`. `>>` is arithmetic, `>>>` is logical
  (IL `shr.un`). The count is masked to 5 bits (int) or 6 bits (long): **emit `& 31` / `& 63`** before
  `shl`/`shr`, as C# does.
- **Comparison** `< <= > >=`: both operands the same numeric type or `char`.
- **Equality** `== !=`: same primitive type (value comparison; NaN ≠ NaN); strings by value
  (`String.op_Equality`); classes and arrays by reference (they must be related types); `nil` against any
  reference type. Not allowed on structs.
- **Logical** `&& || !`: `bool` only. `&&` and `||` short-circuit.
- **Conditional** `c ? a : b`: `c` is `bool`. The branches must have the same type, or one must convert
  implicitly to the other (an upcast, `nil`, or an adapting int literal).
- **Assignment** is an expression whose value is the assigned value (a copy, for structs). The target
  is a variable, field or array element. In a compound assignment, the target's subexpressions (receiver,
  array, index) are evaluated once, and the old value is read before the right side is evaluated.
- **Increment/decrement** `++x x++ --x x--` on `int`, `long` or `double` storage locations. Prefix forms
  yield the new value, postfix forms the old one.
- **Member access**: `obj.field`, `arr.length`, `str.length`, `str[i]` (a `char`; strings are immutable).
  Accessing a member of `nil` throws `NullReferenceException`. For an assignment, it is thrown *after*
  the right-hand side has been evaluated, as in IL.

## Built-in functions

Each built-in maps to exactly one BCL method for each argument type. `BoundBuiltinCall.Method` holds the
`MethodInfo`, so a compiler can emit `call` (or `callvirt` for instance methods) directly.

| Tern                                  | BCL                                             |
|---------------------------------------|-------------------------------------------------|
| `print(x)`, `println(x)`, `println()` | `Console.Write(T)`, `Console.WriteLine(T)` for T in int, long, double, bool, char, string, object (any class/array) |
| `readLine(): string`                  | `Console.ReadLine()` (nil at end of input)      |
| `toString(x): string`                 | `Convert.ToString(T)`                           |
| `parseInt(s)`, `parseLong(s)`, `parseDouble(s)` | `Int32.Parse`, `Int64.Parse`, `Double.Parse` (`FormatException` on bad input) |
| `substring(s, start, length)`         | `s.Substring(start, length)`                    |
| `sqrt pow floor ceil`                 | `Math.Sqrt`, `Math.Pow`, `Math.Floor`, `Math.Ceiling` (double) |
| `abs min max`                         | `Math.Abs/Min/Max` for int, long, double        |
| `clock(): long`                       | `Environment.TickCount64` (milliseconds)        |
| `exit(code)`                          | `Environment.Exit(int)`                         |

Built-ins with several signatures are resolved by exact argument types, then by implicit conversion.
Booleans print as `True`/`False` and doubles in shortest round-trip form (`1`, `0.5`, `Infinity`), as the
BCL formats them. The interpreter and the tests use the invariant culture.

## Runtime errors

Runtime errors are CLR exceptions: `NullReferenceException`, `IndexOutOfRangeException`,
`InvalidCastException`, `DivideByZeroException`, `OverflowException`, `FormatException`,
`ArgumentOutOfRangeException`. The interpreter reports the exception type and the Tern line number.
Unbounded recursion is reported as `StackOverflowException` once the call depth passes 10,000 (a real
CLR stack overflow cannot be caught, and terminates the process).

## Not (yet) in the language

Delegates, lambdas and closures; generics; interfaces; abstract classes; static members; access modifiers;
exceptions as a language feature (try/catch/throw); boxing; method overloading; field initializers;
`foreach`; multidimensional arrays; unsigned and other integer types (`byte`, `short`, `uint`…); `float`.
