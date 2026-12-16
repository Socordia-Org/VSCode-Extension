using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Jumps from a name to the declaration of its type. A variable or a field goes to the type it is declared with, and a
// type name goes to the type itself.
public class TypeDefinitionHandler(BufferManager bufferManager, Workspace workspace, SymbolResolver resolver, FeatureSettings features)
    : TypeDefinitionHandlerBase
{
    public override Task<LocationOrLocationLinks?> Handle(TypeDefinitionParams request, CancellationToken cancellationToken)
    {
        if (!features.TypeDefinition)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);
        var identifier = workspace.GetIdentifierAt(uri, request.Position);

        if (buffer is null || identifier is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var offset = workspace.OffsetAt(uri, request.Position);
        var cursorNode = ScopeResolver.Innermost(buffer.Declarations, offset);
        var symbol = resolver.Resolve(buffer, cursorNode, identifier);

        if (symbol is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var typeName = resolver.DeclaredTypeOf(symbol) ?? symbol.Name;
        var declaration = workspace.DeclarationsNamed(typeName).FirstOrDefault();

        if (declaration.Declaration is null || declaration.Unit is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        if (workspace.SpanOfName(declaration.Unit, declaration.Declaration, typeName) is not { } span)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var location = new Location
        {
            Uri = DocumentUri.FromFileSystemPath(declaration.Unit.Document.Name),
            Range = workspace.RangeOf(declaration.Unit, span)
        };

        return Task.FromResult<LocationOrLocationLinks?>(
            new LocationOrLocationLinks(new LocationOrLocationLink(location)));
    }

    protected override TypeDefinitionRegistrationOptions CreateRegistrationOptions(TypeDefinitionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new TypeDefinitionRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}