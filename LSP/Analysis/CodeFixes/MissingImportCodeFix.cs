namespace Socordia.LSP.Analysis;

// Repairs SOC001 by adding an import for the namespace the analyzer found, at the top of the document.
public sealed class MissingImportCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [MissingImportAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Data is not { Length: > 0 } ns)
            yield break;

        // Inserted at the start of the document, so it sits above all declarations and any existing imports.
        var insertAt = 0;
        var statement = $"import {ns};{Environment.NewLine}";

        yield return new CodeFix(
            $"Add 'import {ns}'",
            [new TextChange(insertAt, insertAt, statement)]);
    }
}
