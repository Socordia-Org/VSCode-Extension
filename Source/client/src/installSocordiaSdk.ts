/**
 * Installs the newest Socordia.Sdk MSBuild SDK into the Sdks folder of the local .NET SDK, so projects reference it
 * without a version: `<Project Sdk="Socordia.Sdk">`. Does the same as the install script in the Socordia repository.
 */

import * as fs from "fs/promises";
import * as os from "os";
import * as path from "path";
import * as zlib from "zlib";
import { CommandResult, CommandRunner, downloadFile, FileDownloader, runCommand } from "./installDotNetSdk";
import { compareVersions, fetchLatestSdkVersion, SdkPackageName } from "./updateSdk";

/** The NuGet flat container feed that lists the package versions and serves the package. */
export const NuGetFlatContainerUrl = "https://api.nuget.org/v3-flatcontainer";

/** The name of the folder that holds the MSBuild SDKs of an installed .NET SDK. */
const SdksFolder = "Sdks";

/** Top-level package items that carry NuGet metadata and are not part of the installed SDK. */
const PackageMetadataNames = ["_rels", "package", "[content_types].xml", ".signature.p7s"];
const PackageMetadataExtensions = [".nuspec", ".p7s"];

const EndOfCentralDirectorySignature = 0x06054b50;
const CentralDirectorySignature = 0x02014b50;
const LocalFileHeaderSignature = 0x04034b50;

/** One installed .NET SDK as printed by `dotnet --list-sdks`: its version and the folder that holds its Sdks. */
export interface DotNetSdk {
    readonly version: string;
    readonly directory: string;
}

export interface InstallSocordiaSdkOptions {
    platform?: NodeJS.Platform;
    run?: CommandRunner;
    download?: FileDownloader;
    /** Reads the Socordia.Sdk version to install. Defaults to the latest version on nuget.org. */
    fetchLatestVersion?: () => Promise<string>;
    /** Tells whether a folder accepts new files. Defaults to writing and removing a probe file. */
    isWritable?: (directory: string) => Promise<boolean>;
    /** Installs the extracted package with administrator rights. Defaults to a PowerShell elevation prompt on Windows. */
    elevate?: (sourceDirectory: string, targets: readonly string[]) => Promise<string[]>;
}

export interface InstallSocordiaSdkResult {
    readonly version: string;
    readonly targets: string[];
    readonly warnings: string[];
    readonly elevated: boolean;
}

/** Reads the lines of `dotnet --list-sdks`, which print `<version> [<sdk directory>]`. */
export function parseDotNetSdkList(output: string): DotNetSdk[] {
    const sdks: DotNetSdk[] = [];
    for (const line of output.split(/\r?\n/)) {
        const match = /^\s*(\S+)\s+\[(.+)\]\s*$/.exec(line);
        if (match !== null) {
            sdks.push({ version: match[1], directory: match[2].trim() });
        }
    }
    return sdks;
}

/** Returns the highest .NET SDK version of the list, or undefined when the list is empty. */
export function pickHighestSdkVersion(sdks: readonly Pick<DotNetSdk, "version">[]): string | undefined {
    let highest: string | undefined;
    for (const sdk of sdks) {
        if (highest === undefined || compareVersions(sdk.version, highest) > 0) {
            highest = sdk.version;
        }
    }
    return highest;
}

/** The target folder of the Socordia MSBuild SDK: `<sdk directory>/<version>/Sdks/Socordia.Sdk`. */
export function socordiaSdkPath(sdk: DotNetSdk): string {
    return path.join(sdk.directory, sdk.version, SdksFolder, SdkPackageName);
}

/** The URL of the Socordia.Sdk package in the NuGet flat container of the version. */
export function socordiaSdkPackageUrl(version: string): string {
    const id = SdkPackageName.toLowerCase();
    return `${NuGetFlatContainerUrl}/${id}/${version}/${id}.${version}.nupkg`;
}

/**
 * Tells whether a folder accepts new files. When the folder does not exist, the nearest existing parent is probed, and
 * the answer is false when even that parent cannot be written to.
 */
export async function isDirectoryWritable(directory: string): Promise<boolean> {
    let probe = path.resolve(directory);
    while (!(await pathExists(probe))) {
        const parent = path.dirname(probe);
        if (parent === probe) {
            return false;
        }
        probe = parent;
    }

    const file = path.join(probe,
        `.socordia-sdk-write-test-${process.pid}-${Date.now()}-${Math.random().toString(16).slice(2)}`);
    try {
        await fs.writeFile(file, "");
    } catch {
        return false;
    }
    await fs.rm(file, { force: true }).catch(() => {});
    return true;
}

/**
 * Extracts a .nupkg (a zip archive) into a directory, skipping the NuGet metadata items that are not part of the
 * installed SDK. Entries outside the destination or with unsupported compression are rejected.
 */
export async function extractNuGetPackage(archivePath: string, destination: string): Promise<void> {
    const buffer = await fs.readFile(archivePath);
    const root = path.resolve(destination);
    await fs.mkdir(root, { recursive: true });

    for (const entry of readZipEntries(buffer)) {
        const segments = entry.name.replace(/\\/g, "/").split("/");
        if (segments[segments.length - 1] === "") {
            continue;
        }
        if (segments.some(segment => segment === "" || segment === "." || segment === "..")) {
            throw new Error(`Refusing to extract unsafe package entry: ${entry.name}`);
        }
        if (isPackageMetadata(segments)) {
            continue;
        }

        const targetPath = path.resolve(root, ...segments);
        if (!targetPath.startsWith(root + path.sep)) {
            throw new Error(`Refusing to extract package entry outside the destination: ${entry.name}`);
        }

        const data = readZipEntryData(buffer, entry);
        await fs.mkdir(path.dirname(targetPath), { recursive: true });
        await fs.writeFile(targetPath, data);
    }
}

/** The PowerShell script that installs the extracted package into the targets with administrator rights. */
export function elevatedInstallScript(sourceDirectory: string, targets: readonly string[], logPath: string): string {
    return [
        "$ErrorActionPreference = 'Stop'",
        `$logPath = ${quotePowerShell(logPath)}`,
        "function Stop-Install([string]$message) {",
        "    Set-Content -LiteralPath $logPath -Value $message -Encoding UTF8",
        "    exit 1",
        "}",
        "$warnings = New-Object System.Collections.Generic.List[string]",
        "try {",
        `    $source = ${quotePowerShell(sourceDirectory)}`,
        `    $targets = @(${targets.map(quotePowerShell).join(", ")})`,
        "    foreach ($target in $targets) {",
        "        $staging = \"$target.staging\"",
        "        if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }",
        "        New-Item -ItemType Directory -Path $staging -Force | Out-Null",
        "        Get-ChildItem -LiteralPath $source -Force | Copy-Item -Destination $staging -Recurse -Force",
        "        $backup = \"$target.old\"",
        "        if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue }",
        "        $hadExisting = Test-Path -LiteralPath $target",
        "        try {",
        "            if ($hadExisting) { Move-Item -LiteralPath $target -Destination $backup -Force }",
        "        } catch {",
        "            Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue",
        `            Stop-Install "Could not replace '$target' because files in it are in use. Close Visual Studio and running builds, then run the command again."`,
        "        }",
        "        try {",
        "            Move-Item -LiteralPath $staging -Destination $target -Force",
        "        } catch {",
        "            if ($hadExisting -and -not (Test-Path -LiteralPath $target)) { Move-Item -LiteralPath $backup -Destination $target -Force -ErrorAction SilentlyContinue }",
        "            Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue",
        `            Stop-Install "Could not install into '$target': $($_.Exception.Message)"`,
        "        }",
        "        if ($hadExisting) {",
        "            Remove-Item -LiteralPath $backup -Recurse -Force -ErrorAction SilentlyContinue",
        `            if (Test-Path -LiteralPath $backup) { $warnings.Add("The previous installation '$backup' could not be removed. Delete it manually.") }`,
        "        }",
        "    }",
        "    if ($warnings.Count -gt 0) { Set-Content -LiteralPath $logPath -Value ($warnings -join \"`n\") -Encoding UTF8 }",
        "    exit 0",
        "} catch {",
        "    Stop-Install $_.Exception.Message",
        "}",
    ].join("\r\n") + "\r\n";
}

/** The command that runs the elevated install script in a new administrator PowerShell and waits for it. */
export function elevatedInstallCommand(scriptPath: string): string {
    const quotedScript = quotePowerShell(`"${scriptPath}"`);
    return [
        "$ErrorActionPreference = 'Stop'",
        "$process = $null",
        `try { $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ${quotedScript}); ` +
            "$process = Start-Process -FilePath 'powershell.exe' -ArgumentList $arguments -Verb RunAs -Wait -PassThru } " +
            "catch { [Console]::Error.WriteLine($_.Exception.Message) }",
        "if ($null -eq $process) { exit 1 }",
        "exit $process.ExitCode",
    ].join("; ");
}

/**
 * Downloads the newest Socordia.Sdk package from NuGet and installs it into the Sdks folder of the newest .NET SDK.
 * A running MSBuild server is stopped first, and the existing installation is only replaced after the new content has
 * been staged next to it, so a locked installation stays intact.
 */
export async function installSocordiaSdk(options: InstallSocordiaSdkOptions = {}): Promise<InstallSocordiaSdkResult> {
    const platform = options.platform ?? process.platform;
    const run = options.run ?? runCommand;
    const download = options.download ?? downloadFile;
    const fetchLatestVersion = options.fetchLatestVersion ?? (() => fetchLatestSdkVersion());
    const isWritable = options.isWritable ?? isDirectoryWritable;

    const sdks = await installedDotNetSdks(run);
    const version = await fetchLatestVersion();
    const newest = pickHighestSdkVersion(sdks);
    const targets = sdks.filter(sdk => sdk.version === newest).map(socordiaSdkPath);

    const warnings: string[] = [];
    let elevated = false;
    const workDirectory = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-sdk-"));
    try {
        const archivePath = path.join(workDirectory, `${SdkPackageName}.${version}.nupkg`);
        await download(socordiaSdkPackageUrl(version), archivePath);

        const contentDirectory = path.join(workDirectory, "package");
        await extractNuGetPackage(archivePath, contentDirectory);
        if (!(await pathExists(path.join(contentDirectory, "Sdk", "Sdk.props")))) {
            throw new Error(`The package '${SdkPackageName}' does not contain Sdk/Sdk.props.`);
        }

        // A running MSBuild server keeps the task assemblies of an installed SDK open, which blocks replacing it.
        if (await anyPathExists(targets)) {
            await stopBuildServers(run);
        }

        const writable = await Promise.all(targets.map(target => isWritable(path.dirname(target))));
        if (writable.every(value => value)) {
            for (const target of targets) {
                const staging = `${target}.staging`;
                await fs.rm(staging, { recursive: true, force: true });
                await fs.mkdir(staging, { recursive: true });
                await copyDirectory(contentDirectory, staging);
                await replaceInstalledSdk(staging, target, warnings);
            }
        } else if (platform === "win32") {
            const elevate = options.elevate
                ?? ((sourceDirectory: string, elevatedTargets: readonly string[]) => installElevated(sourceDirectory, elevatedTargets, run));
            warnings.push(...await elevate(contentDirectory, targets));
            elevated = true;
        } else {
            throw new Error(`No write access to '${targets[0]}'. Start VS Code with sudo.`);
        }
    } finally {
        await fs.rm(workDirectory, { recursive: true, force: true });
    }

    return { version, targets, warnings, elevated };
}

async function installedDotNetSdks(run: CommandRunner): Promise<DotNetSdk[]> {
    let result: CommandResult;
    try {
        result = await run("dotnet", ["--list-sdks"]);
    } catch {
        throw new Error("dotnet was not found in PATH. Install the .NET SDK first, for example with the command " +
            "'Socordia: Install .NET SDK (11.0)'.");
    }
    if (result.exitCode !== 0) {
        const output = result.output.trim();
        throw new Error(output.length > 0
            ? `Could not list the installed .NET SDKs: ${output}`
            : "Could not list the installed .NET SDKs.");
    }

    const sdks: DotNetSdk[] = [];
    for (const sdk of parseDotNetSdkList(result.output)) {
        if (await pathExists(path.join(sdk.directory, sdk.version, SdksFolder))) {
            sdks.push(sdk);
        }
    }
    if (sdks.length === 0) {
        throw new Error("No .NET SDKs were found. Install the .NET SDK first, for example with the command " +
            "'Socordia: Install .NET SDK (11.0)'.");
    }
    return sdks;
}

async function stopBuildServers(run: CommandRunner): Promise<void> {
    try {
        await run("dotnet", ["build-server", "shutdown"]);
    } catch {
        // Best effort: when a server still holds files open, the swap reports the locked installation.
    }
}

async function replaceInstalledSdk(staging: string, target: string, warnings: string[]): Promise<void> {
    const backup = `${target}.old`;
    await fs.rm(backup, { recursive: true, force: true });
    const hadExisting = await pathExists(target);
    if (hadExisting) {
        try {
            await fs.rename(target, backup);
        } catch {
            await fs.rm(staging, { recursive: true, force: true }).catch(() => {});
            throw new Error(`Could not replace '${target}' because files in it are in use. ` +
                "Close Visual Studio and running builds, then run the command again.");
        }
    }

    try {
        await fs.rename(staging, target);
    } catch (error) {
        if (hadExisting && !(await pathExists(target))) {
            await fs.rename(backup, target).catch(() => {});
        }
        await fs.rm(staging, { recursive: true, force: true }).catch(() => {});
        throw new Error(`Could not install into '${target}': ${errorMessage(error)}`);
    }

    if (hadExisting) {
        await fs.rm(backup, { recursive: true, force: true }).catch(() => {});
        if (await pathExists(backup)) {
            warnings.push(`The previous installation '${backup}' could not be removed. Delete it manually.`);
        }
    }
}

async function installElevated(sourceDirectory: string, targets: readonly string[],
    run: CommandRunner): Promise<string[]> {
    const workDirectory = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-sdk-elevated-"));
    try {
        const scriptPath = path.join(workDirectory, "install-socordia-sdk.ps1");
        const logPath = path.join(workDirectory, "install.log");
        await fs.writeFile(scriptPath, elevatedInstallScript(sourceDirectory, targets, logPath), "utf8");

        const result = await run("powershell.exe",
            ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", elevatedInstallCommand(scriptPath)]);
        const log = await readTextIfExists(logPath);
        if (result.exitCode !== 0) {
            const detail = log.length > 0 ? log : result.output.trim();
            throw new Error(detail.length > 0
                ? detail
                : `Administrator rights are required to install ${SdkPackageName} into '${targets[0]}'.`);
        }
        return log.split(/\r?\n/).map(line => line.trim()).filter(line => line.length > 0);
    } finally {
        await fs.rm(workDirectory, { recursive: true, force: true });
    }
}

async function copyDirectory(source: string, destination: string): Promise<void> {
    await fs.mkdir(destination, { recursive: true });
    for (const item of await fs.readdir(source, { withFileTypes: true })) {
        const from = path.join(source, item.name);
        const to = path.join(destination, item.name);
        if (item.isDirectory()) {
            await copyDirectory(from, to);
        } else {
            await fs.copyFile(from, to);
        }
    }
}

async function readTextIfExists(file: string): Promise<string> {
    try {
        // Windows PowerShell writes a byte order mark with -Encoding UTF8.
        return (await fs.readFile(file, "utf8")).replace(/^\uFEFF/, "").trim();
    } catch {
        return "";
    }
}

async function pathExists(target: string): Promise<boolean> {
    try {
        await fs.stat(target);
        return true;
    } catch {
        return false;
    }
}

async function anyPathExists(targets: readonly string[]): Promise<boolean> {
    return (await Promise.all(targets.map(pathExists))).some(exists => exists);
}

function quotePowerShell(value: string): string {
    return `'${value.replace(/'/g, "''")}'`;
}

function errorMessage(error: unknown): string {
    return error instanceof Error ? error.message : String(error);
}

function isPackageMetadata(segments: readonly string[]): boolean {
    const first = segments[0].toLowerCase();
    if (PackageMetadataNames.includes(first)) {
        return true;
    }
    return segments.length === 1 && PackageMetadataExtensions.some(extension => first.endsWith(extension));
}

interface ZipEntry {
    name: string;
    compressionMethod: number;
    compressedSize: number;
    uncompressedSize: number;
    localHeaderOffset: number;
}

function readZipEntries(buffer: Buffer): ZipEntry[] {
    const endOffset = findEndOfCentralDirectory(buffer);
    const totalEntries = buffer.readUInt16LE(endOffset + 10);
    const directoryOffset = buffer.readUInt32LE(endOffset + 16);

    const entries: ZipEntry[] = [];
    let offset = directoryOffset;
    for (let index = 0; index < totalEntries; index++) {
        if (buffer.readUInt32LE(offset) !== CentralDirectorySignature) {
            throw new Error(`Invalid zip central directory entry at offset ${offset}.`);
        }

        const nameLength = buffer.readUInt16LE(offset + 28);
        const extraLength = buffer.readUInt16LE(offset + 30);
        const commentLength = buffer.readUInt16LE(offset + 32);
        entries.push({
            name: buffer.subarray(offset + 46, offset + 46 + nameLength).toString("utf8"),
            compressionMethod: buffer.readUInt16LE(offset + 10),
            compressedSize: buffer.readUInt32LE(offset + 20),
            uncompressedSize: buffer.readUInt32LE(offset + 24),
            localHeaderOffset: buffer.readUInt32LE(offset + 42),
        });
        offset += 46 + nameLength + extraLength + commentLength;
    }
    return entries;
}

function findEndOfCentralDirectory(buffer: Buffer): number {
    for (let offset = buffer.length - 22; offset >= Math.max(0, buffer.length - 22 - 0xffff); offset--) {
        if (buffer.readUInt32LE(offset) === EndOfCentralDirectorySignature) {
            return offset;
        }
    }
    throw new Error("The package is not a valid zip archive: end of central directory record not found.");
}

function readZipEntryData(buffer: Buffer, entry: ZipEntry): Buffer {
    if (buffer.readUInt32LE(entry.localHeaderOffset) !== LocalFileHeaderSignature) {
        throw new Error(`Invalid zip local header for package entry: ${entry.name}`);
    }
    const nameLength = buffer.readUInt16LE(entry.localHeaderOffset + 26);
    const extraLength = buffer.readUInt16LE(entry.localHeaderOffset + 28);
    const dataStart = entry.localHeaderOffset + 30 + nameLength + extraLength;
    const compressed = buffer.subarray(dataStart, dataStart + entry.compressedSize);

    let data: Buffer;
    if (entry.compressionMethod === 0) {
        data = Buffer.from(compressed);
    } else if (entry.compressionMethod === 8) {
        data = zlib.inflateRawSync(compressed);
    } else {
        throw new Error(`Unsupported zip compression method ${entry.compressionMethod} for package entry: ${entry.name}`);
    }
    if (data.length !== entry.uncompressedSize) {
        throw new Error(`Unexpected size for package entry ${entry.name}: ${data.length} != ${entry.uncompressedSize}`);
    }
    return data;
}
