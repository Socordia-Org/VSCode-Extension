using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Highlights every use of the symbol under the cursor that lies in the current document.
public class DocumentHighlightHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features) : DocumentHighlightHandlerBase
{
    public override Task<DocumentHighlightContainer?> Handle(DocumentHighlightParams request, CancellationToken cancellationToken)
    {
        if (!features.DocumentHighlight)
            return Task.FromResult<DocumentHighlightContainer?>(null);

        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<DocumentHighlightContainer?>(null);

        var document = buffer.Document.Name;
        var definitions = workspace.FindReferencesTo(identifier).ToArray();

        var highlights = definitions.Concat(workspace.FindUsages(identifier, definitions))
            .Where(match => string.Equals(match.Document, document, StringComparison.OrdinalIgnoreCase))
            .Select(match => new DocumentHighlight
            {
                Range = workspace.RangeOf(document, match.Span),
                Kind = DocumentHighlightKind.Text
            });

        return Task.FromResult<DocumentHighlightContainer?>(new DocumentHighlightContainer(highlights));
    }

    protected override DocumentHighlightRegistrationOptions CreateRegistrationOptions(DocumentHighlightCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DocumentHighlightRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}