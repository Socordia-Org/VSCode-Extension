using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Window;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using MediatR;
using Newtonsoft.Json.Linq;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Socordia.LSP.Testing;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Handlers;

// Commands the server offers the editor by name. Each command has the prefix `socordia.lsp.`, so it does not collide with
// the commands the client registers itself. The edit is sent to the editor, which applies it to the document.
public class ExecuteCommandHandler(BufferManager bufferManager, IWorkspaceLanguageServer workspaceServer,
    IWindowLanguageServer windowServer, FeatureSettings features, IEditorConfigOptionsProvider editorConfig,
    TextDocumentSyncHandler documents, Workspace workspace) : ExecuteCommandHandlerBase
{
    public const string SortImports = "socordia.lsp.sortImports";
    public const string RunTest = "socordia.lsp.runTest";
    public const string RunAllTests = "socordia.lsp.runAllTests";
    public const string RunProgram = "socordia.lsp.runProgram";
    public const string SetSeverity = "socordia.lsp.setSeverity";
    public const string SetLanguageVersion = "socordia.lsp.setLanguageVersion";
    public const string ExplainSelection = "socordia.lsp.explainSelection";

    public static readonly string[] Commands = [SortImports, RunTest, RunAllTests, RunProgram, SetSeverity, SetLanguageVersion, ExplainSelection];

    public override Task<Unit> Handle(ExecuteCommandParams request, CancellationToken cancellationToken)
    {
        // Running a test is the action of the test lens, so it is not hidden by the switch that turns off the other
        // server-side commands.
        if (request.Command == RunTest)
            return RunTestAsync(request, cancellationToken);

        // Running every test is the action of the project outline, so it has the same standing as a single test.
        if (request.Command == RunAllTests)
            return RunAllTestsAsync(request, cancellationToken);

        // Running the program is the action of the play button above `main`, so it has the same standing as a test.
        if (request.Command == RunProgram)
            return RunProgramAsync(request, cancellationToken);

        // Setting a severity is the action of the quick fix that picks the level, so it is not hidden by the switch
        // either.
        if (request.Command == SetSeverity)
            return SetSeverityAsync(request);

        // Raising the language version is the quick fix of SOC046, so it is not hidden by the switch either.
        if (request.Command == SetLanguageVersion)
            return SetLanguageVersionAsync(request);

        // Explaining the selection is the action the user picks on a selected query, so it is not hidden by the switch.
        if (request.Command == ExplainSelection)
            return ExplainSelectionAsync(request);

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

    // Writes the chosen severity of a rule into the nearest .editorconfig, or creates one next to the document when there
    // is none. The argument order is the one the quick fix sends: document, rule, level.
    private async Task<Unit> SetSeverityAsync(ExecuteCommandParams request)
    {
        if (request.Arguments is not { Count: >= 3 } arguments
            || arguments[0] is not JValue { Type: JTokenType.String } uriValue || uriValue.Value is not string uriText
            || arguments[1] is not JValue { Type: JTokenType.String } ruleValue || ruleValue.Value is not string rule
            || arguments[2] is not JValue { Type: JTokenType.String } severityValue || severityValue.Value is not string severity)
            return Unit.Value;

        severity = severity.ToLowerInvariant();
        if (severity is not ("none" or "warning" or "error"))
            return Unit.Value;

        var documentPath = DocumentUri.Parse(uriText).GetFileSystemPath();
        var config = EditorConfigWriter.NearestConfig(documentPath);
        var edit = config is null
            ? CreateConfig(documentPath, rule, severity)
            : ChangeConfig(config, rule, severity);

        var response = await workspaceServer.ApplyWorkspaceEdit(new ApplyWorkspaceEditParams
        {
            Edit = edit,
            Label = $"Set {rule} to {severity}"
        });

        // The editor's file watcher may report the saved .editorconfig only later, or not at all when the edit comes from
        // the server itself. Refresh here, so the open documents show the new severity right away.
        if (response?.Applied != false)
        {
            editorConfig.Invalidate();
            documents.RepublishOpenDocuments();
        }

        return Unit.Value;
    }

    // Rewrites the nearest existing .editorconfig with the new severity.
    private static WorkspaceEdit ChangeConfig(string config, string rule, string severity)
    {
        var uri = DocumentUri.FromFileSystemPath(config);
        var text = File.ReadAllText(config);
        var updated = EditorConfigWriter.SetSeverity(text, rule, severity);
        var lines = text.Split('\n');
        var range = new Range(0, 0, lines.Length - 1, lines[^1].Length);

        return new WorkspaceEdit
        {
            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
            {
                [uri] = [new TextEdit { Range = range, NewText = updated }]
            }
        };
    }

    // Creates an .editorconfig next to the document that holds only the severity of the rule.
    private static WorkspaceEdit CreateConfig(string documentPath, string rule, string severity)
    {
        var folder = Path.GetDirectoryName(documentPath) ?? string.Empty;
        var uri = DocumentUri.FromFileSystemPath(Path.Combine(folder, ".editorconfig"));

        return new WorkspaceEdit
        {
            DocumentChanges = new Container<WorkspaceEditDocumentChange>(
                new WorkspaceEditDocumentChange(new CreateFile { Uri = uri, Options = new CreateFileOptions { Overwrite = false, IgnoreIfExists = true } }),
                new WorkspaceEditDocumentChange(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier { Uri = uri, Version = null },
                    Edits = new TextEditContainer(new TextEdit
                    {
                        Range = new Range(0, 0, 0, 0),
                        NewText = EditorConfigWriter.SetSeverity(string.Empty, rule, severity)
                    })
                }))
        };
    }

    // Writes SocordiaLangVersion into the project file of the document, then tells the editor it changed so the new
    // version applies at once.
    private Task<Unit> SetLanguageVersionAsync(ExecuteCommandParams request)
    {
        if (request.Arguments is not { Count: >= 2 } arguments
            || arguments[0] is not JValue { Type: JTokenType.String } uriValue || uriValue.Value is not string uriText
            || arguments[1] is not JValue { Type: JTokenType.String } versionValue || versionValue.Value is not string version)
            return Unit.Task;

        var documentPath = DocumentUri.Parse(uriText).GetFileSystemPath();
        var projectFile = ProjectModel.FindProjectFile(documentPath);
        if (projectFile is null || !File.Exists(projectFile))
            return Unit.Task;

        var text = File.ReadAllText(projectFile);
        File.WriteAllText(projectFile, ProjectFileWriter.SetLanguageVersion(text, version));

        workspace.ReloadProjects();
        documents.RepublishOpenDocuments();

        return Unit.Task;
    }

    // Opens the explanation of the selected text as a Markdown document. The argument is the selected text itself. The
    // document is written to a temporary file, so the editor can render it with its own Markdown preview.
    private Task<Unit> ExplainSelectionAsync(ExecuteCommandParams request)
    {
        if (request.Arguments is not { Count: >= 1 } arguments
            || arguments[0] is not JValue { Type: JTokenType.String } selectionValue || selectionValue.Value is not string selection)
            return Unit.Task;

        var path = Path.Combine(Path.GetTempPath(), $"socordia-selection-{Guid.NewGuid():N}.md");
        File.WriteAllText(path, SelectionExplainer.Explain(selection));

        windowServer.ShowDocument(new ShowDocumentParams
        {
            Uri = DocumentUri.FromFileSystemPath(path),
            External = false,
            TakeFocus = true
        });

        return Unit.Task;
    }

    private async Task<Unit> RunTestAsync(ExecuteCommandParams request, CancellationToken cancellationToken)
    {
        if (request.Arguments is not { Count: >= 2 } arguments
            || arguments[0] is not JValue { Type: JTokenType.String } uriValue || uriValue.Value is not string uriText
            || arguments[1] is not JValue { Type: JTokenType.String } filterValue || filterValue.Value is not string filter)
            return Unit.Value;

        var outcome = await MSTestRunner.RunAsync(DocumentUri.Parse(uriText), filter, cancellationToken);
        TestResults.Record(filter, outcome.Success);
        workspaceServer.SendCodeLensRefresh(new CodeLensRefreshParams());

        windowServer.ShowMessage(new ShowMessageParams
        {
            Type = outcome.Success ? MessageType.Info : MessageType.Error,
            Message = outcome.Message
        });

        return Unit.Value;
    }

    private async Task<Unit> RunAllTestsAsync(ExecuteCommandParams request, CancellationToken cancellationToken)
    {
        // The first argument is the active document, or null when no Socordia file is open.
        var documentPath = request.Arguments is { Count: >= 1 } arguments
            && arguments[0] is JValue { Type: JTokenType.String } value && value.Value is string uriText
            ? DocumentUri.Parse(uriText).GetFileSystemPath()
            : null;

        var outcome = await MSTestRunner.RunAllAsync(documentPath, cancellationToken);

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