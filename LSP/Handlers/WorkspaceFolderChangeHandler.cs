using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Reads the project again when the editor adds a folder of the workspace, so its documents and macros are known.
public class WorkspaceFolderChangeHandler(Workspace workspace, WorkspaceProgress progress, FeatureSettings features) : DidChangeWorkspaceFoldersHandlerBase
{
    public override async Task<Unit> Handle(DidChangeWorkspaceFoldersParams request, CancellationToken cancellationToken)
    {
        if (!features.WorkspaceFolderChanges)
            return Unit.Value;

        await progress.RunAsync("Loading the workspace", () =>
        {
            foreach (var folder in request.Event.Added)
                workspace.OpenFolder(folder.Uri.GetFileSystemPath());
        });

        return Unit.Value;
    }

    protected override DidChangeWorkspaceFolderRegistrationOptions CreateRegistrationOptions(ClientCapabilities clientCapabilities) =>
        new() { Supported = true, ChangeNotifications = true };
}