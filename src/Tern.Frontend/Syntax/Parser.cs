namespace Tern.Syntax;

/// <summary>
/// Recursive-descent parser in the style of Crafting Interpreters. Each grammar rule is one method;
/// precedence climbs from <see cref="Expression"/> (lowest) to <see cref="Primary"/> (highest).
/// </summary>
/// <remarks>
/// <code>
/// program      → declaration* EOF
/// declaration  → classDecl | structDecl | funDecl | varDecl
/// classDecl    → "class" IDENT ( ":" IDENT )? "{" member* "}"
/// structDecl   → "struct" IDENT "{" member* "}"
/// member       → "var" IDENT ":" type ";"
///              | "init" "(" params? ")" block
///              | ( "virtual" | "override" )? "fun" function
/// funDecl      → "fun" function
/// function     → IDENT "(" params? ")" ( ":" type )? block
/// varDecl      → "var" IDENT ( ":" type )? ( "=" expression )? ";"
/// type         → ( "int" | "long" | "double" | "bool" | "char" | "string" | "void" | IDENT ) ( "[" "]" )*
///
/// statement    → exprStmt | forStmt | ifStmt | whileStmt | doStmt | switchStmt
///              | returnStmt | breakStmt | continueStmt | block | varDecl
/// switchStmt   → "switch" "(" expression ")" "{" ( ( "case" expression ( "," expression )* | "default" ) ":" statement* )* "}"
///
/// expression   → assignment
/// assignment   → conditional ( ( "=" | "+=" | "-=" | ... ) assignment )?
/// conditional  → logicOr ( "?" expression ":" conditional )?
/// logicOr      → logicAnd ( "||" logicAnd )*
/// logicAnd     → bitOr ( "&amp;&amp;" bitOr )*
/// bitOr        → bitXor ( "|" bitXor )*
/// bitXor       → bitAnd ( "^" bitAnd )*
/// bitAnd       → equality ( "&amp;" equality )*
/// equality     → comparison ( ( "==" | "!=" ) comparison )*
/// comparison   → typeTest ( ( "&lt;" | "&lt;=" | "&gt;" | "&gt;=" ) typeTest )*
/// typeTest     → shift ( "is" type )*
/// shift        → term ( ( "&lt;&lt;" | "&gt;&gt;" | "&gt;&gt;&gt;" ) term )*
/// term         → factor ( ( "+" | "-" ) factor )*
/// factor       → cast ( ( "*" | "/" | "%" ) cast )*
/// cast         → unary ( "as" type )*
/// unary        → ( "!" | "-" | "~" | "++" | "--" ) unary | postfix
/// postfix      → call ( "++" | "--" )*
/// call         → primary ( "(" arguments? ")" | "." IDENT | "[" expression "]" )*
/// primary      → literal | "this" | "nil" | IDENT | "(" expression ")" | "super" "." IDENT
///              | "new" typeName "[" expression "]" ( "[" "]" )* | "[" arguments? "]"
/// </code>
/// </remarks>
public sealed class Parser
{
    private sealed class ParseError : Exception;

    private readonly List<Token> _tokens;
    private readonly DiagnosticBag _diagnostics;
    private int _current;

    public Parser(List<Token> tokens, DiagnosticBag diagnostics)
    {
        _tokens = tokens;
        _diagnostics = diagnostics;
    }

    public List<Stmt> Parse()
    {
        var declarations = new List<Stmt>();
        while (!IsAtEnd())
        {
            var decl = Declaration();
            if (decl != null) declarations.Add(decl);
        }
        return declarations;
    }

    // ---------------------------------------------------------------- declarations

    private Stmt? Declaration()
    {
        try
        {
            if (Match(TokenType.Class)) return ClassDeclaration(Previous(), isStruct: false);
            if (Match(TokenType.Struct)) return ClassDeclaration(Previous(), isStruct: true);
            if (Match(TokenType.Fun)) return Function(Stmt.MethodModifier.None);
            if (Match(TokenType.Var)) return VarDeclaration();

            throw Error(Peek(), "Expected a declaration ('class', 'struct', 'fun' or 'var').");
        }
        catch (ParseError)
        {
            Synchronize(topLevel: true);
            return null;
        }
    }

    private Stmt.Class ClassDeclaration(Token keyword, bool isStruct)
    {
        Token name = Consume(TokenType.Identifier, isStruct ? "Expected struct name." : "Expected class name.");

        Token? baseClass = null;
        if (Match(TokenType.Colon))
        {
            baseClass = Consume(TokenType.Identifier, "Expected base class name.");
            if (isStruct) _diagnostics.Report(baseClass, "Structs cannot inherit from other types.");
        }

        Consume(TokenType.LeftBrace, "Expected '{' before class body.");

        var fields = new List<Stmt.Var>();
        var methods = new List<Stmt.Function>();
        var constructors = new List<Stmt.Function>();

        while (!Check(TokenType.RightBrace) && !IsAtEnd())
        {
            try
            {
                if (Match(TokenType.Var))
                {
                    fields.Add(FieldDeclaration());
                }
                else if (Check(TokenType.Identifier) && Peek().Lexeme == "init" && CheckNext(TokenType.LeftParen))
                {
                    constructors.Add(Constructor());
                }
                else if (Match(TokenType.Virtual))
                {
                    Consume(TokenType.Fun, "Expected 'fun' after 'virtual'.");
                    methods.Add(Function(Stmt.MethodModifier.Virtual));
                }
                else if (Match(TokenType.Override))
                {
                    Consume(TokenType.Fun, "Expected 'fun' after 'override'.");
                    methods.Add(Function(Stmt.MethodModifier.Override));
                }
                else if (Match(TokenType.Fun))
                {
                    methods.Add(Function(Stmt.MethodModifier.None));
                }
                else
                {
                    throw Error(Peek(), "Expected a field ('var'), constructor ('init') or method ('fun').");
                }
            }
            catch (ParseError)
            {
                SynchronizeMember();
            }
        }

        Consume(TokenType.RightBrace, "Expected '}' after class body.");
        return new Stmt.Class(keyword, name, baseClass, fields, methods, constructors, isStruct);
    }

    private Stmt.Var FieldDeclaration()
    {
        Token name = Consume(TokenType.Identifier, "Expected field name.");
        Consume(TokenType.Colon, "Expected ':' and a type after field name.");
        TypeSyntax type = Type();
        if (Match(TokenType.Equal))
        {
            _diagnostics.Report(Previous(), "Field initializers are not supported; assign the field in 'init'.");
            Expression();
        }
        Consume(TokenType.Semicolon, "Expected ';' after field declaration.");
        return new Stmt.Var(name, type, null);
    }

    private Stmt.Function Constructor()
    {
        Token name = Advance(); // 'init'
        var parameters = Parameters();
        if (Check(TokenType.Colon))
        {
            throw Error(Peek(), "A constructor cannot declare a return type.");
        }
        Token brace = Consume(TokenType.LeftBrace, "Expected '{' before constructor body.");
        return new Stmt.Function(name, parameters, null, Block(brace), Stmt.MethodModifier.None, isConstructor: true);
    }

    private Stmt.Function Function(Stmt.MethodModifier modifier)
    {
        Token name = Consume(TokenType.Identifier, "Expected function name.");
        var parameters = Parameters();

        TypeSyntax? returnType = null;
        if (Match(TokenType.Colon)) returnType = Type();

        Token brace = Consume(TokenType.LeftBrace, "Expected '{' before function body.");
        return new Stmt.Function(name, parameters, returnType, Block(brace), modifier, isConstructor: false);
    }

    private List<Stmt.Parameter> Parameters()
    {
        Consume(TokenType.LeftParen, "Expected '(' after function name.");
        var parameters = new List<Stmt.Parameter>();
        if (!Check(TokenType.RightParen))
        {
            do
            {
                Token name = Consume(TokenType.Identifier, "Expected parameter name.");
                Consume(TokenType.Colon, "Expected ':' and a type after parameter name.");
                parameters.Add(new Stmt.Parameter(name, Type()));
            } while (Match(TokenType.Comma));
        }
        Consume(TokenType.RightParen, "Expected ')' after parameters.");
        return parameters;
    }

    private Stmt.Var VarDeclaration()
    {
        Token name = Consume(TokenType.Identifier, "Expected variable name.");

        TypeSyntax? type = null;
        if (Match(TokenType.Colon)) type = Type();

        Expr? initializer = null;
        if (Match(TokenType.Equal)) initializer = Expression();

        if (type == null && initializer == null)
        {
            _diagnostics.Report(name, "A variable declaration needs a type, an initializer, or both.");
        }

        Consume(TokenType.Semicolon, "Expected ';' after variable declaration.");
        return new Stmt.Var(name, type, initializer);
    }

    private TypeSyntax Type()
    {
        Token name = TypeName();
        int rank = 0;
        while (Check(TokenType.LeftBracket) && CheckNext(TokenType.RightBracket))
        {
            Advance();
            Advance();
            rank++;
        }
        return new TypeSyntax(name, rank);
    }

    private Token TypeName()
    {
        if (Match(TokenType.Int, TokenType.Long, TokenType.Double, TokenType.Bool, TokenType.Char,
                TokenType.String, TokenType.Void, TokenType.Identifier))
        {
            return Previous();
        }
        throw Error(Peek(), "Expected a type.");
    }

    // ---------------------------------------------------------------- statements

    private Stmt Statement()
    {
        if (Match(TokenType.Var)) return VarDeclaration();
        if (Match(TokenType.For)) return ForStatement();
        if (Match(TokenType.If)) return IfStatement();
        if (Match(TokenType.While)) return WhileStatement();
        if (Match(TokenType.Do)) return DoWhileStatement();
        if (Match(TokenType.Switch)) return SwitchStatement();
        if (Match(TokenType.Return)) return ReturnStatement();
        if (Match(TokenType.Break))
        {
            Token keyword = Previous();
            Consume(TokenType.Semicolon, "Expected ';' after 'break'.");
            return new Stmt.Break(keyword);
        }
        if (Match(TokenType.Continue))
        {
            Token keyword = Previous();
            Consume(TokenType.Semicolon, "Expected ';' after 'continue'.");
            return new Stmt.Continue(keyword);
        }
        if (Match(TokenType.LeftBrace)) return new Stmt.Block(Previous(), Block(Previous()));

        if (Check(TokenType.Fun) || Check(TokenType.Class) || Check(TokenType.Struct))
        {
            // Report the error but parse the declaration anyway, so the enclosing block stays intact.
            Token keyword = Advance();
            Error(keyword, "Functions, classes and structs can only be declared at the top level.");
            if (keyword.Type == TokenType.Fun) Function(Stmt.MethodModifier.None);
            else ClassDeclaration(keyword, keyword.Type == TokenType.Struct);
            return new Stmt.Block(keyword, []);
        }

        return ExpressionStatement();
    }

    /// <summary>A statement inside a block, with error recovery.</summary>
    private Stmt? BlockItem()
    {
        try
        {
            return Statement();
        }
        catch (ParseError)
        {
            Synchronize();
            return null;
        }
    }

    private List<Stmt> Block(Token openBrace)
    {
        var statements = new List<Stmt>();
        while (!Check(TokenType.RightBrace) && !IsAtEnd())
        {
            var stmt = BlockItem();
            if (stmt != null) statements.Add(stmt);
        }
        Consume(TokenType.RightBrace, $"Expected '}}' to close the block opened on line {openBrace.Line}.");
        return statements;
    }

    private Stmt ForStatement()
    {
        Token keyword = Previous();
        Consume(TokenType.LeftParen, "Expected '(' after 'for'.");

        Stmt? initializer;
        if (Match(TokenType.Semicolon)) initializer = null;
        else if (Match(TokenType.Var)) initializer = VarDeclaration();
        else initializer = ExpressionStatement();

        Expr? condition = Check(TokenType.Semicolon) ? null : Expression();
        Consume(TokenType.Semicolon, "Expected ';' after loop condition.");

        Expr? increment = Check(TokenType.RightParen) ? null : Expression();
        Consume(TokenType.RightParen, "Expected ')' after for clauses.");

        return new Stmt.For(keyword, initializer, condition, increment, Statement());
    }

    private Stmt IfStatement()
    {
        Token keyword = Previous();
        Consume(TokenType.LeftParen, "Expected '(' after 'if'.");
        Expr condition = Expression();
        Consume(TokenType.RightParen, "Expected ')' after if condition.");

        Stmt thenBranch = Statement();
        Stmt? elseBranch = Match(TokenType.Else) ? Statement() : null;
        return new Stmt.If(keyword, condition, thenBranch, elseBranch);
    }

    private Stmt WhileStatement()
    {
        Token keyword = Previous();
        Consume(TokenType.LeftParen, "Expected '(' after 'while'.");
        Expr condition = Expression();
        Consume(TokenType.RightParen, "Expected ')' after condition.");
        return new Stmt.While(keyword, condition, Statement());
    }

    private Stmt DoWhileStatement()
    {
        Token keyword = Previous();
        Stmt body = Statement();
        Consume(TokenType.While, "Expected 'while' after do-loop body.");
        Consume(TokenType.LeftParen, "Expected '(' after 'while'.");
        Expr condition = Expression();
        Consume(TokenType.RightParen, "Expected ')' after condition.");
        Consume(TokenType.Semicolon, "Expected ';' after do-while loop.");
        return new Stmt.DoWhile(keyword, body, condition);
    }

    private Stmt SwitchStatement()
    {
        Token keyword = Previous();
        Consume(TokenType.LeftParen, "Expected '(' after 'switch'.");
        Expr subject = Expression();
        Consume(TokenType.RightParen, "Expected ')' after switch value.");
        Consume(TokenType.LeftBrace, "Expected '{' before switch body.");

        var sections = new List<Stmt.SwitchSection>();
        while (!Check(TokenType.RightBrace) && !IsAtEnd())
        {
            Token sectionKeyword;
            var labels = new List<Expr>();
            bool isDefault = false;

            if (Match(TokenType.Case))
            {
                sectionKeyword = Previous();
                do labels.Add(Expression());
                while (Match(TokenType.Comma));
            }
            else if (Match(TokenType.Default))
            {
                sectionKeyword = Previous();
                isDefault = true;
            }
            else
            {
                throw Error(Peek(), "Expected 'case' or 'default' in switch body.");
            }

            Consume(TokenType.Colon, "Expected ':' after case label.");

            var body = new List<Stmt>();
            while (!Check(TokenType.Case) && !Check(TokenType.Default) && !Check(TokenType.RightBrace) && !IsAtEnd())
            {
                var stmt = BlockItem();
                if (stmt != null) body.Add(stmt);
            }

            sections.Add(new Stmt.SwitchSection(sectionKeyword, labels, isDefault, body));
        }

        Consume(TokenType.RightBrace, "Expected '}' after switch body.");
        return new Stmt.Switch(keyword, subject, sections);
    }

    private Stmt ReturnStatement()
    {
        Token keyword = Previous();
        Expr? value = Check(TokenType.Semicolon) ? null : Expression();
        Consume(TokenType.Semicolon, "Expected ';' after return value.");
        return new Stmt.Return(keyword, value);
    }

    private Stmt ExpressionStatement()
    {
        Expr expr = Expression();
        Consume(TokenType.Semicolon, "Expected ';' after expression.");
        return new Stmt.Expression(expr);
    }

    // ---------------------------------------------------------------- expressions

    private Expr Expression() => Assignment();

    private Expr Assignment()
    {
        Expr expr = Conditional();

        if (Match(TokenType.Equal, TokenType.PlusEqual, TokenType.MinusEqual, TokenType.StarEqual, TokenType.SlashEqual,
                TokenType.PercentEqual, TokenType.AmpEqual, TokenType.PipeEqual, TokenType.CaretEqual,
                TokenType.LessLessEqual, TokenType.GreaterGreaterEqual, TokenType.GreaterGreaterGreaterEqual))
        {
            Token op = Previous();
            Expr value = Assignment();

            if (expr is Expr.Variable or Expr.Get or Expr.Index)
            {
                return new Expr.Assign(expr, op, value);
            }

            _diagnostics.Report(op, "Invalid assignment target.");
        }

        return expr;
    }

    private Expr Conditional()
    {
        Expr expr = LogicOr();
        if (Match(TokenType.Question))
        {
            Token question = Previous();
            Expr thenBranch = Expression();
            Consume(TokenType.Colon, "Expected ':' in conditional expression.");
            Expr elseBranch = Conditional();
            return new Expr.Conditional(expr, question, thenBranch, elseBranch);
        }
        return expr;
    }

    private Expr LogicOr()
    {
        Expr expr = LogicAnd();
        while (Match(TokenType.PipePipe))
        {
            Token op = Previous();
            expr = new Expr.Logical(expr, op, LogicAnd());
        }
        return expr;
    }

    private Expr LogicAnd()
    {
        Expr expr = BitOr();
        while (Match(TokenType.AmpAmp))
        {
            Token op = Previous();
            expr = new Expr.Logical(expr, op, BitOr());
        }
        return expr;
    }

    private Expr BitOr() => LeftAssociative(BitXor, TokenType.Pipe);
    private Expr BitXor() => LeftAssociative(BitAnd, TokenType.Caret);
    private Expr BitAnd() => LeftAssociative(Equality, TokenType.Amp);
    private Expr Equality() => LeftAssociative(Comparison, TokenType.EqualEqual, TokenType.BangEqual);

    private Expr Comparison() => LeftAssociative(TypeTest,
        TokenType.Less, TokenType.LessEqual, TokenType.Greater, TokenType.GreaterEqual);

    private Expr TypeTest()
    {
        Expr expr = Shift();
        while (Match(TokenType.Is))
        {
            Token keyword = Previous();
            expr = new Expr.TypeTest(expr, keyword, Type());
        }
        return expr;
    }

    private Expr Shift() => LeftAssociative(Term,
        TokenType.LessLess, TokenType.GreaterGreater, TokenType.GreaterGreaterGreater);

    private Expr Term() => LeftAssociative(Factor, TokenType.Plus, TokenType.Minus);
    private Expr Factor() => LeftAssociative(Cast, TokenType.Star, TokenType.Slash, TokenType.Percent);

    private Expr Cast()
    {
        Expr expr = Unary();
        while (Match(TokenType.As))
        {
            Token keyword = Previous();
            expr = new Expr.Cast(expr, keyword, Type());
        }
        return expr;
    }

    private Expr LeftAssociative(Func<Expr> operand, params TokenType[] operators)
    {
        Expr expr = operand();
        while (Match(operators))
        {
            Token op = Previous();
            expr = new Expr.Binary(expr, op, operand());
        }
        return expr;
    }

    private Expr Unary()
    {
        if (Match(TokenType.Bang, TokenType.Minus, TokenType.Tilde))
        {
            Token op = Previous();
            return new Expr.Unary(op, Unary());
        }
        if (Match(TokenType.PlusPlus, TokenType.MinusMinus))
        {
            Token op = Previous();
            return new Expr.Increment(op, Unary(), isPrefix: true);
        }
        return Postfix();
    }

    private Expr Postfix()
    {
        Expr expr = Call();
        while (Match(TokenType.PlusPlus, TokenType.MinusMinus))
        {
            expr = new Expr.Increment(Previous(), expr, isPrefix: false);
        }
        return expr;
    }

    private Expr Call()
    {
        Expr expr = Primary();
        while (true)
        {
            if (Match(TokenType.LeftParen))
            {
                expr = FinishCall(expr);
            }
            else if (Match(TokenType.Dot))
            {
                Token name = Consume(TokenType.Identifier, "Expected member name after '.'.");
                expr = new Expr.Get(expr, name);
            }
            else if (Match(TokenType.LeftBracket))
            {
                Token bracket = Previous();
                Expr index = Expression();
                Consume(TokenType.RightBracket, "Expected ']' after index.");
                expr = new Expr.Index(expr, bracket, index);
            }
            else
            {
                break;
            }
        }
        return expr;
    }

    private Expr FinishCall(Expr callee)
    {
        Token paren = Previous();
        var arguments = Arguments(TokenType.RightParen);
        Consume(TokenType.RightParen, "Expected ')' after arguments.");
        return new Expr.Call(callee, paren, arguments);
    }

    private List<Expr> Arguments(TokenType terminator)
    {
        var arguments = new List<Expr>();
        if (!Check(terminator))
        {
            do arguments.Add(Expression());
            while (Match(TokenType.Comma));
        }
        return arguments;
    }

    private Expr Primary()
    {
        if (Match(TokenType.True, TokenType.False, TokenType.Nil, TokenType.IntLiteral, TokenType.LongLiteral,
                TokenType.DoubleLiteral, TokenType.StringLiteral, TokenType.CharLiteral))
        {
            return new Expr.Literal(Previous());
        }

        if (Match(TokenType.This)) return new Expr.This(Previous());

        if (Match(TokenType.Super))
        {
            Token keyword = Previous();
            Consume(TokenType.Dot, "Expected '.' after 'super'.");
            Token method = Consume(TokenType.Identifier, "Expected superclass method name.");
            return new Expr.Super(keyword, method);
        }

        if (Match(TokenType.Identifier)) return new Expr.Variable(Previous());

        if (Match(TokenType.LeftParen))
        {
            Expr expr = Expression();
            Consume(TokenType.RightParen, "Expected ')' after expression.");
            return new Expr.Grouping(expr);
        }

        if (Match(TokenType.New))
        {
            Token keyword = Previous();
            Token typeName = TypeName();
            Consume(TokenType.LeftBracket, "Expected '[' and a length after the array element type.");
            Expr length = Expression();
            Consume(TokenType.RightBracket, "Expected ']' after array length.");

            int rank = 0;
            while (Check(TokenType.LeftBracket) && CheckNext(TokenType.RightBracket))
            {
                Advance();
                Advance();
                rank++;
            }
            return new Expr.NewArray(keyword, new TypeSyntax(typeName, rank), length);
        }

        if (Match(TokenType.LeftBracket))
        {
            Token bracket = Previous();
            var elements = Arguments(TokenType.RightBracket);
            Consume(TokenType.RightBracket, "Expected ']' after array elements.");
            return new Expr.ArrayLiteral(bracket, elements);
        }

        throw Error(Peek(), "Expected expression.");
    }

    // ---------------------------------------------------------------- helpers

    private bool Match(params TokenType[] types)
    {
        foreach (var type in types)
        {
            if (Check(type))
            {
                Advance();
                return true;
            }
        }
        return false;
    }

    private Token Consume(TokenType type, string message)
    {
        if (Check(type)) return Advance();

        // A missing ';' is best reported where it should have been: right after the previous token.
        if (type == TokenType.Semicolon && _current > 0)
        {
            Token previous = Previous();
            _diagnostics.Report(previous.Line, previous.Column + previous.Lexeme.Length,
                $"After '{previous.Lexeme}': {message}");
            throw new ParseError();
        }

        throw Error(Peek(), message);
    }

    private bool Check(TokenType type) => !IsAtEnd() && Peek().Type == type;

    private bool CheckNext(TokenType type) =>
        _current + 1 < _tokens.Count && _tokens[_current + 1].Type == type;

    private Token Advance()
    {
        if (!IsAtEnd()) _current++;
        return Previous();
    }

    private bool IsAtEnd() => Peek().Type == TokenType.Eof;
    private Token Peek() => _tokens[_current];
    private Token Previous() => _tokens[_current - 1];

    private ParseError Error(Token token, string message)
    {
        string where = token.Type == TokenType.Eof ? "end of file" : $"'{token.Lexeme}'";
        _diagnostics.Report(token, $"At {where}: {message}");
        return new ParseError();
    }

    /// <summary>Discards tokens until we're probably at the start of the next statement.</summary>
    private void Synchronize(bool topLevel = false)
    {
        // Inside a block, leave a '}' for the block to consume so its structure survives.
        if (!topLevel && Peek().Type == TokenType.RightBrace) return;

        Advance();
        while (!IsAtEnd())
        {
            if (Previous().Type == TokenType.Semicolon) return;

            switch (Peek().Type)
            {
                case TokenType.Class:
                case TokenType.Struct:
                case TokenType.Fun:
                case TokenType.Var:
                case TokenType.For:
                case TokenType.If:
                case TokenType.While:
                case TokenType.Do:
                case TokenType.Switch:
                case TokenType.Return:
                case TokenType.Case:
                case TokenType.Default:
                case TokenType.RightBrace:
                    return;
            }

            Advance();
        }
    }

    /// <summary>Recovery inside a class body: skip to the next member or the closing brace.</summary>
    private void SynchronizeMember()
    {
        int depth = 0;
        while (!IsAtEnd())
        {
            switch (Peek().Type)
            {
                case TokenType.LeftBrace:
                    depth++;
                    break;
                case TokenType.RightBrace:
                    if (depth == 0) return;
                    depth--;
                    if (depth == 0)
                    {
                        Advance();
                        return;
                    }
                    break;
                case TokenType.Var or TokenType.Fun or TokenType.Virtual or TokenType.Override when depth == 0:
                    return;
                case TokenType.Semicolon when depth == 0:
                    Advance();
                    return;
            }
            Advance();
        }
    }
}
