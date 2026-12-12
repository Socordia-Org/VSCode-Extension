using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class RenameHandler(Workspace workspace, BufferManager bufferManager) : RenameHandlerBase
{
    public override Task<WorkspaceEdit?> Handle(RenameParams request, CancellationToken cancellationToken)
    {
        var identifier = workspace.GetIdentifierAt(request.TextDocument.Uri, request.Position);

        if (identifier is null)
            return Task.FromResult(null as WorkspaceEdit);

        var newText = request.NewName;
        var workspaceEdits = new Dictionary<DocumentUri, IEnumerable<TextEdit>>();

        // Each match is a span in one document. The offsets are converted to line and character positions.
        foreach (var (document, span) in workspace.FindReferencesTo(identifier))
        {
            var uri = DocumentUri.FromFileSystemPath(document);
            var range = workspace.RangeOf(document, span);

            if (!workspaceEdits.ContainsKey(uri))
                workspaceEdits[uri] = new List<TextEdit>();

            ((List<TextEdit>)workspaceEdits[uri]).Add(new TextEdit { NewText = newText, Range = range });
        }

        return Task.FromResult<WorkspaceEdit?>(new WorkspaceEdit
        {
            Changes = workspaceEdits
        });
    }

    protected override RenameRegistrationOptions CreateRegistrationOptions(RenameCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new RenameRegistrationOptions { DocumentSelector = TextDocumentSyncHandler.DocumentSelector };
    }
}