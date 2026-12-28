using MrKWatkins.Ast.Position;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.Parsing;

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
        if (BraceEdit(documentText, span, plan, newline, indentUnit, node is MatchExpression) is not { } edit)
            yield break;

        List<TextChange> edits = [edit];
        if (node is MatchExpression expression && expression.Arms.Count > 0)
        {
            var tokens = new Lexer().Tokenize(new TextFile("match.scs", documentText));
            var last = tokens.LastOrDefault(token => token.Start >= span.Start && token.End <= edit.Start
                && token.Type is not (TokenType.DocComment or TokenType.EOF));
            if (last is null)
                yield break;
            if (last.Type != TokenType.Comma)
            {
                if (last.End == edit.Start)
                    edits[0] = new TextChange(edit.Start, edit.End, "," + edit.NewText);
                else
                    edits.Add(new TextChange(last.End, last.End, ","));
            }
        }

        var title = plan.Kind == ExhaustivenessMissingKind.CatchAll ? "Add catch-all case" : "Add missing cases";
        yield return new CodeFix(title, edits);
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
