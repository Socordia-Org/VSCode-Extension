using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;

namespace Socordia.LSP.Analysis;

public sealed class ExhaustivenessCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [ExhaustivenessAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Payload is not ExhaustivenessMissingCases plan)
            yield break;

        if (finding.Node is not (MatchExpression or MatchStatement))
            yield break;

        var node = finding.Node;
        var span = node.Span ?? finding.Span;
        var newline = documentText.Contains("\r\n") ? "\r\n" : "\n";
        var indentUnit = documentText.Contains("\n\t") || documentText.StartsWith('\t') ? "\t" : "    ";
        var isExpression = node is MatchExpression;

        if (BraceEdit(documentText, span, plan, newline, indentUnit, isExpression) is not { } edit)
            yield break;

        var title = plan.Kind == ExhaustivenessMissingKind.CatchAll ? "Add catch-all case" : "Add missing cases";
        yield return new CodeFix(title, [edit]);
    }

    private static TextChange? BraceEdit(string text, (int Start, int End) span, ExhaustivenessMissingCases plan,
        string newline, string indentUnit, bool isExpression)
    {
        var end = Math.Clamp(span.End, 0, text.Length);
        var start = Math.Clamp(span.Start, 0, end);
        var index = end - 1;
        while (index >= start && (char.IsWhiteSpace(text[index]) || text[index] == ';'))
            index--;

        if (index < start || text[index] != '}')
            return null;

        var brace = index;
        var lineStart = RuleSupport.LineStart(text, brace);
        var linePrefix = text[lineStart..brace];
        var blockIndent = LeadingWhitespaceOfLine(text, start);

        if (linePrefix.Trim().Length == 0)
        {
            var caseIndent = linePrefix + indentUnit;
            var lines = CaseLines(plan, caseIndent, indentUnit, isExpression);
            if (lines.Count == 0)
                return null;

            return new TextChange(lineStart, lineStart, string.Join(newline, lines) + newline);
        }

        var inlineIndent = blockIndent + indentUnit;
        var inlineLines = CaseLines(plan, inlineIndent, indentUnit, isExpression);
        if (inlineLines.Count == 0)
            return null;

        return new TextChange(brace, brace, newline + string.Join(newline, inlineLines) + newline + blockIndent);
    }

    private static List<string> CaseLines(ExhaustivenessMissingCases plan, string indent, string indentUnit,
        bool isExpression)
    {
        var lines = new List<string>();
        var patterns = PatternTexts(plan);
        if (isExpression)
        {
            if (string.IsNullOrWhiteSpace(plan.ResultType))
                return lines;

            foreach (var pattern in patterns)
                lines.Add($"{indent}{pattern} => default({plan.ResultType}),");

            return lines;
        }

        var bodyIndent = indent + indentUnit;
        foreach (var pattern in patterns)
        {
            lines.Add(plan.Kind == ExhaustivenessMissingKind.CatchAll
                ? $"{indent}default:"
                : $"{indent}case {pattern}:");
            AppendBody(lines, plan, bodyIndent);
        }

        return lines;
    }

    private static void AppendBody(List<string> lines, ExhaustivenessMissingCases plan, string bodyIndent)
    {
        if (!string.IsNullOrWhiteSpace(plan.ReturnType)
            && !string.Equals(plan.ReturnType, "none", StringComparison.OrdinalIgnoreCase))
        {
            lines.Add($"{bodyIndent}return default({plan.ReturnType});");
        }
        else
        {
            lines.Add($"{bodyIndent}return;");
        }
    }

    private static IReadOnlyList<string> PatternTexts(ExhaustivenessMissingCases plan)
    {
        if (plan.Kind == ExhaustivenessMissingKind.CatchAll)
            return ["_"];

        if (plan.Kind == ExhaustivenessMissingKind.Variants)
            return plan.Cases;

        if (!string.IsNullOrWhiteSpace(plan.EnumType))
            return plan.Cases.Select(value => $"{plan.EnumType}::{value}").ToList();

        return plan.Cases;
    }

    private static string LeadingWhitespaceOfLine(string text, int position)
    {
        var lineStart = RuleSupport.LineStart(text, position);
        var end = lineStart;
        while (end < text.Length && end < position && text[end] is ' ' or '\t')
            end++;

        return text[lineStart..end];
    }
}
