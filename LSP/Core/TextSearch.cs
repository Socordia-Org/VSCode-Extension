namespace Socordia.LSP.Core;

// Helper for finding whole words in a document. A span often covers a whole declaration, so the part that spells
// the name is looked up inside it.
public static class TextSearch
{
    public static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    public static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    public static bool IsIdentifierOrDot(char c) => IsIdentifierPart(c) || c == '.';

    // The position where the type arguments before a `(` or `::` start, given the position after their closing `>`.
    // Nested angle brackets are matched; without a matching `<` the end is returned unchanged.
    public static int SkipTypeArguments(string text, int end)
    {
        var depth = 0;
        for (var i = end - 1; i >= 0; i--)
        {
            if (text[i] == '>')
                depth++;
            else if (text[i] == '<' && --depth == 0)
                return i;
        }

        return end;
    }

    // The receiver text before `receiver.Method(`, or null when the call is not a member call.
    public static string? ReceiverBefore(string text, int calleeStart)
    {
        var index = Math.Clamp(calleeStart, 0, text.Length);
        while (index > 0 && char.IsWhiteSpace(text[index - 1]))
            index--;

        if (index == 0 || text[index - 1] != '.')
            return null;

        var end = index - 1;
        var start = end;
        while (start > 0 && IsIdentifierOrDot(text[start - 1]))
            start--;

        return start < end ? text[start..end] : null;
    }

    // The name of the type before `::` in `Name<T, ...>::member(`, without its type arguments, or null when the call
    // has no `::` in front of it.
    public static string? TypeBeforeConstructorCall(string text, int calleeStart)
    {
        var index = Math.Clamp(calleeStart, 0, text.Length);
        while (index > 0 && char.IsWhiteSpace(text[index - 1]))
            index--;

        if (index < 2 || text[index - 1] != ':' || text[index - 2] != ':')
            return null;

        var end = index - 2;
        if (end > 0 && text[end - 1] == '>')
            end = SkipTypeArguments(text, end);

        var start = end;
        while (start > 0 && IsIdentifierPart(text[start - 1]))
            start--;

        return start < end ? text[start..end] : null;
    }

    // The identifier that surrounds the given offset, or that ends right before it. Null when the offset is not on
    // a name, which is what punctuation and whitespace give.
    public static (int Start, int End)? WordAt(string text, int offset)
    {
        var index = Math.Clamp(offset, 0, text.Length);

        // At the end of a word the editor reports the position after its last character, so use that character.
        if (index >= text.Length || !IsIdentifierPart(text[index]))
        {
            if (index == 0 || !IsIdentifierPart(text[index - 1]))
                return null;

            index--;
        }

        var start = index;
        while (start > 0 && IsIdentifierPart(text[start - 1]))
            start--;

        var end = index;
        while (end + 1 < text.Length && IsIdentifierPart(text[end + 1]))
            end++;

        if (!IsIdentifierStart(text[start]))
            return null;

        return (start, end + 1);
    }

    // Finds the first whole-word occurrence of a name between the given offsets, so `len` does not match in `length`.
    public static (int Start, int End)? FindWord(string text, string name, int from, int limit)
    {
        if (name.Length == 0)
            return null;

        var offset = Math.Max(from, 0);
        var end = Math.Min(limit, text.Length);

        while (offset + name.Length <= end)
        {
            var found = text.IndexOf(name, offset, StringComparison.Ordinal);

            if (found < 0 || found + name.Length > end)
                return null;

            if (IsBoundary(text, found - 1) && IsBoundary(text, found + name.Length))
                return (found, found + name.Length);

            offset = found + 1;
        }

        return null;
    }

    // Every whole-word occurrence of the name that is code and not comment or text. One pass over the document, so
    // counting the uses of a name stays linear in its length.
    public static IEnumerable<(int Start, int End)> FindWords(string text, string name)
    {
        if (name.Length == 0)
            yield break;

        var state = ScanState.Code;
        var holes = new Stack<int>();
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];

            // A `${...}` hole inside a string is code, so a name in it is a use. Its braces decide where it ends.
            if (state == ScanState.Code && holes.Count > 0)
            {
                if (c == '{')
                    holes.Push(holes.Pop() + 1);
                else if (c == '}')
                {
                    var depth = holes.Pop() - 1;
                    if (depth == 0)
                    {
                        state = ScanState.String;
                    }
                    else
                    {
                        holes.Push(depth);
                    }

                    i++;
                    continue;
                }
            }

            switch (state)
            {
                case ScanState.LineComment:
                    if (c == '\n')
                        state = ScanState.Code;
                    break;

                case ScanState.BlockComment:
                    if (c == '*' && i + 1 < text.Length && text[i + 1] == '/')
                    {
                        state = ScanState.Code;
                        i++;
                    }

                    break;

                case ScanState.String:
                    if (c == '\\')
                        i++;
                    else if (c == '$' && i + 1 < text.Length && text[i + 1] == '{')
                    {
                        holes.Push(1);
                        state = ScanState.Code;
                        i += 2;
                        continue;
                    }
                    else if (c == '"')
                        state = ScanState.Code;
                    break;

                case ScanState.Char:
                    if (c == '\\')
                        i++;
                    else if (c == '\'')
                        state = ScanState.Code;
                    break;

                default:
                    if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                    {
                        state = ScanState.LineComment;
                        i++;
                        break;
                    }

                    if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                    {
                        state = ScanState.BlockComment;
                        i++;
                        break;
                    }

                    if (c == '"')
                    {
                        state = ScanState.String;
                        break;
                    }

                    if (c == '\'')
                    {
                        state = ScanState.Char;
                        break;
                    }

                    if (IsIdentifierStart(c) && (i == 0 || !IsIdentifierPart(text[i - 1]))
                        && string.CompareOrdinal(text, i, name, 0, name.Length) == 0
                        && IsBoundary(text, i + name.Length))
                    {
                        yield return (i, i + name.Length);
                        i += name.Length;
                        continue;
                    }

                    break;
            }

            i++;
        }
    }

    // True when the offset lies in a comment or a string/char literal, where a word is text and not a name.
    public static bool IsInTriviaOrLiteral(string text, int offset)
    {
        var limit = Math.Clamp(offset, 0, text.Length);
        var state = ScanState.Code;
        var holes = new Stack<int>();

        for (var i = 0; i < limit; i++)
        {
            var c = text[i];

            // Inside a `${...}` hole of a string the text is code, so the offset there is not trivia or literal.
            if (state == ScanState.Code && holes.Count > 0)
            {
                if (c == '{')
                    holes.Push(holes.Pop() + 1);
                else if (c == '}')
                {
                    var depth = holes.Pop() - 1;
                    if (depth == 0)
                        state = ScanState.String;
                    else
                        holes.Push(depth);
                }

                continue;
            }

            switch (state)
            {
                case ScanState.LineComment:
                    if (c == '\n')
                        state = ScanState.Code;
                    break;

                case ScanState.BlockComment:
                    if (c == '*' && i + 1 < text.Length && text[i + 1] == '/')
                    {
                        state = ScanState.Code;
                        i++;
                    }

                    break;

                case ScanState.String:
                    if (c == '\\')
                        i++;
                    else if (c == '$' && i + 1 < text.Length && text[i + 1] == '{')
                    {
                        holes.Push(1);
                        state = ScanState.Code;
                        i++;
                    }
                    else if (c == '"')
                        state = ScanState.Code;
                    break;

                case ScanState.Char:
                    if (c == '\\')
                        i++;
                    else if (c == '\'')
                        state = ScanState.Code;
                    break;

                default:
                    if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                    {
                        state = ScanState.LineComment;
                        i++;
                    }
                    else if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                    {
                        state = ScanState.BlockComment;
                        i++;
                    }
                    else if (c == '"')
                    {
                        state = ScanState.String;
                    }
                    else if (c == '\'')
                    {
                        state = ScanState.Char;
                    }

                    break;
            }
        }

        return state is ScanState.LineComment or ScanState.BlockComment or ScanState.String or ScanState.Char;
    }

    private static bool IsBoundary(string text, int index) =>
        index < 0 || index >= text.Length || !IsIdentifierPart(text[index]);

    private enum ScanState
    {
        Code,
        LineComment,
        BlockComment,
        String,
        Char
    }
}
