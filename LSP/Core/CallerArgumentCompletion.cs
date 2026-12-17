using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Core;

// Offers the parameter names of the signature inside `@CallerArgumentExpression("…")` and `@CallerArgumentName("…")`.
// The marker names another parameter of the same signature, so those names are what fits there.
public static class CallerArgumentCompletion
{
    private static readonly string[] Markers = ["CallerArgumentExpression", "CallerArgumentName"];

    // Whether the caret is inside the string of one of the caller-info annotations, such as `@CallerArgumentName("val|`.
    public static bool IsCallerArgumentName(string text, int offset)
    {
        if (offset <= 0 || offset > text.Length)
            return false;

        // Walk back over the string the caret is in: the opening quote, then the `(` and the annotation name before it.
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

        var name = text[nameStart..(nameEnd + 1)];
        return nameStart > 0 && text[nameStart - 1] == '@' && Markers.Contains(name);
    }

    // The parameter names of the function the annotation belongs to, the caller-info marker's own parameter excluded.
    public static IEnumerable<CompletionItem> GetItems(IReadOnlyList<AstNode> matchings)
    {
        var function = matchings.OfType<FunctionDefinition>().LastOrDefault();
        if (function is null)
            return [];

        return function.Signature.Parameters
            .Select(parameter => parameter.Name)
            .Select(name => new CompletionItem
            {
                Label = name,
                Kind = CompletionItemKind.Variable,
                InsertText = name,
            });
    }

    private static int LastNonSpace(string text, int index)
    {
        var i = index - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i]))
            i--;

        return i;
    }
}
