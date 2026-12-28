'use strict';

import * as path from 'path';
import {
  EventEmitter, ExtensionContext, FileType, RelativePattern, ThemeIcon, TreeDataProvider, TreeItem,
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

// Shows the project outline in its own view. The view refreshes when a Socordia file is created, deleted or saved.
export function registerProjectOutline(context: ExtensionContext, client: () => LanguageClient | undefined): ProjectOutlineProvider {
  const provider = new ProjectOutlineProvider(client);
  const view = window.createTreeView('socordia.projectOutline', { treeDataProvider: provider, showCollapseAll: true });

  const watcher = workspace.createFileSystemWatcher('**/*.{scs,scsproj,sln,slnx}');
  context.subscriptions.push(
    view,
    watcher,
    watcher.onDidCreate(() => provider.refresh()),
    watcher.onDidDelete(() => provider.refresh()),
    commands.registerCommand('socordia.refreshProjectOutline', () => provider.refresh()),
  );

  return provider;
}
