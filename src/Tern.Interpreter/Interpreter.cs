using System.Reflection;
using System.Runtime.ExceptionServices;
using Tern.Semantics;

namespace Tern.Interpreter;

/// <summary>
/// A tree-walking interpreter over the bound tree. It is the reference implementation of Tern's
/// semantics: a compiled program should produce exactly the same output and throw the same CLR
/// exception types.
/// </summary>
public sealed class Interpreter : IBoundExprVisitor<object?>, IBoundStmtVisitor<Interpreter.Completion>
{
    /// <summary>Maximum call depth before reporting a stack overflow (the CLR would crash the process).</summary>
    public const int MaxCallDepth = 10_000;

    /// <summary>Stack size of the thread created by <see cref="RunOnLargeStack{T}"/>.</summary>
    private const int InterpreterStackSize = 512 * 1024 * 1024;

    private readonly BoundProgram _program;
    private readonly TextWriter _output;
    private readonly TextReader _input;
    private readonly object?[] _globals;
    private readonly Dictionary<(NamedTypeSymbol, MethodSymbol), MethodSymbol> _dispatchCache = new();

    private Frame _frame = new([], [], null);
    private object? _returnValue;
    private int _depth;
    private int _line;

    private sealed record Frame(object?[] Arguments, object?[] Locals, object? This);

    public enum CompletionKind { Normal, Break, Continue, Return }

    /// <summary>How a statement finished. Break/continue carry the label they target.</summary>
    public readonly record struct Completion(CompletionKind Kind, BoundLabel? Label = null)
    {
        public static readonly Completion Normal = new(CompletionKind.Normal);
    }

    private sealed class ExitException(int code) : Exception
    {
        public int Code { get; } = code;
    }

    public Interpreter(BoundProgram program, TextWriter output, TextReader input)
    {
        if (program.Main == null) throw new ArgumentException("Program has no entry point.", nameof(program));
        _program = program;
        _output = output;
        _input = input;
        _globals = new object?[program.Globals.Count];
    }

    /// <summary>
    /// Runs the program: initializes globals in order, then calls <c>main</c>.
    /// Returns the exit code (0, or the argument to <c>exit</c>).
    /// </summary>
    /// <exception cref="TernRuntimeException">The program threw a CLR exception.</exception>
    public int Run()
    {
        try
        {
            foreach (var global in _program.Globals)
            {
                _line = global.Value?.Line ?? _line;
                _globals[global.Global.Index] = global.Value == null
                    ? Values.Default(global.Global.Type)
                    : Evaluate(global.Value);
            }

            Invoke(_program.Main!, null, []);
            return 0;
        }
        catch (ExitException exit)
        {
            return exit.Code;
        }
        catch (TernRuntimeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new TernRuntimeException(ex, _line);
        }
        finally
        {
            _output.Flush();
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> on a thread with a large stack, since every interpreted call
    /// uses many CLR stack frames. Exceptions are rethrown on the calling thread.
    /// </summary>
    public static T RunOnLargeStack<T>(Func<T> action)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        }, InterpreterStackSize);
        thread.CurrentCulture = Thread.CurrentThread.CurrentCulture;
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }

    // =================================================================================
    // Calls
    // =================================================================================

    private object? Invoke(FunctionLikeSymbol function, object? thisValue, object?[] arguments)
    {
        if (++_depth > MaxCallDepth)
        {
            throw new StackOverflowException("Call depth exceeded " + MaxCallDepth + ".");
        }

        var savedFrame = _frame;
        int savedLine = _line;
        _frame = new Frame(arguments, new object?[function.Locals.Count], thisValue);
        try
        {
            _returnValue = null;
            Execute(function.Body!);
            var result = _returnValue;
            _returnValue = null;

            // Only restored on a normal return, so a runtime error reports the line where it happened.
            _line = savedLine;
            return result;
        }
        finally
        {
            _frame = savedFrame;
            _depth--;
        }
    }

    private object?[] EvaluateAll(List<BoundExpr> expressions)
    {
        var values = new object?[expressions.Count];
        for (int i = 0; i < values.Length; i++) values[i] = Evaluate(expressions[i]);
        return values;
    }

    /// <summary>Finds the implementation of a virtual method for a runtime type.</summary>
    private MethodSymbol ResolveVirtual(NamedTypeSymbol runtimeType, MethodSymbol method)
    {
        if (!_dispatchCache.TryGetValue((runtimeType, method), out var target))
        {
            // No overloading and no hiding means the most-derived method with this name is the override.
            target = runtimeType.LookupMethod(method.Name)!;
            _dispatchCache[(runtimeType, method)] = target;
        }
        return target;
    }

    public object? VisitCall(BoundCall expr) => Invoke(expr.Function, null, EvaluateAll(expr.Arguments));

    public object? VisitMethodCall(BoundMethodCall expr)
    {
        // A struct receiver is passed by reference so the method can mutate it in place.
        object? receiver = EvaluateReceiver(expr.Receiver);
        var arguments = EvaluateAll(expr.Arguments);

        if (receiver == null) throw new NullReferenceException("Object reference not set to an instance of an object.");

        var method = expr.Method;
        if (expr.IsVirtualCall) method = ResolveVirtual(((ClassInstance)receiver).Type, method);
        return Invoke(method, receiver, arguments);
    }

    public object? VisitObjectCreation(BoundObjectCreation expr)
    {
        var arguments = EvaluateAll(expr.Arguments);
        object instance = expr.NamedType.IsStruct ? new StructValue(expr.NamedType) : new ClassInstance(expr.NamedType);
        if (expr.Constructor != null) Invoke(expr.Constructor, instance, arguments);
        return instance;
    }

    public object? VisitBuiltinCall(BoundBuiltinCall expr)
    {
        object? receiver = expr.Receiver == null ? null : Evaluate(expr.Receiver);
        var arguments = EvaluateAll(expr.Arguments);

        if (expr.Receiver != null && receiver == null)
        {
            throw new NullReferenceException("Object reference not set to an instance of an object.");
        }

        var method = expr.Method;
        if (method.DeclaringType == typeof(Console)) return InvokeConsole(method, arguments);
        if (method.DeclaringType == typeof(Environment) && method.Name == nameof(Environment.Exit))
        {
            throw new ExitException((int)arguments[0]!);
        }

        try
        {
            return method.Invoke(receiver, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    /// <summary>Redirects Console methods to this interpreter's input and output.</summary>
    private object? InvokeConsole(MethodInfo method, object?[] arguments)
    {
        if (method.Name == nameof(Console.ReadLine))
        {
            _output.Flush();
            return _input.ReadLine();
        }

        var parameterTypes = method.GetParameters().Select(p => p.ParameterType).ToArray();
        var writerMethod = typeof(TextWriter).GetMethod(method.Name, parameterTypes)!;
        return writerMethod.Invoke(_output, arguments);
    }

    // =================================================================================
    // Variables, fields, arrays and struct semantics
    // =================================================================================

    private object? Evaluate(BoundExpr expr) => expr.Accept(this);

    /// <summary>Copies struct values read out of a storage location, giving value semantics.</summary>
    private static object? CopyIfStruct(object? value) => value is StructValue s ? s.Copy() : value;

    /// <summary>
    /// Evaluates a receiver for member access. For a struct storage location this returns the
    /// stored <see cref="StructValue"/> itself rather than a copy, so mutations are visible.
    /// </summary>
    private object? EvaluateReceiver(BoundExpr expr)
    {
        if (expr.Type is not NamedTypeSymbol { IsStruct: true }) return Evaluate(expr);

        return expr switch
        {
            BoundVariable v => Slot(v.Variable).Get(),
            BoundThis => _frame.This,
            BoundFieldAccess f => FieldsOf(EvaluateReceiver(f.Receiver))[f.Field.Index],
            BoundArrayElement a => ElementLocation(a).Get(),
            _ => Evaluate(expr), // a temporary
        };
    }

    private static object?[] FieldsOf(object? instance) => instance switch
    {
        ClassInstance c => c.Fields,
        StructValue s => s.Fields,
        _ => throw new NullReferenceException("Object reference not set to an instance of an object."),
    };

    /// <summary>
    /// A place a value can be stored: a slot in a frame/global array, a field, or an array element.
    /// The container is only dereferenced on access, so a nil receiver throws at the same point a
    /// compiled program would (after the right-hand side is evaluated).
    /// </summary>
    private readonly record struct Location(object? Container, int Index)
    {
        private object?[] Storage => Container switch
        {
            object?[] slots => slots,
            ClassInstance c => c.Fields,
            StructValue s => s.Fields,
            ArrayValue a => a.Items,
            _ => throw new NullReferenceException("Object reference not set to an instance of an object."),
        };

        public object? Get() => Storage[Index];
        public void Set(object? value) => Storage[Index] = value;
    }

    private Location Slot(VariableSymbol variable) => variable switch
    {
        LocalSymbol l => new Location(_frame.Locals, l.Index),
        ParameterSymbol p => new Location(_frame.Arguments, p.Index),
        GlobalSymbol g => new Location(_globals, g.Index),
        _ => throw new InvalidOperationException(),
    };

    private Location ElementLocation(BoundArrayElement expr)
    {
        var array = Evaluate(expr.Array);
        int index = (int)Evaluate(expr.Index)!;
        return new Location(array, index);
    }

    private Location EvaluateLocation(BoundExpr target) => target switch
    {
        BoundVariable v => Slot(v.Variable),
        BoundFieldAccess f => new Location(EvaluateReceiver(f.Receiver), f.Field.Index),
        BoundArrayElement a => ElementLocation(a),
        _ => throw new InvalidOperationException($"Not assignable: {target.GetType().Name}"),
    };

    public object? VisitVariable(BoundVariable expr) => CopyIfStruct(Slot(expr.Variable).Get());

    public object? VisitThis(BoundThis expr) => CopyIfStruct(_frame.This);

    public object? VisitFieldAccess(BoundFieldAccess expr) =>
        CopyIfStruct(FieldsOf(EvaluateReceiver(expr.Receiver))[expr.Field.Index]);

    public object? VisitArrayElement(BoundArrayElement expr) => CopyIfStruct(ElementLocation(expr).Get());

    public object? VisitArrayLength(BoundArrayLength expr) => Evaluate(expr.Array) switch
    {
        ArrayValue a => a.Items.Length,
        _ => throw new NullReferenceException("Object reference not set to an instance of an object."),
    };

    public object? VisitArrayCreation(BoundArrayCreation expr) =>
        new ArrayValue(expr.ArrayType, (int)Evaluate(expr.Length)!);

    public object? VisitArrayLiteral(BoundArrayLiteral expr) => new ArrayValue(expr.ArrayType, EvaluateAll(expr.Elements));

    public object? VisitAssignment(BoundAssignment expr)
    {
        var location = EvaluateLocation(expr.Target);
        var value = Evaluate(expr.Value);
        location.Set(value);
        return CopyIfStruct(value);
    }

    public object? VisitCompoundAssignment(BoundCompoundAssignment expr)
    {
        var location = EvaluateLocation(expr.Target);
        var current = location.Get();
        var value = Evaluate(expr.Value);
        var result = Operators.Binary(expr.Operator, current, value);
        location.Set(result);
        return result;
    }

    public object? VisitIncrement(BoundIncrement expr)
    {
        var location = EvaluateLocation(expr.Target);
        var old = location.Get();
        // Each arm is boxed explicitly: otherwise C# would give the switch the natural type double.
        object updated = (old, expr.IsIncrement) switch
        {
            (int i, true) => (object)unchecked(i + 1),
            (int i, false) => (object)unchecked(i - 1),
            (long l, true) => (object)unchecked(l + 1),
            (long l, false) => (object)unchecked(l - 1),
            (double d, true) => (object)(d + 1),
            (double d, false) => (object)(d - 1),
            _ => throw new InvalidOperationException(),
        };
        location.Set(updated);
        return expr.IsPrefix ? updated : old;
    }

    // =================================================================================
    // Other expressions
    // =================================================================================

    public object? VisitLiteral(BoundLiteral expr) => expr.Value;

    public object? VisitUnary(BoundUnary expr) => Operators.Unary(expr.Operator, Evaluate(expr.Operand));

    public object? VisitBinary(BoundBinary expr) =>
        Operators.Binary(expr.Operator, Evaluate(expr.Left), Evaluate(expr.Right));

    public object? VisitLogical(BoundLogical expr)
    {
        bool left = (bool)Evaluate(expr.Left)!;
        if (expr.IsAnd ? !left : left) return left;
        return (bool)Evaluate(expr.Right)!;
    }

    public object? VisitConditional(BoundConditional expr) =>
        (bool)Evaluate(expr.Condition)! ? Evaluate(expr.Then) : Evaluate(expr.Else);

    public object? VisitConversion(BoundConversion expr)
    {
        var value = Evaluate(expr.Operand);
        switch (expr.Kind)
        {
            case ConversionKind.Numeric:
                return Operators.ConvertNumeric(value!, expr.Type);
            case ConversionKind.Upcast:
                return value;
            case ConversionKind.Downcast:
                if (value is ClassInstance instance && !IsInstanceOf(instance, (NamedTypeSymbol)expr.Type))
                {
                    throw new InvalidCastException(
                        $"Unable to cast object of type '{instance.Type.Name}' to type '{expr.Type.Name}'.");
                }
                return value;
            default:
                throw new InvalidOperationException();
        }
    }

    public object? VisitTypeTest(BoundTypeTest expr) =>
        Evaluate(expr.Operand) is ClassInstance instance && IsInstanceOf(instance, expr.TargetType);

    private static bool IsInstanceOf(ClassInstance instance, NamedTypeSymbol type) =>
        instance.Type == type || instance.Type.IsSubclassOf(type);

    public object? VisitError(BoundError expr) =>
        throw new InvalidOperationException("Cannot run a program with type errors.");

    // =================================================================================
    // Statements
    // =================================================================================

    private Completion Execute(BoundStmt stmt)
    {
        _line = stmt.Line;
        return stmt.Accept(this);
    }

    public Completion VisitBlock(BoundBlock stmt)
    {
        foreach (var s in stmt.Statements)
        {
            var completion = Execute(s);
            if (completion.Kind != CompletionKind.Normal) return completion;
        }
        return Completion.Normal;
    }

    public Completion VisitExpressionStatement(BoundExpressionStatement stmt)
    {
        Evaluate(stmt.Expression);
        return Completion.Normal;
    }

    public Completion VisitBaseConstructorCall(BoundBaseConstructorCall stmt)
    {
        // System.Object's constructor does nothing. Arguments are evaluated in the derived constructor's frame.
        if (stmt.Constructor.IsObjectConstructor) return Completion.Normal;

        var arguments = EvaluateAll(stmt.Arguments);
        Invoke(stmt.Constructor, _frame.This, arguments);
        return Completion.Normal;
    }

    public Completion VisitVariableDeclaration(BoundVariableDeclaration stmt)
    {
        _frame.Locals[stmt.Local.Index] = stmt.Initializer == null
            ? Values.Default(stmt.Local.Type)
            : Evaluate(stmt.Initializer);
        return Completion.Normal;
    }

    public Completion VisitIf(BoundIf stmt)
    {
        if ((bool)Evaluate(stmt.Condition)!) return Execute(stmt.Then);
        return stmt.Else != null ? Execute(stmt.Else) : Completion.Normal;
    }

    /// <summary>
    /// Interprets how a loop body finished. Returns null to keep looping, or the completion
    /// the loop itself should finish with.
    /// </summary>
    private static Completion? LoopBodyResult(Completion completion, BoundLoop loop)
    {
        switch (completion.Kind)
        {
            case CompletionKind.Normal:
                return null;
            case CompletionKind.Continue when completion.Label == loop.ContinueLabel:
                return null;
            case CompletionKind.Break when completion.Label == loop.BreakLabel:
                return Completion.Normal;
            default:
                return completion;
        }
    }

    public Completion VisitWhile(BoundWhile stmt)
    {
        while (true)
        {
            _line = stmt.Line;
            if (!(bool)Evaluate(stmt.Condition)!) return Completion.Normal;
            if (LoopBodyResult(Execute(stmt.Body), stmt) is { } done) return done;
        }
    }

    public Completion VisitDoWhile(BoundDoWhile stmt)
    {
        while (true)
        {
            if (LoopBodyResult(Execute(stmt.Body), stmt) is { } done) return done;
            _line = stmt.Line;
            if (!(bool)Evaluate(stmt.Condition)!) return Completion.Normal;
        }
    }

    public Completion VisitFor(BoundFor stmt)
    {
        if (stmt.Initializer != null) Execute(stmt.Initializer);
        while (true)
        {
            _line = stmt.Line;
            if (stmt.Condition != null && !(bool)Evaluate(stmt.Condition)!) return Completion.Normal;
            if (LoopBodyResult(Execute(stmt.Body), stmt) is { } done) return done;
            _line = stmt.Line;
            if (stmt.Increment != null) Evaluate(stmt.Increment);
        }
    }

    public Completion VisitBreak(BoundBreak stmt) => new(CompletionKind.Break, stmt.Target);

    public Completion VisitContinue(BoundContinue stmt) => new(CompletionKind.Continue, stmt.Target);

    public Completion VisitReturn(BoundReturn stmt)
    {
        _returnValue = stmt.Value == null ? null : Evaluate(stmt.Value);
        return new Completion(CompletionKind.Return);
    }

    public Completion VisitSwitch(BoundSwitch stmt)
    {
        var value = Evaluate(stmt.Subject);

        BoundSwitchSection? match = null;
        foreach (var section in stmt.Sections)
        {
            if (value != null && section.Values.Any(v => v.Equals(value)))
            {
                match = section;
                break;
            }
        }
        match ??= stmt.Sections.FirstOrDefault(s => s.IsDefault);
        if (match == null) return Completion.Normal;

        var completion = Execute(match.Body);
        if (completion.Kind == CompletionKind.Break && completion.Label == stmt.BreakLabel) return Completion.Normal;
        return completion;
    }
}
