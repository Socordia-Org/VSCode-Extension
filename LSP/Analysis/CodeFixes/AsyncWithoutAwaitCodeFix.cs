using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.LSP.Core;

namespace Socordia.LSP.Analysis;

public sealed class AsyncWithoutAwaitCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [AsyncWithoutAwaitAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Node is not FunctionDefinition { Body: { } body } function
            || DescribeReturnType(function.Signature.ReturnType) is not { } task)
        {
            yield break;
        }

        var start = function.Span?.Start ?? finding.Span.Start;
        var lineStart = RuleSupport.LineStart(documentText, start);
        var index = FindModifier(documentText, lineStart, start);
        if (index < 0)
            yield break;

        var changes = new List<TextChange>();
        var modifierEnd = index + "async".Length;
        while (modifierEnd < documentText.Length && char.IsWhiteSpace(documentText[modifierEnd]))
            modifierEnd++;
        changes.Add(new TextChange(index, modifierEnd, string.Empty));

        if (!AddReturnChanges(documentText, function, body, task, changes))
            yield break;

        yield return new CodeFix("Remove 'async'", changes);
    }

    private static TaskReturnType? DescribeReturnType(TypeName? returnType)
    {
        if (returnType is null)
            return null;

        var type = Unwrap(returnType);
        if (type is not SimpleTypeName simple)
            return null;

        var generic = type is GenericTypeName;
        return simple.Name switch
        {
            "Task" => new TaskReturnType(generic,
                "System.Threading.Tasks.Task::get_CompletedTask()",
                "System.Threading.Tasks.Task::FromResult"),
            "ValueTask" => new TaskReturnType(generic,
                "System.Threading.Tasks.ValueTask::new()",
                "System.Threading.Tasks.ValueTask::FromResult"),
            _ => null
        };
    }

    private static TypeName Unwrap(TypeName type) =>
        type is QualifiedTypeName qualified ? Unwrap(qualified.Type) : type;

    private static bool AddReturnChanges(string text, FunctionDefinition function, Block body, TaskReturnType task,
        List<TextChange> changes)
    {
        var returns = RuleSupport.Descendants(body).OfType<ReturnStatement>().ToList();

        if (task.Generic)
        {
            foreach (var statement in returns)
            {
                if (statement.Value is EmptyNode || statement.Value.Span is not { } valueSpan)
                    return false;

                changes.Add(new TextChange(valueSpan.Start, valueSpan.Start, $"{task.WrapPrefix}("));
                changes.Add(new TextChange(valueSpan.End, valueSpan.End, ")"));
            }

            return returns.Count > 0 || function.IsExpressionBody;
        }

        foreach (var statement in returns)
        {
            if (statement.Value is not EmptyNode || statement.Span is not { } span)
                return false;

            changes.Add(new TextChange(span.Start, span.End, $"return {task.CompletedExpression};"));
        }

        if (function.IsExpressionBody)
            return false;

        var last = body.Children.LastOrDefault();
        if (last is not ReturnStatement)
        {
            if (body.Span is not { } bodySpan || bodySpan.End <= bodySpan.Start || bodySpan.End - 1 >= text.Length
                || text[bodySpan.End - 1] != '}')
            {
                return false;
            }

            var closeBrace = bodySpan.End - 1;
            var closeLineStart = RuleSupport.LineStart(text, closeBrace);
            var indent = text[closeLineStart..closeBrace];
            if (string.IsNullOrWhiteSpace(indent))
            {
                changes.Add(new TextChange(closeLineStart, closeLineStart,
                    $"{indent}    return {task.CompletedExpression};\n"));
            }
            else
            {
                changes.Add(new TextChange(closeBrace, closeBrace, $" return {task.CompletedExpression}; "));
            }
        }

        return true;
    }

    private static int FindModifier(string text, int lineStart, int before)
    {
        if (before <= lineStart)
            return -1;

        var limit = Math.Clamp(before, 0, text.Length);
        while (limit >= lineStart)
        {
            var index = text.LastIndexOf("async", limit, StringComparison.Ordinal);
            if (index < lineStart)
                return -1;

            var beforeChar = index > 0 ? text[index - 1] : '\0';
            var afterChar = index + "async".Length < text.Length ? text[index + "async".Length] : '\0';
            if (!IsWordChar(beforeChar) && !IsWordChar(afterChar))
                return index;

            limit = index - 1;
        }

        return -1;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
