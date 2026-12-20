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
            """
    };

    public static string? For(string keyword) => Docs.GetValueOrDefault(keyword);
}
