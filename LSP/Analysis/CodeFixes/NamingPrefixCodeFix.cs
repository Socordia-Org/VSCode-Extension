using System.Text.RegularExpressions;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Repairs SOC019 by renaming the declaration to the name the analyzer computed. Every whole-word occurrence of the old name
// in the document is renamed too, so the references keep pointing at the declaration. Other documents are not changed.
public sealed class NamingPrefixCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [NamingPrefixAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var (start, end) = finding.Span;
        if (finding.Data is not { Length: > 0 } newName || start < 0 || end > documentText.Length || start >= end)
            yield break;

        var name = documentText[start..end];
        if (name == newName)
            yield break;

        var changes = Regex.Matches(documentText, $@"\b{Regex.Escape(name)}\b")
            .Select(match => new TextChange(match.Index, match.Index + match.Length, newName))
            .ToList();

        if (changes.Count == 0)
            yield break;

        yield return new CodeFix($"Rename to '{newName}'", changes);
    }
}