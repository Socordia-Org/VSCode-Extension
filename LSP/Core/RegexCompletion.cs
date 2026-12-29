using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// Offers regex constructs inside a string that is passed to a parameter marked `@StringSyntax("Regex")`, as the C#
// editor does for `StringSyntaxAttribute.Regex`.
public static class RegexCompletion
{
    // Each entry is the snippet inserted and a short description, the same constructs the C# editor offers.
    private static readonly (string Insert, string Detail)[] Constructs =
    [
        (".", "Any character except \\n"),
        ("^", "Start of string or line"),
        ("$", "End of string or line"),
        ("[character_group]", "Positive character group"),
        ("[^character_group]", "Negative character group"),
        ("[first-last]", "Range of characters"),
        ("[base_group-[excluded_group]]", "Character class subtraction"),
        ("\\b", "Word boundary"),
        ("\\B", "Not a word boundary"),
        ("\\d", "Decimal digit character"),
        ("\\D", "Any character that is not a decimal digit"),
        ("\\w", "Word character"),
        ("\\W", "Any character that is not a word character"),
        ("\\s", "White-space character"),
        ("\\S", "Any character that is not white space"),
        ("\\n", "New line"),
        ("\\r", "Carriage return"),
        ("\\t", "Tab"),
        ("\\p{name}", "Unicode category or unicode block"),
        ("\\P{name}", "Any character not in the Unicode category or block"),
        ("\\k<name>", "Named backreference"),
        ("(group)", "Capturing group"),
        ("(?:group)", "Non-capturing group"),
        ("(?<name>group)", "Named capturing group"),
        ("(?=group)", "Positive lookahead"),
        ("(?!group)", "Negative lookahead"),
        ("(?<=group)", "Positive lookbehind"),
        ("(?<!group)", "Negative lookbehind"),
        ("*", "Zero or more"),
        ("+", "One or more"),
        ("?", "Zero or one"),
        ("{n}", "Exactly n occurrences"),
        ("{n,}", "At least n occurrences"),
        ("{n,m}", "Between n and m occurrences"),
        ("|", "Alternation"),
    ];

    public static IEnumerable<CompletionItem> GetItems() =>
        Constructs.Select(construct => new CompletionItem
        {
            Label = construct.Insert,
            Detail = construct.Detail,
            Kind = CompletionItemKind.Snippet,
            InsertText = construct.Insert,
        });
}
