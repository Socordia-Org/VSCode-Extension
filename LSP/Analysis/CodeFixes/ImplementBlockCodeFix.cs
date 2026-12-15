using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;

namespace Socordia.LSP.Analysis;

// Moves an implement block out of the file that also declares its type. The new file carries the module declaration
// and imports of the source, so the moved members still reach the same names.
public sealed class ImplementBlockCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [ImplementBlockAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Node is not ImplementationDeclaration implementation || implementation.Span is not { } span)
            yield break;

        var newFileName = finding.Data is { Length: > 0 } name ? name : "implementation.scs";
        var newline = documentText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        // The new file is written next to the current document, so a path from another directory is reduced to its name.
        newFileName = Path.GetFileName(newFileName);

        var block = documentText[span.Start..span.End].Trim();
        var headers = HeaderLines(implementation, documentText);
        var content = BuildContent(headers, block, newline);

        var (start, end) = RemovalRange(documentText, span);

        yield return new CodeFix($"Move implement block to {newFileName}",
            [new TextChange(start, end, string.Empty)],
            NewFiles: [new NewFile(newFileName, content)]);
    }

    private static string BuildContent(IReadOnlyList<string> headers, string block, string newline)
    {
        var parts = new List<string>();

        if (headers.Count > 0)
            parts.Add(string.Join(newline, headers));

        parts.Add(block);

        return string.Join(newline + newline, parts) + newline;
    }

    // The module declaration and imports of the document, which the implement block may refer to.
    private static List<string> HeaderLines(ImplementationDeclaration implementation, string text)
    {
        List<string> lines = [];

        if (implementation.Root is not RootBlock root)
            return lines;

        foreach (var child in root.Children)
        {
            if (child is not (ModuleDeclaration or ImportStatement))
                continue;

            if (DeclarationText(child, text) is { Length: > 0 } declaration)
                lines.Add(declaration);
        }

        return lines;
    }

    private static string? DeclarationText(AstNode node, string text)
    {
        if (node.Span is not { } span || span.Start < 0 || span.End > text.Length || span.End < span.Start)
            return null;

        return text[span.Start..span.End].TrimEnd(' ', '\t', '\r', '\n');
    }

    // Removes the block with its line; a blank line directly before it goes as well so no empty gap is left behind.
    private static (int Start, int End) RemovalRange(string text, (int Start, int End) span)
    {
        var lineStart = RuleSupport.LineStart(text, span.Start);
        var start = text[lineStart..span.Start].All(char.IsWhiteSpace) ? lineStart : span.Start;
        var end = span.End;
        var lineEnd = end;

        while (lineEnd < text.Length && text[lineEnd] is ' ' or '\t')
            lineEnd++;

        if (lineEnd >= text.Length || text[lineEnd] is '\r' or '\n')
        {
            end = lineEnd;

            while (end < text.Length && text[end] is '\r' or '\n')
                end++;

            if (start == lineStart && start > 0)
            {
                var previousStart = RuleSupport.LineStart(text, start - 1);
                if (text[previousStart..start].Trim().Length == 0)
                    start = previousStart;
            }
        }

        return (start, end);
    }
}
