namespace Socordia.LSP.Analysis;

// Repairs SOC017 by removing the empty lines beyond the first, so one blank line remains.
public sealed class ExtraBlankLinesCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [ExtraBlankLinesAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var (start, end) = finding.Span;
        if (start < 0 || end > documentText.Length || start >= end)
            yield break;

        yield return new CodeFix("Remove extra blank lines", [new TextChange(start, end, string.Empty)]);
    }
}