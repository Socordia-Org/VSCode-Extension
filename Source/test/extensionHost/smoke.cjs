"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs/promises");
const path = require("node:path");
const vscode = require("vscode");

async function waitForHover(uri, position, timeoutMs = 45000) {
  const deadline = Date.now() + timeoutMs;
  let lastHovers = [];

  while (Date.now() < deadline) {
    lastHovers = await vscode.commands.executeCommand("vscode.executeHoverProvider", uri, position);
    if (Array.isArray(lastHovers) && lastHovers.length > 0) {
      return lastHovers;
    }
    await new Promise(resolve => setTimeout(resolve, 250));
  }

  return lastHovers;
}

function hoverText(hovers) {
  return hovers
    .flatMap(hover => hover.contents ?? [])
    .map(content => {
      if (typeof content === "string") {
        return content;
      }
      if (content && typeof content.value === "string") {
        return content.value;
      }
      return JSON.stringify(content);
    })
    .join("\n");
}

function normalizeLineEndings(text) {
  return text.replace(/\r\n/g, "\n");
}

async function waitForSortImports(document, originalNormalized, timeoutMs = 15000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    await vscode.commands.executeCommand("socordia.sortImports");
    if (normalizeLineEndings(document.getText()) !== originalNormalized) {
      return;
    }
    await new Promise(resolve => setTimeout(resolve, 250));
  }
}

async function run() {
  const documentPath = process.env.SOCORDIA_SMOKE_DOCUMENT;
  assert.ok(documentPath, "SOCORDIA_SMOKE_DOCUMENT must be set by the smoke runner.");

  const extension = vscode.extensions.getExtension("furesoft.socordia");
  assert.ok(extension, "Expected extension furesoft.socordia to be loaded from the packaged VSIX.");

  await extension.activate();
  assert.equal(extension.isActive, true, "Expected extension furesoft.socordia to activate.");

  const registeredCommands = await vscode.commands.getCommands(true);
  assert.ok(registeredCommands.includes("socordia.sortImports"), "Expected socordia.sortImports command to be registered.");

  const document = await vscode.workspace.openTextDocument(vscode.Uri.file(documentPath));
  assert.equal(document.languageId, "scs", "Expected .scs file to open with languageId 'scs'.");
  const editor = await vscode.window.showTextDocument(document);

  const originalText = normalizeLineEndings(document.getText());
  const nonImportMarker = "\n\nfunc triple(";
  const markerIndex = originalText.indexOf(nonImportMarker);
  assert.ok(markerIndex > 0, `Expected smoke fixture to contain unsorted imports before func triple. Got:\n${originalText}`);
  const originalBody = originalText.slice(markerIndex);

  // Hover on `triple` in `func triple(v: i32) -> i32 { return v * 3; }` (line 3 after the two import lines + blank line).
  const tripleLine = originalText.slice(0, markerIndex + 2).split("\n").length - 1;
  const hovers = await waitForHover(document.uri, new vscode.Position(tripleLine, 7));
  assert.ok(Array.isArray(hovers) && hovers.length > 0, "Expected hover response from the language server inside the Extension Host.");

  const text = hoverText(hovers);
  assert.ok(text.includes("triple"), `Expected hover text to mention 'triple', got: ${text}`);

  editor.selection = new vscode.Selection(0, 0, 0, 0);
  await waitForSortImports(document, originalText);

  const sortedText = normalizeLineEndings(document.getText());
  const expectedText = "import Alpha;\nimport Beta;" + originalBody;
  assert.equal(sortedText, expectedText, `Expected socordia.sortImports to sort imports without modifying other code.\nActual:\n${sortedText}`);
  assert.ok(sortedText.endsWith(originalBody), "Expected non-import document content to remain unchanged.");

  const external = vscode.Uri.file(path.join(path.dirname(documentPath), "external.scs"));
  await fs.writeFile(external.fsPath, "func watchedExternal() -> i32 { return 1; }\n");
  const watchedOffset = document.getText().indexOf("watchedExternal(");
  const position = document.positionAt(watchedOffset);
  const deadline = Date.now() + 15000;
  let found = false;
  while (Date.now() < deadline && !found) {
    const definitions = await vscode.commands.executeCommand("vscode.executeDefinitionProvider", document.uri, position);
    found = definitions?.some(definition => (definition.targetUri ?? definition.uri)?.toString() === external.toString()) ?? false;
    if (!found) {
      await new Promise(resolve => setTimeout(resolve, 250));
    }
  }
  assert.ok(found, "Expected a source file added outside VS Code to appear in Go to Definition without restarting.");
}

module.exports = { run };
