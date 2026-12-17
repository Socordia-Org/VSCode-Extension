using Socordia.CodeAnalysis.Validation;
using Socordia.LSP.Core;

namespace Socordia.LSP.Analysis;

// Suppresses the finding with a `@SuppressMessage` on the declaration it is written on. A suppression needs a
// justification, so the fix writes a placeholder the author replaces.
public sealed class SuppressMessageCodeFix : ICodeFixProvider
{
    private const string Category = "Socordia";

    // Every built-in analyzer can be suppressed, so the fix applies to each of their diagnostics.
    public IReadOnlyList<string> FixableDiagnosticIds { get; } =
        [.. BuiltIn.All.SelectMany(analyzer => analyzer.SupportedDiagnostics).Select(descriptor => descriptor.Id)];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var start = AnnotationPlacement.AboveAnnotations(documentText, RuleSupport.LineStart(documentText, finding.Span.Start));
        var indent = new string([.. documentText.Skip(start).TakeWhile(c => c == ' ' || c == '\t')]);
        var id = finding.Descriptor.Id;

        // The annotation goes above the other annotations, because a suppression covers the declaration it is written on.
        var line = $"{indent}@{SuppressMessage.AnnotationName}(\"{Category}\", \"{id}\", " +
                   "Justification = \"TODO: explain why this is suppressed.\")";

        yield return new CodeFix($"Suppress {id} with SuppressMessage",
            [new TextChange(start, start, line + Environment.NewLine)]);
    }
}
