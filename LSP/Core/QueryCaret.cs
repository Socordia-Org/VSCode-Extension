namespace Socordia.LSP.Core;

// Where the caret stands in a query: at the source after `in`, or at the start of a clause. Read from the text before the
// caret on the same line, so it works while the document is still incomplete.
public static class QueryCaret
{
    public enum Position
    {
        None,
        Source,
        Clause,
        Collection
    }

    public static Position At(string text, int offset)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, offset - 1)) + 1;
        var before = text[lineStart..offset];

        // collect is followed by the name of the collection, so only the collection names fit there.
        if (System.Text.RegularExpressions.Regex.IsMatch(before, @"\bcollect\s+(mut\s+)?\w*$"))
            return Position.Collection;

        // A query starts at `from <name>` and needs no `select` before the caret to be open.
        var from = LastQueryFrom(before);
        if (from < 0)
            return Position.None;

        // A `select` ends the query unless `into name` continues it over the result, which opens a new set of clauses.
        var afterFrom = before[from..];
        if (HasOpenSelect(afterFrom))
            return Position.None;

        // The source comes right after `from <name> in`, with only spaces between the keywords and the caret.
        // `from item at index in` names the position of each element too, so the optional `at <name>` is part of the header.
        if (System.Text.RegularExpressions.Regex.IsMatch(afterFrom, @"^from\s+\w+(\s*:\s*[\w<>\[\],\s]+)?(\s+at\s+\w+)?\s+in\s*$"))
            return Position.Source;

        return Position.Clause;
    }

    // The position of the last `from` of the line that starts a query, as a whole word, or -1.
    private static int LastQueryFrom(string before)
    {
        var index = before.LastIndexOf("from ", StringComparison.Ordinal);
        return index > 0 && IsWordChar(before[index - 1]) ? -1 : index;
    }

    // True when the last result (`select` or `aggregate`) is not continued by `into`, so the query has ended with its value.
    private static bool HasOpenSelect(string text)
    {
        var result = Math.Max(text.LastIndexOf(" select", StringComparison.Ordinal),
            text.LastIndexOf(" aggregate", StringComparison.Ordinal));
        if (result < 0)
            return false;

        return !System.Text.RegularExpressions.Regex.IsMatch(text[result..], @"\sinto\s");
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
