using Socordia.CodeAnalysis.AST.Statements;

namespace Socordia.LSP.Analysis;

public sealed class EmptyBlockCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [EmptyBlockAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Node is not IfStatement statement || statement.ElseBlock.Children.Count > 0)
            yield break;

        var span = statement.Span ?? finding.Span;
        var start = RuleSupport.LineStart(documentText, span.Start);
        var end = RuleSupport.LineEndIncludingBreak(documentText, span.End);

        yield return new CodeFix("Remove empty if", [new TextChange(start, end, string.Empty)]);
    }
}
