using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Analysis;
using Socordia.Semantics;

namespace Socordia.LSP.Core;

public sealed class WorkspaceSemanticModel(Workspace workspace) : ISemanticModel
{
    private readonly object _gate = new();
    private readonly Dictionary<string, SemanticCompilation> _compilations = new(Workspace.Paths);
    private long _version = -1;

    // Compatibility for callers without a document. Language-server requests use CompilationFor or ModelFor.
    public SemanticCompilation Compilation => workspace.PrimaryDocument is { } document
        ? CompilationFor(document) : GetCompilation(null);

    public SemanticCompilation CompilationFor(string documentPath) => GetCompilation(documentPath);

    private SemanticCompilation GetCompilation(string? path)
    {
        lock (_gate)
        {
            var version = workspace.Version;
            if (version != _version)
            {
                _compilations.Clear();
                _version = version;
            }

            var scope = path is null ? (Workspace.DocumentScope?)null : workspace.ScopeFor(path);
            var key = scope?.Key ?? string.Empty;
            if (_compilations.TryGetValue(key, out var compilation))
                return compilation;

            compilation = new SemanticCompilation(
                scope is { } value ? workspace.UnitsFor(value) : workspace.Units,
                scope is { } referenceScope ? Workspace.AssembliesFor(referenceScope) : [],
                SocordiaC.LooseProgram.BaseLibraryPath());
            _compilations[key] = compilation;
            return compilation;
        }
    }

    public SemanticModel ModelFor(CompilationUnit unit, IReadOnlyList<AstNode>? matchings = null, int offset = 0,
        CancellationToken cancellationToken = default) =>
        CompilationFor(unit.Document.Name).GetModel(unit, matchings, offset, cancellationToken);

    public ISemanticModel ForDocument(string documentPath) => new ScopedModel(workspace, documentPath);

    public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) =>
        workspace.FindReferencesTo(name);

    public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) =>
        workspace.FindUsages(name);

    public string? TypeDisplayOf(CompilationUnit unit, AstNode node) => ModelFor(unit).GetTypeInfo(node).Display;

    private sealed class ScopedModel(Workspace workspace, string documentPath) : ISemanticModel
    {
        public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) =>
            workspace.FindReferencesTo(name, documentPath);

        public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) =>
            workspace.FindUsages(name, documentPath: documentPath);

        public string? TypeDisplayOf(CompilationUnit unit, AstNode node) =>
            workspace.Semantics.ModelFor(unit).GetTypeInfo(node).Display;
    }
}
