using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// After `System.` the sub-namespaces and the public types of that namespace fit. The namespace is checked before a
// value of the same name, so `System.` offers the namespace even when a local named `System` exists.
public static partial class NamespaceCompletion
{
    // A dotted name followed by `.` and the partial segment that completion replaces.
    [GeneratedRegex(@"([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)\.[A-Za-z0-9_]*$")]
    private static partial Regex DottedAccess();

    // True when the text before the caret is a dotted name that names a known namespace, so the dot selects a segment
    // of that namespace instead of a member of a value.
    public static bool TryGetNamespace(string text, int offset, IEnumerable<string> assemblies,
        out string namespaceName)
    {
        namespaceName = string.Empty;

        var before = text[..Math.Clamp(offset, 0, text.Length)];
        var match = DottedAccess().Match(before);

        if (!match.Success)
            return false;

        var candidate = match.Groups[1].Value;
        var known = Utils.KnownNamespaces(assemblies).ToHashSet(StringComparer.Ordinal);

        if (!known.Contains(candidate) && !known.Any(ns => ns.StartsWith(candidate + ".", StringComparison.Ordinal)))
            return false;

        namespaceName = candidate;
        return true;
    }

    // The next segments below the namespace, as modules, and the public types declared in it, as classes.
    public static IEnumerable<CompletionItem> GetItems(string namespaceName, IEnumerable<string> assemblies)
    {
        var paths = assemblies.ToList();

        var segments = Utils.SuggestNamespace(namespaceName, paths)
            .Select(item => new CompletionItem
            {
                Label = item.Label,
                Kind = CompletionItemKind.Module,
                Detail = $"{namespaceName}.{item.Label}",
                LabelDetails = new CompletionItemLabelDetails { Detail = "namespace" }
            });

        var types = Utils.TypeNamesInNamespace(namespaceName, paths)
            .Select(name => new CompletionItem
            {
                Label = name,
                Kind = CompletionItemKind.Class,
                Detail = $"{namespaceName}.{name}",
                LabelDetails = new CompletionItemLabelDetails { Detail = "class" }
            });

        return segments
            .Concat(types)
            .DistinctBy(item => item.Label)
            .OrderBy(item => item.Label, StringComparer.Ordinal);
    }
}
