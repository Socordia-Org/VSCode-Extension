'use strict';

import * as path from 'path';
import { execFile } from 'child_process';
import {
  DataTransfer, DataTransferItem, EventEmitter, ExtensionContext, FileType, ProgressLocation, RelativePattern, ThemeIcon,
  TreeDataProvider, TreeDragAndDropController, TreeItem,
  TreeItemCollapsibleState, Uri, window, workspace, commands
} from 'vscode';
import type { LanguageClient } from 'vscode-languageclient/node';
import { openNuGetExplorer, pickProject } from './nugetExplorer';

// The output channel the dotnet commands write to. It is the channel of the extension, passed in at registration.
let output: { info(message: string): void; error(message: string): void; show(): void } | undefined;

// A node of the solution tree as the server sends it.
interface SolutionNodeData {
  label: string;
  kind: 'solutionFolder' | 'project' | 'projectReference' | 'package' | 'assembly' | 'referenceGroup';
  path: string | null;
  children: SolutionNodeData[];
}

// A folder or file inside a project, read from the file system.
class EntryNode {
  constructor(readonly uri: Uri, readonly isFolder: boolean) {}
}

// A node of the outline: a piece of the solution tree, or a file or folder of a project.
// `projectFile` is set on the nodes below a project, so a reference group knows the project it belongs to.
type OutlineNode = { solutionNode: SolutionNodeData; projectFile?: string } | EntryNode;

// Shows the solution of the workspace: its solution folders and projects, and for each project its files, folders and
// references grouped by kind. The tree comes from the server, which reads the solution file.
export class ProjectOutlineProvider implements TreeDataProvider<OutlineNode> {
  private readonly changed = new EventEmitter<OutlineNode | undefined>();
  readonly onDidChangeTreeData = this.changed.event;

  // The project files of the solution as they were last loaded, offered when a reference is added.
  projectFiles: string[] = [];

  // The top-level nodes of the outline as they were last loaded. They start expanded, so the first level is open.
  private readonly rootNodes = new Set<OutlineNode>();

  // The build state of each project, keyed by project file, as the server last reported it.
  readonly buildStates = new Map<string, BuildState>();

  constructor(private readonly client: () => LanguageClient | undefined, private readonly nugetIcon?: Uri) {}

  refresh(): void {
    this.changed.fire(undefined);
  }

  getTreeItem(node: OutlineNode): TreeItem {
    if (node instanceof EntryNode) {
      const item = new TreeItem(path.basename(node.uri.fsPath),
        node.isFolder ? TreeItemCollapsibleState.Collapsed : TreeItemCollapsibleState.None);
      item.resourceUri = node.uri;
      if (!node.isFolder) {
        item.command = { command: 'vscode.open', title: 'Open', arguments: [node.uri] };
      }
      // Folders and Socordia files get their own context values, so only they offer their own actions.
      item.contextValue = node.isFolder ? 'folder' : node.uri.fsPath.endsWith('.scs') ? 'socordiaFile' : undefined;
      item.iconPath = node.isFolder ? ThemeIcon.Folder : ThemeIcon.File;
      return item;
    }

    const data = node.solutionNode;
    const hasChildren = data.children.length > 0 || data.kind === 'project';
    // The first level starts expanded, every deeper level starts collapsed.
    const collapsible = !hasChildren ? TreeItemCollapsibleState.None
      : this.rootNodes.has(node) ? TreeItemCollapsibleState.Expanded
      : TreeItemCollapsibleState.Collapsed;
    // A project keeps the project icon. Once a build exists, a check mark follows its name, so the build is visible at a
    // glance; an outdated or missing build gets a short note instead.
    const state = data.kind === 'project' && data.path ? this.buildStates.get(data.path) : undefined;
    const item = new TreeItem(state === 'current' ? `${data.label} ✓` : data.label, collapsible);
    item.iconPath = data.kind === 'package' && this.nugetIcon ? this.nugetIcon : iconOf(data.kind);
    if (state === 'current') {
      item.description = 'built';
    } else if (state === 'outdated') {
      item.description = 'outdated';
    } else if (state === 'notBuilt') {
      item.description = 'not built';
    }
    if (data.path) {
      item.tooltip = data.path;
      if (data.kind === 'project' || data.kind === 'projectReference') {
        item.resourceUri = Uri.file(data.path);
      }
    }
    // The two reference groups share a kind, so each gets its own context value for its menu entries.
    item.contextValue = data.kind === 'referenceGroup'
      ? (data.label === 'Packages' ? 'packagesGroup' : data.label === 'Projects' ? 'projectsGroup' : data.kind)
      : data.kind;
    return item;
  }

  async getChildren(node?: OutlineNode): Promise<OutlineNode[]> {
    if (node instanceof EntryNode) {
      return node.isFolder ? listEntries(node.uri.fsPath) : [];
    }

    if (node) {
      // A project passes its own file on to the nodes below it, so a reference group can find the project it belongs to.
      const owner = node.solutionNode.kind === 'project' ? node.solutionNode.path ?? undefined : node.projectFile;
      const children: OutlineNode[] = node.solutionNode.children.map(child => ({ solutionNode: child, projectFile: owner }));
      // A project lists its references first, then its files and folders.
      if (node.solutionNode.kind === 'project' && node.solutionNode.path) {
        const entries = await listEntries(path.dirname(node.solutionNode.path));
        return [...children, ...entries];
      }
      return children;
    }

    return this.roots();
  }

  // The top level of the outline is the solution of the workspace, or the single project it holds when it has no
  // solution, or nothing when it has neither.
  private async roots(): Promise<OutlineNode[]> {
    const client = this.client();
    const folder = workspace.workspaceFolders?.[0];
    if (!client || !folder) {
      return [];
    }

    const document = await findAnyDocument(folder.uri);
    if (!document) {
      return [];
    }

    const result = await client.sendRequest<{ solution: string | null; nodes: SolutionNodeData[] }>(
      'socordia/solutionTree', { document: document.fsPath });
    this.projectFiles = projectFilesIn(result.nodes);
    await this.checkBuildStates(client);
    this.rootNodes.clear();
    const roots = result.nodes.map(solutionNode => ({ solutionNode }));
    roots.forEach(root => this.rootNodes.add(root));
    return roots;
  }

  // Asks the server for each project whether it is built and current. A project's own file stands in for a document,
  // because the server looks at the folder of the document.
  private async checkBuildStates(client: LanguageClient): Promise<void> {
    this.buildStates.clear();
    for (const project of this.projectFiles) {
      try {
        const probe = await client.sendRequest<{ notBuilt: boolean; stale: boolean }>(
          'socordia/ilSource', { document: project, typeName: '' });
        this.buildStates.set(project, probe.notBuilt ? 'notBuilt' : probe.stale ? 'outdated' : 'current');
      } catch {
        // A project the server cannot check keeps its plain icon.
      }
    }
  }
}

// The entries of a folder, folders first. The build output and the packages folder are left out, as they hold copies or
// downloads rather than the sources of the project. The project file is left out too: its project node already stands
// for it.
async function listEntries(directory: string): Promise<EntryNode[]> {
  const uri = Uri.file(directory);
  const entries = await workspace.fs.readDirectory(uri);
  return entries
    .filter(([name]) => name !== 'bin' && name !== 'obj' && name !== 'node_modules' && !name.startsWith('.')
      && !/\.[a-z]*proj$/i.test(name))
    .sort(([a, aType], [b, bType]) => (aType === bType ? a.localeCompare(b) : (aType & FileType.Directory ? -1 : 1)))
    .map(([name, type]) => new EntryNode(Uri.joinPath(uri, name), (type & FileType.Directory) !== 0));
}

// Finds one Socordia file or project of the workspace, so the server can locate the solution that holds it. A project
// file works as well as a source file, because the server only looks at its folder.
async function findAnyDocument(root: Uri): Promise<Uri | undefined> {
  const found = await workspace.findFiles(new RelativePattern(root, `{**/*.scs,${PROJECT_GLOB}}`), '**/{bin,obj,node_modules}/**', 1);
  return found[0];
}

// The icon of each kind of node. Packages, projects and assemblies are told apart by their icon.
function iconOf(kind: SolutionNodeData['kind']): ThemeIcon {
  switch (kind) {
    case 'solutionFolder': return ThemeIcon.Folder;
    case 'project': return new ThemeIcon('project');
    case 'projectReference': return new ThemeIcon('references');
    case 'package': return new ThemeIcon('extensions');
    case 'assembly': return new ThemeIcon('library');
    case 'referenceGroup': return new ThemeIcon('symbol-namespace');
  }
}

// Asks for a template and a name, creates the project from the template and adds it to the solution of the workspace.
// The new project is shown in the outline after it is added.
async function addProjectToSolution(provider: ProjectOutlineProvider, client: () => LanguageClient | undefined): Promise<void> {
  const current = client();
  if (!current) {
    return;
  }

  const solution = await findSolution(current);
  if (!solution) {
    window.showWarningMessage('No solution was found for this workspace.');
    return;
  }

  const templates = await current.sendRequest<{ templates: { short: string; name: string }[]; error: string | null }>(
    'socordia/listTemplates', {});
  if (templates.error || templates.templates.length === 0) {
    window.showErrorMessage(`No Socordia project templates are installed. ${templates.error ?? ''}`.trim());
    return;
  }

  const picked = await window.showQuickPick(
    templates.templates.map(template => ({ label: template.name, description: template.short, short: template.short })),
    { title: 'New Socordia project', placeHolder: 'Choose the project template' });
  if (!picked) {
    return;
  }

  const name = await window.showInputBox({
    title: 'New Socordia project',
    prompt: 'Name of the project. It becomes the folder, the assembly and the namespace.',
    validateInput: value => /^[A-Za-z_][A-Za-z0-9_]*$/.test(value.trim()) ? undefined
      : 'Use only letters, digits and underscores, and start with a letter or underscore.'
  });
  if (!name) {
    return;
  }

  const result = await window.withProgress(
    { location: ProgressLocation.Notification, title: 'Creating project' },
    () => current.sendRequest<{ project: string | null; error: string | null }>(
      'socordia/addProject', { solution, template: picked.short, name: name.trim() }));

  if (result.error || !result.project) {
    window.showErrorMessage(`Could not add the project: ${result.error ?? 'unknown error'}`);
    return;
  }

  window.showInformationMessage(`Added ${name.trim()} to the solution.`);
  provider.refresh();
}

// The project file of a project node, or undefined when the node is not a project.
function projectFileOf(node: OutlineNode | undefined): string | undefined {
  if (!node || !('solutionNode' in node) || node.solutionNode.kind !== 'project' || !node.solutionNode.path) {
    return undefined;
  }
  return node.solutionNode.path;
}

// Builds the project of the node, reporting the result in the output channel like the build of the decompile does.
async function buildFromOutline(node: OutlineNode | undefined, build: (project: string) => Promise<boolean>): Promise<void> {
  const project = projectFileOf(node);
  if (!project) {
    window.showWarningMessage('Choose a project to build.');
    return;
  }

  const built = await window.withProgress(
    { location: ProgressLocation.Notification, title: `Building ${path.basename(project)}` },
    () => build(project));
  if (built) {
    window.showInformationMessage(`${path.basename(project)} built.`);
  }
}

// Runs every test of this project only. The server finds the project from the project file it is given.
async function runProjectTests(node: OutlineNode | undefined, client: () => LanguageClient | undefined): Promise<void> {
  const project = projectFileOf(node);
  const current = client();
  if (!project || !current) {
    window.showWarningMessage('Choose a project to run its tests.');
    return;
  }

  try {
    await current.sendRequest('workspace/executeCommand', {
      command: 'socordia.lsp.runAllTests',
      arguments: [Uri.file(project).toString()]
    });
  } catch (error) {
    window.showErrorMessage(`Socordia test run failed: ${error}`);
  }
}

// Adds a NuGet package to the project of the Packages group, with an optional version. The package is restored by the
// dotnet CLI, which writes the PackageReference in the project file.
async function addPackage(node: OutlineNode | undefined, provider: ProjectOutlineProvider,
  client: () => LanguageClient | undefined): Promise<void> {
  const project = referenceProjectOf(node);
  if (!project) {
    window.showWarningMessage('Choose the Packages group of a project.');
    return;
  }

  const name = await window.showInputBox({
    title: 'Add NuGet package',
    prompt: 'Name of the package, as on NuGet.org',
    validateInput: value => value.trim().length > 0 ? undefined : 'Enter a package name.'
  });
  if (!name) {
    return;
  }

  const version = await window.showInputBox({
    title: 'Add NuGet package',
    prompt: 'Version. Leave empty for the latest version.'
  });

  const args = ['add', project, 'package', name.trim(), ...(version?.trim() ? ['--version', version.trim()] : [])];
  await runDotnetWithProgress(`Adding ${name.trim()}`, args, path.dirname(project), provider, client);
}

// Adds a reference from the project of the Projects group to another project of the solution. The projects offered are
// the ones the outline lists under the solution.
async function addProjectReference(node: OutlineNode | undefined, provider: ProjectOutlineProvider,
  solutionProjects: () => string[], client: () => LanguageClient | undefined): Promise<void> {
  const project = referenceProjectOf(node);
  if (!project) {
    window.showWarningMessage('Choose the Projects group of a project.');
    return;
  }

  const candidates = solutionProjects().filter(candidate => candidate !== project);
  const picked = await window.showQuickPick(
    candidates.map(candidate => ({ label: path.basename(candidate, path.extname(candidate)), description: candidate, candidate })),
    { title: 'Add project reference', placeHolder: 'Choose the project to reference' });
  if (!picked) {
    return;
  }

  await runDotnetWithProgress(`Referencing ${picked.label}`,
    ['add', project, 'reference', picked.candidate], path.dirname(project), provider, client);
}

// The build state of a project: current, outdated, or never built.
type BuildState = 'current' | 'outdated' | 'notBuilt';

// Every project file in a solution tree, in the order the tree lists them.
function projectFilesIn(nodes: SolutionNodeData[]): string[] {
  return nodes.flatMap(node => [
    ...(node.kind === 'project' && node.path ? [node.path] : []),
    ...projectFilesIn(node.children),
  ]);
}

// The projects of the solution the outline shows, for the project reference picker.
function solutionProjectsOf(provider: ProjectOutlineProvider): string[] {
  return provider.projectFiles;
}

// Every MSBuild project file: .scsproj, .csproj, .fsproj, .vbproj and the rest. The outline lists them all.
const PROJECT_GLOB = '**/*.*proj';

// The drag and drop of the outline. Only Socordia files can be dragged, and they can be dropped on a folder of a project
// or on the project itself. The file keeps its name and moves into the target folder.
const SOCORDIA_FILE_MIME = 'application/vnd.socordia.file';

class OutlineDragAndDrop implements TreeDragAndDropController<OutlineNode> {
  readonly dragMimeTypes = [SOCORDIA_FILE_MIME];
  readonly dropMimeTypes = [SOCORDIA_FILE_MIME];

  constructor(private readonly provider: ProjectOutlineProvider) {}

  handleDrag(source: readonly OutlineNode[], dataTransfer: DataTransfer): void {
    const files = source.filter((node): node is EntryNode =>
      node instanceof EntryNode && !node.isFolder && node.uri.fsPath.endsWith('.scs'));
    if (files.length === 0) {
      return;
    }
    dataTransfer.set(SOCORDIA_FILE_MIME, new DataTransferItem(files.map(file => file.uri.fsPath)));
  }

  async handleDrop(target: OutlineNode | undefined, dataTransfer: DataTransfer): Promise<void> {
    const item = dataTransfer.get(SOCORDIA_FILE_MIME);
    let files: string[] = [];
    try {
      files = item ? JSON.parse(await item.asString()) as string[] : [];
    } catch {
      files = [];
    }
    const folder = dropFolderOf(target);
    if (!folder || files.length === 0) {
      return;
    }

    for (const file of files) {
      const destination = Uri.file(path.join(folder, path.basename(file)));
      if (path.dirname(file) === folder) {
        continue;
      }
      if (await exists(destination)) {
        window.showErrorMessage(`${path.basename(file)} already exists in ${path.basename(folder)}.`);
        continue;
      }
      await workspace.fs.rename(Uri.file(file), destination, { overwrite: false });
    }
    this.provider.refresh();
  }
}

// The folder a dropped file goes into: a folder of the tree, or the folder of a project. Anything else takes no drop.
function dropFolderOf(node: OutlineNode | undefined): string | undefined {
  if (node instanceof EntryNode && node.isFolder) {
    return node.uri.fsPath;
  }
  if (node && 'solutionNode' in node && node.solutionNode.kind === 'project' && node.solutionNode.path) {
    return path.dirname(node.solutionNode.path);
  }
  return undefined;
}

// Renames a Socordia file in its folder. The new name keeps the .scs extension and must not exist already.
async function renameFile(node: OutlineNode | undefined, provider: ProjectOutlineProvider): Promise<void> {
  if (!node || !(node instanceof EntryNode) || node.isFolder || path.extname(node.uri.fsPath) !== '.scs') {
    window.showWarningMessage('Choose a Socordia file to rename.');
    return;
  }

  const current = path.basename(node.uri.fsPath, '.scs');
  const name = await window.showInputBox({
    title: 'Rename Socordia file',
    value: current,
    validateInput: value => /^[A-Za-z_][A-Za-z0-9_]*$/.test(value.trim()) ? undefined
      : 'Use only letters, digits and underscores, and start with a letter or underscore.'
  });
  if (!name || name.trim() === current) {
    return;
  }

  const target = Uri.file(path.join(path.dirname(node.uri.fsPath), `${name.trim()}.scs`));
  if (await exists(target)) {
    window.showErrorMessage(`${path.basename(target.fsPath)} already exists in this folder.`);
    return;
  }

  await workspace.fs.rename(node.uri, target, { overwrite: false });
  provider.refresh();
}

// Deletes a Socordia file after the user confirms. The deletion goes to the trash, so it can be restored.
async function deleteFile(node: OutlineNode | undefined, provider: ProjectOutlineProvider): Promise<void> {
  if (!node || !(node instanceof EntryNode) || node.isFolder || path.extname(node.uri.fsPath) !== '.scs') {
    window.showWarningMessage('Choose a Socordia file to delete.');
    return;
  }

  const name = path.basename(node.uri.fsPath);
  const answer = await window.showWarningMessage(`Delete ${name}?`, { modal: true }, 'Delete');
  if (answer !== 'Delete') {
    return;
  }

  await workspace.fs.delete(node.uri, { useTrash: true });
  provider.refresh();
}

// Creates a folder in the folder of the node, which is the project folder or a folder inside it. The folder name must be
// a valid identifier, because a folder becomes a namespace part.
async function newFolder(node: OutlineNode | undefined, provider: ProjectOutlineProvider): Promise<void> {
  let parent: string | undefined;
  if (node instanceof EntryNode && node.isFolder) {
    parent = node.uri.fsPath;
  } else if (node && 'solutionNode' in node && node.solutionNode.kind === 'project' && node.solutionNode.path) {
    parent = path.dirname(node.solutionNode.path);
  }
  if (!parent) {
    window.showWarningMessage('Choose a project or a folder to add a folder to.');
    return;
  }

  const name = await window.showInputBox({
    title: 'New folder',
    prompt: 'Name of the folder. It becomes a namespace part.',
    validateInput: value => /^[A-Za-z_][A-Za-z0-9_]*$/.test(value.trim()) ? undefined
      : 'Use only letters, digits and underscores, and start with a letter or underscore.'
  });
  if (!name) {
    return;
  }

  const target = Uri.file(path.join(parent, name.trim()));
  if (await exists(target)) {
    window.showErrorMessage(`${name.trim()} already exists here.`);
    return;
  }

  await workspace.fs.createDirectory(target);
  provider.refresh();
}

// Whether a file exists at the given location.
async function exists(uri: Uri): Promise<boolean> {
  try {
    await workspace.fs.stat(uri);
    return true;
  } catch {
    return false;
  }
}

// Shows a project, folder or file in the operating system's file explorer. The built-in command does the work; this
// command only passes the path of the node.
async function revealInExplorer(node: OutlineNode | undefined): Promise<void> {
  const uri = node instanceof EntryNode ? node.uri
    : node && 'solutionNode' in node && node.solutionNode.path ? Uri.file(node.solutionNode.path) : undefined;
  if (!uri) {
    window.showWarningMessage('Choose a project, folder or file to reveal.');
    return;
  }

  await commands.executeCommand('revealFileInOS', uri);
}

// Opens a solution or a single project from the workspace or from anywhere on disk. The chosen file's folder becomes the
// workspace, so the outline shows that solution, or that project when its folder holds no solution.
async function openSolutionOrProject(): Promise<void> {
  const picked = await window.showOpenDialog({
    title: 'Open Solution or Project',
    canSelectFiles: true,
    canSelectFolders: false,
    canSelectMany: false,
    openLabel: 'Open',
    filters: {
      'Solutions and Projects': ['sln', 'slnx', 'scsproj', 'csproj', 'fsproj', 'vbproj'],
      'Solutions': ['sln', 'slnx'],
      'Projects': ['scsproj', 'csproj', 'fsproj', 'vbproj'],
    },
  });
  const file = picked?.[0];
  if (!file) {
    return;
  }

  await commands.executeCommand('vscode.openFolder', Uri.file(path.dirname(file.fsPath)));
}

// Adds a project that exists in the workspace but is not in the solution yet. The projects offered are the ones the
// outline does not list under the solution.
async function addExistingProject(provider: ProjectOutlineProvider, client: () => LanguageClient | undefined): Promise<void> {
  const current = client();
  if (!current) {
    return;
  }

  const solution = await findSolution(current);
  if (!solution) {
    window.showWarningMessage('No solution was found for this workspace.');
    return;
  }

  const listed = new Set(provider.projectFiles.map(file => path.normalize(file).toLowerCase()));
  const candidates = (await workspace.findFiles(PROJECT_GLOB, '**/{bin,obj,node_modules}/**'))
    .map(uri => uri.fsPath)
    .filter(file => !listed.has(path.normalize(file).toLowerCase()));
  if (candidates.length === 0) {
    window.showInformationMessage('Every Socordia project of the workspace is already in the solution.');
    return;
  }

  const picked = await window.showQuickPick(
    candidates.map(candidate => ({ label: path.basename(candidate, path.extname(candidate)), description: candidate, candidate })),
    { title: 'Add existing project to the solution', placeHolder: 'Choose the project file' });
  if (!picked) {
    return;
  }

  await runDotnetWithProgress(`Adding ${picked.label}`, ['sln', solution, 'add', picked.candidate],
    path.dirname(solution), provider, client);
}

// Removes a project from the solution after the user confirms. The project folder and its files stay on disk; only the
// entry in the solution file goes.
async function removeFromSolution(node: OutlineNode | undefined, provider: ProjectOutlineProvider,
  client: () => LanguageClient | undefined): Promise<void> {
  const project = projectFileOf(node);
  const current = client();
  if (!project || !current) {
    window.showWarningMessage('Choose a project to remove from the solution.');
    return;
  }

  const solution = await findSolution(current);
  if (!solution) {
    window.showWarningMessage('No solution was found for this workspace.');
    return;
  }

  const name = path.basename(project);
  const answer = await window.showWarningMessage(
    `Remove ${name} from the solution? Its files stay on disk.`, { modal: true }, 'Remove');
  if (answer !== 'Remove') {
    return;
  }

  await runDotnetWithProgress(`Removing ${name}`, ['sln', solution, 'remove', project], path.dirname(solution), provider,
    client);
}

// The project file of a Packages or Projects group, or undefined when the node is another kind of node.
function referenceProjectOf(node: OutlineNode | undefined): string | undefined {
  if (!node || !('solutionNode' in node)) {
    return undefined;
  }
  const { kind, label } = node.solutionNode;
  const isGroup = kind === 'referenceGroup' && (label === 'Packages' || label === 'Projects');
  return isGroup ? node.projectFile : undefined;
}

// Runs a dotnet command with a progress notification, then refreshes the outline, since the references changed.
async function runDotnetWithProgress(title: string, args: string[], cwd: string, provider: ProjectOutlineProvider,
  client: () => LanguageClient | undefined): Promise<void> {
  const ok = await window.withProgress({ location: ProgressLocation.Notification, title }, () =>
    new Promise<boolean>(resolve => {
      execFile('dotnet', args, { cwd, maxBuffer: 16 * 1024 * 1024 }, (error, stdout, stderr) => {
        output?.info(stdout);
        output?.info(stderr);
        if (error) {
          window.showErrorMessage(`dotnet ${args[0]} failed: ${stderr.trim() || error.message}`);
        }
        resolve(!error);
      });
    }));
  if (ok) {
    await reloadProjects(client);
    provider.refresh();
  }
}

// Tells the server to index the packages that were just installed, so their namespaces and types are known without a
// restart of VS Code.
async function reloadProjects(client: () => LanguageClient | undefined): Promise<void> {
  await client()?.sendRequest('socordia/reloadProjects', {});
}

// Opens the project file of the node in the editor.
async function openProjectFile(node: OutlineNode | undefined): Promise<void> {
  const project = projectFileOf(node);
  if (!project) {
    window.showWarningMessage('Choose a project to open its project file.');
    return;
  }

  await window.showTextDocument(await workspace.openTextDocument(Uri.file(project)));
}

// Asks for a name and creates a Socordia source file in the folder of the project. The file holds a class of the same
// name, so it compiles as it is. An existing file is never overwritten, and the file opens after it is created.
async function addFileToProject(provider: ProjectOutlineProvider, node: OutlineNode | undefined): Promise<void> {
  if (!node || !('solutionNode' in node) || node.solutionNode.kind !== 'project' || !node.solutionNode.path) {
    window.showWarningMessage('Choose a project to add a file to.');
    return;
  }
  const project = node.solutionNode.path;

  const name = await window.showInputBox({
    title: 'New Socordia file',
    prompt: 'Name of the file. It also names the class in it.',
    validateInput: value => /^[A-Za-z_][A-Za-z0-9_]*$/.test(value.trim()) ? undefined
      : 'Use only letters, digits and underscores, and start with a letter or underscore.'
  });
  if (!name) {
    return;
  }

  const target = Uri.file(path.join(path.dirname(project), `${name.trim()}.scs`));
  try {
    await workspace.fs.stat(target);
    window.showErrorMessage(`${path.basename(target.fsPath)} already exists in this project.`);
    return;
  } catch {
    // The file does not exist yet, which is the case this command creates it for.
  }

  const className = name.trim();
  await workspace.fs.writeFile(target, Buffer.from(`public class ${className}\n{\n}\n`, 'utf8'));
  await window.showTextDocument(await workspace.openTextDocument(target));
  provider.refresh();
}

// The solution of the workspace, found by the server from the first Socordia file of the workspace.
async function findSolution(client: LanguageClient): Promise<string | undefined> {
  const folder = workspace.workspaceFolders?.[0];
  if (!folder) {
    return undefined;
  }

  const document = (await workspace.findFiles(new RelativePattern(folder.uri, `{**/*.scs,${PROJECT_GLOB}}`), '**/{bin,obj,node_modules}/**', 1))[0];
  if (!document) {
    return undefined;
  }

  const result = await client.sendRequest<{ solution: string | null }>('socordia/solutionTree', { document: document.fsPath });
  return result.solution ?? undefined;
}

// Shows the project outline in its own view. The view refreshes when a Socordia file is created, deleted or saved.
export function registerProjectOutline(context: ExtensionContext, client: () => LanguageClient | undefined,
  build: (project: string) => Promise<boolean>, log: { info(message: string): void; error(message: string): void; show(): void }): ProjectOutlineProvider {
  output = log;
  const provider = new ProjectOutlineProvider(client, Uri.joinPath(context.extensionUri, 'media', 'nuget.svg'));
  const view = window.createTreeView('socordia.projectOutline', {
    treeDataProvider: provider,
    showCollapseAll: true,
    dragAndDropController: new OutlineDragAndDrop(provider),
  });

  const watcher = workspace.createFileSystemWatcher(`{**/*.scs,${PROJECT_GLOB},**/*.sln,**/*.slnx}`);
  context.subscriptions.push(
    view,
    watcher,
    watcher.onDidCreate(() => provider.refresh()),
    watcher.onDidDelete(() => provider.refresh()),
    commands.registerCommand('socordia.refreshProjectOutline', () => provider.refresh()),
    commands.registerCommand('socordia.addProjectToSolution', () => addProjectToSolution(provider, client)),
    commands.registerCommand('socordia.addFileToProject', (node?: OutlineNode) => addFileToProject(provider, node)),
    commands.registerCommand('socordia.buildProjectFromOutline', (node?: OutlineNode) => buildFromOutline(node, build)),
    commands.registerCommand('socordia.runProjectTests', (node?: OutlineNode) => runProjectTests(node, client)),
    commands.registerCommand('socordia.openProjectFile', (node?: OutlineNode) => openProjectFile(node)),
    commands.registerCommand('socordia.newFolder', (node?: OutlineNode) => newFolder(node, provider)),
    commands.registerCommand('socordia.openNuGetExplorer', async (node?: OutlineNode) => {
      const project = projectFileOf(node) ?? await pickProject();
      if (project) {
        await openNuGetExplorer(project, client, () => provider.refresh());
      }
    }),
    commands.registerCommand('socordia.addExistingProject', () => addExistingProject(provider, client)),
    commands.registerCommand('socordia.revealInExplorer', (node?: OutlineNode) => revealInExplorer(node)),
    commands.registerCommand('socordia.openSolution', () => openSolutionOrProject()),
    commands.registerCommand('socordia.removeProjectFromSolution', (node?: OutlineNode) =>
      removeFromSolution(node, provider, client)),
    commands.registerCommand('socordia.renameSocordiaFile', (node?: OutlineNode) => renameFile(node, provider)),
    commands.registerCommand('socordia.deleteSocordiaFile', (node?: OutlineNode) => deleteFile(node, provider)),
    commands.registerCommand('socordia.addPackageToProject', (node?: OutlineNode) => addPackage(node, provider, client)),
    commands.registerCommand('socordia.addProjectReference', (node?: OutlineNode) =>
      addProjectReference(node, provider, () => solutionProjectsOf(provider), client)),
  );

  return provider;
}
