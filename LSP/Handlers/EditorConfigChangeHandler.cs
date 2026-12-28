using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using FileSystemWatcher = OmniSharp.Extensions.LanguageServer.Protocol.Models.FileSystemWatcher;

namespace Socordia.LSP.Handlers;

// Keeps project context, disk sources and analyzer options current without restarting the server.
public sealed class EditorConfigChangeHandler(IEditorConfigOptionsProvider options, TextDocumentSyncHandler documents,
    Workspace workspace)
    : DidChangeWatchedFilesHandlerBase
{
    public override Task<Unit> Handle(DidChangeWatchedFilesParams request, CancellationToken cancellationToken)
    {
        var editorConfigChanged = request.Changes.Any(change => IsEditorConfig(change.Uri));
        if (editorConfigChanged)
            options.Invalidate();

        if (workspace.RefreshWatchedFiles(request.Changes.Select(change => change.Uri)) || editorConfigChanged)
            documents.RepublishOpenDocuments();

        return Unit.Task;
    }

    private static bool IsEditorConfig(DocumentUri uri)
    {
        if (uri.Scheme != "file")
            return false;

        var path = uri.GetFileSystemPath();

        return string.Equals(Path.GetFileName(path), ".editorconfig", StringComparison.OrdinalIgnoreCase);
    }

    protected override DidChangeWatchedFilesRegistrationOptions CreateRegistrationOptions(
        DidChangeWatchedFilesCapability capability, ClientCapabilities clientCapabilities)
    {
        return new DidChangeWatchedFilesRegistrationOptions
        {
            Watchers = new Container<FileSystemWatcher>(
                new[] { "**/.editorconfig", "**/*.scs", "**/*.scsproj", "**/*.csproj", "**/project.assets.json" }
                    .Select(pattern => new FileSystemWatcher
                    {
                        GlobPattern = pattern!,
                        Kind = WatchKind.Create | WatchKind.Change | WatchKind.Delete
                    }))
        };
    }
}
