import path from "node:path";

export const SERVER_FILE_BASE = "LSP-Server";

// The single source of truth for the platforms the language server is built and packaged for.
// `rid` is the .NET runtime identifier, `vsceTarget` the VS Code target platform.
export const serverTargets = Object.freeze([
  { rid: "win-x64", vsceTarget: "win32-x64", platform: "win32", arch: "x64", executable: `${SERVER_FILE_BASE}.exe`, coreRuntime: "coreclr.dll" },
  { rid: "win-arm64", vsceTarget: "win32-arm64", platform: "win32", arch: "arm64", executable: `${SERVER_FILE_BASE}.exe`, coreRuntime: "coreclr.dll" },
  { rid: "linux-x64", vsceTarget: "linux-x64", platform: "linux", arch: "x64", executable: SERVER_FILE_BASE, coreRuntime: "libcoreclr.so" },
  { rid: "linux-arm64", vsceTarget: "linux-arm64", platform: "linux", arch: "arm64", executable: SERVER_FILE_BASE, coreRuntime: "libcoreclr.so" },
  { rid: "osx-x64", vsceTarget: "darwin-x64", platform: "darwin", arch: "x64", executable: SERVER_FILE_BASE, coreRuntime: "libcoreclr.dylib" },
  { rid: "osx-arm64", vsceTarget: "darwin-arm64", platform: "darwin", arch: "arm64", executable: SERVER_FILE_BASE, coreRuntime: "libcoreclr.dylib" },
]);

export function targetByRid(rid) {
  const target = serverTargets.find(candidate => candidate.rid === rid);
  if (!target) {
    throw new Error(`Unsupported runtime identifier '${rid}'. Supported: ${serverTargets.map(t => t.rid).join(", ")}`);
  }
  return target;
}

export function targetByVsceTarget(vsceTarget) {
  const target = serverTargets.find(candidate => candidate.vsceTarget === vsceTarget);
  if (!target) {
    throw new Error(`Unsupported VS Code target '${vsceTarget}'. Supported: ${serverTargets.map(t => t.vsceTarget).join(", ")}`);
  }
  return target;
}

export function serverDirectoryFor(extensionRoot, rid) {
  return path.join(extensionRoot, "server", rid);
}
