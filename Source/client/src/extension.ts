'use strict';

import {
  debug, ExtensionContext, Location, LogOutputChannel, Position, Range, StatusBarAlignment, StatusBarItem,
  TextDocumentContentProvider, Uri, window, workspace, commands
} from 'vscode';
import { SocordiaDebugConfigurationProvider } from './debugConfigurationProvider';
import {
  LanguageClient,
  LanguageClientOptions,
  ServerOptions,
  State,
  StateChangeEvent
} from 'vscode-languageclient/node';
import { resolveExtensionRoot, resolveServerBinary, startupFailureMessage } from './serverLocator';
import { createProject, installTemplates, projectTypes, validateProjectName } from './newProject';

let client: LanguageClient | undefined;
let statusBar: StatusBarItem | undefined;
let output: LogOutputChannel | undefined;
let extensionRoot: string | undefined;
let serverBinaryPath: string | undefined;

export function activate(context: ExtensionContext) {
    extensionRoot = resolveExtensionRoot(context.extensionPath);
    output = window.createOutputChannel("Socordia Language Server", { log: true });
    statusBar = window.createStatusBarItem(StatusBarAlignment.Right, 100);
    statusBar.command = "socordia.restartLanguageServer";
    context.subscriptions.push(output, statusBar);

    context.subscriptions.push(
        commands.registerCommand("socordia.restartLanguageServer", () => restart()),
        commands.registerCommand("socordia.sortImports", () => commands.executeCommand("editor.action.codeAction", { kind: "refactor", apply: "first" })),
        commands.registerCommand("socordia.showReferences", (uri: string, line: number, character: number,
            locations: { uri: string; startLine: number; startCharacter: number; endLine: number; endCharacter: number }[]) =>
            showReferences(uri, line, character, locations)),
        commands.registerCommand("socordia.runTest", (uri: string, filter: string) => runTest(uri, filter)),
        commands.registerCommand("socordia.runProgram", (uri: string) => runProgram(uri)),
        commands.registerCommand("socordia.debugProgram", (uri: string) => debugProgram(uri)),
        commands.registerCommand("socordia.newProject", () => newProject())
    );

    watchFeatureSettings(context);

    // Goto definition opens a type of a referenced assembly as a virtual document. Its text comes from the server.
    context.subscriptions.push(workspace.registerTextDocumentContentProvider(METADATA_SCHEME, new MetadataSourceProvider()));

    // netcoredbg is installed before a Socordia debug session starts, so the adapter finds it.
    context.subscriptions.push(debug.registerDebugConfigurationProvider("socordia",
        new SocordiaDebugConfigurationProvider(extensionRoot)));

    void startClient();
}

export function deactivate(): Thenable<void> | undefined {
    return client?.stop();
}

const METADATA_SCHEME = "socordia-metadata";

// Provides the declarations of a referenced type. The document is read-only: the editor only shows its text.
class MetadataSourceProvider implements TextDocumentContentProvider {
    async provideTextDocumentContent(uri: Uri): Promise<string> {
        if (!client) {
            return "";
        }

        const result = await client.sendRequest<{ text: string | null }>("socordia/metadataSource", { uri: uri.toString() });
        return result.text ?? "";
    }
}

// Starts a fresh client, so project files that changed since the last start are read again.
async function restart(): Promise<void> {
    if (client) {
        await client.stop();
        client = undefined;
    }
    await startClient();
}

async function startClient(): Promise<void> {
    serverBinaryPath = undefined;

    try {
        const created = createClient();
        client = created;
        await created.start();
    } catch (error) {
        client = undefined;
        const message = startupFailureMessage(serverBinaryPath, error);
        output?.appendLine(message);
        window.showErrorMessage(message);
        showState(State.Stopped);
    }
}

function createClient(): LanguageClient {
    const resolved = resolveServerBinary(extensionRoot ?? resolveExtensionRoot());
    serverBinaryPath = resolved.path;

    const serverOptions: ServerOptions = {
        run: { command: resolved.path, args: [] },
        debug: { command: resolved.path, args: [] }
    };

    // Options to control the language client
    let clientOptions: LanguageClientOptions = {
      initializationOptions: {
        referencesCodeLens: workspace.getConfiguration("socordia").get<boolean>("referencesCodeLens.enabled", true),
        testsCodeLens: workspace.getConfiguration("socordia").get<boolean>("testsCodeLens.enabled", true),
        variableTypeHints: workspace.getConfiguration("socordia").get<boolean>("inlayHints.variableTypes", true),
        features: featureSettings()
      },
      documentSelector: [
        {
          pattern: "**/*.scs",
        },
      ],

      synchronize: {
        configurationSection: "SocordiaLanguageServer",
        // .editorconfig changes are sent too, so the server reloads the severities without a restart.
        fileEvents: [
          workspace.createFileSystemWatcher("**/*.scs"),
          workspace.createFileSystemWatcher("**/.editorconfig"),
        ],
      },
      outputChannel: output,
    };

    const created = new LanguageClient(
      "SocordiaLanguageServer",
      "Socordia Language Server",
      serverOptions,
      clientOptions
    );

    created.onDidChangeState((event: StateChangeEvent) => showState(event.newState));
    showState(State.Starting);

    return created;
}

// Opens the reference list of a declaration. The language server sends plain JSON, while `showReferences` only accepts
// the editor's own types, so the values are converted here: without this the editor rejects the command.
function showReferences(uri: string, line: number, character: number,
    locations: { uri: string; startLine: number; startCharacter: number; endLine: number; endCharacter: number }[]): void {
    const position = new Position(line, character);

    const converted = (locations ?? []).map(location => new Location(
        Uri.parse(location.uri),
        new Range(location.startLine, location.startCharacter, location.endLine, location.endCharacter)));

    commands.executeCommand("editor.action.showReferences", Uri.parse(uri), position, converted);
}

// Forwards a "Run test" lens to the language server, which invokes `dotnet test` with the MSTest filter and reports
// the result through a window message.
async function runTest(uri: string, filter: string): Promise<void> {
    if (!client) {
        return;
    }

    try {
        await client.sendRequest("workspace/executeCommand", {
            command: "socordia.lsp.runTest",
            arguments: [uri, filter]
        });
    } catch (error) {
        window.showErrorMessage(`Socordia test run failed: ${error}`);
    }
}

// Runs the program of the project that holds the document, on the play button above `main`.
async function runProgram(uri: string): Promise<void> {
    if (!client) {
        return;
    }

    try {
        await client.sendRequest("workspace/executeCommand", {
            command: "socordia.lsp.runProgram",
            arguments: [uri]
        });
    } catch (error) {
        window.showErrorMessage(`Socordia program run failed: ${error}`);
    }
}

// Debugs the program of the document, on the debug button above `main`. The debug adapter builds the project in Debug
// configuration and launches it, the same as the launch configuration of the file does.
async function debugProgram(uri: string): Promise<void> {
    const folder = workspace.getWorkspaceFolder(Uri.parse(uri));
    const started = await debug.startDebugging(folder, {
        type: "socordia",
        request: "launch",
        name: "Debug the Socordia program",
        program: Uri.parse(uri).fsPath,
    });
    if (!started) {
        window.showErrorMessage("Socordia debug could not start the program.");
    }
}

// Creates a Socordia project: the user picks the type, then a name, then the parent folder. The template comes from the
// Socordia.Templates package, which is installed first so that `dotnet new` knows the Socordia short names.
async function newProject(): Promise<void> {
    const picked = await window.showQuickPick(
        projectTypes.map(type => ({ label: type.label, description: type.description, type })),
        { title: "New Socordia project", placeHolder: "Choose the project type" });
    if (!picked) {
        return;
    }

    const name = await window.showInputBox({
        title: "New Socordia project",
        prompt: "Project name",
        value: picked.type.label === "App" ? "App1" : `${picked.type.label}1`,
        validateInput: validateProjectName,
    });
    if (name === undefined) {
        return;
    }

    const [folder] = await window.showOpenDialog({
        canSelectFiles: false,
        canSelectFolders: true,
        canSelectMany: false,
        openLabel: "Create project here",
    }) ?? [];
    if (!folder) {
        return;
    }

    try {
        await window.withProgress({ location: { viewId: "explorer" }, title: "Creating Socordia project" }, async () => {
            await installTemplates();
            await createProject(picked.type, name, folder.fsPath);
        });
        window.showInformationMessage(`Created ${picked.type.label.toLowerCase()} project '${name.trim()}'.`);
    } catch (error) {
        window.showErrorMessage(`Could not create the project: ${error}`);
    }
}

// The server offers a feature only when the editor asks for it, so the switches are read once at startup. Each switch
// lives under socordia.features in the settings and maps to the name the server reads.
const featureNames = [
  "documentHighlight", "selectionRange", "rangeFormatting", "formatOnSave",
  "typeDefinition", "onTypeFormatting", "documentLinks", "executeCommands"
];

function featureSettings(): Record<string, boolean> {
  const config = workspace.getConfiguration("socordia.features");
  return Object.fromEntries(featureNames.map(name => [name, config.get<boolean>(name, false)]));
}

// Feature switches are read when the server starts, so a change restarts it.
function watchFeatureSettings(context: ExtensionContext): void {
  context.subscriptions.push(workspace.onDidChangeConfiguration(event => {
    if (event.affectsConfiguration("socordia.features")) {
      restart();
    }
  }));
}

function showState(state: State): void {
    if (!statusBar) {
        return;
    }

    switch (state) {
        case State.Starting:
            statusBar.text = "$(sync~spin) Socordia";
            statusBar.tooltip = "Socordia language server is starting";
            break;
        case State.Running:
            statusBar.text = "$(check) Socordia";
            statusBar.tooltip = "Socordia language server is running. Click to restart.";
            break;
        case State.Stopped:
            statusBar.text = "$(error) Socordia";
            statusBar.tooltip = "Socordia language server stopped. Click to restart.";
            break;
    }

    statusBar.show();
}