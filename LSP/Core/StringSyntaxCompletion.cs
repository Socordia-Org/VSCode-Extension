using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Offers the syntax names inside `@StringSyntax("…")`, the names of the C# `StringSyntaxAttribute`.
public static class StringSyntaxCompletion
{
    // The syntax names the compiler accepts. They match the values of the C# `StringSyntaxAttribute`.
    private static readonly string[] SyntaxNames =
    [
        "C#", "F#", "Visual Basic", "CompositeFormat", "DateOnlyFormat", "DateTimeFormat", "EnumFormat", "GuidFormat",
        "Json", "NumericFormat", "Regex", "TimeOnlyFormat", "TimeSpanFormat", "Uri", "Xml",
    ];

    // Whether the caret is inside the string of `@StringSyntax("…")`, such as `@StringSyntax("Re|`.
    public static bool IsStringSyntaxName(string text, int offset)
    {
        if (offset <= 0 || offset > text.Length)
            return false;

        // Walk back over the string the caret is in: the opening quote, then the `(` and the attribute name before it.
        var quote = text.LastIndexOf('"', offset - 1);
        if (quote < 0 || text.LastIndexOf('\n', offset - 1) > quote)
            return false;

        var open = LastNonSpace(text, quote);
        if (open < 0 || text[open] != '(')
            return false;

        var nameEnd = LastNonSpace(text, open);
        if (nameEnd < 0)
            return false;

        var nameStart = nameEnd;
        while (nameStart > 0 && TextSearch.IsIdentifierPart(text[nameStart - 1]))
            nameStart--;

        return nameStart > 0 && text[nameStart - 1] == '@' && text[nameStart..(nameEnd + 1)] == "StringSyntax";
    }

    public static IEnumerable<CompletionItem> GetItems() =>
        SyntaxNames.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.EnumMember,
            InsertText = name,
        });

    private static int LastNonSpace(string text, int index)
    {
        var i = index - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i]))
            i--;

        return i;
    }
}
