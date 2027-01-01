using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.Macros;
using Socordia.CodeAnalysis.Mixins;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// Parses a document into the tree the editor works on: macros and mixins of the other open documents, of the
// referenced libraries and of the document itself are collected first, then applied to this one.
public sealed class DocumentParser(BufferManager bufferManager, Func<string, IEnumerable<string>> librarySources,
    Func<string, IEnumerable<CompilationUnit>>? sourceUnits = null)
{
    public CompilationUnit Parse(string documentPath, string text) => ParseWithExpansion(documentPath, text).Unit;

    // Parses the document and returns the expander as well, whose generated sources an editor can show.
    public (CompilationUnit Unit, MixinExpander Mixins) ParseWithExpansion(string documentPath, string text)
    {
        // Referenced libraries carry the source of their macros and mixins in an assembly attribute, the same way the
        // compiler reads them. Without this a mixin of a library is unknown here while the compiler applies it.
        // Each source has its own time budget, so they are read before the one of the document starts.
        List<CompilationUnit> libraries =
            [.. librarySources(documentPath).Select(LibrarySources.Parse).OfType<CompilationUnit>()];

        MixinExpander? mixins = null;
        var cu = SafeParser.Run(documentPath, text, () =>
        {
            var unit = CompilationUnit.FromText(documentPath, text);
            mixins = new MixinExpander(unit.Messages);
            Expand(unit, mixins, documentPath, libraries);
            return unit;
        });

        return (cu, mixins ?? new MixinExpander(cu.Messages));
    }

    private void Expand(CompilationUnit cu, MixinExpander mixins, string documentPath,
        IReadOnlyList<CompilationUnit> libraries)
    {
        var units = (sourceUnits?.Invoke(documentPath) ?? bufferManager.GetBuffers())
            .Where(unit => !Workspace.Paths.Equals(unit.Document.Name, documentPath)).ToList();
        var expander = new MacroExpander(cu.Messages, isDebug: true);

        // Macros are collected from every document of the project first, so a call can use a macro declared in
        // another file. The document being parsed is skipped, because its buffer may still hold the previous text.
        foreach (var unit in units)
            expander.Collect(unit.Declarations, document: unit.Document);

        expander.Collect(cu.Declarations, document: cu.Document);

        // Mixins are read from every document first, then applied to this one, so a type can include a mixin of
        // another file. The declarations stay in the tree, so the editor can show where a member came from.
        foreach (var unit in units)
            mixins.Collect(unit);

        mixins.Collect(cu);

        foreach (var library in libraries)
            mixins.Collect(library);

        mixins.Expand(cu, keepDeclarations: true);

        foreach (var library in libraries)
        {
            expander.Collect(library.Declarations, fromReference: true, document: library.Document);
        }

        // Passing the document gives every message a position, so the editor shows it where the problem is.
        expander.Expand(cu.Declarations, cu.Document);
    }
}
