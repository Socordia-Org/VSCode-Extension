using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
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

        if (symbol is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        // A generated member stands nowhere in the text of its own document; its tag names the node of the mixin it
        // was written as, which is where the editor should jump.
        var node = symbol.Node;
        var unit = symbol.Unit;

        if (node.Tag is AstNode origin && workspace.UnitOf(origin) is { } originUnit)
        {
            node = origin;
            unit = originUnit;
        }

        if (workspace.SpanOfName(unit, node, symbol.Name) is not { } span)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var location = new Location
        {
            Uri = DocumentUri.FromFileSystemPath(unit.Document.Name),
            Range = workspace.RangeOf(unit, span)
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
