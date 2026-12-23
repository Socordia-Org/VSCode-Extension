namespace Socordia.LSP.Analysis;

// Finds where a fix inserts a line above a declaration, past the attributes already written there.
public static class AttributePlacement
{
    // The start of the line above which a new line goes: the declaration's line, moved up over the attributes directly
    // above it, so the new line belongs to the same declaration.
    public static int AboveAttributes(string text, int lineStart)
    {
        while (lineStart > 0)
        {
            var previousStart = RuleSupport.LineStart(text, lineStart - 1);
            if (!text[previousStart..lineStart].TrimStart().StartsWith('@'))
                break;

            lineStart = previousStart;
        }

        return lineStart;
    }
}
