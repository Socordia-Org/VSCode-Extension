using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// Interpolated string holes are expressions inside a string literal. Completion treats a caret in a hole as code,
// while plain string text stays quiet.
public static class InterpolatedStringCompletion
{
    public static bool IsInHole(string text, int offset)
    {
        if (offset <= 0 || offset > text.Length || !TryGetStringStart(text, offset, out var quote, out var stringStart))
            return false;

        // Only double-quoted strings interpolate; single quotes are character literals.
        if (quote != '"')
            return false;

        return IsInBraceHole(text, stringStart, offset) || IsInSimpleHole(text, stringStart, offset);
    }

    private static bool TryGetStringStart(string text, int offset, out char quote, out int stringStart)
    {
        quote = '\0';
        stringStart = -1;

        var lineStart = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        for (var i = lineStart; i < offset; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == quote)
                {
                    quote = '\0';
                    stringStart = -1;
                }

                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                stringStart = i;
            }
        }

        return quote != '\0';
    }

    // `${ ... }` starts an expression hole that may contain braces and nested strings.
    private static bool IsInBraceHole(string text, int stringStart, int offset)
    {
        for (var i = stringStart + 1; i < offset; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] != '$' || i + 1 >= offset || text[i + 1] != '{')
                continue;

            var close = InterpolatedStringParser.FindClosingBrace(text, i + 1);
            if (close < 0 || close >= offset)
                return true;

            i = close;
        }

        return false;
    }

    // `$name` and a member chain typed after it, such as `$name.` or `$name.fi`.
    private static bool IsInSimpleHole(string text, int stringStart, int offset)
    {
        var runStart = offset;
        while (runStart > stringStart + 1 && IsHoleChainChar(text[runStart - 1]))
            runStart--;

        var dollar = runStart - 1;
        if (dollar <= stringStart || text[dollar] != '$' || IsEscaped(text, dollar))
            return false;

        if (runStart == dollar + 1)
            return true;

        var first = text[dollar + 1];
        return first == '_' || char.IsLetter(first);
    }

    private static bool IsHoleChainChar(char c) => c == '.' || c == '_' || char.IsLetterOrDigit(c);

    private static bool IsEscaped(string text, int index)
    {
        var backslashes = 0;
        for (var i = index - 1; i >= 0 && text[i] == '\\'; i--)
            backslashes++;

        return backslashes % 2 == 1;
    }
}
