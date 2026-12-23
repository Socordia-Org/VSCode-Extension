using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Analysis;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Core;

// The semantic model of the language server: the shared snapshot of the open documents, and symbol lookup over them.
public sealed class WorkspaceSemanticModel(Workspace workspace) : ISemanticModel
{
    private readonly object _gate = new();
    private long _version = -1;
    private string? _primary;
    private SemanticCompilation? _compilation;

    // The shared semantic compilation of the current buffers. Rebuilt when a buffer changes or the primary document
    // moves to another project, so repeated queries in one request share the work.
    public SemanticCompilation Compilation
    {
        get
        {
            var version = workspace.Version;
            var primary = workspace.PrimaryDocument ?? string.Empty;

            lock (_gate)
            {
                if (_compilation is not null && _version == version && _primary == primary)
                    return _compilation;

                var units = workspace.Units;
                _compilation = new SemanticCompilation(units,
                    primary.Length == 0 ? [] : workspace.AssembliesFor(primary),
                    SocordiaC.LooseProgram.BaseLibraryPath());
                _version = version;
                _primary = primary;
                return _compilation;
            }
        }
    }

    public SemanticModel ModelFor(CompilationUnit unit, IReadOnlyList<AstNode>? matchings = null, int offset = 0,
        CancellationToken cancellationToken = default) =>
        Compilation.GetModel(unit, matchings, offset, cancellationToken);

    public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) =>
        workspace.FindReferencesTo(name);

    public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) =>
        workspace.FindUsages(name);

    public string? TypeDisplayOf(CompilationUnit unit, AstNode node) =>
        ModelFor(unit).GetTypeInfo(node).Display;
}
