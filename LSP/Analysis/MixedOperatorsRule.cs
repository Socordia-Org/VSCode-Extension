using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Analysis;

// SOC008: an additive operator is combined with a multiplicative one without parentheses, which reads ambiguously.
// Reported only. The nested operands carry no span, so the text to wrap in parentheses cannot be located reliably.
public sealed class MixedOperatorsAnalyzer : IDiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Descriptor = new("SOC008", "Mixed operators", MessageSeverity.Info);

    public IReadOnlyList<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Descriptor];

    private static readonly HashSet<string> Additive = ["+", "-"];
    private static readonly HashSet<string> Multiplicative = ["*", "/", "%"];

    public void Analyze(AnalysisContext context)
    {
        foreach (var binary in RuleSupport.Descendants(context.Unit.Declarations).OfType<BinaryOperatorExpression>())
        {
            foreach (var operand in binary.Children.OfType<BinaryOperatorExpression>())
            {
                if (!Additive.Contains(binary.Operator) || !Multiplicative.Contains(operand.Operator))
                    continue;

                // Operator nodes carry no span, so the finding uses the nearest ancestor that has one.
                if (SpanOf(binary) is not { } span)
                    continue;

                context.Report(Descriptor,
                    $"Mixing '{binary.Operator}' and '{operand.Operator}' without parentheses. Add parentheses to make the order clear.",
                    span);
            }
        }
    }

    private static (int Start, int End)? SpanOf(AstNode node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (current.Span is { } span)
                return span;
        }

        return null;
    }
}