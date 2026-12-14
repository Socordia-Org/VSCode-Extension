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
                .Select(entry => new SymbolInformationOrDocumentSymbol(new DocumentSymbol
                {
                    Name = entry.Name!,
                    Kind = KindOf(entry.Declaration),
                    Range = workspace.RangeOf(buffer, entry.Declaration.Span!.Value),
                    SelectionRange = workspace.RangeOf(buffer, entry.Declaration.Span!.Value)
                }))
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

    private static SymbolKind KindOf(Declaration declaration)
    {
        return declaration is FunctionDefinition ? SymbolKind.Function : SymbolKind.Class;
    }
}
