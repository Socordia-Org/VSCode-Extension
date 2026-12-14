namespace Socordia.LSP.Analysis;

// Repairs SOC018 by removing the spaces and tabs at the end of the reported line.
public sealed class TrailingWhitespaceCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [TrailingWhitespaceAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var (start, end) = finding.Span;
        if (start < 0 || end > documentText.Length || start >= end)
            yield break;

        yield return new CodeFix("Remove trailing whitespace", [new TextChange(start, end, string.Empty)]);
    }
}