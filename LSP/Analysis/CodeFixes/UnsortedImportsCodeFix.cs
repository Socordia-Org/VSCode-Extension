using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Repairs SOC016 by sorting the import lines of the reported run, ignoring case, and dropping exact duplicates.
public sealed class UnsortedImportsCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [UnsortedImportsAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var (start, end) = finding.Span;
        var lines = documentText[start..end]
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Trim().Length > 0)
            .DistinctBy(line => line.Trim())
            .OrderBy(line => line.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var sorted = string.Join('\n', lines);
        if (sorted.Length == 0 || sorted == documentText[start..end])
            yield break;

        yield return new CodeFix("Sort imports", [new TextChange(start, end, sorted)]);
    }
}