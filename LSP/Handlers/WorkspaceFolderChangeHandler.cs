using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Refreshes the source index when the editor adds or removes workspace folders.
public class WorkspaceFolderChangeHandler(Workspace workspace, WorkspaceProgress progress, FeatureSettings features,
    TextDocumentSyncHandler documents) : DidChangeWorkspaceFoldersHandlerBase
{
    public override async Task<Unit> Handle(DidChangeWorkspaceFoldersParams request, CancellationToken cancellationToken)
    {
        if (!features.WorkspaceFolderChanges)
            return Unit.Value;

        await progress.RunAsync("Loading the workspace", () => workspace.UpdateWorkspaceFolders(
            request.Event.Added.Where(folder => folder.Uri.Scheme == "file").Select(folder => folder.Uri.GetFileSystemPath()),
            request.Event.Removed.Where(folder => folder.Uri.Scheme == "file").Select(folder => folder.Uri.GetFileSystemPath())));
        documents.RepublishOpenDocuments();

        return Unit.Value;
    }

    protected override DidChangeWorkspaceFolderRegistrationOptions CreateRegistrationOptions(ClientCapabilities clientCapabilities) =>
        new() { Supported = true, ChangeNotifications = true };
}