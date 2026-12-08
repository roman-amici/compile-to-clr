namespace Tern.Syntax;

/// <summary>
/// Syntax for a type annotation: a name (a primitive keyword or a class/struct identifier)
/// followed by zero or more <c>[]</c> suffixes.
/// </summary>
public sealed class TypeSyntax
{
    public TypeSyntax(Token name, int arrayRank)
    {
        Name = name;
        ArrayRank = arrayRank;
    }

    public Token Name { get; }

    /// <summary>Number of trailing <c>[]</c> (so <c>int[][]</c> has rank 2).</summary>
    public int ArrayRank { get; }

    public override string ToString() => Name.Lexeme + string.Concat(Enumerable.Repeat("[]", ArrayRank));
}

/// <summary>Untyped expression syntax produced by the parser.</summary>
public abstract class Expr
{
    public abstract R Accept<R>(IVisitor<R> visitor);

    public interface IVisitor<R>
    {
        R VisitLiteral(Literal expr);
        R VisitVariable(Variable expr);
        R VisitAssign(Assign expr);
        R VisitBinary(Binary expr);
        R VisitLogical(Logical expr);
        R VisitUnary(Unary expr);
        R VisitIncrement(Increment expr);
        R VisitCall(Call expr);
        R VisitGet(Get expr);
        R VisitIndex(Index expr);
        R VisitThis(This expr);
        R VisitSuper(Super expr);
        R VisitGrouping(Grouping expr);
        R VisitConditional(Conditional expr);
        R VisitCast(Cast expr);
        R VisitTypeTest(TypeTest expr);
        R VisitNewArray(NewArray expr);
        R VisitArrayLiteral(ArrayLiteral expr);
    }

    /// <summary>A literal. <see cref="Token"/> holds the decoded value (see <see cref="Syntax.Token.Literal"/>).</summary>
    public sealed class Literal(Token token) : Expr
    {
        public Token Token { get; } = token;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitLiteral(this);
    }

    public sealed class Variable(Token name) : Expr
    {
        public Token Name { get; } = name;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitVariable(this);
    }

    /// <summary><c>target = value</c> or a compound assignment such as <c>target += value</c>.</summary>
    public sealed class Assign(Expr target, Token op, Expr value) : Expr
    {
        public Expr Target { get; } = target;
        public Token Operator { get; } = op;
        public Expr Value { get; } = value;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitAssign(this);
    }

    public sealed class Binary(Expr left, Token op, Expr right) : Expr
    {
        public Expr Left { get; } = left;
        public Token Operator { get; } = op;
        public Expr Right { get; } = right;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitBinary(this);
    }

    /// <summary>Short-circuiting <c>&amp;&amp;</c> and <c>||</c>.</summary>
    public sealed class Logical(Expr left, Token op, Expr right) : Expr
    {
        public Expr Left { get; } = left;
        public Token Operator { get; } = op;
        public Expr Right { get; } = right;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitLogical(this);
    }

    public sealed class Unary(Token op, Expr operand) : Expr
    {
        public Token Operator { get; } = op;
        public Expr Operand { get; } = operand;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitUnary(this);
    }

    /// <summary><c>++x</c>, <c>--x</c>, <c>x++</c> or <c>x--</c>.</summary>
    public sealed class Increment(Token op, Expr target, bool isPrefix) : Expr
    {
        public Token Operator { get; } = op;
        public Expr Target { get; } = target;
        public bool IsPrefix { get; } = isPrefix;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitIncrement(this);
    }

    public sealed class Call(Expr callee, Token paren, List<Expr> arguments) : Expr
    {
        public Expr Callee { get; } = callee;
        public Token Paren { get; } = paren;
        public List<Expr> Arguments { get; } = arguments;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitCall(this);
    }

    /// <summary>Member access: <c>object.name</c>.</summary>
    public sealed class Get(Expr obj, Token name) : Expr
    {
        public Expr Object { get; } = obj;
        public Token Name { get; } = name;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitGet(this);
    }

    /// <summary>Element access: <c>object[index]</c>.</summary>
    public sealed class Index(Expr obj, Token bracket, Expr indexExpr) : Expr
    {
        public Expr Object { get; } = obj;
        public Token Bracket { get; } = bracket;
        public Expr IndexExpr { get; } = indexExpr;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitIndex(this);
    }

    public sealed class This(Token keyword) : Expr
    {
        public Token Keyword { get; } = keyword;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitThis(this);
    }

    /// <summary><c>super.method</c>; only valid as the callee of a call.</summary>
    public sealed class Super(Token keyword, Token method) : Expr
    {
        public Token Keyword { get; } = keyword;
        public Token Method { get; } = method;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitSuper(this);
    }

    public sealed class Grouping(Expr expression) : Expr
    {
        public Expr Expression { get; } = expression;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitGrouping(this);
    }

    /// <summary><c>condition ? thenExpr : elseExpr</c>.</summary>
    public sealed class Conditional(Expr condition, Token question, Expr thenBranch, Expr elseBranch) : Expr
    {
        public Expr Condition { get; } = condition;
        public Token Question { get; } = question;
        public Expr ThenBranch { get; } = thenBranch;
        public Expr ElseBranch { get; } = elseBranch;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitConditional(this);
    }

    /// <summary><c>expr as Type</c>.</summary>
    public sealed class Cast(Expr expression, Token keyword, TypeSyntax type) : Expr
    {
        public Expr Expression { get; } = expression;
        public Token Keyword { get; } = keyword;
        public TypeSyntax Type { get; } = type;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitCast(this);
    }

    /// <summary><c>expr is Type</c>.</summary>
    public sealed class TypeTest(Expr expression, Token keyword, TypeSyntax type) : Expr
    {
        public Expr Expression { get; } = expression;
        public Token Keyword { get; } = keyword;
        public TypeSyntax Type { get; } = type;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitTypeTest(this);
    }

    /// <summary>
    /// <c>new T[length]</c>, optionally followed by more <c>[]</c> for jagged arrays:
    /// <c>new int[3][]</c> creates an <c>int[][]</c> of length 3. <see cref="ElementType"/>
    /// is the element type (<c>int[]</c> in that example).
    /// </summary>
    public sealed class NewArray(Token keyword, TypeSyntax elementType, Expr length) : Expr
    {
        public Token Keyword { get; } = keyword;
        public TypeSyntax ElementType { get; } = elementType;
        public Expr Length { get; } = length;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitNewArray(this);
    }

    /// <summary><c>[a, b, c]</c>.</summary>
    public sealed class ArrayLiteral(Token bracket, List<Expr> elements) : Expr
    {
        public Token Bracket { get; } = bracket;
        public List<Expr> Elements { get; } = elements;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitArrayLiteral(this);
    }
}
