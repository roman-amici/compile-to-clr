using Tern.Syntax;

namespace Tern.Semantics;

public sealed partial class TypeChecker
{
    // =================================================================================
    // Literals and names
    // =================================================================================

    public BoundExpr VisitLiteral(Expr.Literal expr) => BindLiteral(expr.Token, negate: false);

    private BoundExpr BindLiteral(Token token, bool negate)
    {
        int line = token.Line;
        switch (token.Type)
        {
            case TokenType.True: return new BoundLiteral(line, true, TypeSymbol.Bool);
            case TokenType.False: return new BoundLiteral(line, false, TypeSymbol.Bool);
            case TokenType.Nil: return new BoundLiteral(line, null, TypeSymbol.Null);
            case TokenType.StringLiteral: return new BoundLiteral(line, (string)token.Literal!, TypeSymbol.String);
            case TokenType.CharLiteral: return new BoundLiteral(line, (char)token.Literal!, TypeSymbol.Char);

            case TokenType.DoubleLiteral:
                double d = (double)token.Literal!;
                return new BoundLiteral(line, negate ? -d : d, TypeSymbol.Double);

            case TokenType.IntLiteral:
            {
                ulong v = (ulong)token.Literal!;
                int value;
                if (token.IsHex && v <= uint.MaxValue) value = unchecked((int)(uint)v);
                else if (v <= int.MaxValue) value = (int)v;
                else if (negate && v == 1UL << 31) return new BoundLiteral(line, int.MinValue, TypeSymbol.Int);
                else
                {
                    Error(token, "Integer literal is too large for 'int'; add an 'L' suffix to make it a long.");
                    return new BoundError(line);
                }
                return new BoundLiteral(line, negate ? unchecked(-value) : value, TypeSymbol.Int);
            }

            case TokenType.LongLiteral:
            {
                ulong v = (ulong)token.Literal!;
                long value;
                if (token.IsHex || v <= long.MaxValue) value = unchecked((long)v);
                else if (negate && v == 1UL << 63) return new BoundLiteral(line, long.MinValue, TypeSymbol.Long);
                else
                {
                    Error(token, "Integer literal is too large for 'long'.");
                    return new BoundError(line);
                }
                return new BoundLiteral(line, negate ? unchecked(-value) : value, TypeSymbol.Long);
            }

            default:
                throw new InvalidOperationException($"Unexpected literal token {token.Type}.");
        }
    }

    public BoundExpr VisitVariable(Expr.Variable expr)
    {
        var name = expr.Name;
        switch (LookupName(name.Lexeme))
        {
            case NameLookup.Variable v:
                return new BoundVariable(name.Line, v.Symbol);
            case NameLookup.Field f:
                return new BoundFieldAccess(name.Line, ImplicitThis(name), f.Symbol);
            case NameLookup.UninitializedLocal:
                Error(name, $"Cannot read local variable '{name.Lexeme}' in its own initializer.");
                break;
            case NameLookup.Method:
                Error(name, $"Method '{name.Lexeme}' must be called; methods are not values.");
                break;
            case NameLookup.Function:
                Error(name, $"Function '{name.Lexeme}' must be called; functions are not values.");
                break;
            case NameLookup.Builtin:
                Error(name, $"Built-in function '{name.Lexeme}' must be called; functions are not values.");
                break;
            case NameLookup.Type:
                Error(name, $"'{name.Lexeme}' is a type, not a value.");
                break;
            case NameLookup.GlobalNotYetDeclared:
                Error(name, $"Global variable '{name.Lexeme}' is used before its declaration.");
                break;
            default:
                Error(name, $"Undefined variable '{name.Lexeme}'.");
                break;
        }
        return new BoundError(name.Line);
    }

    /// <summary>The receiver of an unqualified field or method reference inside a method.</summary>
    private BoundExpr ImplicitThis(Token at)
    {
        if (_inBaseConstructorArguments)
        {
            Error(at, "Cannot use 'this' or instance members in the arguments to 'super.init'.");
        }
        return new BoundThis(at.Line, _currentType!);
    }

    public BoundExpr VisitThis(Expr.This expr)
    {
        if (_currentType == null)
        {
            Error(expr.Keyword, "'this' can only be used inside methods and constructors.");
            return new BoundError(expr.Keyword.Line);
        }
        return ImplicitThis(expr.Keyword);
    }

    public BoundExpr VisitSuper(Expr.Super expr)
    {
        Error(expr.Keyword, "'super' can only be used to call a base class method, as in 'super.method(...)'.");
        return new BoundError(expr.Keyword.Line);
    }

    public BoundExpr VisitGrouping(Expr.Grouping expr) => Bind(expr.Expression);

    // =================================================================================
    // Operators
    // =================================================================================

    public BoundExpr VisitUnary(Expr.Unary expr)
    {
        var op = expr.Operator;

        // Fold "-literal" so that int.MinValue and long.MinValue can be written.
        if (op.Type == TokenType.Minus && expr.Operand is Expr.Literal
            {
                Token.Type: TokenType.IntLiteral or TokenType.LongLiteral or TokenType.DoubleLiteral
            } literal)
        {
            return BindLiteral(literal.Token, negate: true);
        }

        var operand = Bind(expr.Operand);
        if (operand.Type.IsError) return operand;
        var type = operand.Type;

        switch (op.Type)
        {
            case TokenType.Minus when type.IsNumeric:
                return new BoundUnary(op.Line, UnaryOperatorKind.Negate, operand);
            case TokenType.Bang when type == TypeSymbol.Bool:
                return new BoundUnary(op.Line, UnaryOperatorKind.LogicalNot, operand);
            case TokenType.Tilde when type.IsIntegral:
                return new BoundUnary(op.Line, UnaryOperatorKind.BitwiseNot, operand);
        }

        Error(op, $"Operator '{op.Lexeme}' cannot be applied to type '{type}'.");
        return new BoundError(op.Line);
    }

    public BoundExpr VisitBinary(Expr.Binary expr)
    {
        var left = Bind(expr.Left);
        var right = Bind(expr.Right);
        return BindBinaryOperator(expr.Operator, left, right);
    }

    private BoundExpr BindBinaryOperator(Token op, BoundExpr left, BoundExpr right)
    {
        if (left.Type.IsError || right.Type.IsError) return new BoundError(op.Line);

        int line = op.Line;
        switch (op.Type)
        {
            case TokenType.Plus when left.Type == TypeSymbol.String || right.Type == TypeSymbol.String:
            {
                var l = ConvertToString(left, op);
                var r = l == null ? null : ConvertToString(right, op);
                if (l == null || r == null) return new BoundError(line); // already reported
                return new BoundBinary(line, l, BinaryOperatorKind.StringConcat, r, TypeSymbol.String);
            }

            case TokenType.Plus or TokenType.Minus or TokenType.Star or TokenType.Slash or TokenType.Percent:
                if (UnifyOperands(ref left, ref right) is { IsNumeric: true } arithmeticType)
                {
                    return new BoundBinary(line, left, ArithmeticKind(op.Type), right, arithmeticType);
                }
                break;

            case TokenType.Amp or TokenType.Pipe or TokenType.Caret:
                if (UnifyOperands(ref left, ref right) is { } bitwiseType &&
                    (bitwiseType.IsIntegral || bitwiseType == TypeSymbol.Bool))
                {
                    return new BoundBinary(line, left, BitwiseKind(op.Type), right, bitwiseType);
                }
                break;

            case TokenType.LessLess or TokenType.GreaterGreater or TokenType.GreaterGreaterGreater:
                if (left.Type.IsIntegral && right.Type == TypeSymbol.Int)
                {
                    return new BoundBinary(line, left, ShiftKind(op.Type), right, left.Type);
                }
                break;

            case TokenType.Less or TokenType.LessEqual or TokenType.Greater or TokenType.GreaterEqual:
                if (UnifyOperands(ref left, ref right) is { } compareType &&
                    (compareType.IsNumeric || compareType == TypeSymbol.Char))
                {
                    return new BoundBinary(line, left, ComparisonKind(op.Type), right, TypeSymbol.Bool);
                }
                break;

            case TokenType.EqualEqual or TokenType.BangEqual:
                return BindEquality(op, left, right);
        }

        Error(op, $"Operator '{op.Lexeme}' cannot be applied to operands of type '{left.Type}' and '{right.Type}'.");
        return new BoundError(line);
    }

    private BoundExpr BindEquality(Token op, BoundExpr left, BoundExpr right)
    {
        bool equal = op.Type == TokenType.EqualEqual;
        var lt = left.Type;
        var rt = right.Type;

        if ((lt == TypeSymbol.String || lt == TypeSymbol.Null) && (rt == TypeSymbol.String || rt == TypeSymbol.Null) &&
            (lt == TypeSymbol.String || rt == TypeSymbol.String))
        {
            return new BoundBinary(op.Line, left, equal ? BinaryOperatorKind.StringEqual : BinaryOperatorKind.StringNotEqual,
                right, TypeSymbol.Bool);
        }

        if (lt.IsReferenceType || lt == TypeSymbol.Null || rt.IsReferenceType || rt == TypeSymbol.Null)
        {
            if (IsImplicitlyConvertible(lt, rt) || IsImplicitlyConvertible(rt, lt))
            {
                return new BoundBinary(op.Line, left,
                    equal ? BinaryOperatorKind.ReferenceEqual : BinaryOperatorKind.ReferenceNotEqual, right, TypeSymbol.Bool);
            }
        }
        else if (lt is NamedTypeSymbol { IsStruct: true } || rt is NamedTypeSymbol { IsStruct: true })
        {
            Error(op, $"Operator '{op.Lexeme}' cannot be applied to structs; compare their fields instead.");
            return new BoundError(op.Line);
        }
        else if (UnifyOperands(ref left, ref right) is { } type &&
                 (type.IsNumeric || type == TypeSymbol.Bool || type == TypeSymbol.Char))
        {
            return new BoundBinary(op.Line, left, equal ? BinaryOperatorKind.Equal : BinaryOperatorKind.NotEqual,
                right, TypeSymbol.Bool);
        }

        Error(op, $"Operator '{op.Lexeme}' cannot be applied to operands of type '{lt}' and '{rt}'.");
        return new BoundError(op.Line);
    }

    /// <summary>
    /// Makes both operands the same type, re-typing an int literal to match a long/double on the
    /// other side. Returns the common type, or null if the operand types differ.
    /// </summary>
    private static TypeSymbol? UnifyOperands(ref BoundExpr left, ref BoundExpr right)
    {
        if (left.Type == right.Type) return left.Type;

        if (TryCoerce(right, left.Type) is BoundLiteral r && left.Type.IsNumeric)
        {
            right = r;
            return left.Type;
        }
        if (TryCoerce(left, right.Type) is BoundLiteral l && right.Type.IsNumeric)
        {
            left = l;
            return right.Type;
        }
        return null;
    }

    /// <summary>Wraps a non-string operand of string concatenation in a <c>Convert.ToString</c> call.</summary>
    private BoundExpr? ConvertToString(BoundExpr expr, Token op)
    {
        if (expr.Type == TypeSymbol.String) return expr;

        var argType = expr.Type.IsReferenceType || expr.Type == TypeSymbol.Null ? TypeSymbol.Object : expr.Type;
        var overload = Builtins.Lookup("toString")!.Overloads.FirstOrDefault(o => o.ParameterTypes[0] == argType);
        if (overload == null)
        {
            Error(op, $"Cannot concatenate a value of type '{expr.Type}' to a string.");
            return null;
        }
        return new BoundBuiltinCall(expr.Line, overload.Method, null, [expr], TypeSymbol.String);
    }

    private static BinaryOperatorKind ArithmeticKind(TokenType type) => type switch
    {
        TokenType.Plus or TokenType.PlusEqual => BinaryOperatorKind.Add,
        TokenType.Minus or TokenType.MinusEqual => BinaryOperatorKind.Subtract,
        TokenType.Star or TokenType.StarEqual => BinaryOperatorKind.Multiply,
        TokenType.Slash or TokenType.SlashEqual => BinaryOperatorKind.Divide,
        TokenType.Percent or TokenType.PercentEqual => BinaryOperatorKind.Remainder,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static BinaryOperatorKind BitwiseKind(TokenType type) => type switch
    {
        TokenType.Amp or TokenType.AmpEqual => BinaryOperatorKind.BitwiseAnd,
        TokenType.Pipe or TokenType.PipeEqual => BinaryOperatorKind.BitwiseOr,
        TokenType.Caret or TokenType.CaretEqual => BinaryOperatorKind.BitwiseXor,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static BinaryOperatorKind ShiftKind(TokenType type) => type switch
    {
        TokenType.LessLess or TokenType.LessLessEqual => BinaryOperatorKind.LeftShift,
        TokenType.GreaterGreater or TokenType.GreaterGreaterEqual => BinaryOperatorKind.RightShift,
        TokenType.GreaterGreaterGreater or TokenType.GreaterGreaterGreaterEqual => BinaryOperatorKind.UnsignedRightShift,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static BinaryOperatorKind ComparisonKind(TokenType type) => type switch
    {
        TokenType.Less => BinaryOperatorKind.Less,
        TokenType.LessEqual => BinaryOperatorKind.LessOrEqual,
        TokenType.Greater => BinaryOperatorKind.Greater,
        TokenType.GreaterEqual => BinaryOperatorKind.GreaterOrEqual,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public BoundExpr VisitLogical(Expr.Logical expr)
    {
        var left = Bind(expr.Left);
        var right = Bind(expr.Right);
        if (left.Type.IsError || right.Type.IsError) return new BoundError(expr.Operator.Line);

        if (left.Type != TypeSymbol.Bool || right.Type != TypeSymbol.Bool)
        {
            Error(expr.Operator,
                $"Operator '{expr.Operator.Lexeme}' cannot be applied to operands of type '{left.Type}' and '{right.Type}'.");
            return new BoundError(expr.Operator.Line);
        }
        return new BoundLogical(expr.Operator.Line, left, expr.Operator.Type == TokenType.AmpAmp, right);
    }

    public BoundExpr VisitConditional(Expr.Conditional expr)
    {
        var condition = CoerceToBool(Bind(expr.Condition), expr.Question);
        var then = Bind(expr.ThenBranch);
        var otherwise = Bind(expr.ElseBranch);
        if (then.Type.IsError || otherwise.Type.IsError) return new BoundError(expr.Question.Line);

        if (then.Type != TypeSymbol.Null && TryCoerce(otherwise, then.Type) is { } e)
        {
            return new BoundConditional(expr.Question.Line, condition, then, e, then.Type);
        }
        if (otherwise.Type != TypeSymbol.Null && TryCoerce(then, otherwise.Type) is { } t)
        {
            return new BoundConditional(expr.Question.Line, condition, t, otherwise, otherwise.Type);
        }

        Error(expr.Question, $"The branches of '?:' have incompatible types '{then.Type}' and '{otherwise.Type}'.");
        return new BoundError(expr.Question.Line);
    }

    // =================================================================================
    // Assignment
    // =================================================================================

    /// <summary>Binds an expression that is being assigned to, and checks it is assignable.</summary>
    private BoundExpr BindAssignmentTarget(Expr target, Token op)
    {
        var bound = Bind(target);
        switch (bound)
        {
            case BoundError:
                return bound;
            case BoundVariable:
            case BoundArrayElement:
                return bound;
            case BoundFieldAccess field:
                if (field.Receiver.Type is NamedTypeSymbol { IsStruct: true } && !BoundFacts.IsStorageLocation(field.Receiver))
                {
                    Error(op, "Cannot assign to a field of a temporary struct value; store it in a variable first.");
                    return new BoundError(op.Line);
                }
                return bound;
            case BoundArrayLength:
                Error(op, "An array's 'length' is read-only.");
                return new BoundError(op.Line);
            case BoundBuiltinCall when target is Expr.Index:
                Error(op, "Strings are immutable; cannot assign to a character of a string.");
                return new BoundError(op.Line);
            case BoundBuiltinCall:
                Error(op, "A string's 'length' is read-only.");
                return new BoundError(op.Line);
            default:
                Error(op, "Invalid assignment target.");
                return new BoundError(op.Line);
        }
    }

    public BoundExpr VisitAssign(Expr.Assign expr)
    {
        var op = expr.Operator;
        var target = BindAssignmentTarget(expr.Target, op);
        var value = Bind(expr.Value);
        if (target.Type.IsError || value.Type.IsError) return new BoundError(op.Line);

        if (op.Type == TokenType.Equal)
        {
            return new BoundAssignment(op.Line, target, Coerce(value, target.Type, op));
        }

        var targetType = target.Type;
        switch (op.Type)
        {
            case TokenType.PlusEqual when targetType == TypeSymbol.String:
                if (ConvertToString(value, op) is { } str)
                {
                    return new BoundCompoundAssignment(op.Line, target, BinaryOperatorKind.StringConcat, str);
                }
                return new BoundError(op.Line);

            case TokenType.PlusEqual or TokenType.MinusEqual or TokenType.StarEqual or TokenType.SlashEqual
                or TokenType.PercentEqual when targetType.IsNumeric:
                if (TryCoerce(value, targetType) is { } arith && arith.Type == targetType)
                {
                    return new BoundCompoundAssignment(op.Line, target, ArithmeticKind(op.Type), arith);
                }
                break;

            case TokenType.AmpEqual or TokenType.PipeEqual or TokenType.CaretEqual
                when targetType.IsIntegral || targetType == TypeSymbol.Bool:
                if (TryCoerce(value, targetType) is { } bits && bits.Type == targetType)
                {
                    return new BoundCompoundAssignment(op.Line, target, BitwiseKind(op.Type), bits);
                }
                break;

            case TokenType.LessLessEqual or TokenType.GreaterGreaterEqual or TokenType.GreaterGreaterGreaterEqual
                when targetType.IsIntegral && value.Type == TypeSymbol.Int:
                return new BoundCompoundAssignment(op.Line, target, ShiftKind(op.Type), value);
        }

        Error(op, $"Operator '{op.Lexeme}' cannot be applied to operands of type '{targetType}' and '{value.Type}'.");
        return new BoundError(op.Line);
    }

    public BoundExpr VisitIncrement(Expr.Increment expr)
    {
        var op = expr.Operator;
        if (expr.Target is not (Expr.Variable or Expr.Get or Expr.Index))
        {
            Error(op, $"The operand of '{op.Lexeme}' must be a variable, field or array element.");
            return new BoundError(op.Line);
        }

        var target = BindAssignmentTarget(expr.Target, op);
        if (target.Type.IsError) return target;

        if (!target.Type.IsNumeric)
        {
            Error(op, $"Operator '{op.Lexeme}' cannot be applied to type '{target.Type}'.");
            return new BoundError(op.Line);
        }
        return new BoundIncrement(op.Line, target, op.Type == TokenType.PlusPlus, expr.IsPrefix);
    }

    // =================================================================================
    // Type operators
    // =================================================================================

    public BoundExpr VisitCast(Expr.Cast expr)
    {
        var operand = Bind(expr.Expression);
        var target = ResolveType(expr.Type);
        if (operand.Type.IsError || target.IsError) return new BoundError(expr.Keyword.Line);

        var from = operand.Type;
        int line = expr.Keyword.Line;

        if (from == target) return operand;

        bool IsNumericLike(TypeSymbol t) => t.IsNumeric || t == TypeSymbol.Char;
        if (IsNumericLike(from) && IsNumericLike(target))
        {
            return new BoundConversion(line, operand, target, ConversionKind.Numeric);
        }

        if (IsImplicitlyConvertible(from, target))
        {
            return new BoundConversion(line, operand, target, ConversionKind.Upcast);
        }

        if (from is NamedTypeSymbol { IsClass: true } fromClass && target is NamedTypeSymbol { IsClass: true } toClass &&
            toClass.IsSubclassOf(fromClass))
        {
            return new BoundConversion(line, operand, target, ConversionKind.Downcast);
        }

        Error(expr.Keyword, $"Cannot convert type '{from}' to '{target}'.");
        return new BoundError(line);
    }

    public BoundExpr VisitTypeTest(Expr.TypeTest expr)
    {
        var operand = Bind(expr.Expression);
        var target = ResolveType(expr.Type);
        if (operand.Type.IsError || target.IsError) return new BoundError(expr.Keyword.Line);

        if (operand.Type is not NamedTypeSymbol { IsClass: true } fromClass)
        {
            Error(expr.Keyword, $"'is' requires a class instance, not a value of type '{operand.Type}'.");
            return new BoundError(expr.Keyword.Line);
        }
        if (target is not NamedTypeSymbol { IsClass: true } toClass)
        {
            Error(expr.Keyword, "'is' can only test for a class type.");
            return new BoundError(expr.Keyword.Line);
        }
        if (toClass != fromClass && !toClass.IsSubclassOf(fromClass) && !fromClass.IsSubclassOf(toClass))
        {
            Error(expr.Keyword, $"A '{fromClass}' can never be a '{toClass}'.");
            return new BoundError(expr.Keyword.Line);
        }
        return new BoundTypeTest(expr.Keyword.Line, operand, toClass);
    }

    // =================================================================================
    // Members, indexing and arrays
    // =================================================================================

    public BoundExpr VisitGet(Expr.Get expr)
    {
        var receiver = Bind(expr.Object);
        var name = expr.Name;
        if (receiver.Type.IsError) return receiver;

        switch (receiver.Type)
        {
            case ArrayTypeSymbol when name.Lexeme == "length":
                return new BoundArrayLength(name.Line, receiver);

            case var t when t == TypeSymbol.String && name.Lexeme == "length":
                return new BoundBuiltinCall(name.Line, Builtins.StringLength, receiver, [], TypeSymbol.Int);

            case NamedTypeSymbol type:
                if (type.LookupField(name.Lexeme) is { } field) return new BoundFieldAccess(name.Line, receiver, field);
                if (type.LookupMethod(name.Lexeme) != null)
                {
                    Error(name, $"Method '{name.Lexeme}' must be called; methods are not values.");
                    return new BoundError(name.Line);
                }
                Error(name, $"'{type.Name}' has no field named '{name.Lexeme}'.");
                return new BoundError(name.Line);

            case var t when t == TypeSymbol.Null:
                Error(name, "Cannot access a member of 'nil'.");
                return new BoundError(name.Line);

            default:
                Error(name, $"Type '{receiver.Type}' has no member named '{name.Lexeme}'.");
                return new BoundError(name.Line);
        }
    }

    public BoundExpr VisitIndex(Expr.Index expr)
    {
        var receiver = Bind(expr.Object);
        var index = Bind(expr.IndexExpr);
        int line = expr.Bracket.Line;
        if (receiver.Type.IsError) return receiver;

        if (!index.Type.IsError && index.Type != TypeSymbol.Int)
        {
            Error(expr.Bracket, $"An index must be of type 'int', not '{index.Type}'.");
            index = new BoundError(line);
        }

        if (receiver.Type is ArrayTypeSymbol) return new BoundArrayElement(line, receiver, index);
        if (receiver.Type == TypeSymbol.String)
        {
            return new BoundBuiltinCall(line, Builtins.StringChars, receiver, [index], TypeSymbol.Char);
        }

        Error(expr.Bracket, $"Cannot index a value of type '{receiver.Type}'.");
        return new BoundError(line);
    }

    public BoundExpr VisitNewArray(Expr.NewArray expr)
    {
        var elementType = ResolveType(expr.ElementType);
        var length = Bind(expr.Length);
        if (!length.Type.IsError && length.Type != TypeSymbol.Int)
        {
            Error(expr.Keyword, $"An array length must be of type 'int', not '{length.Type}'.");
        }
        if (elementType.IsError) return new BoundError(expr.Keyword.Line);
        if (elementType == TypeSymbol.Void)
        {
            Error(expr.ElementType.Name, "Cannot have an array of void.");
            return new BoundError(expr.Keyword.Line);
        }
        return new BoundArrayCreation(expr.Keyword.Line, ArrayTypeSymbol.Get(elementType), length);
    }

    public BoundExpr VisitArrayLiteral(Expr.ArrayLiteral expr)
    {
        int line = expr.Bracket.Line;
        if (expr.Elements.Count == 0)
        {
            Error(expr.Bracket, "Cannot infer the type of an empty array literal; use 'new T[0]'.");
            return new BoundError(line);
        }

        var elements = expr.Elements.Select(Bind).ToList();
        if (elements.Any(e => e.Type.IsError)) return new BoundError(line);

        var elementType = elements[0].Type;
        if (elementType == TypeSymbol.Null || elementType == TypeSymbol.Void)
        {
            Error(expr.Bracket, "Cannot infer the element type of the array literal from its first element.");
            return new BoundError(line);
        }

        for (int i = 1; i < elements.Count; i++)
        {
            elements[i] = Coerce(elements[i], elementType, ExprToken(expr.Elements[i]));
        }
        return new BoundArrayLiteral(line, ArrayTypeSymbol.Get(elementType), elements);
    }

    // =================================================================================
    // Calls
    // =================================================================================

    public BoundExpr VisitCall(Expr.Call expr)
    {
        int line = expr.Paren.Line;
        switch (expr.Callee)
        {
            case Expr.Variable variable:
                return BindNamedCall(expr, variable.Name);

            case Expr.Get get:
            {
                var receiver = Bind(get.Object);
                if (receiver.Type.IsError)
                {
                    BindArgumentsForErrors(expr.Arguments);
                    return receiver;
                }

                var name = get.Name;
                if (receiver.Type is NamedTypeSymbol type)
                {
                    if (type.LookupMethod(name.Lexeme) is { } method)
                    {
                        var args = BindArguments(expr.Paren, method.Parameters.Select(p => p.Type).ToList(),
                            expr.Arguments, $"'{method.DeclaringType.Name}.{method.Name}'");
                        return new BoundMethodCall(line, receiver, method, args,
                            isVirtualCall: method.IsDispatchedVirtually);
                    }
                    Error(name, type.LookupField(name.Lexeme) != null
                        ? $"'{name.Lexeme}' is a field, not a method."
                        : $"'{type.Name}' has no method named '{name.Lexeme}'.");
                }
                else
                {
                    Error(name, $"Type '{receiver.Type}' has no methods.");
                }
                BindArgumentsForErrors(expr.Arguments);
                return new BoundError(line);
            }

            case Expr.Super super:
                return BindSuperCall(expr, super);

            default:
                Bind(expr.Callee);
                BindArgumentsForErrors(expr.Arguments);
                Error(expr.Paren, "Only functions, methods and constructors can be called.");
                return new BoundError(line);
        }
    }

    private BoundExpr BindNamedCall(Expr.Call expr, Token name)
    {
        int line = expr.Paren.Line;
        switch (LookupName(name.Lexeme))
        {
            case NameLookup.Function f:
                return new BoundCall(line, f.Symbol,
                    BindArguments(expr.Paren, f.Symbol.Parameters.Select(p => p.Type).ToList(), expr.Arguments,
                        $"'{name.Lexeme}'"));

            case NameLookup.Method m:
            {
                var receiver = ImplicitThis(name);
                var args = BindArguments(expr.Paren, m.Symbol.Parameters.Select(p => p.Type).ToList(), expr.Arguments,
                    $"'{name.Lexeme}'");
                return new BoundMethodCall(line, receiver, m.Symbol, args, isVirtualCall: m.Symbol.IsDispatchedVirtually);
            }

            case NameLookup.Type t:
            {
                var type = t.Symbol;
                if (type.IsStruct && expr.Arguments.Count == 0)
                {
                    return new BoundObjectCreation(line, type, null, []);
                }
                if (type.Constructor == null)
                {
                    Error(name, $"Struct '{type.Name}' has no 'init'; it can only be created with '{type.Name}()'.");
                    BindArgumentsForErrors(expr.Arguments);
                    return new BoundError(line);
                }
                var args = BindArguments(expr.Paren, type.Constructor.Parameters.Select(p => p.Type).ToList(),
                    expr.Arguments, $"'{type.Name}' constructor");
                return new BoundObjectCreation(line, type, type.Constructor, args);
            }

            case NameLookup.Builtin b:
                return BindBuiltinCall(expr, b.Symbol);

            case NameLookup.Variable or NameLookup.Field:
                Error(name, $"'{name.Lexeme}' is a variable, not a function; functions are not values.");
                break;

            case NameLookup.UninitializedLocal:
                Error(name, $"Cannot read local variable '{name.Lexeme}' in its own initializer.");
                break;

            default:
                Error(name, $"Undefined function '{name.Lexeme}'.");
                break;
        }

        BindArgumentsForErrors(expr.Arguments);
        return new BoundError(line);
    }

    private BoundExpr BindSuperCall(Expr.Call expr, Expr.Super super)
    {
        int line = expr.Paren.Line;
        var keyword = super.Keyword;

        if (super.Method.Lexeme == "init")
        {
            Error(keyword, "'super.init(...)' can only be the first statement of a constructor.");
        }
        else if (_currentType == null)
        {
            Error(keyword, "'super' can only be used inside methods.");
        }
        else if (_currentType.BaseType == null)
        {
            Error(keyword, $"'{_currentType.Name}' has no base class.");
        }
        else if (_currentType.BaseType.LookupMethod(super.Method.Lexeme) is not { } method)
        {
            Error(super.Method, $"Base class '{_currentType.BaseType.Name}' has no method named '{super.Method.Lexeme}'.");
        }
        else
        {
            var receiver = ImplicitThis(keyword);
            var args = BindArguments(expr.Paren, method.Parameters.Select(p => p.Type).ToList(), expr.Arguments,
                $"'{method.DeclaringType.Name}.{method.Name}'");
            return new BoundMethodCall(line, receiver, method, args, isVirtualCall: false);
        }

        BindArgumentsForErrors(expr.Arguments);
        return new BoundError(line);
    }

    private BoundExpr BindBuiltinCall(Expr.Call expr, BuiltinFunction builtin)
    {
        int line = expr.Paren.Line;
        var args = expr.Arguments.Select(Bind).ToList();
        if (args.Any(a => a.Type.IsError)) return new BoundError(line);

        var candidates = builtin.Overloads.Where(o => o.ParameterTypes.Count == args.Count).ToList();

        // Prefer an exact match, then one reachable through implicit conversions.
        var overload = candidates.FirstOrDefault(o => o.ParameterTypes.Zip(args).All(p => p.First == p.Second.Type))
                       ?? candidates.FirstOrDefault(o => o.ParameterTypes.Zip(args).All(p => TryCoerce(p.Second, p.First) != null));

        if (overload == null)
        {
            string argTypes = string.Join(", ", args.Select(a => a.Type.ToString()));
            Error(expr.Paren, builtin.Overloads.Any(o => o.ParameterTypes.Count == args.Count)
                ? $"Built-in function '{builtin.Name}' cannot be called with arguments ({argTypes})."
                : $"Built-in function '{builtin.Name}' does not take {args.Count} argument(s).");
            return new BoundError(line);
        }

        var converted = args.Zip(overload.ParameterTypes).Select(p => TryCoerce(p.First, p.Second)!).ToList();
        if (overload.IsInstance)
        {
            return new BoundBuiltinCall(line, overload.Method, converted[0], converted.Skip(1).ToList(), overload.ReturnType);
        }
        return new BoundBuiltinCall(line, overload.Method, null, converted, overload.ReturnType);
    }

    private List<BoundExpr> BindArguments(Token paren, IReadOnlyList<TypeSymbol> parameterTypes, List<Expr> arguments,
        string calleeDescription)
    {
        if (arguments.Count != parameterTypes.Count)
        {
            Error(paren, $"{calleeDescription} expects {parameterTypes.Count} argument(s) but got {arguments.Count}.");
            BindArgumentsForErrors(arguments);
            return [];
        }

        var bound = new List<BoundExpr>();
        for (int i = 0; i < arguments.Count; i++)
        {
            bound.Add(Coerce(Bind(arguments[i]), parameterTypes[i], ExprToken(arguments[i])));
        }
        return bound;
    }

    /// <summary>Binds arguments only to report errors inside them, after the call itself failed.</summary>
    private void BindArgumentsForErrors(List<Expr> arguments)
    {
        foreach (var arg in arguments) Bind(arg);
    }
}
