using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Socordia.LSP.Configuration;
using FileSystemWatcher = OmniSharp.Extensions.LanguageServer.Protocol.Models.FileSystemWatcher;

namespace Socordia.LSP.Handlers;

// Reloads the severities when an .editorconfig is created, changed or deleted, so the open documents show the new
// severities without a restart.
public sealed class EditorConfigChangeHandler(IEditorConfigOptionsProvider options, TextDocumentSyncHandler documents)
    : DidChangeWatchedFilesHandlerBase
{
    public override Task<Unit> Handle(DidChangeWatchedFilesParams request, CancellationToken cancellationToken)
    {
        if (!request.Changes.Any(change => IsEditorConfig(change.Uri)))
            return Unit.Task;

        options.Invalidate();
        documents.RepublishOpenDocuments();

        return Unit.Task;
    }

    private static bool IsEditorConfig(DocumentUri uri)
    {
        var path = uri.GetFileSystemPath();

        return string.Equals(Path.GetFileName(path), ".editorconfig", StringComparison.OrdinalIgnoreCase);
    }

    protected override DidChangeWatchedFilesRegistrationOptions CreateRegistrationOptions(
        DidChangeWatchedFilesCapability capability, ClientCapabilities clientCapabilities)
    {
        return new DidChangeWatchedFilesRegistrationOptions
        {
            Watchers = new Container<FileSystemWatcher>(new FileSystemWatcher
            {
                GlobPattern = "**/.editorconfig",
                Kind = WatchKind.Create | WatchKind.Change | WatchKind.Delete
            })
        };
    }
}
