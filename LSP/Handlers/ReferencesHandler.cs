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
        var finder = new SymbolReferences(workspace, cancellationToken, bufferManager);
        if (bufferManager.IsVirtual(uri) || bufferManager.GetBuffer(uri) is not { } buffer
            || finder.At(buffer, request.Position) is not { } selected)
            return Task.FromResult<LocationContainer?>(null);

        var locations = finder.Find(selected.Target, request.Context?.IncludeDeclaration == true)
            .Select(match => match.ToLocation(workspace));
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
