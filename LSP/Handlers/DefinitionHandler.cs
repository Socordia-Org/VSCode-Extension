using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class DefinitionHandler(BufferManager bufferManager, Workspace workspace) : DefinitionHandlerBase
{
    public override Task<LocationOrLocationLinks?> Handle(DefinitionParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        // Resolve through the scope chain first, so a local binding wins over a same-named declaration elsewhere.
        var offset = workspace.OffsetAt(uri, request.Position);
        var cursorNode = ScopeResolver.Innermost(buffer.Declarations, offset);
        var local = ScopeResolver.Resolve(buffer.Declarations, cursorNode, identifier);

        var locations = local is { Span: { } span }
            ? [new Location { Uri = uri, Range = workspace.RangeOf(buffer.Document.Name, span) }]
            : workspace.FindReferencesTo(identifier)
                .Select(match => new Location
                {
                    Uri = DocumentUri.FromFileSystemPath(match.Document),
                    Range = workspace.RangeOf(match.Document, match.Span)
                })
                .ToArray();

        return Task.FromResult<LocationOrLocationLinks?>(
            new LocationOrLocationLinks(locations.Select(location => new LocationOrLocationLink(location))));
    }

    protected override DefinitionRegistrationOptions CreateRegistrationOptions(DefinitionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DefinitionRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}
