using Tern.Syntax;

namespace Tern.Semantics;

public sealed partial class TypeChecker
{
    public BoundStmt VisitExpression(Stmt.Expression stmt)
    {
        var expr = Bind(stmt.Expr);
        return new BoundExpressionStatement(expr.Line, expr);
    }

    public BoundStmt VisitVar(Stmt.Var stmt)
    {
        var scope = _scopes[^1];
        if (scope.ContainsKey(stmt.Name.Lexeme))
        {
            Error(stmt.Name, $"A variable named '{stmt.Name.Lexeme}' is already declared in this scope.");
        }

        // Mark the name as "being declared" so the initializer can't read it.
        scope[stmt.Name.Lexeme] = null;

        BoundExpr? initializer = stmt.Initializer == null ? null : Bind(stmt.Initializer);
        var type = DeclaredVariableType(stmt, ref initializer);

        var local = DeclareLocal(stmt.Name, type);
        return new BoundVariableDeclaration(stmt.Name.Line, local, initializer);
    }

    public BoundStmt VisitBlock(Stmt.Block stmt)
    {
        BeginScope();
        var block = BindStatements(stmt.Statements, stmt.Brace.Line);
        EndScope();
        return block;
    }

    /// <summary>Binds the body of an if/while/for. A bare declaration there would be pointless, so it's an error.</summary>
    private BoundStmt BindEmbedded(Stmt stmt)
    {
        if (stmt is Stmt.Var v)
        {
            Error(v.Name, "A variable declaration cannot be the body of an 'if', 'else' or loop; wrap it in a block.");
        }
        BeginScope();
        var bound = BindStatement(stmt);
        EndScope();
        return bound;
    }

    public BoundStmt VisitIf(Stmt.If stmt)
    {
        var condition = CoerceToBool(Bind(stmt.Condition), stmt.Keyword);
        var then = BindEmbedded(stmt.ThenBranch);
        var elseStmt = stmt.ElseBranch == null ? null : BindEmbedded(stmt.ElseBranch);
        return new BoundIf(stmt.Keyword.Line, condition, then, elseStmt);
    }

    private BoundStmt BindLoopBody(Stmt body, BoundLabel breakLabel, BoundLabel continueLabel)
    {
        _jumpTargets.Add(new JumpTarget(breakLabel, continueLabel));
        var bound = BindEmbedded(body);
        _jumpTargets.RemoveAt(_jumpTargets.Count - 1);
        return bound;
    }

    public BoundStmt VisitWhile(Stmt.While stmt)
    {
        var condition = CoerceToBool(Bind(stmt.Condition), stmt.Keyword);
        var breakLabel = NewLabel("while_break");
        var continueLabel = NewLabel("while_continue");
        var body = BindLoopBody(stmt.Body, breakLabel, continueLabel);
        return new BoundWhile(stmt.Keyword.Line, condition, body, breakLabel, continueLabel);
    }

    public BoundStmt VisitDoWhile(Stmt.DoWhile stmt)
    {
        var breakLabel = NewLabel("do_break");
        var continueLabel = NewLabel("do_continue");
        var body = BindLoopBody(stmt.Body, breakLabel, continueLabel);
        var condition = CoerceToBool(Bind(stmt.Condition), stmt.Keyword);
        return new BoundDoWhile(stmt.Keyword.Line, body, condition, breakLabel, continueLabel);
    }

    public BoundStmt VisitFor(Stmt.For stmt)
    {
        BeginScope();
        var initializer = stmt.Initializer == null ? null : BindStatement(stmt.Initializer);
        var condition = stmt.Condition == null ? null : CoerceToBool(Bind(stmt.Condition), stmt.Keyword);
        var increment = stmt.Increment == null ? null : Bind(stmt.Increment);

        var breakLabel = NewLabel("for_break");
        var continueLabel = NewLabel("for_continue");
        var body = BindLoopBody(stmt.Body, breakLabel, continueLabel);
        EndScope();

        return new BoundFor(stmt.Keyword.Line, initializer, condition, increment, body, breakLabel, continueLabel);
    }

    public BoundStmt VisitBreak(Stmt.Break stmt)
    {
        if (_jumpTargets.Count == 0)
        {
            Error(stmt.Keyword, "'break' must be inside a loop or switch.");
            return new BoundBlock(stmt.Keyword.Line, []);
        }
        return new BoundBreak(stmt.Keyword.Line, _jumpTargets[^1].Break);
    }

    public BoundStmt VisitContinue(Stmt.Continue stmt)
    {
        for (int i = _jumpTargets.Count - 1; i >= 0; i--)
        {
            if (_jumpTargets[i].Continue is { } label) return new BoundContinue(stmt.Keyword.Line, label);
        }
        Error(stmt.Keyword, "'continue' must be inside a loop.");
        return new BoundBlock(stmt.Keyword.Line, []);
    }

    public BoundStmt VisitReturn(Stmt.Return stmt)
    {
        var function = _function!;
        var value = stmt.Value == null ? null : Bind(stmt.Value);

        if (function is ConstructorSymbol)
        {
            if (value != null) Error(stmt.Keyword, "Cannot return a value from a constructor.");
            return new BoundReturn(stmt.Keyword.Line, null);
        }

        if (function.ReturnType == TypeSymbol.Void)
        {
            if (value != null)
            {
                Error(stmt.Keyword, $"'{function.Name}' returns void, so 'return' cannot have a value.");
            }
            return new BoundReturn(stmt.Keyword.Line, null);
        }

        if (value == null)
        {
            Error(stmt.Keyword, $"'{function.Name}' must return a value of type '{function.ReturnType}'.");
            return new BoundReturn(stmt.Keyword.Line, new BoundError(stmt.Keyword.Line));
        }

        return new BoundReturn(stmt.Keyword.Line, Coerce(value, function.ReturnType, stmt.Keyword));
    }

    public BoundStmt VisitSwitch(Stmt.Switch stmt)
    {
        var subject = Bind(stmt.Subject);
        var type = subject.Type;
        if (!type.IsError && type != TypeSymbol.Int && type != TypeSymbol.Long && type != TypeSymbol.Char &&
            type != TypeSymbol.String)
        {
            Error(stmt.Keyword, $"Cannot switch on a value of type '{type}'; use int, long, char or string.");
            type = TypeSymbol.Error;
        }

        var breakLabel = NewLabel("switch_break");
        var seen = new HashSet<object>();
        bool hasDefault = false;
        var sections = new List<BoundSwitchSection>();

        foreach (var section in stmt.Sections)
        {
            if (section.IsDefault)
            {
                if (hasDefault) Error(section.Keyword, "A switch can only have one 'default' section.");
                hasDefault = true;
            }

            var values = new List<object>();
            foreach (var labelExpr in section.Labels)
            {
                var label = Bind(labelExpr);
                if (type.IsError || label.Type.IsError) continue;

                var token = ExprToken(labelExpr);
                if (label is not BoundLiteral { Value: not null })
                {
                    Error(token, "A case label must be a literal constant.");
                    continue;
                }

                var coerced = TryCoerce(label, type);
                if (coerced is not BoundLiteral { Value: { } value })
                {
                    Error(token, $"Case label of type '{label.Type}' does not match switch type '{type}'.");
                    continue;
                }

                if (!seen.Add(value))
                {
                    Error(token, $"Duplicate case label '{labelExpr switch { Expr.Literal l => l.Token.Lexeme, _ => value }}'.");
                    continue;
                }
                values.Add(value);
            }

            _jumpTargets.Add(new JumpTarget(breakLabel, null));
            BeginScope();
            var body = BindStatements(section.Body, section.Keyword.Line);
            EndScope();
            _jumpTargets.RemoveAt(_jumpTargets.Count - 1);

            sections.Add(new BoundSwitchSection(values, section.IsDefault, body));
        }

        return new BoundSwitch(stmt.Keyword.Line, subject, sections, breakLabel);
    }

    public BoundStmt VisitFunction(Stmt.Function stmt) =>
        throw new InvalidOperationException("Functions are only declared at the top level.");

    public BoundStmt VisitClass(Stmt.Class stmt) =>
        throw new InvalidOperationException("Classes are only declared at the top level.");
}

/// <summary>Control-flow facts computed over the bound tree.</summary>
public static class ControlFlow
{
    /// <summary>
    /// Conservatively decides whether a statement can never complete normally because every path
    /// through it returns (or loops forever). Used for the "not all code paths return a value" check.
    /// </summary>
    public static bool AlwaysReturns(BoundStmt stmt) => stmt switch
    {
        BoundReturn => true,
        BoundBlock b => b.Statements.Any(AlwaysReturns),
        BoundIf i => i.Else != null && AlwaysReturns(i.Then) && AlwaysReturns(i.Else),
        BoundWhile w => IsTrue(w.Condition) && !Breaks(w.Body, w.BreakLabel),
        BoundFor f => (f.Condition == null || IsTrue(f.Condition)) && !Breaks(f.Body, f.BreakLabel),
        BoundDoWhile d => (AlwaysReturns(d.Body) || IsTrue(d.Condition)) && !Breaks(d.Body, d.BreakLabel),
        BoundSwitch s => s.Sections.Any(sec => sec.IsDefault) &&
                         s.Sections.All(sec => AlwaysReturns(sec.Body) && !Breaks(sec.Body, s.BreakLabel)),
        _ => false,
    };

    private static bool IsTrue(BoundExpr expr) => expr is BoundLiteral { Value: true };

    /// <summary>True if <paramref name="stmt"/> contains a break that targets <paramref name="label"/>.</summary>
    private static bool Breaks(BoundStmt stmt, BoundLabel label) => stmt switch
    {
        BoundBreak b => b.Target == label,
        BoundBlock b => b.Statements.Any(s => Breaks(s, label)),
        BoundIf i => Breaks(i.Then, label) || (i.Else != null && Breaks(i.Else, label)),
        BoundWhile w => Breaks(w.Body, label),
        BoundFor f => Breaks(f.Body, label),
        BoundDoWhile d => Breaks(d.Body, label),
        BoundSwitch s => s.Sections.Any(sec => Breaks(sec.Body, label)),
        _ => false,
    };
}
