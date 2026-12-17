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
        // Several open documents can declare the same module, so a module maps to the first of them. A dictionary keyed
        // by module would throw on the second one.
        var modules = bufferManager.GetBuffers()
            .Select(unit => (Module: ModuleNames.Of(unit), Document: unit.Document.Name))
            .Where(entry => entry.Module is not null)
            .GroupBy(entry => entry.Module!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Document, StringComparer.Ordinal);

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