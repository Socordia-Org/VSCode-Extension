using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

// Wraps the mixed operators in parentheses, which removes the ambiguity SOC008 reports.
public sealed class MixedOperatorsCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [MixedOperatorsAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Span.Start < 0 || finding.Span.End > documentText.Length || finding.Span.End <= finding.Span.Start)
            yield break;

        yield return new CodeFix("Add parentheses around the expression",
            [new TextChange(finding.Span.Start, finding.Span.Start, "("), new TextChange(finding.Span.End, finding.Span.End, ")")]);
    }
}
