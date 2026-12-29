'use strict';

import * as path from 'path';
import { execFile } from 'child_process';
import { ProgressLocation, ViewColumn, WebviewPanel, window, workspace } from 'vscode';
import type { LanguageClient } from 'vscode-languageclient/node';
import { latestStableOf, searchPackages, versionsOf } from './nugetApi';

// One package the project references, with the newest stable version it could move to.
interface InstalledEntry {
  id: string;
  version: string | null;
  latest: string | null;
}

// The messages the webview sends to the extension.
type FromWebview =
  | { type: 'search'; query: string; prerelease: boolean }
  | { type: 'versions'; id: string; prerelease: boolean }
  | { type: 'install'; id: string; version: string }
  | { type: 'uninstall'; id: string }
  | { type: 'loadInstalled' };

// The open explorer, one per project. A second open for the same project shows the panel that is already there.
const panels = new Map<string, WebviewPanel>();

// Opens the NuGet explorer for one project. The project is the one the user chose or the one the outline passed in.
export async function openNuGetExplorer(project: string, client: () => LanguageClient | undefined,
  onChanged: () => void): Promise<void> {
  const existing = panels.get(project);
  if (existing) {
    existing.reveal(ViewColumn.Active);
    return;
  }

  const panel = window.createWebviewPanel('socordia.nuget', `NuGet: ${path.basename(project)}`, ViewColumn.Active,
    { enableScripts: true, retainContextWhenHidden: true });
  panels.set(project, panel);
  panel.onDidDispose(() => panels.delete(project));
  panel.webview.html = html();

  panel.webview.onDidReceiveMessage((message: FromWebview) => {
    void handle(panel, project, message, client, onChanged);
  });
}

// Handles one message of the webview: searches and version lists are read, changes run the dotnet CLI.
async function handle(panel: WebviewPanel, project: string, message: FromWebview,
  client: () => LanguageClient | undefined, onChanged: () => void): Promise<void> {
  switch (message.type) {
    case 'search': {
      const results = await searchPackages(message.query, message.prerelease).catch(() => []);
      void panel.webview.postMessage({ type: 'results', results });
      return;
    }
    case 'versions': {
      const versions = await versionsOf(message.id, message.prerelease).catch(() => [] as string[]);
      void panel.webview.postMessage({ type: 'versions', id: message.id, versions });
      return;
    }
    case 'loadInstalled': {
      const installed = await installedOf(project, client);
      void panel.webview.postMessage({ type: 'installed', installed });
      return;
    }
    case 'install':
      await runAndReport(panel, project, ['add', project, 'package', message.id, '--version', message.version], onChanged,
        client);
      return;
    case 'uninstall':
      await runAndReport(panel, project, ['remove', project, 'package', message.id], onChanged, client);
      return;
  }
}

// The packages of the project, each with its newest stable version. The latest version is looked up per package, in
// parallel, so a project with many packages still answers quickly.
async function installedOf(project: string, client: () => LanguageClient | undefined): Promise<InstalledEntry[]> {
  const current = client();
  if (!current) {
    return [];
  }

  const result = await current.sendRequest<{ packages: { id: string; version: string | null }[]; error: string | null }>(
    'socordia/packageReferences', { project });
  return Promise.all(result.packages.map(async pkg => ({
    id: pkg.id,
    version: pkg.version,
    latest: await latestStableOf(pkg.id).catch(() => null),
  })));
}

// Runs a dotnet package command with progress, then tells the webview how it went and refreshes the installed list.
async function runAndReport(panel: WebviewPanel, project: string, args: string[], onChanged: () => void,
  client: () => LanguageClient | undefined): Promise<void> {
  const title = args[0] === 'add' ? 'Installing package' : 'Removing package';
  const ok = await window.withProgress({ location: ProgressLocation.Notification, title }, () =>
    new Promise<boolean>(resolve => {
      execFile('dotnet', args, { cwd: path.dirname(project), maxBuffer: 16 * 1024 * 1024 }, (error, _stdout, stderr) => {
        if (error) {
          window.showErrorMessage(`dotnet ${args[0]} failed: ${stderr.trim() || error.message}`);
        }
        resolve(!error);
      });
    }));

  void panel.webview.postMessage({ type: 'done', ok });
  if (ok) {
    await client()?.sendRequest('socordia/reloadProjects', {});
    onChanged();
    void panel.webview.postMessage({ type: 'refreshInstalled' });
  }
}

// The webview page. The script talks to the extension through postMessage and never touches the network itself.
function html(): string {
  return `<!DOCTYPE html>
<html>
<head>
<meta charset="UTF-8">
<style>
  body { font-family: var(--vscode-font-family); color: var(--vscode-foreground); padding: 0 12px; }
  .tabs { display: flex; gap: 4px; margin: 10px 0; }
  .tab { background: none; border: 1px solid transparent; color: var(--vscode-foreground); padding: 4px 10px; cursor: pointer; }
  .tab.active { border-color: var(--vscode-focusBorder); }
  .row { display: flex; gap: 8px; align-items: center; margin-bottom: 8px; }
  input[type=text], select { background: var(--vscode-input-background); color: var(--vscode-input-foreground);
    border: 1px solid var(--vscode-input-border, transparent); padding: 4px 6px; flex: 1; }
  button.action { background: var(--vscode-button-background); color: var(--vscode-button-foreground); border: none;
    padding: 5px 12px; cursor: pointer; }
  button.action:disabled { opacity: 0.5; cursor: default; }
  button.danger { background: var(--vscode-inputValidation-errorBackground); }
  .layout { display: flex; gap: 16px; }
  .list { flex: 1; max-height: 70vh; overflow: auto; }
  .detail { flex: 1; }
  .item { padding: 6px 8px; cursor: pointer; border-bottom: 1px solid var(--vscode-widget-border, transparent); }
  .item.selected { background: var(--vscode-list-activeSelectionBackground); color: var(--vscode-list-activeSelectionForeground); }
  .item small { opacity: 0.7; display: block; }
  .badge { color: var(--vscode-notificationsWarningIcon-foreground); font-size: 11px; margin-left: 6px; }
  .muted { opacity: 0.7; }
</style>
</head>
<body>
  <div class="tabs">
    <button class="tab active" data-tab="browse">Browse</button>
    <button class="tab" data-tab="installed">Installed</button>
  </div>
  <div class="row" id="searchRow">
    <input type="text" id="query" placeholder="Search NuGet packages">
    <label><input type="checkbox" id="prerelease"> Prerelease</label>
  </div>
  <div class="layout">
    <div class="list" id="list"></div>
    <div class="detail" id="detail"><p class="muted">Select a package.</p></div>
  </div>
<script>
  const vscode = acquireVsCodeApi();
  const state = { tab: 'browse', results: [], installed: [], selected: null, versions: {}, busy: false };

  function esc(text) {
    return String(text).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function currentList() {
    return state.tab === 'browse' ? state.results : state.installed;
  }

  function renderList() {
    const list = document.getElementById('list');
    const items = currentList();
    if (items.length === 0) {
      list.innerHTML = '<p class="muted">' + (state.tab === 'browse' ? 'Type to search NuGet.' : 'No packages referenced.') + '</p>';
      return;
    }
    list.innerHTML = items.map(item => {
      const selected = state.selected === item.id ? ' selected' : '';
      const badge = item.latest && item.version && item.latest !== item.version && isNewer(item.latest, item.version)
        ? '<span class="badge">update ' + esc(item.latest) + '</span>' : '';
      const version = item.version ? ' ' + esc(item.version) : (item.latest ? ' ' + esc(item.latest) : '');
      return '<div class="item' + selected + '" data-id="' + esc(item.id) + '">' + esc(item.id) + version + badge +
        '<small>' + esc(item.description || '') + '</small></div>';
    }).join('');
  }

  // Compares two versions by their numeric parts, the same rule the extension uses for update badges.
  function isNewer(a, b) {
    const pa = a.split('-')[0].split('.').map(n => parseInt(n, 10) || 0);
    const pb = b.split('-')[0].split('.').map(n => parseInt(n, 10) || 0);
    for (let i = 0; i < Math.max(pa.length, pb.length); i++) {
      const d = (pa[i] || 0) - (pb[i] || 0);
      if (d !== 0) return d > 0;
    }
    return false;
  }

  function renderDetail() {
    const detail = document.getElementById('detail');
    const item = currentList().find(entry => entry.id === state.selected);
    if (!item) {
      detail.innerHTML = '<p class="muted">Select a package.</p>';
      return;
    }

    const installed = state.installed.find(entry => entry.id === item.id);
    const versions = state.versions[item.id] || null;
    const options = versions === null ? '<option>Loading...</option>'
      : versions.map(v => '<option value="' + esc(v) + '">' + esc(v) + '</option>').join('');
    const action = installed
      ? '<button class="action" id="change">Change version</button> <button class="action danger" id="uninstall">Uninstall</button>'
      : '<button class="action" id="install">Install</button>';

    detail.innerHTML = '<h3>' + esc(item.id) + '</h3>' +
      '<p class="muted">' + (installed ? 'Installed: ' + esc(installed.version || 'unknown') : 'Not installed') + '</p>' +
      '<div class="row"><select id="version">' + options + '</select></div>' +
      '<div class="row">' + action + '</div>';

    if (versions === null) {
      vscode.postMessage({ type: 'versions', id: item.id, prerelease: document.getElementById('prerelease').checked });
    }
  }

  function render() {
    renderList();
    renderDetail();
  }

  function select(id) {
    state.selected = id;
    render();
  }

  function send(message) {
    state.busy = true;
    vscode.postMessage(message);
  }

  document.querySelectorAll('.tab').forEach(tab => tab.addEventListener('click', () => {
    state.tab = tab.dataset.tab;
    document.querySelectorAll('.tab').forEach(t => t.classList.toggle('active', t === tab));
    document.getElementById('searchRow').style.display = state.tab === 'browse' ? 'flex' : 'none';
    state.selected = null;
    render();
  }));

  let timer;
  document.getElementById('query').addEventListener('input', event => {
    clearTimeout(timer);
    timer = setTimeout(() => send({ type: 'search', query: event.target.value, prerelease: document.getElementById('prerelease').checked }), 300);
  });
  document.getElementById('prerelease').addEventListener('change', () => {
    state.versions = {};
    send({ type: 'search', query: document.getElementById('query').value, prerelease: document.getElementById('prerelease').checked });
  });

  document.getElementById('list').addEventListener('click', event => {
    const row = event.target.closest('.item');
    if (row) select(row.dataset.id);
  });

  document.getElementById('detail').addEventListener('click', event => {
    const id = state.selected;
    if (!id) return;
    const version = document.getElementById('version') && document.getElementById('version').value;
    if (event.target.id === 'install' || event.target.id === 'change') {
      send({ type: 'install', id, version });
    } else if (event.target.id === 'uninstall') {
      send({ type: 'uninstall', id });
    }
  });

  window.addEventListener('message', event => {
    const message = event.data;
    switch (message.type) {
      case 'results':
        state.results = message.results.map(r => ({ id: r.id, version: null, latest: r.version, description: r.description }));
        render();
        break;
      case 'installed':
        state.installed = message.installed.map(p => ({ id: p.id, version: p.version, latest: p.latest, description: '' }));
        render();
        break;
      case 'versions':
        state.versions[message.id] = message.versions;
        if (state.selected === message.id) renderDetail();
        break;
      case 'done':
        state.busy = false;
        break;
      case 'refreshInstalled':
        vscode.postMessage({ type: 'loadInstalled' });
        break;
    }
  });

  vscode.postMessage({ type: 'loadInstalled' });
</script>
</body>
</html>`;
}

// The project to open the explorer for: the project file the user picks from the workspace.
export async function pickProject(): Promise<string | undefined> {
  const files = await workspace.findFiles('**/*.*proj', '**/{bin,obj,node_modules}/**');
  if (files.length === 0) {
    window.showWarningMessage('No project was found in this workspace.');
    return undefined;
  }

  const picked = await window.showQuickPick(
    files.map(file => ({ label: path.basename(file.fsPath), description: file.fsPath, file })),
    { title: 'NuGet: choose a project' });
  return picked?.file.fsPath;
}

