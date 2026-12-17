"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const {
  ServerLocatorError,
  executableNameFor,
  resolveExtensionRoot,
  resolveRuntimeIdentifier,
  resolveServerBinary,
  startupFailureMessage,
} = require("../out-test/serverLocator.js");

function fakeFileSystem({ exists = true, isFile = true, mode = 0o755, chmodError, accessError } = {}) {
  const calls = { chmod: [], access: [] };
  let currentMode = mode;

  return {
    calls,
    fileSystem: {
      constants: { X_OK: 1 },
      existsSync: () => exists,
      statSync: () => ({ isFile: () => isFile, mode: currentMode }),
      chmodSync: (_filePath, newMode) => {
        calls.chmod.push(newMode);
        if (chmodError) {
          throw chmodError;
        }
        currentMode = newMode;
      },
      accessSync: (_filePath, accessMode) => {
        calls.access.push(accessMode);
        if (accessError) {
          throw accessError;
        }
      },
    },
  };
}

test("maps every platform and architecture to its runtime identifier", () => {
  const expected = {
    "win32-x64": "win-x64",
    "win32-arm64": "win-arm64",
    "linux-x64": "linux-x64",
    "linux-arm64": "linux-arm64",
    "darwin-x64": "osx-x64",
    "darwin-arm64": "osx-arm64",
  };

  for (const [combination, rid] of Object.entries(expected)) {
    const [platform, arch] = combination.split("-");
    assert.equal(resolveRuntimeIdentifier(platform, arch), rid);
  }
});

test("rejects unsupported platform and architecture combinations with a clear error", () => {
  for (const [platform, arch] of [["win32", "x86"], ["freebsd", "x64"], ["linux", "arm"], ["darwin", "ia32"]]) {
    assert.throws(
      () => resolveRuntimeIdentifier(platform, arch),
      error => error instanceof ServerLocatorError
        && error.message.includes("Unsupported platform/architecture")
        && error.message.includes(`${platform}-${arch}`)
        && error.message.includes("win32-x64"));
  }
});

test("uses an .exe only for Windows runtime identifiers", () => {
  assert.equal(executableNameFor("win-x64"), "LSP-Server.exe");
  assert.equal(executableNameFor("win-arm64"), "LSP-Server.exe");
  assert.equal(executableNameFor("linux-x64"), "LSP-Server");
  assert.equal(executableNameFor("linux-arm64"), "LSP-Server");
  assert.equal(executableNameFor("osx-x64"), "LSP-Server");
  assert.equal(executableNameFor("osx-arm64"), "LSP-Server");
});

test("resolves the extension directory from the extension path and never from cwd", () => {
  const extensionRoot = path.join(os.tmpdir(), "socordia-extension-root");
  assert.equal(resolveExtensionRoot(extensionRoot), path.resolve(extensionRoot));
  assert.equal(resolveExtensionRoot("", path.join(extensionRoot, "dist")), extensionRoot);

  const previousCwd = process.cwd();
  const otherCwd = fs.mkdtempSync(path.join(os.tmpdir(), "socordia-cwd-"));
  try {
    process.chdir(otherCwd);
    const resolved = resolveServerBinary(extensionRoot, {
      platform: "win32",
      arch: "x64",
      fileSystem: fakeFileSystem().fileSystem,
    });
    assert.equal(resolved.directory, path.join(extensionRoot, "server", "win-x64"));
    assert.equal(resolved.path, path.join(extensionRoot, "server", "win-x64", "LSP-Server.exe"));
    assert.ok(!resolved.path.startsWith(otherCwd));
  } finally {
    process.chdir(previousCwd);
    fs.rmSync(otherCwd, { recursive: true, force: true });
  }
});

test("resolves the correct executable for every platform and architecture", () => {
  const combinations = [
    ["win32", "x64", "win-x64", "LSP-Server.exe"],
    ["win32", "arm64", "win-arm64", "LSP-Server.exe"],
    ["linux", "x64", "linux-x64", "LSP-Server"],
    ["linux", "arm64", "linux-arm64", "LSP-Server"],
    ["darwin", "x64", "osx-x64", "LSP-Server"],
    ["darwin", "arm64", "osx-arm64", "LSP-Server"],
  ];

  for (const [platform, arch, rid, executable] of combinations) {
    const { fileSystem } = fakeFileSystem();
    const resolved = resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
      platform,
      arch,
      fileSystem,
    });
    assert.equal(resolved.rid, rid);
    assert.equal(resolved.executable, executable);
    assert.equal(resolved.path, path.join(os.tmpdir(), "socordia-ext", "server", rid, executable));
  }
});

test("reports a missing server binary with platform, runtime identifier and path", () => {
  const extensionRoot = path.join(os.tmpdir(), "socordia-ext");
  const { fileSystem } = fakeFileSystem({ exists: false });
  const expectedPath = path.join(extensionRoot, "server", "linux-arm64", "LSP-Server");

  assert.throws(
    () => resolveServerBinary(extensionRoot, { platform: "linux", arch: "arm64", fileSystem }),
    error => error instanceof ServerLocatorError
      && error.message.includes("missing")
      && error.message.includes("linux-arm64")
      && error.message.includes(expectedPath)
      && error.message.includes("publish-server.mjs"));
});

test("reports an unsupported platform through resolveServerBinary", () => {
  const { fileSystem } = fakeFileSystem();
  assert.throws(
    () => resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
      platform: "freebsd",
      arch: "x64",
      fileSystem,
    }),
    error => error instanceof ServerLocatorError && error.message.includes("freebsd-x64"));
});

test("rejects a server path that is not a file", () => {
  const extensionRoot = path.join(os.tmpdir(), "socordia-ext");
  const { fileSystem } = fakeFileSystem({ isFile: false });
  assert.throws(
    () => resolveServerBinary(extensionRoot, { platform: "win32", arch: "x64", fileSystem }),
    error => error instanceof ServerLocatorError && error.message.includes("not a file"));
});

test("sets chmod 755 on Linux when the executable bit is missing", () => {
  const { fileSystem, calls } = fakeFileSystem({ mode: 0o644 });
  const resolved = resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
    platform: "linux",
    arch: "x64",
    fileSystem,
  });

  assert.deepEqual(calls.chmod, [0o755]);
  assert.deepEqual(calls.access, [fileSystem.constants.X_OK]);
  assert.equal(resolved.executable, "LSP-Server");
});

test("sets chmod 755 on macOS when the executable bit is missing", () => {
  const { fileSystem, calls } = fakeFileSystem({ mode: 0o640 });
  resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
    platform: "darwin",
    arch: "arm64",
    fileSystem,
  });

  assert.deepEqual(calls.chmod, [0o755]);
});

test("keeps existing executable permissions on Unix", () => {
  const { fileSystem, calls } = fakeFileSystem({ mode: 0o755 });
  resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
    platform: "linux",
    arch: "x64",
    fileSystem,
  });

  assert.deepEqual(calls.chmod, []);
  assert.deepEqual(calls.access, [fileSystem.constants.X_OK]);
});

test("reports a binary that cannot be made executable", () => {
  const { fileSystem } = fakeFileSystem({ mode: 0o644, chmodError: new Error("read-only file system") });
  assert.throws(
    () => resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
      platform: "linux",
      arch: "x64",
      fileSystem,
    }),
    error => error instanceof ServerLocatorError
      && error.message.includes("not executable")
      && error.message.includes("chmod 755")
      && error.message.includes("read-only file system"));
});

test("reports a binary that stays non-executable after chmod", () => {
  const { fileSystem } = fakeFileSystem({ mode: 0o755, accessError: new Error("permission denied") });
  assert.throws(
    () => resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
      platform: "darwin",
      arch: "x64",
      fileSystem,
    }),
    error => error instanceof ServerLocatorError
      && error.message.includes("not executable")
      && error.message.includes("permission denied"));
});

test("does not chmod or check Unix access bits on Windows", () => {
  const { fileSystem, calls } = fakeFileSystem({ mode: 0o644 });
  resolveServerBinary(path.join(os.tmpdir(), "socordia-ext"), {
    platform: "win32",
    arch: "arm64",
    fileSystem,
  });

  assert.deepEqual(calls.chmod, []);
  assert.deepEqual(calls.access, []);
});

test("finds a real binary in a temporary extension directory", () => {
  const extensionRoot = fs.mkdtempSync(path.join(os.tmpdir(), "socordia-ext-"));
  try {
    const rid = "win-x64";
    const directory = path.join(extensionRoot, "server", rid);
    fs.mkdirSync(directory, { recursive: true });
    const binary = path.join(directory, "LSP-Server.exe");
    fs.writeFileSync(binary, "stub");

    const resolved = resolveServerBinary(extensionRoot, { platform: "win32", arch: "x64" });
    assert.equal(resolved.path, binary);
  } finally {
    fs.rmSync(extensionRoot, { recursive: true, force: true });
  }
});

test("sets the executable bit on a real Unix file when it is missing", { skip: process.platform === "win32" }, () => {
  const extensionRoot = fs.mkdtempSync(path.join(os.tmpdir(), "socordia-ext-unix-"));
  try {
    const rid = resolveRuntimeIdentifier(process.platform, process.arch);
    const executable = executableNameFor(rid);
    const directory = path.join(extensionRoot, "server", rid);
    fs.mkdirSync(directory, { recursive: true });
    const binary = path.join(directory, executable);
    fs.writeFileSync(binary, "stub");
    fs.chmodSync(binary, 0o644);

    const resolved = resolveServerBinary(extensionRoot, {
      platform: process.platform,
      arch: process.arch,
    });
    assert.equal(resolved.path, binary);
    assert.equal(fs.statSync(binary).mode & 0o777, 0o755);
  } finally {
    fs.rmSync(extensionRoot, { recursive: true, force: true });
  }
});

test("formats process start failures with the binary path and cause", () => {
  const message = startupFailureMessage("/extension/server/linux-x64/LSP-Server", new Error("spawn ENOENT"));
  assert.ok(message.includes("could not be started"));
  assert.ok(message.includes("/extension/server/linux-x64/LSP-Server"));
  assert.ok(message.includes("spawn ENOENT"));
  assert.ok(startupFailureMessage(undefined, "unknown error").includes("unknown error"));
});
