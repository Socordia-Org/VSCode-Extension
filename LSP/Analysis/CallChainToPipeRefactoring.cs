using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Expressions;

namespace Socordia.LSP.Analysis;

// Rewrites a call chain as a pipeline: `f(g(x, c), b)` becomes `x |> g(c) |> f(b)`. The value at the bottom of the chain
// comes first, and every call keeps its own remaining arguments. Only a call whose first argument is itself a call is
// rewritten, so a plain call is left as it is. The arguments are copied from the source, so their text does not change.
public sealed class CallChainToPipeRefactoring : IRefactoringProvider
{
    public string Title => "Convert call chain to pipeline";

    public CodeFix? Refactor(CompilationUnit unit, string documentText)
    {
        var changes = new List<TextChange>();

        foreach (var call in AstTraversal.DescendantsAndSelfDistinct(unit.Declarations).OfType<CallExpression>())
        {
            // A call inside another chain is part of the outer chain's rewrite, so only the outermost one is taken.
            if (call.Parent is CallExpression || call.Span is not { } span)
                continue;

            if (call.Arguments.FirstOrDefault() is not CallExpression)
                continue;

            var pipe = BuildPipe(call, documentText);
            if (pipe is null)
                continue;

            changes.Add(new TextChange(span.Start, span.End, pipe));
        }

        return changes.Count == 0 ? null : new CodeFix(Title, changes);
    }

    // The pipeline text for a call chain, or null when some part has no source text to copy.
    private static string? BuildPipe(CallExpression outer, string documentText)
    {
        var steps = new List<string>();
        AstNode current = outer;

        // Walk down the first arguments, collecting each call as a step, until the value at the bottom is reached.
        while (current is CallExpression call)
        {
            var args = call.Arguments.ToList();
            if (args.Count == 0)
                return null;

            steps.Insert(0, StepText(call, args.Skip(1), documentText));
            current = args[0];
        }

        var value = SourceOf(current, documentText);
        if (value is null)
            return null;

        return string.Join(" |> ", new[] { value }.Concat(steps));
    }

    // One step of the pipe: the callee with the arguments after the piped value, such as `g(c)`.
    private static string? StepText(CallExpression call, IEnumerable<AstNode> rest, string documentText)
    {
        var args = new List<string>();
        foreach (var argument in rest)
        {
            var text = SourceOf(argument, documentText);
            if (text is null)
                return null;

            args.Add(text);
        }

        var typeArguments = call.TypeArguments.Count == 0 ? string.Empty
            : "<" + string.Join(", ", call.TypeArguments.Select(type => type.ToString())) + ">";

        return $"{call.Callee.Name}{typeArguments}({string.Join(", ", args)})";
    }

    // The exact source text of a node, taken from its span.
    private static string? SourceOf(AstNode node, string documentText)
    {
        if (node.Span is not { } span || span.Start < 0 || span.End > documentText.Length || span.End < span.Start)
            return null;

        return documentText[span.Start..span.End];
    }
}
