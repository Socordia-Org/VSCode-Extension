import { test } from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import {
  buildIgnoreContent,
  extractZip,
  packageTarget,
  readZipEntries,
  setZipEntryMode,
} from "../../scripts/package-extension.mjs";
import { serverTargets } from "../../scripts/server-targets.mjs";
import { verifyVsix } from "../../scripts/verify-vsix.mjs";

const testDirectory = path.dirname(fileURLToPath(import.meta.url));
const extensionRoot = path.resolve(testDirectory, "..");
const baseIgnore = fs.readFileSync(path.join(extensionRoot, ".vscodeignore"), "utf8");

function createStoredZip(entries) {
  const localParts = [];
  const centralParts = [];
  let offset = 0;

  for (const entry of entries) {
    const name = Buffer.from(entry.name, "utf8");
    const data = entry.data ?? Buffer.alloc(0);
    const mode = entry.mode ?? 0o100644;

    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4);
    local.writeUInt16LE(0, 6);
    local.writeUInt16LE(0, 8);
    local.writeUInt32LE(0, 14);
    local.writeUInt32LE(data.length, 18);
    local.writeUInt32LE(data.length, 22);
    local.writeUInt16LE(name.length, 26);
    local.writeUInt16LE(0, 28);

    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(0x031e, 4);
    central.writeUInt16LE(20, 6);
    central.writeUInt16LE(0, 8);
    central.writeUInt16LE(0, 10);
    central.writeUInt32LE(0, 16);
    central.writeUInt32LE(data.length, 20);
    central.writeUInt32LE(data.length, 24);
    central.writeUInt16LE(name.length, 28);
    central.writeUInt16LE(0, 30);
    central.writeUInt16LE(0, 32);
    central.writeUInt32LE(((mode & 0xffff) << 16) >>> 0, 38);
    central.writeUInt32LE(offset, 42);

    localParts.push(local, name, data);
    centralParts.push(central, name);
    offset += local.length + name.length + data.length;
  }

  const centralDirectory = Buffer.concat(centralParts);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0);
  end.writeUInt16LE(0, 4);
  end.writeUInt16LE(0, 6);
  end.writeUInt16LE(entries.length, 8);
  end.writeUInt16LE(entries.length, 10);
  end.writeUInt32LE(centralDirectory.length, 12);
  end.writeUInt32LE(offset, 16);
  end.writeUInt16LE(0, 20);

  return Buffer.concat([...localParts, centralDirectory, end]);
}

function writeTempZip(entries) {
  const zipPath = path.join(fs.mkdtempSync(path.join(os.tmpdir(), "socordia-zip-")), "test.vsix");
  fs.writeFileSync(zipPath, createStoredZip(entries));
  return zipPath;
}

function baseEntries(target) {
  const serverPrefix = `extension/server/${target.rid}/`;
  return [
    { name: "extension/package.json", data: Buffer.from("{}") },
    { name: "extension/dist/extension.js", data: Buffer.from("stub") },
    { name: `${serverPrefix}${target.executable}`, data: Buffer.from("server"), mode: target.platform === "win32" ? 0o100644 : 0o100755 },
    { name: `${serverPrefix}${target.coreRuntime}`, data: Buffer.from("runtime") },
  ];
}

for (const target of serverTargets) {
  test(`ignore rules package only server/${target.rid} for ${target.vsceTarget}`, () => {
    const ignore = buildIgnoreContent(baseIgnore, target.rid);
    const lines = ignore.split("\n").map(line => line.trim()).filter(Boolean);

    assert.ok(!lines.some(line => line.startsWith("!")));
    assert.ok(lines.includes("**/*.pdb"));
    for (const other of serverTargets) {
      if (other.rid === target.rid) {
        assert.ok(!lines.includes(`server/${other.rid}/**`));
      } else {
        assert.ok(lines.includes(`server/${other.rid}/**`));
      }
    }
  });

  test(`VSIX verifier accepts a valid ${target.vsceTarget} layout`, () => {
    const zipPath = writeTempZip(baseEntries(target));
    const { failures, serverEntries } = verifyVsix(zipPath, target);
    assert.deepEqual(failures, []);
    assert.equal(serverEntries.length, 2);
  });

  test(`packages and verifies the ${target.vsceTarget} VSIX when server/${target.rid} is built`, {
    skip: !fs.existsSync(path.join(extensionRoot, "server", target.rid, target.executable))
      ? `server/${target.rid} has not been published`
      : false,
  }, () => {
    const result = packageTarget(target, { log: false, stdio: "ignore" });
    const { failures, serverEntries } = verifyVsix(result.outputPath, target);
    assert.deepEqual(failures, []);
    assert.ok(serverEntries.length > 10);
    assert.ok(serverEntries.every(name => name.startsWith(`extension/server/${target.rid}/`)));
    assert.ok(serverEntries.includes(`extension/server/${target.rid}/${target.executable}`));
  });
}

test("VSIX verifier rejects missing, wrong-target, debug and non-executable files", () => {
  const windows = serverTargets.find(target => target.rid === "win-x64");
  const linux = serverTargets.find(target => target.rid === "linux-x64");

  const wrongTargetZip = writeTempZip(baseEntries(linux));
  const wrongTarget = verifyVsix(wrongTargetZip, windows);
  assert.ok(wrongTarget.failures.some(failure => failure.includes("missing required entry")));
  assert.ok(wrongTarget.failures.some(failure => failure.includes("another target")));

  const withDebug = baseEntries(windows);
  withDebug.push({ name: "extension/server/win-x64/LSP-Server.pdb", data: Buffer.from("debug") });
  const debugResult = verifyVsix(writeTempZip(withDebug), windows);
  assert.ok(debugResult.failures.some(failure => failure.includes("debug symbol")));

  const nonExecutable = baseEntries(linux).map(entry =>
    entry.name.endsWith("/LSP-Server") ? { ...entry, mode: 0o100644 } : entry);
  const modeResult = verifyVsix(writeTempZip(nonExecutable), linux);
  assert.ok(modeResult.failures.some(failure => failure.includes("not executable")));
});

test("extracts zip entries and patches Unix executable modes in the central directory", () => {
  const target = serverTargets.find(candidate => candidate.rid === "linux-arm64");
  const entryName = `extension/server/${target.rid}/${target.executable}`;
  const zipPath = writeTempZip(baseEntries(target).map(entry =>
    entry.name === entryName ? { ...entry, mode: 0o100644 } : entry));

  let entries = readZipEntries(zipPath);
  assert.equal(entries.find(entry => entry.name === entryName).mode & 0o777, 0o644);

  setZipEntryMode(zipPath, entryName, 0o100755);
  entries = readZipEntries(zipPath);
  assert.equal(entries.find(entry => entry.name === entryName).mode & 0o777, 0o755);

  const extractDirectory = fs.mkdtempSync(path.join(os.tmpdir(), "socordia-extract-"));
  try {
    extractZip(zipPath, extractDirectory);
    const extractedBinary = path.join(extractDirectory, ...entryName.split("/"));
    assert.equal(fs.readFileSync(extractedBinary, "utf8"), "server");
    if (process.platform !== "win32") {
      assert.equal(fs.statSync(extractedBinary).mode & 0o777, 0o755);
    }
  } finally {
    fs.rmSync(extractDirectory, { recursive: true, force: true });
  }
});
