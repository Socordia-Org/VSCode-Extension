using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Completion of the member selection in `includes MemberNames(…)` and `includes StagedBuilder(…)`: the members of the
// type that are not selected yet. Read from the text, so it works while the list is still being written.
internal static class MemberSelectionCompletion
{
    private static readonly Regex Selection = new(
        """\b(?:class|struct)\s+(?<type>\w+)[^{};]*?\bincludes\b[^{};]*?\b(?<mixin>MemberNames|StagedBuilder)\(\s*(?<selected>(?:\w+\s*,\s*)*)\w*$""",
        RegexOptions.Compiled);

    public static bool IsArgument(string text, int offset) => Match(text, offset).Success;

    public static IReadOnlyList<CompletionItem> GetItems(CompilationUnit? current, IReadOnlyList<CompilationUnit> units,
        string text, int offset, IReadOnlyList<string> assemblies)
    {
        var match = Match(text, offset);
        if (!match.Success)
            return [];

        var selected = match.Groups["selected"].Value
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);

        // The unfinished list can hide the type's body from the parser, so the document is also read without the list.
        var caret = Math.Clamp(offset, 0, text.Length);
        var open = text.LastIndexOf('(', Math.Max(0, caret - 1));
        var lineEnd = text.IndexOf('\n', caret);
        var lineRest = text[caret..(lineEnd < 0 ? text.Length : lineEnd)];
        var close = lineRest.IndexOf(')');
        var after = close >= 0 ? caret + close + 1 : caret;
        var recovered = CompilationUnit.FromText(current?.Document.Name ?? "caret.scs", text[..open] + text[after..]);

        return MixinTypeReference
            .Members(match.Groups["type"].Value, recovered, units.Where(unit => unit != current).ToList(), assemblies,
                // A builder also sets private fields, while only public names are listed.
                publicOnly: match.Groups["mixin"].Value == "MemberNames")
            .Where(item => !selected.Contains(item.Label))
            .ToList();
    }

    private static Match Match(string text, int offset) =>
        Selection.Match(text[..Math.Clamp(offset, 0, text.Length)]);
}
