using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.Operators;

namespace Socordia.LSP.Core;

// The name of an `operator func` is one of the operators the language can overload, such as `add` or `less_than`.
// Typing the name offers those names, so a name the runtime cannot map is not chosen by accident.
public static partial class OperatorNameCompletion
{
    [GeneratedRegex(@"\boperator\s+func\s+[A-Za-z0-9_]*$")]
    private static partial Regex NameOfOperatorFunction();

    // True when the caret is at the name of an operator function: after `operator func` and the part typed so far.
    public static bool IsOperatorName(string text, int offset)
    {
        var before = text[..Math.Clamp(offset, 0, text.Length)];
        return NameOfOperatorFunction().IsMatch(before);
    }

    public static IEnumerable<CompletionItem> GetItems() =>
        OperatorNames.AllNames.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Keyword,
            Detail = "operator name",
            Documentation = "The operator this name overloads, for example `add` for `+`."
        });
}
