using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class DefinitionHandler(BufferManager bufferManager, Workspace workspace, SymbolResolver resolver)
    : DefinitionHandlerBase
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
        var symbol = resolver.Resolve(buffer, cursorNode, identifier);

        if (symbol is null || workspace.SpanOfName(symbol.Unit, symbol.Node, symbol.Name) is not { } span)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var location = new Location
        {
            Uri = DocumentUri.FromFileSystemPath(symbol.Unit.Document.Name),
            Range = workspace.RangeOf(symbol.Unit, span)
        };

        return Task.FromResult<LocationOrLocationLinks?>(
            new LocationOrLocationLinks(new LocationOrLocationLink(location)));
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
