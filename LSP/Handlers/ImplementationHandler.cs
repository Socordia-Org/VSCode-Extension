using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Lists where a mixin is included or a type is extended: `includes Name` clauses and `implement Name` blocks of the
// open documents. Asked on a mixin name, it finds the types that use it; asked on a type name, the implementations of it.
public class ImplementationHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features)
    : ImplementationHandlerBase
{
    public override Task<LocationOrLocationLinks?> Handle(ImplementationParams request, CancellationToken cancellationToken)
    {
        if (!features.Implementation)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var uri = request.TextDocument.Uri;
        var identifier = workspace.GetIdentifierAt(uri, request.Position);
        if (identifier is null)
            return Task.FromResult<LocationOrLocationLinks?>(null);

        var locations = ImplementersOf(workspace, uri.GetFileSystemPath(), identifier);

        return Task.FromResult<LocationOrLocationLinks?>(
            new LocationOrLocationLinks(locations.Select(location => new LocationOrLocationLink(location))));
    }

    // The places that include, extend or implement the name, found in the workspace of the document.
    public static List<Location> ImplementersOf(Workspace workspace, string documentPath, string identifier)
    {
        var locations = new List<Location>();
        foreach (var unit in workspace.ReferenceUnitsFor(documentPath))
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (!UsesName(declaration, identifier, out var span) || span is null)
                    continue;

                locations.Add(new Location
                {
                    Uri = DocumentUri.FromFileSystemPath(unit.Document.Name),
                    Range = workspace.RangeOf(unit, span.Value)
                });
            }
        }

        return locations;
    }

    // True when the declaration includes the name as a mixin, extends it as a base type/interface or implements it.
    private static bool UsesName(Declaration declaration, string name, out (int Start, int End)? span)
    {
        span = null;

        if (declaration is ClassDeclaration type && type.Span is { } classSpan)
        {
            var uses = type.Includes.Any(reference => reference.Name == name)
                       || type.Implementations.Any(reference => TypeNameText.SimpleName(reference) == name)
                       || (type.BaseType is { } baseType && TypeNameText.SimpleName(baseType) == name);

            if (uses)
            {
                span = classSpan;
                return true;
            }
        }

        if (declaration is ImplementationDeclaration implementation && implementation.Span is { } implSpan
            && (TypeNameText.SimpleName(implementation.Target) == name
                || implementation.Includes.Any(reference => reference.Name == name)))
        {
            span = implSpan;
            return true;
        }

        return false;
    }

    protected override ImplementationRegistrationOptions CreateRegistrationOptions(ImplementationCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new ImplementationRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}