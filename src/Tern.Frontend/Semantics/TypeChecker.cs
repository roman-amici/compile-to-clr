using Tern.Syntax;

namespace Tern.Semantics;

/// <summary>
/// Resolves names, checks types and lowers the syntax tree into the bound tree.
/// This plays the role of the book's <c>Resolver</c>, plus static typing.
/// </summary>
/// <remarks>
/// Checking happens in phases so that declarations can be used before they appear in the file:
/// <list type="number">
/// <item>collect every class, struct, function and global name;</item>
/// <item>resolve base classes and order types base-first;</item>
/// <item>declare fields, methods and constructors (checking overrides);</item>
/// <item>declare function signatures;</item>
/// <item>bind global initializers, in order;</item>
/// <item>bind every function, method and constructor body.</item>
/// </list>
/// </remarks>
public sealed partial class TypeChecker : Expr.IVisitor<BoundExpr>, Stmt.IVisitor<BoundStmt>
{
    private readonly DiagnosticBag _diagnostics;

    private readonly Dictionary<string, NamedTypeSymbol> _types = new();
    private readonly Dictionary<string, FunctionSymbol> _functions = new();
    private readonly Dictionary<string, GlobalSymbol> _globals = new();
    private readonly HashSet<string> _globalNames = new();   // every top-level name, declared or not yet bound

    // State for the body currently being checked.
    private FunctionLikeSymbol? _function;
    private NamedTypeSymbol? _currentType;
    private readonly List<Dictionary<string, VariableSymbol?>> _scopes = new();
    private readonly List<JumpTarget> _jumpTargets = new();
    private bool _inBaseConstructorArguments;
    private int _labelCounter;

    private sealed record JumpTarget(BoundLabel Break, BoundLabel? Continue);

    private TypeChecker(DiagnosticBag diagnostics) => _diagnostics = diagnostics;

    public static BoundProgram Check(List<Stmt> declarations, DiagnosticBag diagnostics) =>
        new TypeChecker(diagnostics).CheckProgram(declarations);

    private BoundProgram CheckProgram(List<Stmt> declarations)
    {
        var classDecls = new List<Stmt.Class>();
        var functionDecls = new List<FunctionSymbol>();
        var globalDecls = new List<Stmt.Var>();

        // Phase 1: collect top-level names.
        foreach (var decl in declarations)
        {
            switch (decl)
            {
                case Stmt.Class c when DeclareGlobalName(c.Name):
                    _types[c.Name.Lexeme] = new NamedTypeSymbol(c);
                    classDecls.Add(c);
                    break;
                case Stmt.Function f when DeclareGlobalName(f.Name):
                    var function = new FunctionSymbol(f);
                    _functions[f.Name.Lexeme] = function;
                    functionDecls.Add(function);
                    break;
                case Stmt.Var v when DeclareGlobalName(v.Name):
                    globalDecls.Add(v);
                    break;
            }
        }

        // Phase 2: base classes, then order types so bases come first.
        foreach (var type in _types.Values) ResolveBaseType(type);
        var orderedTypes = OrderTypes();

        // Phase 3: members.
        foreach (var type in orderedTypes) DeclareMembers(type);
        foreach (var type in orderedTypes.Where(t => t.IsStruct)) CheckStructLayout(type);

        // Phase 4: function signatures.
        foreach (var function in functionDecls)
        {
            DeclareSignature(function, function.Declaration);
        }

        // Phase 5: globals, in declaration order.
        var globals = new List<BoundGlobalInitializer>();
        foreach (var decl in globalDecls)
        {
            globals.Add(BindGlobal(decl));
        }

        // Phase 6: bodies.
        foreach (var function in functionDecls)
        {
            BindBody(function, function.Declaration.Body, null, function.Declaration.Name);
        }
        foreach (var type in orderedTypes)
        {
            if (type.Constructor != null) BindConstructor(type, type.Constructor);
            foreach (var method in type.Methods)
            {
                BindBody(method, method.Declaration.Body, type, method.Declaration.Name);
            }
        }

        var main = CheckMain();
        return new BoundProgram(orderedTypes, functionDecls, globals, main);
    }

    // =================================================================================
    // Declarations
    // =================================================================================

    private bool DeclareGlobalName(Token name)
    {
        if (Builtins.Lookup(name.Lexeme) != null)
        {
            Error(name, $"'{name.Lexeme}' is the name of a built-in function.");
            return false;
        }
        if (!_globalNames.Add(name.Lexeme))
        {
            Error(name, $"'{name.Lexeme}' is already declared.");
            return false;
        }
        return true;
    }

    private void ResolveBaseType(NamedTypeSymbol type)
    {
        var baseToken = type.Declaration.BaseClass;
        if (baseToken == null || type.IsStruct) return;

        if (!_types.TryGetValue(baseToken.Lexeme, out var baseType))
        {
            Error(baseToken, $"Unknown base class '{baseToken.Lexeme}'.");
            return;
        }
        if (baseType.IsStruct)
        {
            Error(baseToken, $"Cannot inherit from struct '{baseType.Name}'.");
            return;
        }
        if (baseType == type)
        {
            Error(baseToken, "A class cannot inherit from itself.");
            return;
        }
        type.BaseType = baseType;
    }

    private List<NamedTypeSymbol> OrderTypes()
    {
        var ordered = new List<NamedTypeSymbol>();
        var state = new Dictionary<NamedTypeSymbol, bool>(); // false = visiting, true = done

        void Visit(NamedTypeSymbol type)
        {
            if (state.TryGetValue(type, out bool done))
            {
                if (!done)
                {
                    Error(type.Declaration.BaseClass!, $"Inheritance cycle involving '{type.Name}'.");
                    type.BaseType = null;
                }
                return;
            }

            state[type] = false;
            if (type.BaseType != null) Visit(type.BaseType);
            state[type] = true;
            ordered.Add(type);
        }

        foreach (var type in _types.Values) Visit(type);
        return ordered;
    }

    private void DeclareMembers(NamedTypeSymbol type)
    {
        var decl = type.Declaration;
        int fieldIndex = type.BaseType?.FieldCount ?? 0;
        var memberNames = new HashSet<string>();

        foreach (var fieldDecl in decl.Fields)
        {
            var name = fieldDecl.Name;
            var fieldType = ResolveType(fieldDecl.Type!);
            if (fieldType == TypeSymbol.Void)
            {
                Error(fieldDecl.Type!.Name, "A field cannot have type void.");
                fieldType = TypeSymbol.Error;
            }

            if (!memberNames.Add(name.Lexeme))
            {
                Error(name, $"'{type.Name}' already has a member named '{name.Lexeme}'.");
                continue;
            }
            if (type.BaseType?.LookupField(name.Lexeme) is { } inheritedField)
            {
                Error(name, $"Field '{name.Lexeme}' is already declared in base class '{inheritedField.DeclaringType.Name}'.");
                continue;
            }
            if (type.BaseType?.LookupMethod(name.Lexeme) is { } inheritedMethod)
            {
                Error(name, $"'{name.Lexeme}' is already declared as a method in base class '{inheritedMethod.DeclaringType.Name}'.");
                continue;
            }

            type.Fields.Add(new FieldSymbol(name.Lexeme, fieldType, type, fieldIndex++));
        }
        type.FieldCount = fieldIndex;

        foreach (var methodDecl in decl.Methods)
        {
            var name = methodDecl.Name;
            var method = new MethodSymbol(methodDecl, type);
            DeclareSignature(method, methodDecl);

            if (name.Lexeme == "init")
            {
                Error(name, "'init' is reserved for constructors; declare it without 'fun'.");
                continue;
            }
            if (!memberNames.Add(name.Lexeme))
            {
                Error(name, $"'{type.Name}' already has a member named '{name.Lexeme}'.");
                continue;
            }
            if (type.BaseType?.LookupField(name.Lexeme) is { } inheritedField)
            {
                Error(name, $"'{name.Lexeme}' is already declared as a field in base class '{inheritedField.DeclaringType.Name}'.");
                continue;
            }

            if (type.IsStruct && methodDecl.Modifier != Stmt.MethodModifier.None)
            {
                Error(name, "Struct methods cannot be 'virtual' or 'override'.");
            }

            var baseMethod = type.BaseType?.LookupMethod(name.Lexeme);
            switch (methodDecl.Modifier)
            {
                case Stmt.MethodModifier.Override:
                    method.IsOverride = true;
                    if (baseMethod == null)
                    {
                        Error(name, $"'{name.Lexeme}' is marked 'override' but there is no base class method to override.");
                    }
                    else if (!baseMethod.IsDispatchedVirtually)
                    {
                        Error(name, $"Cannot override '{baseMethod.DeclaringType.Name}.{name.Lexeme}' because it is not virtual.");
                    }
                    else if (!SameSignature(method, baseMethod))
                    {
                        Error(name, $"'{name.Lexeme}' must have the same parameter types and return type as the method it overrides.");
                    }
                    else
                    {
                        method.OverriddenMethod = baseMethod;
                    }
                    break;

                case Stmt.MethodModifier.Virtual:
                    method.IsVirtual = !type.IsStruct;
                    if (baseMethod != null) ReportHiddenMethod(name, baseMethod);
                    break;

                default:
                    if (baseMethod != null) ReportHiddenMethod(name, baseMethod);
                    break;
            }

            type.Methods.Add(method);
        }

        // Constructor.
        foreach (var extra in decl.Constructors.Skip(1))
        {
            Error(extra.Name, $"'{type.Name}' already has a constructor; a type can only declare one 'init'.");
        }

        if (decl.Constructors.Count > 0)
        {
            var ctorDecl = decl.Constructors[0];
            var ctor = new ConstructorSymbol(type, ctorDecl);
            DeclareSignature(ctor, ctorDecl);
            if (type.IsStruct && ctor.Parameters.Count == 0)
            {
                Error(ctorDecl.Name, "A struct constructor must have at least one parameter; T() always produces the zero value.");
            }
            type.Constructor = ctor;
        }
        else if (type.IsClass)
        {
            type.Constructor = new ConstructorSymbol(type, null);
        }
    }

    private void ReportHiddenMethod(Token name, MethodSymbol baseMethod)
    {
        Error(name, baseMethod.IsDispatchedVirtually
            ? $"Method '{name.Lexeme}' is already declared in base class '{baseMethod.DeclaringType.Name}'; use 'override' to override it."
            : $"Method '{name.Lexeme}' is already declared in base class '{baseMethod.DeclaringType.Name}' and is not virtual.");
    }

    private static bool SameSignature(FunctionLikeSymbol a, FunctionLikeSymbol b) =>
        a.ReturnType == b.ReturnType &&
        a.Parameters.Count == b.Parameters.Count &&
        a.Parameters.Zip(b.Parameters).All(p => p.First.Type == p.Second.Type);

    /// <summary>Reports a struct that contains itself by value (which would have infinite size).</summary>
    private void CheckStructLayout(NamedTypeSymbol root)
    {
        var visiting = new HashSet<NamedTypeSymbol>();

        bool Contains(NamedTypeSymbol type)
        {
            if (!visiting.Add(type)) return false;
            foreach (var field in type.Fields)
            {
                if (field.Type is NamedTypeSymbol { IsStruct: true } fieldType &&
                    (fieldType == root || Contains(fieldType)))
                {
                    return true;
                }
            }
            return false;
        }

        if (Contains(root))
        {
            Error(root.Declaration.Name, $"Struct '{root.Name}' contains itself by value through its fields.");
        }
    }

    private void DeclareSignature(FunctionLikeSymbol function, Stmt.Function decl)
    {
        var names = new HashSet<string>();
        foreach (var param in decl.Parameters)
        {
            var type = ResolveType(param.Type);
            if (type == TypeSymbol.Void)
            {
                Error(param.Type.Name, "A parameter cannot have type void.");
                type = TypeSymbol.Error;
            }
            if (!names.Add(param.Name.Lexeme))
            {
                Error(param.Name, $"Duplicate parameter name '{param.Name.Lexeme}'.");
            }
            function.Parameters.Add(new ParameterSymbol(param.Name.Lexeme, type, function.Parameters.Count));
        }

        function.ReturnType = decl.ReturnType == null ? TypeSymbol.Void : ResolveType(decl.ReturnType);
    }

    private BoundGlobalInitializer BindGlobal(Stmt.Var decl)
    {
        _function = null;
        _currentType = null;

        BoundExpr? initializer = decl.Initializer == null ? null : Bind(decl.Initializer);
        TypeSymbol type = DeclaredVariableType(decl, ref initializer);

        var global = new GlobalSymbol(decl.Name.Lexeme, type, _globals.Count);
        _globals[global.Name] = global;
        return new BoundGlobalInitializer(global, initializer);
    }

    /// <summary>Works out the type of a variable declaration and coerces its initializer.</summary>
    private TypeSymbol DeclaredVariableType(Stmt.Var decl, ref BoundExpr? initializer)
    {
        if (decl.Type != null)
        {
            var type = ResolveType(decl.Type);
            if (type == TypeSymbol.Void)
            {
                Error(decl.Type.Name, "A variable cannot have type void.");
                return TypeSymbol.Error;
            }
            if (initializer != null) initializer = Coerce(initializer, type, decl.Name);
            return type;
        }

        if (initializer == null) return TypeSymbol.Error; // the parser already reported this

        if (initializer.Type == TypeSymbol.Null)
        {
            Error(decl.Name, "Cannot infer a type from 'nil'; add a type annotation.");
            return TypeSymbol.Error;
        }
        if (initializer.Type == TypeSymbol.Void)
        {
            Error(decl.Name, "Cannot initialize a variable with a void expression.");
            return TypeSymbol.Error;
        }
        return initializer.Type;
    }

    private FunctionSymbol? CheckMain()
    {
        if (!_functions.TryGetValue("main", out var main))
        {
            if (!_diagnostics.HasErrors) _diagnostics.Report(1, 1, "Program must define 'fun main(): void'.");
            return null;
        }
        if (main.Parameters.Count != 0 || main.ReturnType != TypeSymbol.Void)
        {
            Error(main.Declaration.Name, "'main' must take no parameters and return void.");
        }
        return main;
    }

    // =================================================================================
    // Bodies
    // =================================================================================

    private void BeginBody(FunctionLikeSymbol function, NamedTypeSymbol? type)
    {
        _function = function;
        _currentType = type;
        _scopes.Clear();
        _jumpTargets.Clear();

        var parameters = new Dictionary<string, VariableSymbol?>();
        foreach (var p in function.Parameters) parameters.TryAdd(p.Name, p);
        _scopes.Add(parameters);
    }

    private void EndBody()
    {
        _function = null;
        _currentType = null;
        _scopes.Clear();
    }

    private void BindBody(FunctionLikeSymbol function, List<Stmt> body, NamedTypeSymbol? type, Token name)
    {
        BeginBody(function, type);
        var block = BindStatements(body, body.Count > 0 ? StmtLine(body[0]) : name.Line);
        function.Body = block;

        if (function.ReturnType != TypeSymbol.Void && !function.ReturnType.IsError && !ControlFlow.AlwaysReturns(block))
        {
            Error(name, $"Not all code paths in '{function.Name}' return a value.");
        }
        EndBody();
    }

    private void BindConstructor(NamedTypeSymbol type, ConstructorSymbol ctor)
    {
        BeginBody(ctor, type);

        var body = ctor.Declaration?.Body ?? new List<Stmt>();
        var errorToken = ctor.Declaration?.Name ?? type.Declaration.Name;
        int skip = 0;

        // Class constructors always chain to a base constructor, System.Object's if there is no base
        // class. Struct constructors have none.
        var baseCtor = type.IsClass ? type.BaseType?.Constructor ?? ConstructorSymbol.Object : null;
        ctor.BaseConstructor = baseCtor;
        var baseArguments = new List<BoundExpr>();
        int baseCallLine = errorToken.Line;

        if (body.Count > 0 &&
            body[0] is Stmt.Expression { Expr: Expr.Call { Callee: Expr.Super { Method.Lexeme: "init" } } superCall })
        {
            skip = 1;
            var superToken = ((Expr.Super)superCall.Callee).Keyword;
            baseCallLine = superToken.Line;
            if (type.BaseType != null && baseCtor != null)
            {
                _inBaseConstructorArguments = true;
                baseArguments = BindArguments(superCall.Paren, baseCtor.Parameters.Select(p => p.Type).ToList(),
                    superCall.Arguments, $"'{type.BaseType.Name}' constructor");
                _inBaseConstructorArguments = false;
            }
            else
            {
                Error(superToken, $"'{type.Name}' has no base class, so it cannot call 'super.init'.");
            }
        }
        else if (type.BaseType != null && baseCtor is { Parameters.Count: > 0 })
        {
            Error(errorToken,
                $"The constructor of base class '{type.BaseType.Name}' takes arguments; call 'super.init(...)' as the first statement of 'init'.");
        }

        var block = BindStatements(body.Skip(skip).ToList(), errorToken.Line);
        if (baseCtor != null)
        {
            block.Statements.Insert(0, new BoundBaseConstructorCall(baseCallLine, baseCtor, baseArguments));
        }
        ctor.Body = block;
        EndBody();
    }

    private BoundBlock BindStatements(List<Stmt> statements, int line)
    {
        var bound = new List<BoundStmt>();
        foreach (var stmt in statements) bound.Add(BindStatement(stmt));
        return new BoundBlock(line, bound);
    }

    // =================================================================================
    // Scopes and lookup
    // =================================================================================

    private void BeginScope() => _scopes.Add(new Dictionary<string, VariableSymbol?>());
    private void EndScope() => _scopes.RemoveAt(_scopes.Count - 1);

    private LocalSymbol DeclareLocal(Token name, TypeSymbol type)
    {
        var local = new LocalSymbol(name.Lexeme, type, _function!.Locals.Count);
        _function.Locals.Add(local);
        _scopes[^1][name.Lexeme] = local;
        return local;
    }

    /// <summary>What an unqualified name refers to.</summary>
    private abstract record NameLookup
    {
        public sealed record Variable(VariableSymbol Symbol) : NameLookup;
        public sealed record UninitializedLocal : NameLookup;
        public sealed record Field(FieldSymbol Symbol) : NameLookup;
        public sealed record Method(MethodSymbol Symbol) : NameLookup;
        public sealed record Function(FunctionSymbol Symbol) : NameLookup;
        public sealed record Type(NamedTypeSymbol Symbol) : NameLookup;
        public sealed record Builtin(BuiltinFunction Symbol) : NameLookup;
        public sealed record GlobalNotYetDeclared : NameLookup;
        public sealed record NotFound : NameLookup;
    }

    private NameLookup LookupName(string name)
    {
        for (int i = _scopes.Count - 1; i >= 0; i--)
        {
            if (_scopes[i].TryGetValue(name, out var symbol))
            {
                return symbol == null ? new NameLookup.UninitializedLocal() : new NameLookup.Variable(symbol);
            }
        }

        if (_currentType != null)
        {
            if (_currentType.LookupField(name) is { } field) return new NameLookup.Field(field);
            if (_currentType.LookupMethod(name) is { } method) return new NameLookup.Method(method);
        }

        if (_globals.TryGetValue(name, out var global)) return new NameLookup.Variable(global);
        if (_functions.TryGetValue(name, out var function)) return new NameLookup.Function(function);
        if (_types.TryGetValue(name, out var type)) return new NameLookup.Type(type);
        if (Builtins.Lookup(name) is { } builtin) return new NameLookup.Builtin(builtin);
        if (_globalNames.Contains(name)) return new NameLookup.GlobalNotYetDeclared();
        return new NameLookup.NotFound();
    }

    // =================================================================================
    // Types
    // =================================================================================

    private TypeSymbol ResolveType(TypeSyntax syntax)
    {
        TypeSymbol type = syntax.Name.Type switch
        {
            TokenType.Int => TypeSymbol.Int,
            TokenType.Long => TypeSymbol.Long,
            TokenType.Double => TypeSymbol.Double,
            TokenType.Bool => TypeSymbol.Bool,
            TokenType.Char => TypeSymbol.Char,
            TokenType.String => TypeSymbol.String,
            TokenType.Void => TypeSymbol.Void,
            _ => _types.TryGetValue(syntax.Name.Lexeme, out var named) ? named : TypeSymbol.Error,
        };

        if (type.IsError)
        {
            Error(syntax.Name, $"Unknown type '{syntax.Name.Lexeme}'.");
            return type;
        }

        if (syntax.ArrayRank > 0 && type == TypeSymbol.Void)
        {
            Error(syntax.Name, "Cannot have an array of void.");
            return TypeSymbol.Error;
        }

        for (int i = 0; i < syntax.ArrayRank; i++) type = ArrayTypeSymbol.Get(type);
        return type;
    }

    /// <summary>
    /// Implicit conversions: identity, nil to any reference type, class to base class, and
    /// any reference type to <c>object</c> (only reachable through built-in parameters).
    /// </summary>
    private static bool IsImplicitlyConvertible(TypeSymbol from, TypeSymbol to)
    {
        if (from == to) return true;
        if (from == TypeSymbol.Null) return to.IsReferenceType;
        if (to == TypeSymbol.Object) return from.IsReferenceType;
        return from is NamedTypeSymbol { IsClass: true } fromClass &&
               to is NamedTypeSymbol { IsClass: true } toClass &&
               fromClass.IsSubclassOf(toClass);
    }

    /// <summary>
    /// Converts an expression to <paramref name="target"/> if that is allowed implicitly, re-typing
    /// int literals as long/double literals where needed. Returns null if not convertible.
    /// </summary>
    private static BoundExpr? TryCoerce(BoundExpr expr, TypeSymbol target)
    {
        if (expr.Type.IsError || target.IsError) return expr;
        if (expr.Type == TypeSymbol.Void) return null;
        if (IsImplicitlyConvertible(expr.Type, target)) return expr;

        if (expr is BoundLiteral { Value: int i })
        {
            if (target == TypeSymbol.Long) return new BoundLiteral(expr.Line, (long)i, TypeSymbol.Long);
            if (target == TypeSymbol.Double) return new BoundLiteral(expr.Line, (double)i, TypeSymbol.Double);
        }

        return null;
    }

    private BoundExpr Coerce(BoundExpr expr, TypeSymbol target, Token errorToken)
    {
        var result = TryCoerce(expr, target);
        if (result != null) return result;

        Error(errorToken, expr.Type == TypeSymbol.Void
            ? "A void expression has no value."
            : $"Cannot convert from '{expr.Type}' to '{target}'.");
        return new BoundError(expr.Line);
    }

    private BoundExpr CoerceToBool(BoundExpr expr, Token errorToken)
    {
        if (expr.Type == TypeSymbol.Bool || expr.Type.IsError) return expr;
        Error(errorToken, $"Condition must be of type 'bool', not '{expr.Type}'.");
        return new BoundError(expr.Line);
    }

    // =================================================================================
    // Helpers
    // =================================================================================

    private void Error(Token token, string message) => _diagnostics.Report(token, message);

    private BoundLabel NewLabel(string name) => new($"{name}_{++_labelCounter}");

    private BoundExpr Bind(Expr expr) => expr.Accept(this);

    private BoundStmt BindStatement(Stmt stmt) => stmt.Accept(this);

    private static int StmtLine(Stmt stmt) => stmt switch
    {
        Stmt.Expression e => ExprToken(e.Expr).Line,
        Stmt.Var v => v.Name.Line,
        Stmt.Block b => b.Brace.Line,
        Stmt.If i => i.Keyword.Line,
        Stmt.While w => w.Keyword.Line,
        Stmt.DoWhile d => d.Keyword.Line,
        Stmt.For f => f.Keyword.Line,
        Stmt.Break b => b.Keyword.Line,
        Stmt.Continue c => c.Keyword.Line,
        Stmt.Return r => r.Keyword.Line,
        Stmt.Switch s => s.Keyword.Line,
        Stmt.Function f => f.Name.Line,
        Stmt.Class c => c.Name.Line,
        _ => 0,
    };

    /// <summary>A representative token for an expression, used to position error messages.</summary>
    private static Token ExprToken(Expr expr) => expr switch
    {
        Expr.Literal e => e.Token,
        Expr.Variable e => e.Name,
        Expr.Assign e => e.Operator,
        Expr.Binary e => e.Operator,
        Expr.Logical e => e.Operator,
        Expr.Unary e => e.Operator,
        Expr.Increment e => e.Operator,
        Expr.Call e => ExprToken(e.Callee),
        Expr.Get e => e.Name,
        Expr.Index e => e.Bracket,
        Expr.This e => e.Keyword,
        Expr.Super e => e.Keyword,
        Expr.Grouping e => ExprToken(e.Expression),
        Expr.Conditional e => e.Question,
        Expr.Cast e => e.Keyword,
        Expr.TypeTest e => e.Keyword,
        Expr.NewArray e => e.Keyword,
        Expr.ArrayLiteral e => e.Bracket,
        _ => throw new InvalidOperationException(),
    };
}
