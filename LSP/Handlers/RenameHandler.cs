using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class RenameHandler(BufferManager bufferManager, Workspace workspace) : RenameHandlerBase
{
    public override Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<WorkspaceEdit?>(null);

        var finder = new SymbolReferences(workspace, cancellationToken, bufferManager);
        if (bufferManager.GetBuffer(uri) is not { } buffer || finder.At(buffer, request.Position) is not { } selected)
            return Task.FromResult<WorkspaceEdit?>(null);

        var changes = finder.Find(selected.Target, includeDeclaration: true)
            .Select(match => match.ToLocation(workspace))
            .GroupBy(location => location.Uri)
            .ToDictionary(group => group.Key, group => (IEnumerable<TextEdit>)group.Select(location => new TextEdit
            {
                NewText = request.NewName,
                Range = location.Range
            }).ToArray());
        return Task.FromResult<WorkspaceEdit?>(new WorkspaceEdit { Changes = changes });
    }

    protected override RenameRegistrationOptions CreateRegistrationOptions(RenameCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new RenameRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
        };
    }
}