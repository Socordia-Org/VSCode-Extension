using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;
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
        var model = workspace.Semantics
            .ModelFor(buffer, SemanticOverloads.NodesAt(buffer.Declarations, offset), offset, cancellationToken);
        var symbol = model.ResolveName(cursorNode, identifier).Symbol;

        if (symbol?.Declaration is not { } declaration)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var typeName = model.GetTypeInfo(declaration).Type?.Name ?? symbol.Name;
        var type = model.ResolveName(cursorNode, typeName).Symbol;

        if (type?.Declaration is not { } typeDeclaration || type.Unit is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        if (workspace.SpanOfName(type.Unit, typeDeclaration, typeName) is not { } span)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var location = new Location
        {
            Uri = DocumentUri.FromFileSystemPath(type.Unit.Document.Name),
            Range = workspace.RangeOf(type.Unit, span)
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