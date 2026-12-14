using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

public sealed class UnusedLocalCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [UnusedLocalAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var start = RuleSupport.LineStart(documentText, finding.Span.Start);
        var end = RuleSupport.LineEndIncludingBreak(documentText, finding.Span.End);

        yield return new CodeFix("Remove unused local", [new TextChange(start, end, string.Empty)]);
    }
}
