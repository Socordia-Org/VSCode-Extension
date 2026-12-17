/**
 * Installs netcoredbg, the debugger the debug adapter drives, from its GitHub release. netcoredbg is a native binary,
 * not a .NET tool, so `dotnet tool install` cannot provide it.
 */

import { spawn } from "child_process";
import { createHash } from "crypto";
import { createWriteStream } from "fs";
import * as fs from "fs/promises";
import * as https from "https";
import * as os from "os";
import * as path from "path";
import { Result } from "./result";

/**
 * The GitHub repository netcoredbg is published in. The newest release is installed, so no version is pinned here.
 */
export const NetcoredbgRepository = "Samsung/netcoredbg";

/**
 * The file in the netcoredbg folder that records which release was installed.
 */
export const InstalledReleaseFileName = ".release";

/**
 * A published release: its tag and the assets it lists, each with the digest GitHub computed for it.
 */
export type NetcoredbgRelease = {
    tag: string;
    assets: Array<{ name?: string; digest?: string }>;
};

/**
 * The folder beside the debug adapter that the adapter searches for netcoredbg (NetcoredbgLocator).
 */
export const NetcoredbgFolderName = "netcoredbg";

/**
 * A release asset for one platform: its file name and the executable inside the folder it extracts to.
 */
export type NetcoredbgAsset = {
    fileName: string;
    executableName: string;
};

/**
 * Chooses the release asset for a platform and architecture. Returns null when netcoredbg publishes no build for it,
 * for example macOS on Intel, so the caller can say so instead of downloading the wrong binary.
 * @param platform The value of `process.platform`.
 * @param arch The value of `process.arch`.
 */
export function assetFor(platform: string, arch: string): NetcoredbgAsset | null {
    if (platform === "win32" && arch === "x64") {
        return { fileName: "netcoredbg-win64.zip", executableName: "netcoredbg.exe" };
    }

    if (platform === "linux" && arch === "x64") {
        return { fileName: "netcoredbg-linux-amd64.tar.gz", executableName: "netcoredbg" };
    }

    if (platform === "linux" && arch === "arm64") {
        return { fileName: "netcoredbg-linux-arm64.tar.gz", executableName: "netcoredbg" };
    }

    if (platform === "darwin" && arch === "arm64") {
        return { fileName: "netcoredbg-osx-arm64.zip", executableName: "netcoredbg" };
    }

    return null;
}

/**
 * The URL of an asset in a release.
 */
export function downloadUrl(tag: string, asset: NetcoredbgAsset): string {
    return `https://github.com/${NetcoredbgRepository}/releases/download/${tag}/${asset.fileName}`;
}

/**
 * The newest published release of netcoredbg, as GitHub reports it.
 */
export async function fetchLatestRelease(): Promise<NetcoredbgRelease> {
    const body = await getJson(`https://api.github.com/repos/${NetcoredbgRepository}/releases/latest`);
    if (typeof body?.tag_name !== "string") {
        throw new Error("The latest netcoredbg release has no tag.");
    }

    return {
        tag: body.tag_name,
        assets: Array.isArray(body.assets) ? body.assets : [],
    };
}

/**
 * The release recorded as installed in the netcoredbg folder, or undefined when none is recorded.
 * @param adapterDirectory The folder the debug adapter runs from.
 */
export async function installedRelease(adapterDirectory: string): Promise<string | undefined> {
    try {
        const tag = await fs.readFile(path.join(adapterDirectory, NetcoredbgFolderName, InstalledReleaseFileName), "utf8");
        return tag.trim() || undefined;
    } catch {
        return undefined;
    }
}

/**
 * Whether netcoredbg is already installed where the adapter looks for it beside the adapter.
 * @param adapterDirectory The folder the debug adapter runs from.
 * @param asset The asset for this platform, which names the executable.
 */
export async function isInstalledBeside(adapterDirectory: string, asset: NetcoredbgAsset): Promise<boolean> {
    try {
        await fs.access(path.join(adapterDirectory, NetcoredbgFolderName, asset.executableName));
        return true;
    } catch {
        return false;
    }
}

/**
 * The SHA-256 digest GitHub publishes for an asset of a release, without its `sha256:` prefix. Undefined when the release
 * does not list the asset, so an install never proceeds without a digest to check against.
 * @param release The release.
 * @param fileName The asset file name.
 */
export function publishedDigest(release: NetcoredbgRelease, fileName: string): string | undefined {
    const digest = release.assets.find(asset => asset.name === fileName)?.digest;
    return digest?.startsWith("sha256:") ? digest.slice("sha256:".length) : undefined;
}

// Reads a JSON document over HTTPS. GitHub's API requires a User-Agent header.
function getJson(url: string): Promise<any> {
    return new Promise((resolve, reject) => {
        https.get(url, { headers: { "User-Agent": "socordia-vscode" } }, response => {
            if (response.statusCode !== 200) {
                response.resume();
                reject(new Error(`Reading ${url} failed with status ${response.statusCode}.`));
                return;
            }

            let data = "";
            response.setEncoding("utf8");
            response.on("data", chunk => data += chunk);
            response.on("end", () => {
                try {
                    resolve(JSON.parse(data));
                } catch (error) {
                    reject(error);
                }
            });
        }).on("error", reject);
    });
}

/**
 * Installs a release of netcoredbg beside the debug adapter: downloads the platform's asset, checks its SHA-256 digest
 * against the one GitHub publishes for it, extracts it into the netcoredbg folder and records the release tag there.
 * @param adapterDirectory The folder the debug adapter runs from.
 * @param release The release to install, the newest one.
 * @param asset The asset for this platform.
 */
export async function installNetcoredbg(adapterDirectory: string, release: NetcoredbgRelease,
    asset: NetcoredbgAsset): Promise<Result<void>> {
    const expectedSha256 = publishedDigest(release, asset.fileName);
    if (expectedSha256 === undefined) {
        return Result.err(new Error(`Release ${release.tag} publishes no digest for ${asset.fileName}.`));
    }

    const workDirectory = await fs.mkdtemp(path.join(os.tmpdir(), "netcoredbg-"));
    try {
        const archive = path.join(workDirectory, asset.fileName);
        await download(downloadUrl(release.tag, asset), archive);

        const actual = await sha256Of(archive);
        if (actual !== expectedSha256.toLowerCase()) {
            return Result.err(new Error(`The download of ${asset.fileName} does not match its published digest.`));
        }

        const extracted = path.join(workDirectory, "extracted");
        await fs.mkdir(extracted);
        await extract(archive, extracted);

        const target = path.join(adapterDirectory, NetcoredbgFolderName);
        await fs.rm(target, { recursive: true, force: true });
        await fs.cp(extracted, target, { recursive: true });
        await fs.writeFile(path.join(target, InstalledReleaseFileName), release.tag);
        return Result.ok(undefined);
    } catch (error) {
        return Result.err(error instanceof Error ? error : new Error(String(error)));
    } finally {
        await fs.rm(workDirectory, { recursive: true, force: true });
    }
}

// Downloads a URL to a file, following redirects, which GitHub uses for release assets.
function download(url: string, destination: string): Promise<void> {
    return new Promise((resolve, reject) => {
        https.get(url, response => {
            const status = response.statusCode ?? 0;
            if (status >= 300 && status < 400 && response.headers.location) {
                response.resume();
                download(response.headers.location, destination).then(resolve, reject);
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

function sha256Of(file: string): Promise<string> {
    return fs.readFile(file).then(data => createHash("sha256").update(data).digest("hex"));
}

// Extracts a tar.gz or zip archive with the system tar, which reads both on Windows, macOS and Linux.
function extract(archive: string, destination: string): Promise<void> {
    return new Promise((resolve, reject) => {
        const child = spawn("tar", ["-xf", archive, "-C", destination]);
        let stderr = "";
        child.stderr.on("data", data => stderr += data.toString());
        child.on("error", reject);
        child.on("close", code => code === 0
            ? resolve()
            : reject(new Error(`Extracting ${path.basename(archive)} failed (${code}): ${stderr.trim()}`)));
    });
}
