import { test } from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { extractZip } from "../../scripts/package-extension.mjs";
import { serverTargets, targetByRid, targetByVsceTarget } from "../../scripts/server-targets.mjs";
import { verifyVsix } from "../../scripts/verify-vsix.mjs";
import { startLanguageServer } from "./support/languageServerProcess.mjs";

const testDirectory = path.dirname(fileURLToPath(import.meta.url));
const extensionRoot = path.resolve(testDirectory, "..");

function hostPlatform() {
  return process.platform === "win32" ? "win32" : process.platform === "darwin" ? "darwin" : process.platform;
}

function hostTarget() {
  return serverTargets.find(target => target.platform === hostPlatform() && target.arch === process.arch);
}

function resolveTarget(value) {
  if (!value) {
    return undefined;
  }
  return serverTargets.find(target => target.vsceTarget === value || target.rid === value)
    ?? (() => {
      try {
        return targetByVsceTarget(value);
      } catch {
        return targetByRid(value);
      }
    })();
}

function findVsix() {
  const explicitTarget = resolveTarget(process.env.SOCORDIA_TARGET);
  if (process.env.SOCORDIA_VSIX) {
    const vsixPath = path.resolve(process.env.SOCORDIA_VSIX);
    const target = explicitTarget
      ?? serverTargets.find(candidate => path.basename(vsixPath).endsWith(`-${candidate.vsceTarget}.vsix`));
    return { vsixPath, target };
  }

  const target = explicitTarget ?? hostTarget();
  if (!target) {
    return { vsixPath: undefined, target: undefined };
  }
  const candidates = fs.readdirSync(extensionRoot)
    .filter(name => name.startsWith("socordia-") && name.endsWith(`-${target.vsceTarget}.vsix`))
    .map(name => path.join(extensionRoot, name));
  candidates.sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs);
  return { vsixPath: candidates[0], target };
}

const { vsixPath, target } = findVsix();
const skipReason = vsixPath && target
  ? false
  : `No packaged VSIX found for this platform (${hostPlatform()}-${process.arch}). Build it with npm run package:vsix -- <target>.`;
const host = hostTarget();
const executesOnHost = Boolean(host && target && host.rid === target.rid);
const nativeExecutionSkipReason = !vsixPath || !target
  ? skipReason
  : executesOnHost
    ? false
    : `Cannot execute the ${target.vsceTarget} binary on ${hostPlatform()}-${process.arch}; verify startup on a native runner for that target.`;

test("packaged VSIX contains only the target server files", { skip: skipReason }, () => {
  const { failures, serverEntries } = verifyVsix(vsixPath, target);
  assert.deepEqual(failures, []);
  assert.ok(serverEntries.length > 10);
  assert.ok(serverEntries.every(name => name.startsWith(`extension/server/${target.rid}/`)));
});

test("starts the packaged server without a global dotnet runtime and answers initialize, didOpen and hover", {
  skip: skipReason || nativeExecutionSkipReason,
}, async () => {
  const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), "socordia-vsix-start-"));
  const workspaceDirectory = path.join(tempRoot, "workspace");
  const emptyPathDirectory = path.join(tempRoot, "empty-path");
  fs.mkdirSync(workspaceDirectory, { recursive: true });
  fs.mkdirSync(emptyPathDirectory, { recursive: true });

  const documentPath = path.join(workspaceDirectory, "use.scs");
  const documentText = [
    "func triple(v: i32) -> i32 { return v * 3; }",
    "",
    "func use() -> i32 { let count = triple(1); return triple(count); }",
    "",
  ].join("\n");
  fs.writeFileSync(documentPath, documentText);
  fs.writeFileSync(path.join(workspaceDirectory, "Socordia.scsproj"), '<Project Sdk="Socordia.Sdk" />');

  extractZip(vsixPath, tempRoot);
  const extractedExtension = path.join(tempRoot, "extension");
  const binary = path.join(extractedExtension, "server", target.rid, target.executable);
  assert.ok(fs.existsSync(binary), `Expected server binary in extracted VSIX: ${binary}`);
  if (process.platform !== "win32") {
    assert.equal(fs.statSync(binary).mode & 0o777, 0o755, "Extracted Unix server binary must be executable");
  }

  const environment = {};
  for (const [key, value] of Object.entries(process.env)) {
    if (key.toLowerCase() === "path" || key.toLowerCase().startsWith("dotnet")) {
      continue;
    }
    environment[key] = value;
  }
  environment.PATH = emptyPathDirectory;

  const dotnetProbe = spawnSync("dotnet", ["--version"], { env: environment, cwd: tempRoot, encoding: "utf8" });
  assert.ok(dotnetProbe.error, `dotnet must not be available in the sanitized environment, got: ${dotnetProbe.stdout}`);

  const server = startLanguageServer(binary, { env: environment, cwd: tempRoot });
  try {
    const rootUri = pathToFileURL(workspaceDirectory + path.sep).href;
    const initialize = await server.request("initialize", {
      processId: process.pid,
      rootUri,
      capabilities: {},
    });
    assert.equal(initialize?.serverInfo?.name, "Socordia LSP");

    server.notify("initialized", {});
    await new Promise(resolve => setTimeout(resolve, 250));

    const documentUri = pathToFileURL(documentPath).href;
    server.notify("textDocument/didOpen", {
      textDocument: {
        uri: documentUri,
        languageId: "socordia",
        version: 1,
        text: documentText,
      },
    });

    let hover;
    for (let attempt = 0; attempt < 20 && !hover; attempt++) {
      hover = await server.request("textDocument/hover", {
        textDocument: { uri: documentUri },
        position: { line: 0, character: 7 },
      });
      if (!hover) {
        await new Promise(resolve => setTimeout(resolve, 200));
      }
    }

    assert.ok(hover, `Expected hover response after didOpen. stderr: ${server.getStderr()}`);
    const contents = hover.contents;
    const markdown = typeof contents === "string"
      ? contents
      : (contents?.value ?? JSON.stringify(contents));
    assert.ok(markdown.includes("triple"), `Expected hover for triple, got: ${markdown}`);

    const exit = await server.stop();
    assert.ok(exit, "Language server should exit after shutdown/exit");
  } finally {
    server.kill();
    fs.rmSync(tempRoot, { recursive: true, force: true });
  }
});
