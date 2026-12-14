using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class WorkspaceSymbolHandler(BufferManager bufferManager, Workspace workspace) : WorkspaceSymbolsHandlerBase
{
    public override Task<Container<WorkspaceSymbol>?> Handle(WorkspaceSymbolParams request,
        CancellationToken cancellationToken)
    {
        var query = request.Query ?? string.Empty;

        WorkspaceSymbol[] symbols =
        [
            .. bufferManager.GetBuffers()
                .SelectMany(unit => unit.Declarations.Children
                    .OfType<Declaration>()
                    .Where(declaration => declaration.Span is not null)
                    .Select(declaration => (Unit: unit, Declaration: declaration, Name: Workspace.NameOf(declaration))))
                .Where(entry => entry.Name is not null && entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(entry => new WorkspaceSymbol
                {
                    Name = entry.Name!,
                    Kind = entry.Declaration is FunctionDefinition ? SymbolKind.Function : SymbolKind.Class,
                    Location = new Location
                    {
                        Uri = DocumentUri.FromFileSystemPath(entry.Unit.Document.Name),
                        Range = workspace.RangeOf(entry.Unit.Document.Name, entry.Declaration.Span!.Value)
                    }
                })
        ];

        return Task.FromResult<Container<WorkspaceSymbol>?>(new Container<WorkspaceSymbol>(symbols));
    }

    protected override WorkspaceSymbolRegistrationOptions CreateRegistrationOptions(WorkspaceSymbolCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new WorkspaceSymbolRegistrationOptions();
    }
}

