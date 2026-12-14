using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

public sealed class UnusedParameterCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [UnusedParameterAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Data is not { Length: > 0 } name)
            yield break;

        var start = finding.Span.Start;
        var nameStart = documentText.IndexOf(name, start, StringComparison.Ordinal);
        if (nameStart < 0)
            yield break;

        yield return new CodeFix("Prefix the parameter with _", [new TextChange(nameStart, nameStart, "_")]);
    }
}
