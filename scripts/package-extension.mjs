#!/usr/bin/env node
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { serverDirectoryFor, serverTargets, targetByRid, targetByVsceTarget } from "./server-targets.mjs";

const scriptPath = fileURLToPath(import.meta.url);
const repositoryRoot = path.resolve(path.dirname(scriptPath), "..");

export function buildIgnoreContent(baseIgnore, rid) {
  const lines = baseIgnore
    .split(/\r?\n/)
    .map(line => line.trim())
    .filter(line => line.length > 0 && line !== "server/**");

  // Ignore every other target explicitly instead of negating the active one. A negation would
  // also re-include debug symbols and other globally ignored files inside the active directory.
  for (const target of serverTargets) {
    if (target.rid !== rid) {
      lines.push(`server/${target.rid}/**`);
    }
  }

  return `${lines.join("\n")}\n`;
}

export function packageTarget(target, options = {}) {
  const root = options.root ?? repositoryRoot;
  const extensionRoot = path.join(root, "Source");
  const outDir = options.outDir ?? extensionRoot;
  const serverDirectory = serverDirectoryFor(extensionRoot, target.rid);
  const binary = path.join(serverDirectory, target.executable);
  const coreRuntime = path.join(serverDirectory, target.coreRuntime);

  if (!fs.existsSync(binary)) {
    throw new Error(`Missing server binary for ${target.vsceTarget}: ${binary}. Run scripts/publish-server.mjs ${target.rid} first.`);
  }
  if (!fs.existsSync(coreRuntime)) {
    throw new Error(`The published server for ${target.rid} is not self-contained, missing ${coreRuntime}.`);
  }

  // On Unix hosts keep the apphost executable before vsce reads its file mode.
  if (process.platform !== "win32" && target.platform !== "win32") {
    if ((fs.statSync(binary).mode & 0o111) !== 0o111) {
      fs.chmodSync(binary, 0o755);
    }
  }

  const manifest = JSON.parse(fs.readFileSync(path.join(extensionRoot, "package.json"), "utf8"));
  const outputPath = path.join(outDir, `socordia-${manifest.version}-${target.vsceTarget}.vsix`);
  const baseIgnore = fs.readFileSync(path.join(extensionRoot, ".vscodeignore"), "utf8");
  const tempDirectory = fs.mkdtempSync(path.join(os.tmpdir(), "socordia-vsce-"));
  const ignoreFile = path.join(tempDirectory, `${target.vsceTarget}.vscodeignore`);
  fs.writeFileSync(ignoreFile, buildIgnoreContent(baseIgnore, target.rid));

  try {
    const invocation = npxInvocation();
    const args = [
      "--yes",
      "@vscode/vsce",
      "package",
      "--target", target.vsceTarget,
      "--no-dependencies",
      "--ignoreFile", ignoreFile,
      "--out", outputPath,
    ];

    if (options.log !== false) {
      console.log(`Packaging ${target.vsceTarget} (${target.rid}) -> ${outputPath}`);
    }

    const result = spawnSync(invocation.command, [...(invocation.args ?? []), ...args], {
      cwd: extensionRoot,
      shell: invocation.shell ?? false,
      stdio: options.stdio ?? "inherit",
    });

    if (result.error) {
      throw new Error(`Could not start '${invocation.command}' to package ${target.vsceTarget}: ${result.error.message}`);
    }
    if (result.status !== 0) {
      throw new Error(`vsce package failed for ${target.vsceTarget} with exit code ${result.status}.`);
    }

    // Windows cannot store Unix mode bits on disk. Patch the VSIX central directory so the
    // apphost stays executable when the Unix VSIX is built or packaged on a non-Unix host.
    if (target.platform !== "win32") {
      const binaryEntry = `extension/server/${target.rid}/${target.executable}`;
      setZipEntryMode(outputPath, binaryEntry, 0o100755);
    }

    return { target, outputPath, binary };
  } finally {
    fs.rmSync(tempDirectory, { recursive: true, force: true });
  }
}

export function readZipEntries(zipPath) {
  const buffer = fs.readFileSync(zipPath);
  const eocdOffset = findEndOfCentralDirectory(buffer);
  const totalEntries = buffer.readUInt16LE(eocdOffset + 10);
  const centralDirectoryOffset = buffer.readUInt32LE(eocdOffset + 16);

  const entries = [];
  let offset = centralDirectoryOffset;
  for (let index = 0; index < totalEntries; index++) {
    if (buffer.readUInt32LE(offset) !== 0x02014b50) {
      throw new Error(`Invalid zip central directory entry at offset ${offset}.`);
    }

    const nameLength = buffer.readUInt16LE(offset + 28);
    const extraLength = buffer.readUInt16LE(offset + 30);
    const commentLength = buffer.readUInt16LE(offset + 32);
    const externalAttributes = buffer.readUInt32LE(offset + 38);
    const name = buffer.subarray(offset + 46, offset + 46 + nameLength).toString("utf8");

    entries.push({
      name,
      mode: (externalAttributes >>> 16) & 0xffff,
      centralDirectoryOffset: offset,
    });

    offset += 46 + nameLength + extraLength + commentLength;
  }

  return entries;
}

export function setZipEntryMode(zipPath, entryName, mode) {
  const buffer = fs.readFileSync(zipPath);
  const eocdOffset = findEndOfCentralDirectory(buffer);
  const totalEntries = buffer.readUInt16LE(eocdOffset + 10);
  const centralDirectoryOffset = buffer.readUInt32LE(eocdOffset + 16);

  let offset = centralDirectoryOffset;
  let found = false;
  for (let index = 0; index < totalEntries; index++) {
    if (buffer.readUInt32LE(offset) !== 0x02014b50) {
      throw new Error(`Invalid zip central directory entry at offset ${offset}.`);
    }

    const nameLength = buffer.readUInt16LE(offset + 28);
    const extraLength = buffer.readUInt16LE(offset + 30);
    const commentLength = buffer.readUInt16LE(offset + 32);
    const name = buffer.subarray(offset + 46, offset + 46 + nameLength).toString("utf8");

    if (name === entryName) {
      buffer.writeUInt32LE(((mode & 0xffff) << 16) >>> 0, offset + 38);
      found = true;
    }

    offset += 46 + nameLength + extraLength + commentLength;
  }

  if (!found) {
    throw new Error(`Zip entry not found: ${entryName}`);
  }

  fs.writeFileSync(zipPath, buffer);
}

function npxInvocation() {
  const candidates = [];
  if (process.env.npm_execpath) {
    candidates.push(path.join(path.dirname(process.env.npm_execpath), "npx-cli.js"));
  }
  const nodeDirectory = path.dirname(process.execPath);
  candidates.push(path.join(nodeDirectory, "node_modules", "npm", "bin", "npx-cli.js"));
  candidates.push(path.resolve(nodeDirectory, "..", "lib", "node_modules", "npm", "bin", "npx-cli.js"));

  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      return { command: process.execPath, args: [candidate] };
    }
  }

  return process.platform === "win32"
    ? { command: "npx.cmd", shell: true }
    : { command: "npx" };
}

function findEndOfCentralDirectory(buffer) {
  for (let offset = buffer.length - 22; offset >= Math.max(0, buffer.length - 22 - 0xffff); offset--) {
    if (buffer.readUInt32LE(offset) === 0x06054b50) {
      return offset;
    }
  }
  throw new Error("Zip end of central directory record not found.");
}

export function resolveTarget(value) {
  try {
    return targetByVsceTarget(value);
  } catch {
    return targetByRid(value);
  }
}

function main(argv) {
  const outDirIndex = argv.indexOf("--out-dir");
  const outDir = outDirIndex >= 0 ? argv.splice(outDirIndex, 2)[1] : undefined;
  const requested = argv.length === 0 || argv.includes("--all")
    ? serverTargets
    : argv.filter(arg => arg !== "--all").map(resolveTarget);

  for (const target of requested) {
    packageTarget(target, { outDir });
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === scriptPath) {
  try {
    main(process.argv.slice(2));
  } catch (error) {
    console.error(error instanceof Error ? error.message : String(error));
    process.exitCode = 1;
  }
}
