using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class ReferencesHandler(BufferManager bufferManager, Workspace workspace) : ReferencesHandlerBase
{
    public override Task<LocationContainer?> Handle(ReferenceParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<LocationContainer?>(null);

        // The definition and its uses, which is what the reference count above the declaration counts.
        (string Document, (int Start, int End) Span)[] definitions = [.. workspace.FindReferencesTo(identifier)];

        Location[] locations =
        [
            .. definitions.Concat(workspace.FindUsages(identifier, definitions))
                .Select(match => new Location
                {
                    Uri = DocumentUri.FromFileSystemPath(match.Document),
                    Range = workspace.RangeOf(match.Document, match.Span)
                })
        ];

        return Task.FromResult<LocationContainer?>(new LocationContainer(locations));
    }

    protected override ReferenceRegistrationOptions CreateRegistrationOptions(ReferenceCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new ReferenceRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}
