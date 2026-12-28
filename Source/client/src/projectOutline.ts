'use strict';

import * as path from 'path';
import {
  EventEmitter, ExtensionContext, FileType, ProgressLocation, RelativePattern, ThemeIcon, TreeDataProvider, TreeItem,
  TreeItemCollapsibleState, Uri, window, workspace, commands
} from 'vscode';
import type { LanguageClient } from 'vscode-languageclient/node';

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
type OutlineNode = { solutionNode: SolutionNodeData } | EntryNode;

// Shows the solution of the workspace: its solution folders and projects, and for each project its files, folders and
// references grouped by kind. The tree comes from the server, which reads the solution file.
export class ProjectOutlineProvider implements TreeDataProvider<OutlineNode> {
  private readonly changed = new EventEmitter<OutlineNode | undefined>();
  readonly onDidChangeTreeData = this.changed.event;

  constructor(private readonly client: () => LanguageClient | undefined) {}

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
      item.iconPath = node.isFolder ? ThemeIcon.Folder : ThemeIcon.File;
      return item;
    }

    const data = node.solutionNode;
    const collapsible = data.children.length > 0 || data.kind === 'project'
      ? TreeItemCollapsibleState.Collapsed
      : TreeItemCollapsibleState.None;
    const item = new TreeItem(data.label, collapsible);
    item.iconPath = iconOf(data.kind);
    if (data.path) {
      item.tooltip = data.path;
      if (data.kind === 'project' || data.kind === 'projectReference') {
        item.resourceUri = Uri.file(data.path);
      }
    }
    item.contextValue = data.kind;
    return item;
  }

  async getChildren(node?: OutlineNode): Promise<OutlineNode[]> {
    if (node instanceof EntryNode) {
      return node.isFolder ? listEntries(node.uri.fsPath) : [];
    }

    if (node) {
      const children: OutlineNode[] = node.solutionNode.children.map(child => ({ solutionNode: child }));
      // A project lists its files and folders first, then its references, which the server sent as children.
      if (node.solutionNode.kind === 'project' && node.solutionNode.path) {
        const entries = await listEntries(path.dirname(node.solutionNode.path));
        return [...entries, ...children];
      }
      return children;
    }

    return this.roots();
  }

  // The top level of the outline is the solution of the workspace, or nothing when it has none.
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
    return result.nodes.map(solutionNode => ({ solutionNode }));
  }
}

// The entries of a folder, folders first. The build output and the packages folder are left out, as they hold copies or
// downloads rather than the sources of the project.
async function listEntries(directory: string): Promise<EntryNode[]> {
  const uri = Uri.file(directory);
  const entries = await workspace.fs.readDirectory(uri);
  return entries
    .filter(([name]) => name !== 'bin' && name !== 'obj' && name !== 'node_modules' && !name.startsWith('.'))
    .sort(([a, aType], [b, bType]) => (aType === bType ? a.localeCompare(b) : (aType & FileType.Directory ? -1 : 1)))
    .map(([name, type]) => new EntryNode(Uri.joinPath(uri, name), (type & FileType.Directory) !== 0));
}

// Finds one Socordia file or project of the workspace, so the server can locate the solution that holds it. A project
// file works as well as a source file, because the server only looks at its folder.
async function findAnyDocument(root: Uri): Promise<Uri | undefined> {
  const found = await workspace.findFiles(new RelativePattern(root, '**/*.{scs,scsproj}'), '**/{bin,obj,node_modules}/**', 1);
  return found[0];
}

// The icon of each kind of node. Packages, projects and assemblies are told apart by their icon.
function iconOf(kind: SolutionNodeData['kind']): ThemeIcon {
  switch (kind) {
    case 'solutionFolder': return ThemeIcon.Folder;
    case 'project': return new ThemeIcon('package');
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

  const document = (await workspace.findFiles(new RelativePattern(folder.uri, '**/*.{scs,scsproj}'), '**/{bin,obj,node_modules}/**', 1))[0];
  if (!document) {
    return undefined;
  }

  const result = await client.sendRequest<{ solution: string | null }>('socordia/solutionTree', { document: document.fsPath });
  return result.solution ?? undefined;
}

// Shows the project outline in its own view. The view refreshes when a Socordia file is created, deleted or saved.
export function registerProjectOutline(context: ExtensionContext, client: () => LanguageClient | undefined,
  build: (project: string) => Promise<boolean>): ProjectOutlineProvider {
  const provider = new ProjectOutlineProvider(client);
  const view = window.createTreeView('socordia.projectOutline', { treeDataProvider: provider, showCollapseAll: true });

  const watcher = workspace.createFileSystemWatcher('**/*.{scs,scsproj,sln,slnx}');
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
  );

  return provider;
}
