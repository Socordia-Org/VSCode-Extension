using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Shows the types a type includes (supertypes) and the types that include it (subtypes), taken from the `includes`
// clauses of the open documents.
public class TypeHierarchyHandler(BufferManager bufferManager, Workspace workspace, FeatureSettings features)
    : TypeHierarchyHandlerBase
{
    public override Task<Container<TypeHierarchyItem>?> Handle(TypeHierarchyPrepareParams request, CancellationToken cancellationToken)
    {
        if (!features.TypeHierarchy)
            return Task.FromResult<Container<TypeHierarchyItem>?>(null);

        var uri = request.TextDocument.Uri;
        var identifier = workspace.GetIdentifierAt(uri, request.Position);
        if (identifier is null || DeclarationOf(identifier, uri.GetFileSystemPath()) is not { } declaration)
            return Task.FromResult<Container<TypeHierarchyItem>?>(null);

        return Task.FromResult<Container<TypeHierarchyItem>?>(new Container<TypeHierarchyItem>(Item(declaration.Unit, declaration.Declaration, workspace)));
    }

    public override Task<Container<TypeHierarchyItem>?> Handle(TypeHierarchySupertypesParams request, CancellationToken cancellationToken)
    {
        if (!features.TypeHierarchy)
            return Task.FromResult<Container<TypeHierarchyItem>?>(null);

        var items = new List<TypeHierarchyItem>();
        var path = request.Item.Uri.GetFileSystemPath();
        foreach (var mixin in IncludesOf(request.Item.Name, request.Item.Uri))
        {
            if (DeclarationOf(mixin, path) is { } target)
                items.Add(Item(target.Unit, target.Declaration, workspace));
        }

        return Task.FromResult<Container<TypeHierarchyItem>?>(new Container<TypeHierarchyItem>(items));
    }

    public override Task<Container<TypeHierarchyItem>?> Handle(TypeHierarchySubtypesParams request, CancellationToken cancellationToken)
    {
        if (!features.TypeHierarchy)
            return Task.FromResult<Container<TypeHierarchyItem>?>(null);

        var items = new List<TypeHierarchyItem>();
        foreach (var unit in workspace.ReferenceUnitsFor(request.Item.Uri.GetFileSystemPath()))
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (IncludesName(declaration, request.Item.Name))
                    items.Add(Item(unit, declaration, workspace));
            }
        }

        return Task.FromResult<Container<TypeHierarchyItem>?>(new Container<TypeHierarchyItem>(items));
    }

    private (CompilationUnit Unit, Declaration Declaration)? DeclarationOf(string name, string path)
    {
        foreach (var unit in workspace.UnitsFor(path).OrderByDescending(unit => Workspace.Paths.Equals(unit.Document.Name, path)))
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (NameOf(declaration) == name)
                    return (unit, declaration);
            }
        }

        return null;
    }

    private IEnumerable<string> IncludesOf(string name, DocumentUri uri) =>
        bufferManager.GetBuffer(uri)?.Declarations.Children.OfType<Declaration>()
            .Where(declaration => NameOf(declaration) == name).SelectMany(IncludesOfDeclaration) ?? [];

    private static bool IncludesName(Declaration declaration, string name) =>
        IncludesOfDeclaration(declaration).Contains(name);

    private static IEnumerable<string> IncludesOfDeclaration(Declaration declaration)
    {
        if (declaration is not ClassDeclaration cls)
            return [];

        var names = new List<string>();

        if (cls.BaseType is { } baseType && TypeNameText.SimpleName(baseType) is { } baseName)
            names.Add(baseName);

        foreach (var implementation in cls.Implementations)
        {
            if (TypeNameText.SimpleName(implementation) is { } name)
                names.Add(name);
        }

        names.AddRange(cls.Includes.Select(reference => reference.Name));
        return names;
    }

    private static string? NameOf(Declaration declaration) => Socordia.LSP.Core.Workspace.NameOf(declaration);

    private static TypeHierarchyItem Item(CompilationUnit unit, Declaration declaration, Workspace workspace)
    {
        var name = NameOf(declaration) ?? string.Empty;
        var span = declaration.Span ?? (0, 0);
        var range = workspace.RangeOf(unit, span);

        return new TypeHierarchyItem
        {
            Name = name,
            Kind = SymbolKind.Class,
            Uri = DocumentUri.FromFileSystemPath(unit.Document.Name),
            Range = range,
            SelectionRange = range
        };
    }

    protected override TypeHierarchyRegistrationOptions CreateRegistrationOptions(TypeHierarchyCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new TypeHierarchyRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }
}