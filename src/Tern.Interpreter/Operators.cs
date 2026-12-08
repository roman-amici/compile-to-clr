using Tern.Semantics;

namespace Tern.Interpreter;

/// <summary>
/// Primitive operations. These use C#'s unchecked arithmetic, which has the same semantics as the
/// corresponding IL instructions (wrapping overflow, DivideByZeroException, masked shift counts,
/// saturating double-to-int conversion on .NET 9+).
/// </summary>
public static class Operators
{
    // Note: arms are boxed explicitly so the switch expressions never get a numeric natural type
    // (int arms would otherwise silently widen to long/double).
    public static object Unary(UnaryOperatorKind op, object? operand) => (op, operand) switch
    {
        (UnaryOperatorKind.Negate, int i) => (object)unchecked(-i),
        (UnaryOperatorKind.Negate, long l) => (object)unchecked(-l),
        (UnaryOperatorKind.Negate, double d) => (object)-d,
        (UnaryOperatorKind.LogicalNot, bool b) => (object)!b,
        (UnaryOperatorKind.BitwiseNot, int i) => (object)~i,
        (UnaryOperatorKind.BitwiseNot, long l) => (object)~l,
        _ => throw new InvalidOperationException($"Bad unary operation {op} on {operand}."),
    };

    public static object Binary(BinaryOperatorKind op, object? left, object? right)
    {
        switch (op)
        {
            case BinaryOperatorKind.StringConcat: return string.Concat((string?)left, (string?)right);
            case BinaryOperatorKind.StringEqual: return (string?)left == (string?)right;
            case BinaryOperatorKind.StringNotEqual: return (string?)left != (string?)right;
            case BinaryOperatorKind.ReferenceEqual: return ReferenceEquals(left, right);
            case BinaryOperatorKind.ReferenceNotEqual: return !ReferenceEquals(left, right);
        }

        return left switch
        {
            int a => IntOp(op, a, (int)right!),
            long a => LongOp(op, a, right!),
            double a => DoubleOp(op, a, (double)right!),
            bool a => BoolOp(op, a, (bool)right!),
            char a => CharOp(op, a, (char)right!),
            _ => throw new InvalidOperationException($"Bad binary operation {op} on {left} and {right}."),
        };
    }

    private static object IntOp(BinaryOperatorKind op, int a, int b) => unchecked(op switch
    {
        BinaryOperatorKind.Add => a + b,
        BinaryOperatorKind.Subtract => a - b,
        BinaryOperatorKind.Multiply => a * b,
        BinaryOperatorKind.Divide => a / b,
        BinaryOperatorKind.Remainder => a % b,
        BinaryOperatorKind.BitwiseAnd => a & b,
        BinaryOperatorKind.BitwiseOr => a | b,
        BinaryOperatorKind.BitwiseXor => a ^ b,
        BinaryOperatorKind.LeftShift => a << b,
        BinaryOperatorKind.RightShift => a >> b,
        BinaryOperatorKind.UnsignedRightShift => a >>> b,
        BinaryOperatorKind.Less => a < b,
        BinaryOperatorKind.LessOrEqual => a <= b,
        BinaryOperatorKind.Greater => a > b,
        BinaryOperatorKind.GreaterOrEqual => a >= b,
        BinaryOperatorKind.Equal => a == b,
        BinaryOperatorKind.NotEqual => a != b,
        _ => (object)Bad(op),
    });

    private static object LongOp(BinaryOperatorKind op, long a, object right)
    {
        // Shift counts are always int.
        switch (op)
        {
            case BinaryOperatorKind.LeftShift: return a << (int)right;
            case BinaryOperatorKind.RightShift: return a >> (int)right;
            case BinaryOperatorKind.UnsignedRightShift: return a >>> (int)right;
        }

        long b = (long)right;
        return unchecked(op switch
        {
            BinaryOperatorKind.Add => a + b,
            BinaryOperatorKind.Subtract => a - b,
            BinaryOperatorKind.Multiply => a * b,
            BinaryOperatorKind.Divide => a / b,
            BinaryOperatorKind.Remainder => a % b,
            BinaryOperatorKind.BitwiseAnd => a & b,
            BinaryOperatorKind.BitwiseOr => a | b,
            BinaryOperatorKind.BitwiseXor => a ^ b,
            BinaryOperatorKind.Less => a < b,
            BinaryOperatorKind.LessOrEqual => a <= b,
            BinaryOperatorKind.Greater => a > b,
            BinaryOperatorKind.GreaterOrEqual => a >= b,
            BinaryOperatorKind.Equal => a == b,
            BinaryOperatorKind.NotEqual => a != b,
            _ => (object)Bad(op),
        });
    }

    private static object DoubleOp(BinaryOperatorKind op, double a, double b) => op switch
    {
        BinaryOperatorKind.Add => a + b,
        BinaryOperatorKind.Subtract => a - b,
        BinaryOperatorKind.Multiply => a * b,
        BinaryOperatorKind.Divide => a / b,
        BinaryOperatorKind.Remainder => a % b,
        BinaryOperatorKind.Less => a < b,
        BinaryOperatorKind.LessOrEqual => a <= b,
        BinaryOperatorKind.Greater => a > b,
        BinaryOperatorKind.GreaterOrEqual => a >= b,
        BinaryOperatorKind.Equal => a == b,
        BinaryOperatorKind.NotEqual => a != b,
        _ => Bad(op),
    };

    private static object BoolOp(BinaryOperatorKind op, bool a, bool b) => op switch
    {
        BinaryOperatorKind.BitwiseAnd => a & b,
        BinaryOperatorKind.BitwiseOr => a | b,
        BinaryOperatorKind.BitwiseXor => a ^ b,
        BinaryOperatorKind.Equal => a == b,
        BinaryOperatorKind.NotEqual => a != b,
        _ => Bad(op),
    };

    private static object CharOp(BinaryOperatorKind op, char a, char b) => op switch
    {
        BinaryOperatorKind.Less => a < b,
        BinaryOperatorKind.LessOrEqual => a <= b,
        BinaryOperatorKind.Greater => a > b,
        BinaryOperatorKind.GreaterOrEqual => a >= b,
        BinaryOperatorKind.Equal => a == b,
        BinaryOperatorKind.NotEqual => a != b,
        _ => Bad(op),
    };

    private static object Bad(BinaryOperatorKind op) => throw new InvalidOperationException($"Bad operator {op}.");

    /// <summary>Unchecked conversion between int, long, double and char (IL: <c>conv.i4</c>, <c>conv.i8</c>, <c>conv.r8</c>, <c>conv.u2</c>).</summary>
    public static object ConvertNumeric(object value, TypeSymbol target)
    {
        unchecked
        {
            if (target == TypeSymbol.Int)
            {
                return value switch { long l => (object)(int)l, double d => (int)d, char c => (int)c, _ => (int)value };
            }
            if (target == TypeSymbol.Long)
            {
                return value switch { int i => (object)(long)i, double d => (long)d, char c => (long)c, _ => (long)value };
            }
            if (target == TypeSymbol.Double)
            {
                return value switch { int i => (object)(double)i, long l => (double)l, char c => (double)c, _ => (double)value };
            }
            if (target == TypeSymbol.Char)
            {
                return value switch { int i => (object)(char)i, long l => (char)l, double d => (char)d, _ => (char)value };
            }
        }
        throw new InvalidOperationException($"Bad numeric conversion to {target}.");
    }
}
