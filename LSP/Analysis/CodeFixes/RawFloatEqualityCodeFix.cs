namespace Socordia.LSP.Analysis;

// Replaces `==` on floating-point operands with the tolerance operator `~==`. There is no `!~==`, so `!=` is not offered.
public sealed class RawFloatEqualityCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [RawFloatEqualityAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Data != "==")
            yield break;

        var (start, end) = finding.Span;
        var operatorAt = documentText.IndexOf("==", start, end - start, StringComparison.Ordinal);
        if (operatorAt < 0)
            yield break;

        yield return new CodeFix("Use '~==' with the default tolerance",
            [new TextChange(operatorAt, operatorAt + 2, "~==")]);
    }
}
