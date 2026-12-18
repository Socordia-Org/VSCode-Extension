using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Analysis;

// Repairs SOC013 by renaming the file to the name of its type, so the file and the type match. The file is renamed on
// disk through the editor; the text is not changed.
public sealed class TypeNameCodeFix : ICodeFixProvider
{
    public IReadOnlyList<string> FixableDiagnosticIds { get; } = [TypeNameAnalyzer.Descriptor.Id];

    public IEnumerable<CodeFix> Fix(Finding finding, string documentText)
    {
        if (finding.Data is not { Length: > 0 } typeName)
            yield break;

        yield return new CodeFix($"Rename file to '{typeName}'", [], RenameTo: typeName);
    }
}
