using Socordia.LSP.Analysis;

namespace Socordia.LSP.Core;

// The semantic model of the language server: symbol lookup over the open documents of the workspace.
public sealed class WorkspaceSemanticModel(Workspace workspace) : ISemanticModel
{
    public IEnumerable<(string Document, (int Start, int End) Span)> FindDeclarations(string name) =>
        workspace.FindReferencesTo(name);

    public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name) =>
        workspace.FindUsages(name);
}
