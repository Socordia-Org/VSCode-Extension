using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;

namespace Socordia.LSP.Analysis;

// Sorts the import statements alphabetically and removes duplicates. The block is replaced where the first import was.
public sealed class SortImportsRefactoring : IRefactoringProvider
{
    public string Title => "Sort imports";

    public CodeFix? Refactor(CompilationUnit unit, string documentText)
    {
        var imports = unit.Declarations.Children.OfType<ImportStatement>()
            .Where(import => import.Span is not null)
            .OrderBy(import => import.Span!.Value.Start)
            .ToList();

        if (imports.Count < 2)
            return null;

        var paths = imports.Select(import => ImportText(import, documentText))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(text => text, StringComparer.Ordinal)
            .ToList();

        var first = imports[0].Span!.Value.Start;
        var last = imports[^1].Span!.Value.End;

        // Only contiguous imports are sorted. Code between them would otherwise be removed with the block.
        for (var i = 1; i < imports.Count; i++)
        {
            var gap = documentText[imports[i - 1].Span!.Value.End..imports[i].Span!.Value.Start];
            if (gap.Any(c => !char.IsWhiteSpace(c) && c != ';'))
                return null;
        }

        var lineEnding = documentText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var block = string.Join(lineEnding, paths);
        var original = string.Join(lineEnding, imports.Select(import => ImportText(import, documentText)));
        if (original == block)
            return null;
        return new CodeFix(Title, [new TextChange(first, last, block)]);
    }

    // The source text of one import, taken from its span so the statement keeps the user's own spelling.
    private static string ImportText(ImportStatement import, string documentText)
    {
        var span = import.Span!.Value;
        return documentText[span.Start..span.End];
    }
}
