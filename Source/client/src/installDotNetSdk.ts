/**
 * Installs the newest .NET SDK that the Socordia compiler supports with Microsoft's dotnet-install script.
 */

import { spawn } from "child_process";
import { createWriteStream } from "fs";
import * as fs from "fs/promises";
import * as https from "https";
import * as os from "os";
import * as path from "path";

/** The compiler targets net11.0, so the newest SDK it supports is the latest 11.0 release. */
export const SupportedDotNetSdkChannel = "11.0";

/** The SDK quality that is installed. General availability skips preview and daily builds. */
export const SupportedDotNetSdkQuality = "GA";

export type CommandResult = {
    exitCode: number;
    output: string;
};

export type CommandRunner = (command: string, args: string[]) => Promise<CommandResult>;
export type FileDownloader = (url: string, destination: string) => Promise<void>;

export interface InstallDotNetSdkOptions {
    platform?: NodeJS.Platform;
    installDirectory?: string;
    run?: CommandRunner;
    download?: FileDownloader;
}

export interface InstallDotNetSdkResult {
    installDirectory: string;
    output: string;
}

/** The URL of Microsoft's dotnet-install script for a platform. */
export function dotNetInstallScriptUrl(platform: string): string {
    return `https://dot.net/v1/dotnet-install.${platform === "win32" ? "ps1" : "sh"}`;
}

/**
 * The directory the dotnet-install script installs into by default: %LocalAppData%\Microsoft\dotnet on Windows and
 * ~/.dotnet elsewhere.
 */
export function defaultDotNetInstallDirectory(platform: string = process.platform,
    env: NodeJS.ProcessEnv = process.env, homeDirectory: string = os.homedir()): string {
    if (platform === "win32") {
        const localAppData = env.LOCALAPPDATA || path.win32.join(homeDirectory, "AppData", "Local");
        return path.win32.join(localAppData, "Microsoft", "dotnet");
    }
    return path.posix.join(homeDirectory, ".dotnet");
}

/** Builds the command that runs the dotnet-install script for the supported SDK channel. */
export function dotNetInstallInvocation(platform: string, scriptPath: string, installDirectory: string):
    { command: string; args: string[] } {
    if (platform === "win32") {
        return {
            command: "powershell.exe",
            args: [
                "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", scriptPath,
                "-Channel", SupportedDotNetSdkChannel,
                "-Quality", SupportedDotNetSdkQuality,
                "-InstallDir", installDirectory,
                "-NoPath",
            ],
        };
    }

    return {
        command: "bash",
        args: [
            scriptPath,
            "--channel", SupportedDotNetSdkChannel,
            "--quality", SupportedDotNetSdkQuality,
            "--install-dir", installDirectory,
            "--no-path",
        ],
    };
}

/** Puts the install directory first in PATH, removing an existing entry so the new SDK takes precedence. */
export function prependToPath(currentPath: string | undefined, directory: string,
    delimiter: string = path.delimiter, caseInsensitive: boolean = process.platform === "win32"): string {
    const entries = (currentPath ?? "").split(delimiter).filter(entry => entry.length > 0);
    const matches = (entry: string) => caseInsensitive
        ? entry.toLowerCase() === directory.toLowerCase()
        : entry === directory;
    return [directory, ...entries.filter(entry => !matches(entry))].join(delimiter);
}

/**
 * Downloads Microsoft's dotnet-install script, installs the newest supported .NET SDK for the current user and makes
 * the installation available to the extension host by putting it first in PATH.
 */
export async function installDotNetSdk(options: InstallDotNetSdkOptions = {}): Promise<InstallDotNetSdkResult> {
    const platform = options.platform ?? process.platform;
    const installDirectory = options.installDirectory ?? defaultDotNetInstallDirectory(platform);
    const run = options.run ?? runCommand;
    const download = options.download ?? downloadFile;

    const workDirectory = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-dotnet-"));
    try {
        const scriptName = platform === "win32" ? "dotnet-install.ps1" : "dotnet-install.sh";
        const scriptPath = path.join(workDirectory, scriptName);
        await download(dotNetInstallScriptUrl(platform), scriptPath);

        const invocation = dotNetInstallInvocation(platform, scriptPath, installDirectory);
        const result = await run(invocation.command, invocation.args);
        if (result.exitCode !== 0) {
            const output = result.output.trim();
            throw new Error(output.length > 0
                ? `Could not install .NET SDK ${SupportedDotNetSdkChannel}: ${output}`
                : `Could not install .NET SDK ${SupportedDotNetSdkChannel}.`);
        }

        process.env.PATH = prependToPath(
            process.env.PATH, installDirectory, platform === "win32" ? ";" : ":", platform === "win32");
        return { installDirectory, output: result.output };
    } finally {
        await fs.rm(workDirectory, { recursive: true, force: true });
    }
}

/** Runs a command and resolves with its exit code and combined stdout and stderr output. */
export function runCommand(command: string, args: string[]): Promise<CommandResult> {
    return new Promise((resolve, reject) => {
        const child = spawn(command, args, { windowsHide: true });
        let output = "";
        child.stdout.on("data", chunk => output += chunk.toString());
        child.stderr.on("data", chunk => output += chunk.toString());
        child.on("error", reject);
        child.on("close", code => resolve({ exitCode: code ?? -1, output }));
    });
}

/** Downloads a URL to a file, following up to three redirects. */
export function downloadFile(url: string, destination: string, redirects = 3): Promise<void> {
    return new Promise((resolve, reject) => {
        https.get(url, { headers: { "User-Agent": "socordia-vscode" } }, response => {
            const status = response.statusCode ?? 0;
            if (status >= 300 && status < 400 && response.headers.location && redirects > 0) {
                response.resume();
                downloadFile(new URL(response.headers.location, url).toString(), destination, redirects - 1)
                    .then(resolve, reject);
                return;
            }

            if (status !== 200) {
                response.resume();
                reject(new Error(`Downloading ${url} failed with status ${status}.`));
                return;
            }

            const file = createWriteStream(destination);
            response.pipe(file);
            file.on("finish", () => file.close(() => resolve()));
            file.on("error", reject);
        }).on("error", reject);
    });
}
