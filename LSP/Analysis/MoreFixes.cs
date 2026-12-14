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

// SOC015: a function that is never called in the document and is not a public member. It is reported as a hint, since a
// function called from another document or a library cannot be seen from here.
public sealed class UnusedFunctionAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor =
        new("SOC015", "Unused function", MessageSeverity.Info, "Usage");

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    public void Analyze(AnalysisContext context)
    {
        var calls = RuleSupport.Descendants(context.Unit.Declarations).OfType<CallExpression>()
            .Select(call => call.Callee.Name)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var function in RuleSupport.Descendants(context.Unit.Declarations).OfType<FunctionDefinition>())
        {
            var name = function.Signature.Name.Name;
            if (function.Span is not { } span || name == "main" || name.StartsWith('_') || calls.Contains(name))
                continue;

            if (function.HasModifier(Modifier.Public))
                continue;

            context.Report(Descriptor, $"Function '{name}' is never called in this document.", span, data: name);
        }
    }
}