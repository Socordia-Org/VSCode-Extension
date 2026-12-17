using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.Analysis;

// Repairs SOC028 by adding `async` to the function that awaits, so the await is allowed where it stands.
public sealed class AwaitOutsideAsyncCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [AwaitOutsideAsyncAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Node is not FunctionDefinition function || function.Span is not { } span)
            yield break;

        // `async` goes in front of `func`, after any other modifiers on the line. The span starts at the declaration, so
        // its first `func` keyword is the position to insert at.
        var funcIndex = documentText.IndexOf("func", span.Start, StringComparison.Ordinal);
        if (funcIndex < 0 || funcIndex >= span.End)
            yield break;

        yield return new CodeFix("Add 'async' to the function", [new TextChange(funcIndex, funcIndex, "async ")]);
    }
}
