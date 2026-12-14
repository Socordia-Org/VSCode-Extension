using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Jumps from a name to its declaration. Socordia has no forward declarations, so the declaration is the definition.
public class DeclarationHandler(BufferManager bufferManager, Workspace workspace, SymbolResolver resolver, FeatureSettings features)
    : DeclarationHandlerBase
{
    public override Task<LocationOrLocationLinks?> Handle(DeclarationParams request, CancellationToken cancellationToken)
    {
        if (!features.Declaration)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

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

    protected override DeclarationRegistrationOptions CreateRegistrationOptions(DeclarationCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DeclarationRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}