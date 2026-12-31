namespace Socordia.LSP.Core;

// The documentation shown when the cursor rests on a keyword that has more to say than its declaration.
public static class KeywordDocumentation
{
    private static readonly Dictionary<string, string> Docs = new(StringComparer.Ordinal)
    {
        ["yield"] = """
            ```scs
            yield return value;
            yield break;
            ```

            `yield return` produces the next value of an iterator and suspends the function until the next value is requested. `yield break` ends the sequence.
            """,
        ["from"] = QueryDoc("from name in source", "Starts a query. Each element of `source` is bound to `name` in turn, and the clauses after it work on those elements.", "from x in values select x * 2"),
        ["where"] = QueryDoc("where predicate", "Keeps only the elements for which `predicate` is true. Several `where` clauses filter one after another, in the order written.", "from x in values where x > 1 select x"),
        ["let"] = QueryDoc("let name = value", "Binds a value to `name` for the clauses after it, so it does not have to be written twice.", "from x in values let double = x * 2 select double"),
        ["select"] = QueryDoc("select value", "Ends the query with one result for each element. `select ... into name` continues the query over those results.", "from x in values select x * x"),
        ["orderby"] = QueryDoc("orderby key [ascending | descending]", "Sorts the elements by `key`. Each further key breaks ties of the keys before it.", "from x in values orderby x descending select x"),
        ["join"] = QueryDoc("join name in source on outer equals inner", "Pairs each element with the elements of `source` whose key equals its key. `join ... into group` keeps the matches as a group.", "from a in lefts join b in rights on a.Id equals b.Id select (a, b)"),
        ["group"] = QueryDoc("group element by key", "Groups the elements by `key`. The result is a sequence of groups, and `into name` continues over them.", "from x in values group x by x % 2 into g select g.Key"),
        ["distinct"] = QueryDoc("distinct by key", "Keeps the first element of each key, in the order of the source.", "from x in values distinct by x select x"),
        ["skip"] = QueryDoc("skip count | while predicate", "Drops the first `count` elements of the sorted results. `skip while predicate` drops elements while `predicate` holds, then keeps the rest.", "from x in values orderby x skip 2 select x"),
        ["take"] = QueryDoc("take count | while predicate", "Keeps the first `count` elements of the sorted results. `take while predicate` keeps elements while `predicate` holds, and stops at the first that fails.", "from x in values orderby x take 3 select x"),
        ["reverse"] = QueryDoc("reverse", "Reverses the results after sorting and paging, so it reverses the page the query selects.", "from x in values orderby x take 3 reverse select x"),
        ["chunk"] = QueryDoc("chunk size [into name]", "Groups the results into arrays of at most `size` elements. `into name` continues the query over each array.", "from x in values chunk 2 into batch select batch.Length"),
        ["collect"] = QueryDoc("collect list | array | mut array | set | dict", "Ends the query by collecting its results: `list` as a `List<T>`, `array` as an immutable array, `mut array` as a mutable array, `set` as a `HashSet<T>`.", "from x in values where x > 1 collect list"),
        ["any"] = QueryDoc("any? predicate", "Ends the query with `true` when at least one result satisfies `predicate`, and `false` otherwise.", "from x in values any? x < 0"),
        ["all"] = QueryDoc("all? predicate", "Ends the query with `true` when every result satisfies `predicate`, and `false` otherwise.", "from x in values all? x > 0"),
        ["contains"] = QueryDoc("contains? value", "Ends the query with `true` when the results hold `value`, and `false` otherwise.", "from x in values contains? 2"),        ["aggregate"] = QueryDoc("aggregate sum | count | min | max | average | first | last", "Ends the query with a single value instead of a sequence. `min`, `max`, `average`, `first` and `last` throw when there are no results.", "from x in values where x > 1 aggregate sum")
    };

    // The documentation of a query keyword: its form, what it does, and a general example of it.
    private static string QueryDoc(string form, string description, string example) => $"""
        ```scs
        {form}
        ```

        {description}

        Example:

        ```scs
        {example};
        ```
        """;

    public static string? For(string keyword) => Docs.GetValueOrDefault(keyword);

    // The operators of an index position, shown when the cursor rests on them. They are not keywords, so the hover
    // looks them up by their text.
    private static readonly Dictionary<string, string> OperatorDocs = new(StringComparer.Ordinal)
    {
        ["^"] = """
            ```scs
            values[^1]
            ```

            In an index position `^n` counts from the end: `^1` is the last element and `^2` the one before it. `^0` is not a valid index.
            """,
        [".."] = """
            ```scs
            values[1..^1]
            ```

            In an index position `a..b` is a slice from `a` up to `b`, without the element at `b`. The bounds can be counted from the end with `^`.
            """,
        ["..<"] = """
            ```scs
            values[1..<3]
            ```

            In an index position `a..<b` is a slice from `a` up to `b`, without the element at `b`. It behaves the same as `..` there.
            """
    };

    // The documentation of an operator at the cursor, or null when the text is not one of them.
    public static string? ForOperator(string text) => OperatorDocs.GetValueOrDefault(text);
}
