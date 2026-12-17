using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class DocumentSymbolHandler(BufferManager bufferManager, Workspace workspace) : DocumentSymbolHandlerBase
{
    public override Task<SymbolInformationOrDocumentSymbolContainer> Handle(DocumentSymbolParams request,
        CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult(new SymbolInformationOrDocumentSymbolContainer());

        SymbolInformationOrDocumentSymbol[] symbols =
        [
            .. buffer.Declarations.Children
                .OfType<Declaration>()
                .Where(declaration => declaration.Span is not null)
                .Select(declaration => (Name: Workspace.NameOf(declaration), Declaration: declaration))
                .Where(entry => entry.Name is not null)
                .Select(entry => new SymbolInformationOrDocumentSymbol(DocumentSymbolOf(buffer, entry.Name!, entry.Declaration)))
        ];

        return Task.FromResult(new SymbolInformationOrDocumentSymbolContainer(symbols));
    }

    protected override DocumentSymbolRegistrationOptions CreateRegistrationOptions(DocumentSymbolCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new DocumentSymbolRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector
        };
    }

    // A declaration is an entry of its own, and a class lists its properties and events as children, since they are
    // members of it and not top-level declarations.
    private DocumentSymbol DocumentSymbolOf(CompilationUnit buffer, string name, Declaration declaration)
    {
        var range = workspace.RangeOf(buffer, declaration.Span!.Value);

        return new DocumentSymbol
        {
            Name = name,
            Kind = KindOf(declaration),
            Range = range,
            SelectionRange = range,
            Children = declaration is ClassDeclaration type
                ? new Container<DocumentSymbol>(MembersOf(buffer, type).ToList())
                : null
        };
    }

    // The properties and events of a class, each with its own name and span.
    private IEnumerable<DocumentSymbol> MembersOf(CompilationUnit buffer, ClassDeclaration type)
    {
        foreach (var member in type.Children.OfType<Declaration>())
        {
            if (member is not (PropertyDeclaration or EventDeclaration) || member.Span is not { } span)
                continue;

            var name = Workspace.NameOf(member);
            if (name is null)
                continue;

            var range = workspace.RangeOf(buffer, span);
            yield return new DocumentSymbol
            {
                Name = name,
                Kind = KindOf(member),
                Range = range,
                SelectionRange = range
            };
        }
    }

    private static SymbolKind KindOf(Declaration declaration) => declaration switch
    {
        FunctionDefinition => SymbolKind.Function,
        PropertyDeclaration => SymbolKind.Property,
        EventDeclaration => SymbolKind.Event,
        _ => SymbolKind.Class
    };
}
