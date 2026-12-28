using System.Text.RegularExpressions;

namespace Socordia.LSP.Core;

// Explains a selected part of a query, clause by clause, in the order it is written. The clauses are found by their
// keyword at the start of a line or after a space, so a selection of a whole query or of some of its clauses reads the
// same way.
public static class SelectionExplainer
{
    // A clause keyword is a whole word. `from` and `select` also start a new clause after a line break in a formatted
    // query, so the split is on the word, not on the line.
    private static readonly Regex ClauseStart = new(
        @"(?<![\w.])(from|where|let|select|orderby|join|group|distinct|skip|take|reverse|chunk|collect|aggregate)(?![\w])",
        RegexOptions.Compiled);

    public static string Explain(string selection)
    {
        var text = selection.Trim();
        if (text.Length == 0)
            return "Select a part of a query to explain it.";

        var matches = ClauseStart.Matches(text).ToList();
        if (matches.Count == 0)
            return $"The selection does not start with a query clause. It is an ordinary expression:\n\n```scs\n{text}\n```";

        var lines = new List<string>();
        for (var index = 0; index < matches.Count; index++)
        {
            var start = matches[index].Index;
            var end = index + 1 < matches.Count ? matches[index + 1].Index : text.Length;
            var clause = text[start..end].Trim().TrimEnd(';').Trim();
            var keyword = matches[index].Value;
            lines.Add($"- **{keyword}**: {Describe(keyword, clause)}\n\n  ```scs\n  {clause}\n  ```");
        }

        return $"The selection runs these clauses in order:\n\n{string.Join("\n", lines)}";
    }

    // What one clause does, with the part of the selection it reads. Each description says what the clause does to the
    // results of the clauses before it.
    private static string Describe(string keyword, string clause) => keyword switch
    {
        "from" => "takes each element of the source and binds it to the variable, so the clauses after it work on those elements.",
        "where" => "keeps only the elements for which the condition is true. Each `where` filters the results of the ones before it.",
        "let" => "binds a value to a name for the clauses after it.",
        "select" => "ends the query with one result per element.",
        "orderby" => "sorts the elements by the key. Each later key breaks ties of the keys before it.",
        "join" => "pairs each element with the elements of the other source whose key equals its key.",
        "group" => "groups the elements by the key. The result is a sequence of groups.",
        "distinct" => "keeps the first element of each key, in the order of the source.",
        "skip" => "drops the first elements of the sorted results, as many as the count says.",
        "take" => "keeps the first elements of the sorted results, as many as the count says.",
        "reverse" => "reverses the order of the results after sorting and paging.",
        "chunk" => "groups the results into arrays of at most the given size.",
        "collect" => "ends the query by collecting its results into the named collection.",
        "aggregate" => "ends the query with a single value, such as its sum, count, minimum, maximum, average, first or last.",
        _ => $"`{clause}` is a query clause."
    };
}
