'use strict';

import * as path from 'path';
import { execFile } from 'child_process';
import {
  debug, EventEmitter, ExtensionContext, ExtensionMode, Location, LogOutputChannel, Position, ProgressLocation, Range, StatusBarAlignment, StatusBarItem,
  TextDocumentContentProvider, Uri, ViewColumn, window, workspace, commands, languages, env
} from 'vscode';
import { SocordiaDebugConfigurationProvider } from './debugConfigurationProvider';
import { assetFor, isInstalledBeside } from './netcoredbg';
import { isDotnetCommandAvailable } from './tools';
import {
  LanguageClient,
  LanguageClientOptions,
  ServerOptions,
  State,
  StateChangeEvent
} from 'vscode-languageclient/node';
import { resolveExtensionRoot, resolveServerBinary, startupFailureMessage } from './serverLocator';
import { createProject, installTemplates, projectTypes, validateProjectName } from './newProject';
import { installCompiler, listsCompilerTool } from './installCompiler';
import { compileToIr, irFailureMessage, missingCompilerMessage, type IrCompilerResult } from './ir';
import { installDotNetSdk, runCommand, SupportedDotNetSdkChannel } from './installDotNetSdk';
import { installSocordiaSdk, parseDotNetSdkList } from './installSocordiaSdk';
import {
  hasSupportedDotNetSdk, runFirstRunSetup, setupPrompt, setupSummary, type SetupActions
} from './firstRunSetup';
import { fetchLatestSdkVersion, referencesSocordiaSdk, SdkPackageName, updateSdkVersionInProject } from './updateSdk';
import { registerWindowsFileAssociation } from './windowsFileAssociation';
import { registerProjectOutline } from './projectOutline';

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
        commands.registerCommand("socordia.sortImports", () => commands.executeCommand("editor.action.codeAction", { kind: "source.organizeImports", apply: "first" })),
        commands.registerCommand("socordia.showReferences", (uri: string, line: number, character: number,
            locations: { uri: string; startLine: number; startCharacter: number; endLine: number; endCharacter: number }[]) =>
            showReferences(uri, line, character, locations)),
        commands.registerCommand("socordia.configureSeverity", (uri: string, rule: string, currentSeverity: string) =>
            configureSeverity(uri, rule, currentSeverity)),
        commands.registerCommand("socordia.runTest", (uri: string, filter: string) => runTest(uri, filter)),
        commands.registerCommand("socordia.runProgram", (uri: string) => runProgram(uri)),
        commands.registerCommand("socordia.runLooseFile", () => runLooseFile()),
        commands.registerCommand("socordia.debugProgram", (uri: string) => debugProgram(uri)),
        commands.registerCommand("socordia.newProject", () => newProject()),
        commands.registerCommand("socordia.updateSdkVersion", () => updateSdkVersion()),
        commands.registerCommand("socordia.setup", () => runSetup(context)),
        commands.registerCommand("socordia.installCompiler", () => installCompilerCommand()),
        commands.registerCommand("socordia.installDotNetSdk", () => installDotNetSdkCommand()),
        commands.registerCommand("socordia.installSocordiaSdk", () => installSocordiaSdkCommand()),
        commands.registerCommand("socordia.registerFileAssociation", () => registerFileAssociationCommand(context))
    );

    watchFeatureSettings(context);
    watchBuildStatus(context);
    registerProjectOutline(context, () => client, buildProject, output!);
    context.subscriptions.push(commands.registerCommand("socordia.runAllTests", () => runAllTests()));

    // Goto definition opens a type of a referenced assembly or a library mixin as a virtual document. Their text comes
    // from the server.
    context.subscriptions.push(workspace.registerTextDocumentContentProvider(METADATA_SCHEME, new MetadataSourceProvider()));
    context.subscriptions.push(workspace.registerTextDocumentContentProvider(MIXIN_SCHEME, new MetadataSourceProvider()));
    context.subscriptions.push(workspace.registerTextDocumentContentProvider(IL_SCHEME, new IlSourceProvider()));
    context.subscriptions.push(workspace.registerTextDocumentContentProvider(IR_SCHEME, new IrSourceProvider()));
    context.subscriptions.push(workspace.registerTextDocumentContentProvider(GENERATED_SCHEME, new GeneratedSourceProvider()));
    context.subscriptions.push(workspace.registerTextDocumentContentProvider(MIXIN_TRACE_SCHEME, new MixinExpansionTraceProvider()));
    const expandedProvider = new GeneratedSourceProvider();
    context.subscriptions.push(expandedProvider, workspace.registerTextDocumentContentProvider(EXPANDED_SCHEME, expandedProvider));
    context.subscriptions.push(workspace.onDidChangeTextDocument(event => {
        if (event.document.uri.scheme === "file" && event.document.languageId === "scs") {
            expandedProvider.refresh();
        }
    }));
    context.subscriptions.push(workspace.onDidCloseTextDocument(document => expandedProvider.forget(document.uri)));
    context.subscriptions.push(commands.registerCommand("socordia.decompileCurrentFile", () => decompileCurrentFile()));
    context.subscriptions.push(commands.registerCommand("socordia.showIr", () => showIr()));
    context.subscriptions.push(commands.registerCommand("socordia.decompileMember",
        (uri: string, typeName: string, methodName: string | null) => decompileMember(uri, typeName, methodName)));
    context.subscriptions.push(commands.registerCommand("socordia.showGeneratedCode",
        (uri: string, targetName: string) => showGeneratedCode(uri, targetName)));
    context.subscriptions.push(commands.registerCommand("socordia.debugMixinTemplate",
        (uri: string, mixinName: string, targetName?: string) => debugMixinTemplate(uri, mixinName, targetName)));
    context.subscriptions.push(commands.registerCommand("socordia.showExpandedType",
        (uri: string, targetName: string, offset: number) => showExpandedType(uri, targetName, offset)));

    // netcoredbg is installed before a Socordia debug session starts, so the adapter finds it.
    context.subscriptions.push(debug.registerDebugConfigurationProvider("socordia",
        new SocordiaDebugConfigurationProvider(extensionRoot)));

    void startClient();
    if (context.extensionMode !== ExtensionMode.Test) {
        void reportMissingTools(context);
        registerFileAssociation(context).catch(error => {
            output?.warn(`Could not register the .scs file association: ${errorMessage(error)}`);
        });
        void offerFirstRunSetup(context).catch(error => {
            output?.warn(`Could not run the Socordia setup: ${errorMessage(error)}`);
        });
    }
}

const FILE_ASSOCIATION_STATE_KEY = "windowsFileAssociation";
const FIRST_RUN_STATE_KEY = "firstRunSetup";

// Registers .scs for the current user on Windows once per VS Code executable and install path, so double-clicking a
// file opens it in the editor and Explorer shows the language icon. `force` registers even when nothing changed.
async function registerFileAssociation(context: ExtensionContext, force = false): Promise<void> {
    if (process.platform !== "win32") {
        return;
    }

    const iconPath = path.join(extensionRoot ?? context.extensionPath, "media", "logo.ico");
    const marker = `${process.execPath}|${iconPath}`;
    if (!force && context.globalState.get<string>(FILE_ASSOCIATION_STATE_KEY) === marker) {
        return;
    }

    await registerWindowsFileAssociation({ executablePath: process.execPath, iconPath });
    await context.globalState.update(FILE_ASSOCIATION_STATE_KEY, marker);
}

// The command registers where the automatic registration has to say whether it worked or why it did not run.
async function registerFileAssociationCommand(context: ExtensionContext): Promise<void> {
    if (process.platform !== "win32") {
        window.showInformationMessage("Registering the .scs file association is only available on Windows.");
        return;
    }

    try {
        await registerFileAssociation(context, true);
        window.showInformationMessage("Socordia files (.scs) are now associated with VS Code.");
    } catch (error) {
        window.showErrorMessage(`Could not register the .scs file association: ${errorMessage(error)}`);
    }
}

// The first start offers to install the tools Socordia needs. The answer is remembered, so the question does not come
// back; a dialog dismissed without an answer asks again on the next start.
async function offerFirstRunSetup(context: ExtensionContext): Promise<void> {
    if (context.globalState.get<boolean>(FIRST_RUN_STATE_KEY)) {
        return;
    }

    const answer = await window.showInformationMessage(setupPrompt(process.platform), "Install", "Not now");
    if (answer === undefined) {
        return;
    }

    await context.globalState.update(FIRST_RUN_STATE_KEY, true);
    if (answer === "Install") {
        await runSetup(context);
    }
}

// Installs the tools Socordia needs and reports the result. The first-start dialog and the command run it.
async function runSetup(context: ExtensionContext): Promise<void> {
    const results = await window.withProgress(
        { location: ProgressLocation.Notification, title: "Setting up Socordia" },
        progress => runFirstRunSetup(setupActions(context), {
            onStep: (step, index, total) => progress.report({ message: `${index + 1}/${total}: ${step.label}` }),
        }));

    for (const result of results) {
        output?.info(`Socordia setup: ${result.label}: ${result.status}` +
            (result.detail ? ` (${result.detail})` : ""));
    }

    const summary = setupSummary(results);
    if (!summary.ok) {
        window.showWarningMessage(summary.message);
        return;
    }

    window.showInformationMessage(summary.message);
    void reportMissingTools(context);
}

function setupActions(context: ExtensionContext): SetupActions {
    return {
        isDotNetSdkInstalled: hasDotNetSdk,
        installDotNetSdk: async () => { await installDotNetSdk(); },
        installSocordiaSdk: () => installSocordiaSdk(),
        isCompilerInstalled: hasCompilerTool,
        installCompiler: async () => { await installCompiler(); },
        installTemplates,
        registerFileAssociation: async () => { await registerFileAssociation(context); },
    };
}

// The compiler and the templates target net11.0, so an .NET SDK older than the supported channel is not enough.
async function hasDotNetSdk(): Promise<boolean> {
    try {
        const result = await runCommand("dotnet", ["--list-sdks"]);
        return result.exitCode === 0 && hasSupportedDotNetSdk(parseDotNetSdkList(result.output));
    } catch {
        return false;
    }
}

async function hasCompilerTool(): Promise<boolean> {
    try {
        const result = await runCommand("dotnet", ["tool", "list", "--global"]);
        return result.exitCode === 0 && listsCompilerTool(result.output);
    } catch {
        return false;
    }
}

function errorMessage(error: unknown): string {
    return error instanceof Error ? error.message : String(error);
}

// Shows a warning in the status bar when a tool Socordia needs is missing, so the problem stays visible after the
// one-time message at startup. The dotnet command and netcoredbg are checked; a missing tool does not stop the editor.
async function reportMissingTools(context: ExtensionContext): Promise<void> {
    const missing: string[] = [];

    if ((await isDotnetCommandAvailable()).isErr) {
        missing.push("dotnet");
    }

    const asset = assetFor(process.platform, process.arch);
    const adapterDirectory = path.join(extensionRoot ?? resolveExtensionRoot(context.extensionPath), "debugAdapter");
    if (asset && !(await isInstalledBeside(adapterDirectory, asset))) {
        missing.push("netcoredbg");
    }

    if (missing.length === 0) {
        // A setup run after the warning installed the tool, so the status item shows the server state again.
        if (statusBar?.text.startsWith("$(warning)")) {
            showState(client?.state ?? State.Stopped);
        }
        return;
    }

    if (statusBar) {
        statusBar.text = `$(warning) Socordia: ${missing.join(", ")} missing`;
        statusBar.tooltip = `Socordia needs ${missing.join(" and ")}. Click to restart the language server after installing.`;
        statusBar.command = "socordia.restartLanguageServer";
        statusBar.show();
    }
}

export function deactivate(): Thenable<void> | undefined {
    return client?.stop();
}

const METADATA_SCHEME = "socordia-metadata";
const MIXIN_SCHEME = "socordia-mixin";
const GENERATED_SCHEME = "socordia-generated";
const MIXIN_TRACE_SCHEME = "socordia-mixin-trace";
const EXPANDED_SCHEME = "socordia-expanded";
const IL_SCHEME = "socordia-il";
const IL_LANGUAGE = "socordia-il";
const IR_SCHEME = "socordia-ir";
const IR_LANGUAGE = "socordia-il";

// The IR the compiler printed for a file, keyed by the file path in the URI query.
const irOutputs = new Map<string, string>();

// Provides the IR the compiler emitted for a document. The text is read-only, like a declaration document.
class IrSourceProvider implements TextDocumentContentProvider {
    provideTextDocumentContent(uri: Uri): string {
        return irOutputs.get(uri.query) ?? "";
    }
}

// Runs the compiler tool with `--emit-ir` for the active Socordia document and opens the printed IR beside the
// editor, read-only.
async function showIr(): Promise<void> {
    const active = window.activeTextEditor?.document;
    if (!active || active.languageId !== "scs") {
        window.showWarningMessage("Open a Socordia (.scs) file to show its IR.");
        return;
    }

    let result: IrCompilerResult;
    try {
        result = await window.withProgress(
            { location: ProgressLocation.Notification, title: "Emitting IR" },
            () => compileToIr(active.fileName));
    } catch (error) {
        const code = (error as NodeJS.ErrnoException).code;
        window.showErrorMessage(code === "ENOENT"
            ? missingCompilerMessage()
            : `Could not run the compiler: ${error instanceof Error ? error.message : String(error)}`);
        return;
    }

    if (result.exitCode !== 0) {
        window.showErrorMessage(irFailureMessage(result));
        return;
    }

    irOutputs.set(active.fileName, result.stdout);
    const uri = Uri.parse(`${IR_SCHEME}:/${encodeURIComponent(path.parse(active.fileName).name)}.ir?${encodeURIComponent(active.fileName)}`);
    const document = await languages.setTextDocumentLanguage(await workspace.openTextDocument(uri), IR_LANGUAGE);
    await window.showTextDocument(document, { viewColumn: ViewColumn.Beside, preview: false, preserveFocus: true });
}

// Provides the IL of the built assembly of a document. The text is read-only, like a declaration document.
class IlSourceProvider implements TextDocumentContentProvider {
    async provideTextDocumentContent(uri: Uri): Promise<string> {
        if (!client) {
            return "";
        }

        // The query holds the document, and for a member also the type and method name, joined by a tab.
        // VS Code decodes the query once when it hands the URI over, so it is split as it is.
        const [document, typeName, methodName] = uri.query.split("\t");
        const result = await client.sendRequest<{ text: string | null; error: string | null }>(
            "socordia/ilSource", { document, typeName: typeName || undefined, methodName: methodName || undefined });
        return result.text ?? result.error ?? "";
    }
}

// Asks the server whether the document's project is built. When it has never been built, the user is asked to compile
// it first. When a source changed since the last build, the project is rebuilt without asking, so the decompile shows
// the current code. A yes builds the project and the caller continues; a no or a failed build stops the decompile.
async function ensureBuilt(document: string): Promise<boolean> {
    if (!client) {
        return false;
    }

    const probe = await client.sendRequest<{ notBuilt: boolean; stale: boolean; project: string | null }>(
        "socordia/ilSource", { document, typeName: "" });
    if (!probe.notBuilt && !probe.stale) {
        return true;
    }

    if (probe.notBuilt) {
        const answer = await window.showInformationMessage(
            "This project has not been compiled yet. Compile it now to decompile?", "Compile", "Cancel");
        if (answer !== "Compile" || !probe.project) {
            return false;
        }
    }

    if (!probe.project) {
        return false;
    }

    const built = await window.withProgress(
        { location: ProgressLocation.Notification, title: "Compiling project" },
        () => buildProject(probe.project!));
    if (!built) {
        window.showErrorMessage("The project could not be compiled, so it cannot be decompiled.");
    }
    return built;
}

// Shows a warning in the status bar while the project of the active .scs file has changed since its last build. Clicking
// it rebuilds the project, so the decompile and the run use the current code.
let buildStatus: StatusBarItem | undefined;

function watchBuildStatus(context: ExtensionContext): void {
    buildStatus = window.createStatusBarItem(StatusBarAlignment.Left, 50);
    buildStatus.command = "socordia.buildProject";
    context.subscriptions.push(buildStatus);

    const refresh = () => void updateBuildStatus();
    context.subscriptions.push(
        window.onDidChangeActiveTextEditor(refresh),
        workspace.onDidSaveTextDocument(refresh),
        commands.registerCommand("socordia.buildProject", () => buildActiveProject()),
    );
    refresh();
}

async function updateBuildStatus(): Promise<void> {
    const active = window.activeTextEditor?.document;
    if (!buildStatus || !client || !active || active.languageId !== "scs") {
        buildStatus?.hide();
        return;
    }

    const probe = await client.sendRequest<{ notBuilt: boolean; stale: boolean; project: string | null }>(
        "socordia/ilSource", { document: active.fileName, typeName: "" });
    if (!probe.stale) {
        buildStatus.hide();
        return;
    }

    const german = env.language.startsWith("de");
    buildStatus.text = german ? "$(warning) Socordia: Build veraltet" : "$(warning) Socordia: build outdated";
    buildStatus.tooltip = german
        ? "Das Projekt hat sich seit dem letzten Build geändert. Klicken, um es neu zu bauen."
        : "The project changed since its last build. Click to build it.";
    buildStatus.show();
}

async function buildActiveProject(): Promise<void> {
    const active = window.activeTextEditor?.document;
    if (!active || !client) {
        return;
    }

    const probe = await client.sendRequest<{ notBuilt: boolean; stale: boolean; project: string | null }>(
        "socordia/ilSource", { document: active.fileName, typeName: "" });
    if (!probe.project) {
        window.showWarningMessage("No Socordia project was found for this file.");
        return;
    }

    const built = await window.withProgress(
        { location: ProgressLocation.Notification, title: "Compiling project" },
        () => buildProject(probe.project!));
    if (built) {
        void updateBuildStatus();
    }
}

// Runs `dotnet build` on the project file and reports whether it succeeded. The compiler output goes to the output
// channel, and a failed build offers to show it, so the reason is not lost.
export function buildProject(project: string): Promise<boolean> {
    return new Promise((resolve) => {
        execFile("dotnet", ["build", project], { cwd: path.dirname(project), maxBuffer: 16 * 1024 * 1024 },
            (error, stdout, stderr) => {
                output?.info(`dotnet build ${project}`);
                output?.info(stdout);
                output?.info(stderr);
                if (!error) {
                    resolve(true);
                    return;
                }

                output?.error(`Build of ${project} failed: ${errorMessage(error)}`);
                window.showErrorMessage(`Building ${path.basename(project)} failed.`, "Show Output").then(choice => {
                    if (choice === "Show Output") {
                        output?.show();
                    }
                });
                resolve(false);
            });
    });
}

// Opens the IL of one type or method of a document beside the editor, read-only.
async function decompileMember(uri: string, typeName: string, methodName: string | null): Promise<void> {
    const document = Uri.parse(uri).fsPath;
    if (!await ensureBuilt(document)) {
        return;
    }

    const name = methodName ? `${typeName}.${methodName}` : typeName;
    const query = [document, typeName, methodName ?? ""].join("\t");
    const ilUri = Uri.parse(`${IL_SCHEME}:/${encodeURIComponent(name)}.il?${encodeURIComponent(query)}`);
    const opened = await languages.setTextDocumentLanguage(await workspace.openTextDocument(ilUri), IL_LANGUAGE);
    await window.showTextDocument(opened, { viewColumn: ViewColumn.Beside, preview: false, preserveFocus: true });
}

// Opens the IL of the active Socordia document beside the editor, read-only.
async function decompileCurrentFile(): Promise<void> {
    const active = window.activeTextEditor?.document;
    if (!active || active.languageId !== "scs") {
        window.showWarningMessage("Open a Socordia (.scs) file to decompile it.");
        return;
    }

    if (!await ensureBuilt(active.fileName)) {
        return;
    }

    const uri = Uri.parse(`${IL_SCHEME}:/${encodeURIComponent(path.parse(active.fileName).name)}.il?${encodeURIComponent(active.fileName)}`);
    const document = await languages.setTextDocumentLanguage(await workspace.openTextDocument(uri), IL_LANGUAGE);
    await window.showTextDocument(document, { viewColumn: ViewColumn.Beside, preview: false, preserveFocus: true });
}

// Opens the code a type's mixins generated beside the editor, read-only.
async function showGeneratedCode(uri: string, targetName: string): Promise<void> {
    const document = Uri.parse(uri).fsPath;
    const query = encodeURIComponent(document);
    const generatedUri = Uri.parse(`${GENERATED_SCHEME}:/${encodeURIComponent(targetName)}.scs?doc=${query}`);
    const opened = await workspace.openTextDocument(generatedUri);
    await window.showTextDocument(opened, { viewColumn: ViewColumn.Beside, preview: true, preserveFocus: true });
}

async function showExpandedType(uri: string, targetName: string, offset: number): Promise<void> {
    const document = Uri.parse(uri).fsPath;
    const expandedUri = Uri.parse(`${EXPANDED_SCHEME}:/${offset}/${encodeURIComponent(targetName)}.scs?doc=${encodeURIComponent(document)}`);
    const opened = await workspace.openTextDocument(expandedUri);
    await window.showTextDocument(opened, { viewColumn: ViewColumn.Beside, preview: true, preserveFocus: true });
}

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

// Provides the generated mixin code of a type. The preview is read-only: the editor only shows its text.
class MixinExpansionTraceProvider implements TextDocumentContentProvider {
    async provideTextDocumentContent(uri: Uri): Promise<string> {
        if (!client) return "";
        const result = await client.sendRequest<{ text: string | null }>("socordia/mixinExpansionTrace", { uri: uri.toString() });
        return result.text ?? "No mixin expansion trace was produced.";
    }
}

async function debugMixinTemplate(uri: string, mixinName: string, targetName?: string): Promise<void> {
    if (!client) return;
    const reportUri = Uri.parse(`${MIXIN_TRACE_SCHEME}:/${encodeURIComponent(mixinName)}.trace?doc=${encodeURIComponent(Uri.parse(uri).fsPath)}&target=${encodeURIComponent(targetName ?? "")}&format=text`);
    const report = await workspace.openTextDocument(reportUri);
    await window.showTextDocument(report, { viewColumn: ViewColumn.Beside, preview: false, preserveFocus: true });
}

class GeneratedSourceProvider implements TextDocumentContentProvider {
    private readonly changes = new EventEmitter<Uri>();
    private readonly opened = new Map<string, Uri>();
    private refreshTimer: ReturnType<typeof setTimeout> | undefined;
    readonly onDidChange = this.changes.event;

    async provideTextDocumentContent(uri: Uri): Promise<string> {
        this.opened.set(uri.toString(), uri);
        if (!client) {
            return "";
        }

        const result = await client.sendRequest<{ text: string | null }>("socordia/generatedSource", { uri: uri.toString() });
        return result.text ?? "";
    }

    refresh(): void {
        if (this.refreshTimer) {
            clearTimeout(this.refreshTimer);
        }
        this.refreshTimer = setTimeout(() => {
            this.refreshTimer = undefined;
            for (const uri of this.opened.values()) {
                this.changes.fire(uri);
            }
        }, 250);
    }

    forget(uri: Uri): void {
        this.opened.delete(uri.toString());
    }

    dispose(): void {
        if (this.refreshTimer) {
            clearTimeout(this.refreshTimer);
        }
        this.changes.dispose();
        this.opened.clear();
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
        generatedCodeLens: workspace.getConfiguration("socordia").get<boolean>("generatedCodeLens.enabled", true),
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

// Asks for the severity of a rule and forwards it to the language server, which writes it into the nearest
// .editorconfig. One quick pick keeps the code action list short, instead of one action per severity level.
async function configureSeverity(uri: string, rule: string, currentSeverity: string): Promise<void> {
    if (!client) {
        return;
    }

    const levels = [
        { label: "None", severity: "none", detail: "Turn the rule off" },
        { label: "Warning", severity: "warning", detail: "Show findings of the rule as warnings" },
        { label: "Error", severity: "error", detail: "Show findings of the rule as errors" }
    ];

    const picked = await window.showQuickPick(
        levels.map(level => ({
            label: level.label,
            description: level.severity === currentSeverity ? "current" : undefined,
            detail: level.detail,
            severity: level.severity
        })),
        { title: `Set ${rule} severity in .editorconfig`, placeHolder: "Choose the severity" });

    if (!picked || picked.severity === currentSeverity) {
        return;
    }

    try {
        await client.sendRequest("workspace/executeCommand", {
            command: "socordia.lsp.setSeverity",
            arguments: [uri, rule, picked.severity]
        });
    } catch (error) {
        window.showErrorMessage(`Could not set the ${rule} severity: ${error}`);
    }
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

// Runs every test of the project of the active Socordia file, or of the first project in the workspace when no file is
// open. The server runs `dotnet test` on the project without a filter and reports the result in a message.
async function runAllTests(): Promise<void> {
    if (!client) {
        return;
    }

    const active = window.activeTextEditor?.document;
    let document = active && active.languageId === "scs" ? active.uri.toString() : null;
    if (!document) {
        // A project file locates its own project, so it stands in for a document.
        document = (await workspace.findFiles("**/*.scsproj", "**/{bin,obj,node_modules}/**", 1))[0]?.toString() ?? null;
    }
    if (!document) {
        window.showWarningMessage("No Socordia project was found in this workspace.");
        return;
    }

    try {
        await client.sendRequest("workspace/executeCommand", {
            command: "socordia.lsp.runAllTests",
            arguments: [document]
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

// Runs the active .scs file on its own, without a project around it. The server compiles it, so the same run path
// works for a single file as for a project.
async function runLooseFile(): Promise<void> {
    const active = window.activeTextEditor?.document;
    if (!active || active.languageId !== "scs") {
        window.showWarningMessage("Open a Socordia (.scs) file to run it.");
        return;
    }

    await runProgram(active.uri.toString());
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

// Updates the Socordia.Sdk version of every project in the workspace to the latest version on NuGet.
async function updateSdkVersion(): Promise<void> {
    const projects = await workspace.findFiles("**/*.scsproj", "**/{node_modules,bin,obj}/**");
    if (projects.length === 0) {
        window.showWarningMessage("No .scsproj projects found in the workspace.");
        return;
    }

    try {
        const version = await window.withProgress(
            { location: ProgressLocation.Notification, title: "Reading latest Socordia.Sdk version" },
            () => fetchLatestSdkVersion());

        let references = 0;
        const updated: string[] = [];
        await window.withProgress(
            { location: ProgressLocation.Notification, title: `Updating Socordia.Sdk to ${version}` },
            async () => {
                for (const project of projects) {
                    const bytes = await workspace.fs.readFile(project);
                    const text = Buffer.from(bytes).toString("utf8");
                    if (referencesSocordiaSdk(text)) {
                        references++;
                    }
                    const next = updateSdkVersionInProject(text, version);
                    if (next === text) {
                        continue;
                    }
                    await workspace.fs.writeFile(project, Buffer.from(next, "utf8"));
                    updated.push(project.fsPath);
                }
            });

        if (updated.length > 0) {
            window.showInformationMessage(`Updated ${updated.length} project(s) to Socordia.Sdk ${version}.`);
        } else if (references === 0) {
            window.showInformationMessage("No project in the workspace references Socordia.Sdk.");
        } else {
            window.showInformationMessage(`All projects already use Socordia.Sdk ${version}.`);
        }
    } catch (error) {
        window.showErrorMessage(`Could not update the Socordia SDK version: ${error instanceof Error ? error.message : String(error)}`);
    }
}

// Installs the Socordia compiler (`scc`) as a global .NET tool, so it can be used from any terminal.
async function installCompilerCommand(): Promise<void> {
    try {
        await window.withProgress(
            { location: ProgressLocation.Notification, title: "Installing the Socordia compiler" },
            () => installCompiler());
        window.showInformationMessage("The Socordia compiler is installed as the global tool 'scc'.");
    } catch (error) {
        window.showErrorMessage(`Could not install the Socordia compiler: ${error instanceof Error ? error.message : String(error)}`);
    }
}

// Installs the newest .NET SDK the compiler supports for the current user and adds it to this session's PATH.
async function installDotNetSdkCommand(): Promise<void> {
    try {
        const result = await window.withProgress(
            { location: ProgressLocation.Notification, title: `Installing the .NET SDK ${SupportedDotNetSdkChannel}` },
            () => installDotNetSdk());
        window.showInformationMessage(
            `The .NET SDK ${SupportedDotNetSdkChannel} is installed in '${result.installDirectory}'. ` +
            "The directory was added to PATH for this VS Code session; add it to your PATH to use 'dotnet' from other terminals.");
    } catch (error) {
        window.showErrorMessage(`Could not install the .NET SDK: ${error instanceof Error ? error.message : String(error)}`);
    }
}

// Installs the newest Socordia.Sdk from NuGet into the Sdks folder of the newest .NET SDK, so projects need no version.
async function installSocordiaSdkCommand(): Promise<void> {
    try {
        const result = await window.withProgress(
            { location: ProgressLocation.Notification, title: `Installing the Socordia SDK ${SdkPackageName}` },
            () => installSocordiaSdk());
        const message = `${SdkPackageName} ${result.version} is installed in ` +
            `${result.targets.map(target => `'${target}'`).join(", ")}. ` +
            'Projects can now use <Project Sdk="Socordia.Sdk"> without a version.';
        if (result.warnings.length > 0) {
            window.showWarningMessage(`${message} ${result.warnings.join(" ")}`);
        } else {
            window.showInformationMessage(message);
        }
    } catch (error) {
        window.showErrorMessage(`Could not install the Socordia SDK: ${error instanceof Error ? error.message : String(error)}`);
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