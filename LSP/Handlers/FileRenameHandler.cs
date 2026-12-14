using MediatR;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Keeps the imports right when a document is renamed: the module named by the old file name is replaced by the new one in
// every import line of the open documents.
public class FileRenameHandler(BufferManager bufferManager, FeatureSettings features) : WillRenameFilesHandlerBase
{
    public override Task<WorkspaceEdit?> Handle(WillRenameFilesParams request, CancellationToken cancellationToken)
    {
        if (!features.FileRenames)
            return Task.FromResult<WorkspaceEdit?>(null);

        var changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>();
        foreach (var rename in request.Files)
        {
            var oldModule = ModuleOf(rename.OldUri);
            var newModule = ModuleOf(rename.NewUri);
            if (oldModule is null || newModule is null || oldModule == newModule)
                continue;

            foreach (var unit in bufferManager.GetBuffers())
            {
                var edits = ImportEdits(unit, oldModule, newModule).ToList();
                if (edits.Count > 0)
                    changes[DocumentUri.FromFileSystemPath(unit.Document.Name)] = edits;
            }
        }

        return Task.FromResult<WorkspaceEdit?>(changes.Count == 0 ? null : new WorkspaceEdit { Changes = changes });
    }

    private static string? ModuleOf(DocumentUri uri) =>
        Path.GetFileNameWithoutExtension(uri.GetFileSystemPath()) is { Length: > 0 } name ? name : null;

    // Replaces the module in every import line that names it. The edit sits at the position of the module name in the line,
    // so a word in a comment or a string is never changed.
    private static IEnumerable<TextEdit> ImportEdits(Socordia.CodeAnalysis.AST.CompilationUnit unit, string oldModule, string newModule)
    {
        var lines = unit.Document.Text.ToString().Split('\n');

        for (var line = 0; line < lines.Length; line++)
        {
            var text = lines[line].TrimEnd('\r');
            if (!text.TrimStart().StartsWith("import ", StringComparison.Ordinal))
                continue;

            var column = text.IndexOf(oldModule, StringComparison.Ordinal);
            if (column < 0)
                continue;

            yield return new TextEdit
            {
                Range = new Range(line, column, line, column + oldModule.Length),
                NewText = newModule
            };
        }
    }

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