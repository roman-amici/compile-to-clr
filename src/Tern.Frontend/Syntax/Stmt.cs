namespace Tern.Syntax;

/// <summary>Untyped statement and declaration syntax produced by the parser.</summary>
public abstract class Stmt
{
    public abstract R Accept<R>(IVisitor<R> visitor);

    public interface IVisitor<R>
    {
        R VisitExpression(Expression stmt);
        R VisitVar(Var stmt);
        R VisitBlock(Block stmt);
        R VisitIf(If stmt);
        R VisitWhile(While stmt);
        R VisitDoWhile(DoWhile stmt);
        R VisitFor(For stmt);
        R VisitBreak(Break stmt);
        R VisitContinue(Continue stmt);
        R VisitReturn(Return stmt);
        R VisitSwitch(Switch stmt);
        R VisitFunction(Function stmt);
        R VisitClass(Class stmt);
    }

    public sealed class Expression(Expr expr) : Stmt
    {
        public Expr Expr { get; } = expr;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitExpression(this);
    }

    /// <summary>
    /// <c>var name: Type = initializer;</c>. Either the type or the initializer may be omitted
    /// (but not both). Also used for global variables and for fields (fields have no initializer).
    /// </summary>
    public sealed class Var(Token name, TypeSyntax? type, Expr? initializer) : Stmt
    {
        public Token Name { get; } = name;
        public TypeSyntax? Type { get; } = type;
        public Expr? Initializer { get; } = initializer;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitVar(this);
    }

    public sealed class Block(Token brace, List<Stmt> statements) : Stmt
    {
        public Token Brace { get; } = brace;
        public List<Stmt> Statements { get; } = statements;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitBlock(this);
    }

    public sealed class If(Token keyword, Expr condition, Stmt thenBranch, Stmt? elseBranch) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public Expr Condition { get; } = condition;
        public Stmt ThenBranch { get; } = thenBranch;
        public Stmt? ElseBranch { get; } = elseBranch;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitIf(this);
    }

    public sealed class While(Token keyword, Expr condition, Stmt body) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public Expr Condition { get; } = condition;
        public Stmt Body { get; } = body;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitWhile(this);
    }

    public sealed class DoWhile(Token keyword, Stmt body, Expr condition) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public Stmt Body { get; } = body;
        public Expr Condition { get; } = condition;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitDoWhile(this);
    }

    /// <summary>
    /// A C-style for loop. Unlike the book this is not desugared into a while loop, because
    /// <c>continue</c> must jump to the increment.
    /// </summary>
    public sealed class For(Token keyword, Stmt? initializer, Expr? condition, Expr? increment, Stmt body) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public Stmt? Initializer { get; } = initializer;
        public Expr? Condition { get; } = condition;
        public Expr? Increment { get; } = increment;
        public Stmt Body { get; } = body;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitFor(this);
    }

    public sealed class Break(Token keyword) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitBreak(this);
    }

    public sealed class Continue(Token keyword) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitContinue(this);
    }

    public sealed class Return(Token keyword, Expr? value) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public Expr? Value { get; } = value;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitReturn(this);
    }

    /// <summary>One <c>case a, b:</c> or <c>default:</c> section of a switch.</summary>
    public sealed class SwitchSection(Token keyword, List<Expr> labels, bool isDefault, List<Stmt> body)
    {
        public Token Keyword { get; } = keyword;
        public List<Expr> Labels { get; } = labels;
        public bool IsDefault { get; } = isDefault;
        public List<Stmt> Body { get; } = body;
    }

    public sealed class Switch(Token keyword, Expr subject, List<SwitchSection> sections) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public Expr Subject { get; } = subject;
        public List<SwitchSection> Sections { get; } = sections;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitSwitch(this);
    }

    public sealed class Parameter(Token name, TypeSyntax type)
    {
        public Token Name { get; } = name;
        public TypeSyntax Type { get; } = type;
    }

    public enum MethodModifier { None, Virtual, Override }

    /// <summary>
    /// A top-level function, a method, or a constructor (<c>init</c>, which has
    /// <see cref="IsConstructor"/> set and no return type).
    /// </summary>
    public sealed class Function(Token name, List<Parameter> parameters, TypeSyntax? returnType, List<Stmt> body,
        MethodModifier modifier, bool isConstructor) : Stmt
    {
        public Token Name { get; } = name;
        public List<Parameter> Parameters { get; } = parameters;
        public TypeSyntax? ReturnType { get; } = returnType;
        public List<Stmt> Body { get; } = body;
        public MethodModifier Modifier { get; } = modifier;
        public bool IsConstructor { get; } = isConstructor;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitFunction(this);
    }

    /// <summary>A class or (when <see cref="IsStruct"/>) a struct declaration.</summary>
    public sealed class Class(Token keyword, Token name, Token? baseClass, List<Var> fields, List<Function> methods,
        List<Function> constructors, bool isStruct) : Stmt
    {
        public Token Keyword { get; } = keyword;
        public Token Name { get; } = name;
        public Token? BaseClass { get; } = baseClass;
        public List<Var> Fields { get; } = fields;
        public List<Function> Methods { get; } = methods;

        /// <summary>All <c>init</c> declarations; more than one is a type error.</summary>
        public List<Function> Constructors { get; } = constructors;

        public bool IsStruct { get; } = isStruct;
        public override R Accept<R>(IVisitor<R> visitor) => visitor.VisitClass(this);
    }
}
