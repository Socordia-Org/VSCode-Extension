using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;

namespace Socordia.LSP.Handlers;

// Explicit no-op for `workspace/willRenameFiles`: in Socordia, module names come solely from explicit `module`
// declarations (Driver.GetNamespaceOf falls back to Settings.RootNamespace, never to the filename). Renaming a `.scs`
// file therefore never changes any module identity or import statement. Registration is preserved for LSP client
// compatibility.
public class FileRenameHandler : WillRenameFilesHandlerBase
{
    public override Task<WorkspaceEdit?> Handle(WillRenameFilesParams request, CancellationToken cancellationToken) =>
        Task.FromResult<WorkspaceEdit?>(null);

    protected override WillRenameFilesRegistrationOptions CreateRegistrationOptions(
        FileOperationsWorkspaceClientCapabilities capability, ClientCapabilities clientCapabilities) =>
        new()
        {
            Filters = new Container<FileOperationFilter>(new FileOperationFilter
            {
                Pattern = new FileOperationPattern { Glob = "**/*.scs" }
            })
        };
}