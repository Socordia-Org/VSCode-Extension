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
        var finder = new SymbolReferences(workspace, cancellationToken, bufferManager);
        if (bufferManager.IsVirtual(uri) || bufferManager.GetBuffer(uri) is not { } buffer
            || finder.At(buffer, request.Position) is not { } selected)
            return Task.FromResult<DocumentHighlightContainer?>(null);

        var highlights = finder.Find(selected.Target, includeDeclaration: true, onlyIn: buffer)
            .Select(match => new DocumentHighlight
            {
                Range = workspace.RangeOf(buffer, match.Span),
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