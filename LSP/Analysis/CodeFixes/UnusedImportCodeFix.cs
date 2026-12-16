using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;

namespace Socordia.LSP.Analysis;

public sealed class UnusedImportCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [UnusedImportAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        var start = RuleSupport.LineStart(documentText, finding.Span.Start);
        var end = RuleSupport.LineEndIncludingBreak(documentText, finding.Span.End);

        yield return new CodeFix("Remove unused import", [new TextChange(start, end, string.Empty)]);
    }
}
