using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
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
            return Task.FromResult<LocationOrLocationLinks?>(MetadataLocation(uri, identifier));

        // A generated member stands nowhere in the text of its own document; its origin names the node of the mixin
        // it was written as, which is where the editor should jump.
        var node = symbol.Node;
        var unit = symbol.Unit;

        if (node.Origin is { } origin)
        {
            if (workspace.UnitOf(origin) is { } originUnit)
            {
                node = origin;
                unit = originUnit;
            }
            else if (LibraryMixinLocation(uri, origin, symbol.Name) is { } virtualLocation)
            {
                return Task.FromResult<LocationOrLocationLinks?>(
                    new LocationOrLocationLinks(new LocationOrLocationLink(virtualLocation)));
            }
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

    // A generated member of a mixin that only a referenced assembly declares has no open source document. Its origin
    // points into the mixin source rendered from the template, and the jump opens that source as a virtual document.
    private Location? LibraryMixinLocation(DocumentUri uri, AstNode origin, string name)
    {
        var mixin = EnclosingMixin(origin);
        if (mixin is null)
            return null;

        var document = uri.GetFileSystemPath();
        var text = MixinSourceRenderer.Render(workspace.AssembliesFor(document), mixin);
        if (text is null || workspace.SpanOfName(text, origin, name) is not { } span)
            return null;

        return new Location
        {
            Uri = DocumentUri.From(MixinSourceRenderer.UriOf(mixin, document)),
            Range = workspace.RangeOfText(text, span)
        };
    }

    private static string? EnclosingMixin(AstNode node)
    {
        for (var current = node; current is not null; current = current.HasParent ? current.Parent : null)
        {
            if (current is MixinDeclaration mixin)
                return mixin.Name;
        }

        return null;
    }

    // A type that only a referenced assembly declares has no document to jump to. The location is a virtual document
    // that holds its declarations, which the client loads from the server.
    private LocationOrLocationLinks? MetadataLocation(DocumentUri uri, string identifier)
    {
        var assemblies = workspace.MetadataAssembliesFor(uri.GetFileSystemPath()).ToList();
        if (assemblies.Count == 0)
            return null;

        var documents = workspace.UnitsFor(uri.GetFileSystemPath());
        var fullName = MetadataDeclarationRenderer.FindFullName(assemblies, identifier, documents);
        if (fullName is null)
            return null;

        var location = new Location
        {
            Uri = DocumentUri.From(MetadataDeclarationRenderer.UriOf(fullName, uri.GetFileSystemPath())),
            Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(0, 0, 0, 0)
        };

        return new LocationOrLocationLinks(new LocationOrLocationLink(location));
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
