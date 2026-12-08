using System.Globalization;
using System.Text;

namespace Tern.Syntax;

public sealed class Scanner
{
    private static readonly Dictionary<string, TokenType> Keywords = new()
    {
        ["as"] = TokenType.As,
        ["bool"] = TokenType.Bool,
        ["break"] = TokenType.Break,
        ["case"] = TokenType.Case,
        ["char"] = TokenType.Char,
        ["class"] = TokenType.Class,
        ["continue"] = TokenType.Continue,
        ["default"] = TokenType.Default,
        ["do"] = TokenType.Do,
        ["double"] = TokenType.Double,
        ["else"] = TokenType.Else,
        ["false"] = TokenType.False,
        ["for"] = TokenType.For,
        ["fun"] = TokenType.Fun,
        ["if"] = TokenType.If,
        ["int"] = TokenType.Int,
        ["is"] = TokenType.Is,
        ["long"] = TokenType.Long,
        ["new"] = TokenType.New,
        ["nil"] = TokenType.Nil,
        ["override"] = TokenType.Override,
        ["return"] = TokenType.Return,
        ["string"] = TokenType.String,
        ["struct"] = TokenType.Struct,
        ["super"] = TokenType.Super,
        ["switch"] = TokenType.Switch,
        ["this"] = TokenType.This,
        ["true"] = TokenType.True,
        ["var"] = TokenType.Var,
        ["virtual"] = TokenType.Virtual,
        ["void"] = TokenType.Void,
        ["while"] = TokenType.While,
    };

    private readonly string _source;
    private readonly DiagnosticBag _diagnostics;
    private readonly List<Token> _tokens = new();
    private int _start;
    private int _current;
    private int _line = 1;
    private int _lineStart;      // index of the first character of the current line
    private int _startLine;
    private int _startColumn;

    public Scanner(string source, DiagnosticBag diagnostics)
    {
        _source = source;
        _diagnostics = diagnostics;
    }

    public List<Token> ScanTokens()
    {
        while (!IsAtEnd())
        {
            _start = _current;
            _startLine = _line;
            _startColumn = _current - _lineStart + 1;
            ScanToken();
        }

        _tokens.Add(new Token(TokenType.Eof, "", null, _line, _current - _lineStart + 1));
        return _tokens;
    }

    private void ScanToken()
    {
        char c = Advance();
        switch (c)
        {
            case '(': AddToken(TokenType.LeftParen); break;
            case ')': AddToken(TokenType.RightParen); break;
            case '{': AddToken(TokenType.LeftBrace); break;
            case '}': AddToken(TokenType.RightBrace); break;
            case '[': AddToken(TokenType.LeftBracket); break;
            case ']': AddToken(TokenType.RightBracket); break;
            case ',': AddToken(TokenType.Comma); break;
            case '.': AddToken(TokenType.Dot); break;
            case ';': AddToken(TokenType.Semicolon); break;
            case ':': AddToken(TokenType.Colon); break;
            case '?': AddToken(TokenType.Question); break;
            case '~': AddToken(TokenType.Tilde); break;
            case '+': AddToken(Match('+') ? TokenType.PlusPlus : Match('=') ? TokenType.PlusEqual : TokenType.Plus); break;
            case '-': AddToken(Match('-') ? TokenType.MinusMinus : Match('=') ? TokenType.MinusEqual : TokenType.Minus); break;
            case '*': AddToken(Match('=') ? TokenType.StarEqual : TokenType.Star); break;
            case '%': AddToken(Match('=') ? TokenType.PercentEqual : TokenType.Percent); break;
            case '!': AddToken(Match('=') ? TokenType.BangEqual : TokenType.Bang); break;
            case '=': AddToken(Match('=') ? TokenType.EqualEqual : TokenType.Equal); break;
            case '^': AddToken(Match('=') ? TokenType.CaretEqual : TokenType.Caret); break;
            case '&': AddToken(Match('&') ? TokenType.AmpAmp : Match('=') ? TokenType.AmpEqual : TokenType.Amp); break;
            case '|': AddToken(Match('|') ? TokenType.PipePipe : Match('=') ? TokenType.PipeEqual : TokenType.Pipe); break;
            case '<':
                if (Match('<')) AddToken(Match('=') ? TokenType.LessLessEqual : TokenType.LessLess);
                else AddToken(Match('=') ? TokenType.LessEqual : TokenType.Less);
                break;
            case '>':
                if (Match('>'))
                {
                    if (Match('>')) AddToken(Match('=') ? TokenType.GreaterGreaterGreaterEqual : TokenType.GreaterGreaterGreater);
                    else AddToken(Match('=') ? TokenType.GreaterGreaterEqual : TokenType.GreaterGreater);
                }
                else AddToken(Match('=') ? TokenType.GreaterEqual : TokenType.Greater);
                break;
            case '/':
                if (Match('/'))
                {
                    while (Peek() != '\n' && !IsAtEnd()) Advance();
                }
                else if (Match('*'))
                {
                    BlockComment();
                }
                else AddToken(Match('=') ? TokenType.SlashEqual : TokenType.Slash);
                break;
            case ' ':
            case '\r':
            case '\t':
                break;
            case '\n':
                NewLine();
                break;
            case '"': StringLiteral(); break;
            case '\'': CharLiteral(); break;
            default:
                if (IsDigit(c)) Number();
                else if (IsAlpha(c)) Identifier();
                else Error($"Unexpected character '{c}'.");
                break;
        }
    }

    private void BlockComment()
    {
        while (!IsAtEnd() && !(Peek() == '*' && PeekNext() == '/'))
        {
            if (Advance() == '\n') NewLine();
        }

        if (IsAtEnd())
        {
            Error("Unterminated block comment.");
            return;
        }

        Advance(); // *
        Advance(); // /
    }

    private void Identifier()
    {
        while (IsAlphaNumeric(Peek())) Advance();
        string text = _source[_start.._current];
        AddToken(Keywords.TryGetValue(text, out var type) ? type : TokenType.Identifier);
    }

    private void Number()
    {
        // Hexadecimal: 0x1F, optionally with an L suffix.
        if (_source[_start] == '0' && (Peek() == 'x' || Peek() == 'X') && IsHexDigit(PeekNext()))
        {
            Advance();
            while (IsHexDigit(Peek())) Advance();
            string digits = _source[(_start + 2).._current];
            bool isLong = Match('L') || Match('l');
            if (!ulong.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong hex))
            {
                Error("Hexadecimal literal is too large.");
                hex = 0;
            }
            AddToken(isLong ? TokenType.LongLiteral : TokenType.IntLiteral, hex);
            return;
        }

        while (IsDigit(Peek())) Advance();

        bool isDouble = false;
        if (Peek() == '.' && IsDigit(PeekNext()))
        {
            isDouble = true;
            Advance();
            while (IsDigit(Peek())) Advance();
        }

        if ((Peek() == 'e' || Peek() == 'E') &&
            (IsDigit(PeekNext()) || ((PeekNext() == '+' || PeekNext() == '-') && IsDigit(PeekAt(2)))))
        {
            isDouble = true;
            Advance();
            if (Peek() == '+' || Peek() == '-') Advance();
            while (IsDigit(Peek())) Advance();
        }

        string text = _source[_start.._current];
        if (isDouble)
        {
            AddToken(TokenType.DoubleLiteral, double.Parse(text, CultureInfo.InvariantCulture));
            return;
        }

        bool longSuffix = Match('L') || Match('l');
        if (!ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value))
        {
            Error("Integer literal is too large.");
            value = 0;
        }
        AddToken(longSuffix ? TokenType.LongLiteral : TokenType.IntLiteral, value);
    }

    private void StringLiteral()
    {
        var sb = new StringBuilder();
        while (Peek() != '"' && !IsAtEnd())
        {
            if (Peek() == '\n')
            {
                Error("Unterminated string.");
                AddToken(TokenType.StringLiteral, sb.ToString()); // keep going with what we have
                return;
            }

            char c = Advance();
            if (c == '\\')
            {
                if (ReadEscape() is char escaped) sb.Append(escaped);
            }
            else sb.Append(c);
        }

        if (IsAtEnd())
        {
            Error("Unterminated string.");
            AddToken(TokenType.StringLiteral, sb.ToString());
            return;
        }

        Advance(); // closing "
        AddToken(TokenType.StringLiteral, sb.ToString());
    }

    private void CharLiteral()
    {
        if (Peek() == '\'' || Peek() == '\n' || IsAtEnd())
        {
            Error("Empty or unterminated character literal.");
            if (Peek() == '\'') Advance();
            AddToken(TokenType.CharLiteral, '\0'); // keep the parser in sync
            return;
        }

        char c = Advance();
        char? value = c == '\\' ? ReadEscape() : c;

        if (Peek() != '\'')
        {
            Error("Character literal must contain exactly one character.");
            while (Peek() != '\'' && Peek() != '\n' && !IsAtEnd()) Advance();
            if (Peek() == '\'') Advance();
            AddToken(TokenType.CharLiteral, value ?? '\0'); // keep the parser in sync
            return;
        }

        Advance(); // closing '
        AddToken(TokenType.CharLiteral, value ?? '\0');
    }

    /// <summary>Reads the character(s) after a backslash and returns the escaped character.</summary>
    private char? ReadEscape()
    {
        if (IsAtEnd())
        {
            Error("Unterminated escape sequence.");
            return null;
        }

        char c = Advance();
        switch (c)
        {
            case 'n': return '\n';
            case 't': return '\t';
            case 'r': return '\r';
            case '0': return '\0';
            case '\\': return '\\';
            case '\'': return '\'';
            case '"': return '"';
            case 'u':
                int code = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (!IsHexDigit(Peek()))
                    {
                        Error("Invalid \\u escape; expected four hex digits.");
                        return null;
                    }
                    code = code * 16 + Convert.ToInt32(Advance().ToString(), 16);
                }
                return (char)code;
            default:
                Error($"Invalid escape sequence '\\{c}'.");
                return null;
        }
    }

    private void NewLine()
    {
        _line++;
        _lineStart = _current;
    }

    private void Error(string message) => _diagnostics.Report(_startLine, _startColumn, message);

    private bool Match(char expected)
    {
        if (IsAtEnd() || _source[_current] != expected) return false;
        _current++;
        return true;
    }

    private char Peek() => IsAtEnd() ? '\0' : _source[_current];
    private char PeekNext() => PeekAt(1);
    private char PeekAt(int offset) => _current + offset >= _source.Length ? '\0' : _source[_current + offset];
    private char Advance() => _source[_current++];
    private bool IsAtEnd() => _current >= _source.Length;

    private static bool IsDigit(char c) => c is >= '0' and <= '9';
    private static bool IsHexDigit(char c) => IsDigit(c) || c is >= 'a' and <= 'f' or >= 'A' and <= 'F';
    private static bool IsAlpha(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '_';
    private static bool IsAlphaNumeric(char c) => IsAlpha(c) || IsDigit(c);

    private void AddToken(TokenType type, object? literal = null) =>
        _tokens.Add(new Token(type, _source[_start.._current], literal, _startLine, _startColumn));
}
