using Socordia.CodeAnalysis.AST.Expressions;

namespace Socordia.LSP.Analysis;

// Repairs SOC035 by passing the CancellationToken parameter of the enclosing async function, so the overload that
// accepts a token is selected.
public sealed class PreferCancellationTokenOverloadCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [PreferCancellationTokenOverloadAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Node is not CallExpression call || finding.Data is not { Length: > 0 } tokenName)
            yield break;

        if (call.Span is not { } span || span.Start < 0 || span.End > documentText.Length)
            yield break;

        var close = ClosingParenthesis(documentText, span);
        if (close < 0)
            yield break;

        var newText = call.Arguments.Any() ? ", " + tokenName : tokenName;
        var insertAt = call.Arguments.Any() ? EndOfLastArgument(call, documentText, close) : close;

        yield return new CodeFix($"Pass '{tokenName}' to '{call.Callee.Name}'",
            [new TextChange(insertAt, insertAt, newText)]);
    }

    private static int ClosingParenthesis(string text, (int Start, int End) span)
    {
        for (var index = span.End - 1; index >= span.Start; index--)
        {
            if (text[index] == ')')
                return index;
        }

        return -1;
    }

    private static int EndOfLastArgument(CallExpression call, string text, int close)
    {
        if (call.Arguments.LastOrDefault() is { Span: { } argumentSpan } && argumentSpan.End <= close)
            return argumentSpan.End;

        // A named argument has no span of its own, so the position after the last token before the parenthesis is used.
        var index = close - 1;
        while (index > 0 && char.IsWhiteSpace(text[index]))
            index--;
        return index + 1;
    }
}
