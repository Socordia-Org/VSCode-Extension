using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Window;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using MediatR;
using Newtonsoft.Json.Linq;
using Socordia.LSP.Core;
using Socordia.LSP.Testing;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Commands the server offers the editor by name. Each command has the prefix `socordia.lsp.`, so it does not collide with
// the commands the client registers itself. The edit is sent to the editor, which applies it to the document.
public class ExecuteCommandHandler(BufferManager bufferManager, IWorkspaceLanguageServer workspaceServer,
    IWindowLanguageServer windowServer, FeatureSettings features) : ExecuteCommandHandlerBase
{
    public const string SortImports = "socordia.lsp.sortImports";
    public const string RunTest = "socordia.lsp.runTest";
    public const string RunProgram = "socordia.lsp.runProgram";

    public static readonly string[] Commands = [SortImports, RunTest, RunProgram];

    public override Task<Unit> Handle(ExecuteCommandParams request, CancellationToken cancellationToken)
    {
        // Running a test is the action of the test lens, so it is not hidden by the switch that turns off the other
        // server-side commands.
        if (request.Command == RunTest)
            return RunTestAsync(request, cancellationToken);

        // Running the program is the action of the play button above `main`, so it has the same standing as a test.
        if (request.Command == RunProgram)
            return RunProgramAsync(request, cancellationToken);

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

    private async Task<Unit> RunTestAsync(ExecuteCommandParams request, CancellationToken cancellationToken)
    {
        if (request.Arguments is not { Count: >= 2 } arguments
            || arguments[0] is not JValue { Type: JTokenType.String } uriValue || uriValue.Value is not string uriText
            || arguments[1] is not JValue { Type: JTokenType.String } filterValue || filterValue.Value is not string filter)
            return Unit.Value;

        var outcome = await MSTestRunner.RunAsync(DocumentUri.Parse(uriText), filter, cancellationToken);

        windowServer.ShowMessage(new ShowMessageParams
        {
            Type = outcome.Success ? MessageType.Info : MessageType.Error,
            Message = outcome.Message
        });

        return Unit.Value;
    }

    private async Task<Unit> RunProgramAsync(ExecuteCommandParams request, CancellationToken cancellationToken)
    {
        if (request.Arguments is not { Count: >= 1 } arguments
            || arguments[0] is not JValue { Type: JTokenType.String } uriValue || uriValue.Value is not string uriText)
            return Unit.Value;

        var outcome = await ProgramRunner.RunAsync(DocumentUri.Parse(uriText), cancellationToken);

        windowServer.ShowMessage(new ShowMessageParams
        {
            Type = outcome.Success ? MessageType.Info : MessageType.Error,
            Message = outcome.Message
        });

        return Unit.Value;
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