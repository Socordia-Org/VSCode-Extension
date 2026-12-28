using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server.Capabilities;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Makes the module of each import clickable. The link opens the document that declares that module, when one is open
// in the project.
public class DocumentLinkHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features) : IDocumentLinkHandler
{
    public Task<DocumentLinkContainer?> Handle(DocumentLinkParams request, CancellationToken cancellationToken)
    {
        if (!features.DocumentLinks)
            return Task.FromResult<DocumentLinkContainer?>(null);

        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null)
            return Task.FromResult<DocumentLinkContainer?>(null);

        var document = buffer.Document.Name;
        var modules = TargetsOf(workspace.UnitsFor(document));

        var links = new List<DocumentLink>();
        foreach (var statement in buffer.Declarations.Children.OfType<ImportStatement>())
        {
            var path = ModuleNames.PathOf(statement.Expression);
            if (path.Length == 0 || statement.Expression.Span is not { } span)
                continue;

            if (!modules.TryGetValue(path, out var target))
                continue;

            links.Add(new DocumentLink
            {
                Range = workspace.RangeOf(document, span),
                Target = DocumentUri.FromFileSystemPath(target)
            });
        }

        return Task.FromResult<DocumentLinkContainer?>(new DocumentLinkContainer(links));
    }

    // The document each module links to. A module declared by one open document links to it. A module declared by
    // several has no single document to open, so it is left out rather than linked to an arbitrary one.
    public static Dictionary<string, string> TargetsOf(IEnumerable<CompilationUnit> units)
    {
        var targets = new Dictionary<string, string>(StringComparer.Ordinal);
        var documentsOf = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var unit in units)
        {
            var module = ModuleNames.Of(unit);
            if (module is null)
                continue;

            if (!documentsOf.TryGetValue(module, out var documents))
                documentsOf[module] = documents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            documents.Add(unit.Document.Name);
            targets[module] = unit.Document.Name;
        }

        foreach (var (module, documents) in documentsOf)
        {
            if (documents.Count != 1)
                targets.Remove(module);
        }

        return targets;
    }

    public Task<DocumentLink> Handle(DocumentLink request, CancellationToken cancellationToken) => Task.FromResult(request);

    public DocumentLinkRegistrationOptions GetRegistrationOptions(DocumentLinkCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DocumentLinkRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            ResolveProvider = false
        };
    }
}