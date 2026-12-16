using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using MediatR;
using Newtonsoft.Json.Linq;
using Socordia.LSP.Core;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Commands the server offers the editor by name. Each command has the prefix `socordia.lsp.`, so it does not collide with
// the commands the client registers itself. The edit is sent to the editor, which applies it to the document.
public class ExecuteCommandHandler(BufferManager bufferManager, IWorkspaceLanguageServer workspaceServer, FeatureSettings features)
    : ExecuteCommandHandlerBase
{
    public const string SortImports = "socordia.lsp.sortImports";

    public static readonly string[] Commands = [SortImports];

    public override Task<Unit> Handle(ExecuteCommandParams request, CancellationToken cancellationToken)
    {
        if (!features.ExecuteCommands)
            return Unit.Task;

        if (request.Command != SortImports || request.Arguments is not { Count: > 0 } arguments)
            return Unit.Task;

        // The first argument is the document the editor sends with the command.
        if (arguments[0] is not JValue { Type: JTokenType.String } value || value.Value is not string uriText)
            return Unit.Task;

        var uri = DocumentUri.Parse(uriText);
        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null)
            return Unit.Task;

        var text = buffer.Document.Text.ToString();
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var sorted = ImportSorting.Sort(lines);

        if (sorted.SequenceEqual(lines))
            return Unit.Task;

        // The edit replaces the whole document, so the import lines are reordered in one step.
        var edit = new WorkspaceEdit
        {
            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
            {
                [uri] =
                [
                    new TextEdit
                    {
                        Range = new Range(0, 0, lines.Count - 1, lines[^1].Length),
                        NewText = string.Join('\n', sorted)
                    }
                ]
            }
        };

        workspaceServer.ApplyWorkspaceEdit(new ApplyWorkspaceEditParams { Edit = edit, Label = "Sort imports" });

        return Unit.Task;
    }

    protected override ExecuteCommandRegistrationOptions CreateRegistrationOptions(ExecuteCommandCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new ExecuteCommandRegistrationOptions
        {
            Commands = new Container<string>(Commands)
        };
    }
}