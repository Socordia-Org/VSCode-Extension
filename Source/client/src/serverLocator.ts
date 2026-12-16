import * as fs from "fs";
import * as path from "path";

// Maps the VS Code runtime platform/architecture to the runtime identifier of the bundled server.
const runtimeIdentifiers: Record<string, Record<string, string>> = {
  win32: { x64: "win-x64", arm64: "win-arm64" },
  linux: { x64: "linux-x64", arm64: "linux-arm64" },
  darwin: { x64: "osx-x64", arm64: "osx-arm64" },
};

export const serverFileBase = "LSP-Server";

export interface ServerFileSystem {
  existsSync(filePath: string): boolean;
  statSync(filePath: string): { isFile(): boolean; mode: number };
  chmodSync(filePath: string, mode: number): void;
  accessSync(filePath: string, mode?: number): void;
  constants: { X_OK: number };
}

export interface ResolvedServer {
  rid: string;
  executable: string;
  directory: string;
  path: string;
}

export class ServerLocatorError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "ServerLocatorError";
  }
}

const defaultFileSystem: ServerFileSystem = {
  existsSync: filePath => fs.existsSync(filePath),
  statSync: filePath => fs.statSync(filePath),
  chmodSync: (filePath, mode) => fs.chmodSync(filePath, mode),
  accessSync: (filePath, mode) => fs.accessSync(filePath, mode),
  constants: fs.constants,
};

export function resolveRuntimeIdentifier(platform: string, arch: string): string {
  const rid = runtimeIdentifiers[platform]?.[arch];
  if (!rid) {
    throw new ServerLocatorError(
      `Unsupported platform/architecture for the Socordia language server: ${platform}-${arch}. ` +
      "Supported combinations: win32-x64, win32-arm64, linux-x64, linux-arm64, darwin-x64, darwin-arm64.");
  }
  return rid;
}

export function executableNameFor(rid: string): string {
  return rid.startsWith("win-") ? `${serverFileBase}.exe` : serverFileBase;
}

// Resolves the extension directory, never the working directory of the VS Code process.
export function resolveExtensionRoot(extensionPath?: string, bundledDirname: string = __dirname): string {
  if (extensionPath && extensionPath.trim().length > 0) {
    return path.resolve(extensionPath);
  }
  return path.resolve(bundledDirname, "..");
}

export interface ResolveServerOptions {
  platform?: string;
  arch?: string;
  fileSystem?: ServerFileSystem;
}

export function resolveServerBinary(extensionRoot: string, options: ResolveServerOptions = {}): ResolvedServer {
  const platform = options.platform ?? process.platform;
  const arch = options.arch ?? process.arch;
  const fileSystem = options.fileSystem ?? defaultFileSystem;
  const rid = resolveRuntimeIdentifier(platform, arch);
  const executable = executableNameFor(rid);
  const directory = path.join(extensionRoot, "server", rid);
  const binaryPath = path.join(directory, executable);

  let stat: { isFile(): boolean; mode: number };
  try {
    if (!fileSystem.existsSync(binaryPath)) {
      throw new ServerLocatorError(
        `The Socordia language server binary for ${rid} is missing: ${binaryPath}. ` +
        "Reinstall the extension or build the server with scripts/publish-server.mjs.");
    }
    stat = fileSystem.statSync(binaryPath);
  } catch (error) {
    if (error instanceof ServerLocatorError) {
      throw error;
    }
    throw new ServerLocatorError(`Could not access the Socordia language server binary for ${rid} at ${binaryPath}: ${errorMessage(error)}`);
  }

  if (!stat.isFile()) {
    throw new ServerLocatorError(`The Socordia language server path for ${rid} is not a file: ${binaryPath}`);
  }

  if (platform !== "win32") {
    ensureExecutable(binaryPath, platform, fileSystem);
  }

  return { rid, executable, directory, path: binaryPath };
}

export function ensureExecutable(binaryPath: string, platform: string, fileSystem: ServerFileSystem = defaultFileSystem): void {
  if (platform === "win32") {
    return;
  }

  try {
    const mode = fileSystem.statSync(binaryPath).mode;
    if ((mode & 0o111) !== 0o111) {
      fileSystem.chmodSync(binaryPath, 0o755);
    }
    fileSystem.accessSync(binaryPath, fileSystem.constants.X_OK);
  } catch (error) {
    throw new ServerLocatorError(
      `The Socordia language server binary is not executable: ${binaryPath}. ` +
      `chmod 755 could not be applied: ${errorMessage(error)}`);
  }
}

export function startupFailureMessage(binaryPath: string | undefined, error: unknown): string {
  const reason = errorMessage(error);
  return binaryPath
    ? `The Socordia language server could not be started from '${binaryPath}': ${reason}`
    : `The Socordia language server could not be started: ${reason}`;
}

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}
