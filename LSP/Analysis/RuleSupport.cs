using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Helpers shared by the standard rules.
internal static class RuleSupport
{
    // Every node below the given node, the node included.
    public static IEnumerable<AstNode> Descendants(AstNode node)
    {
        yield return node;

        foreach (var child in node.Children)
        foreach (var inner in Descendants(child))
            yield return inner;
    }

    // The offset of the start of the line that contains the given offset.
    public static int LineStart(string text, int offset)
    {
        var index = offset;
        while (index > 0 && text[index - 1] != '\n')
            index--;
        return index;
    }

    // The offset just past the line break that follows the given offset, so a whole line can be removed.
    public static int LineEndIncludingBreak(string text, int offset)
    {
        var end = offset;
        while (end < text.Length && (text[end] == '\r' || text[end] == '\n'))
            end++;
        return end;
    }
}