using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Expressions;

namespace Socordia.LSP.Analysis;

// Breaks a chain of member calls onto separate lines: `a.B().C()` becomes `a`, then `.B()` and `.C()` on their own
// lines, indented one level beyond the line the chain starts on. A chain needs at least two calls, so a single call or a
// plain member access is left as it is. The parts between the calls are only replaced when they hold the dot and
// whitespace, so an argument or a comment between two steps keeps the refactoring away from the chain.
public sealed class BreakChainedCallsRefactoring : IRefactoringProvider
{
    private const string Indent = "    ";

    public string Title => "Put chained calls on separate lines";

    public CodeFix? Refactor(CompilationUnit unit, string documentText)
    {
        var changes = new List<TextChange>();
        var newline = documentText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n"
            : documentText.Contains('\n') ? "\n"
            : Environment.NewLine;

        foreach (var access in AstTraversal.DescendantsAndSelfDistinct(unit.Declarations)
                     .OfType<BinaryOperatorExpression>()
                     .Where(expression => expression.Operator == "."))
        {
            // A member access inside another chain belongs to the outer chain's rewrite.
            if (access.Parent is BinaryOperatorExpression { Operator: "." })
                continue;

            var steps = new List<BinaryOperatorExpression>();
            AstNode current = access;

            while (current is BinaryOperatorExpression { Operator: "." } member)
            {
                steps.Add(member);
                current = member.Left;
            }

            steps.Reverse();

            if (steps.Count(step => step.Right is CallExpression) < 2)
                continue;

            if (steps[0].Left.Span is not { } chainStart)
                continue;

            var indent = LineIndent(documentText, chainStart.Start) + Indent;
            var chainChanges = new List<TextChange>();
            var usable = true;

            foreach (var step in steps)
            {
                if (step.Left.Span is not { } left || step.Right.Span is not { } right || left.End > right.Start)
                {
                    usable = false;
                    break;
                }

                var gap = documentText[left.End..right.Start];

                if (gap.Trim() != ".")
                {
                    usable = false;
                    break;
                }

                if (gap.Contains('\n'))
                    continue;

                chainChanges.Add(new TextChange(left.End, right.Start, newline + indent + "."));
            }

            if (usable)
                changes.AddRange(chainChanges);
        }

        return changes.Count == 0 ? null : new CodeFix(Title, changes);
    }

    // The whitespace before the first character of the line, so the continuation lines follow the indentation of the
    // line the chain stands on.
    private static string LineIndent(string text, int position)
    {
        var lineStart = position;

        while (lineStart > 0 && text[lineStart - 1] is not ('\n' or '\r'))
            lineStart--;

        var end = lineStart;
        while (end < text.Length && text[end] is ' ' or '\t')
            end++;

        return text[lineStart..end];
    }
}
