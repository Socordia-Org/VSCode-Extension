using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

// SOC005: a local variable is declared in a function body but never read.
public sealed class UnusedLocalAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor = new("SOC005", "Unused local", MessageSeverity.Warning);

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        foreach (var function in RuleSupport.Descendants(context.Unit.Declarations).OfType<FunctionDefinition>())
        {
            if (function.Body is null)
                continue;

            var reads = RuleSupport.Descendants(function.Body).OfType<Identifier>()
                .Select(i => i.Name)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var variable in function.Body.Children.OfType<VariableStatement>())
            {
                if (variable.Span is not { } span || reads.Contains(variable.Name))
                    continue;

                context.Report(Descriptor, $"'{variable.Name}' is never used.", span, data: variable.Name);
            }
        }
    }
}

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