using MrKWatkins.Ast.Position;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// Decides from the tokens whether the caret stands where a type name is expected: after `:` in its type meanings,
// `->`, `as`, `is`, `of`, after `|` in a type union, and after a comma inside a type list.
public static class TypePositionDetector
{
    // True when the caret stands right after `..` in the `with` clause of an implement block, where the end of a range
    // of integer types is written.
    public static bool IsWithRangeEnd(string text, int offset)
    {
        var caret = Math.Clamp(offset, 0, text.Length);
        var wordStart = caret;

        while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
            wordStart--;

        var tokens = SignificantTokens(text);
        var last = LastBefore(tokens, wordStart);

        return last >= 0 && tokens[last].Type == TokenType.RangeOperator && IsWithClauseItem(tokens, last);
    }

    public static bool IsTypePosition(string text, int offset)
    {
        var caret = Math.Clamp(offset, 0, text.Length);
        var wordStart = caret;

        // The name being typed is the partial word before the caret; the token before it decides the context.
        while (wordStart > 0 && TextSearch.IsIdentifierPart(text[wordStart - 1]))
            wordStart--;

        var tokens = SignificantTokens(text);
        var last = LastBefore(tokens, wordStart);

        if (last < 0)
            return false;

        var lastType = tokens[last].Type;

        switch (lastType)
        {
            case TokenType.Arrow:
            case TokenType.As:
            case TokenType.Is:
            case TokenType.Of:
            case TokenType.Implements:
            case TokenType.Requires:
            case TokenType.With:
                return true;

            case TokenType.Colon:
                return IsTypeColon(tokens, last);

            case TokenType.Comma:
                return IsTypeListItem(tokens, last) || IsWithClauseItem(tokens, last);

            // `implement BigInteger with i8..i16`: a range takes a type on its right, as a list item does.
            case TokenType.RangeOperator:
                return IsWithClauseItem(tokens, last);
        }

        if (lastType is TokenType.Pipe or TokenType.Dot or TokenType.GreaterThan or TokenType.CloseParen
            or TokenType.CloseSquare)
        {
            var opener = FindTypeOpener(tokens, last - 1);
            if (opener < 0)
                return false;

            return tokens[opener].Type != TokenType.Colon || IsTypeColon(tokens, opener);
        }

        return false;
    }

    private static List<Token> SignificantTokens(string text)
    {
        var tokens = new Lexer().Tokenize(new TextFile("completion.scs", text));

        return [.. tokens.Where(token => token.Type is not (TokenType.EOF or TokenType.Invalid or TokenType.DocComment))];
    }

    private static int LastBefore(List<Token> tokens, int wordStart)
    {
        for (var i = tokens.Count - 1; i >= 0; i--)
        {
            if (tokens[i].Start < wordStart)
                return i;
        }

        return -1;
    }

    // A colon belongs to a type unless it ends a switch option, a case or a label.
    private static bool IsTypeColon(List<Token> tokens, int colonIndex)
    {
        var next = colonIndex + 1;
        if (next < tokens.Count && tokens[next].Type is TokenType.While or TokenType.Do or TokenType.For)
            return false;

        // Walk back to the keyword that started the construct. A case, default or switch option ends its condition
        // with a colon; a declaration or statement continues into a type.
        for (var i = colonIndex - 1; i >= 0; i--)
        {
            switch (tokens[i].Type)
            {
                case TokenType.Case:
                case TokenType.Default:
                case TokenType.When:
                case TokenType.If:
                case TokenType.Break:
                    return false;

                case TokenType.Semicolon:
                case TokenType.OpenCurly:
                case TokenType.CloseCurly:
                case TokenType.Let:
                case TokenType.Function:
                case TokenType.Property:
                case TokenType.Return:
                case TokenType.Catch:
                case TokenType.Enum:
                case TokenType.Class:
                case TokenType.Struct:
                case TokenType.Interface:
                case TokenType.Union:
                case TokenType.Where:
                case TokenType.Module:
                case TokenType.Macro:
                case TokenType.Import:
                case TokenType.While:
                case TokenType.For:
                case TokenType.Do:
                case TokenType.Switch:
                case TokenType.Match:
                case TokenType.Constructor:
                    return true;
            }
        }

        return true;
    }

    // A comma is a type position when the list it separates takes types: class/interface inheritance, union case
    // lists and generic constraints. Parameter lists are excluded, because a parameter name follows their comma.
    private static bool IsTypeListItem(List<Token> tokens, int commaIndex)
    {
        if (IsUnionCaseList(tokens, commaIndex))
            return true;

        var opener = FindTypeOpener(tokens, commaIndex - 1);
        if (opener < 0 || tokens[opener].Type != TokenType.Colon || !IsTypeColon(tokens, opener))
            return false;

        return IsTypeListOwner(tokens, opener);
    }

    // A comma or `..` inside the `with` clause of an implement block (`implement BigInteger with i8..i16, string`)
    // separates type items. The clause starts at the `with` token and ends at the block, a semicolon or the next
    // declaration.
    private static bool IsWithClauseItem(List<Token> tokens, int separatorIndex)
    {
        for (var i = separatorIndex - 1; i >= 0; i--)
        {
            switch (tokens[i].Type)
            {
                case TokenType.With:
                    return true;

                case TokenType.Semicolon:
                case TokenType.OpenCurly:
                case TokenType.CloseCurly:
                case TokenType.Implement:
                case TokenType.Let:
                case TokenType.Function:
                case TokenType.Operator:
                case TokenType.Property:
                    return false;
            }
        }

        return false;
    }

    // `union Shape(Circle, ^)` lists types in parentheses behind the union name.
    private static bool IsUnionCaseList(List<Token> tokens, int commaIndex)
    {
        var depth = 0;

        for (var i = commaIndex - 1; i >= 0; i--)
        {
            switch (tokens[i].Type)
            {
                case TokenType.CloseParen:
                    depth++;
                    continue;

                case TokenType.OpenParen:
                    if (depth > 0)
                    {
                        depth--;
                        continue;
                    }

                    return i >= 2 && tokens[i - 1].Type == TokenType.Identifier
                                    && tokens[i - 2].Type == TokenType.Union;

                case TokenType.Semicolon:
                case TokenType.OpenCurly:
                case TokenType.CloseCurly:
                case TokenType.Let:
                case TokenType.Function:
                    return false;
            }
        }

        return false;
    }

    // Walks back over the tokens of a type expression to the token that opened the position. A nested `<...>` or
    // `(...)` stays inside the type expression; any other token ends the search without a type context.
    private static int FindTypeOpener(List<Token> tokens, int start)
    {
        for (var i = start; i >= 0; i--)
        {
            switch (tokens[i].Type)
            {
                case TokenType.Identifier:
                case TokenType.Dot:
                case TokenType.Pipe:
                case TokenType.Comma:
                case TokenType.Dollar:
                case TokenType.Questionmark:
                case TokenType.Star:
                case TokenType.LessThan:
                case TokenType.GreaterThan:
                case TokenType.OpenParen:
                case TokenType.CloseParen:
                case TokenType.OpenSquare:
                case TokenType.CloseSquare:
                // `where T : class, IDisposable` and `where T : struct` put these constraint keywords in a type list.
                case TokenType.Class:
                case TokenType.Struct:
                    continue;

                case TokenType.Colon:
                case TokenType.Arrow:
                case TokenType.As:
                case TokenType.Is:
                case TokenType.Of:
                    return i;

                default:
                    return -1;
            }
        }

        return -1;
    }

    // Checks that the colon opens a type list rather than a parameter, return type or other single type: the header
    // before it must be a type declaration or a `where` constraint.
    private static bool IsTypeListOwner(List<Token> tokens, int colonIndex)
    {
        for (var i = colonIndex - 1; i >= 0; i--)
        {
            var type = tokens[i].Type;

            if (type is TokenType.Class or TokenType.Struct or TokenType.Interface or TokenType.Enum or TokenType.Where
                or TokenType.Union)
                return true;

            if (type is TokenType.Semicolon or TokenType.OpenCurly or TokenType.CloseCurly or TokenType.Function
                or TokenType.Let or TokenType.Property or TokenType.Macro or TokenType.Module or TokenType.Import)
                return false;
        }

        return false;
    }
}
