/**
 * Updates the Socordia.Sdk version of .scsproj files to the latest version on NuGet.
 */

import * as https from "https";

/** The MSBuild SDK name written in the project file. */
export const SdkPackageName = "Socordia.Sdk";

/** The NuGet package id of the Socordia MSBuild SDK, as it appears in the flat container URL. */
const SdkNuGetPackageId = "socordia.sdk";

const NuGetVersionsUrl = `https://api.nuget.org/v3-flatcontainer/${SdkNuGetPackageId}/index.json`;

const ProjectSdkPattern = /(<Project\b[^>]*?\bSdk\s*=\s*["'])Socordia\.Sdk(?:\/[^"']*)?(["'])/gi;
const SdkReferencePattern = /<Project\b[^>]*?\bSdk\s*=\s*["']Socordia\.Sdk(?:\/[^"']*)?["']/i;

/**
 * Replaces the Socordia.Sdk version in every `<Project Sdk="Socordia.Sdk/...">` attribute, and adds the version when
 * the project references the SDK without one. Other SDKs and the rest of the text stay unchanged.
 */
export function updateSdkVersionInProject(text: string, version: string): string {
    return text.replace(ProjectSdkPattern, (_match, prefix: string, quote: string) =>
        `${prefix}${SdkPackageName}/${version}${quote}`);
}

/** True when the project references the Socordia.Sdk MSBuild SDK. */
export function referencesSocordiaSdk(text: string): boolean {
    return SdkReferencePattern.test(text);
}

/**
 * Compares two NuGet versions. A stable version sorts after a prerelease of the same numbers; prerelease identifiers
 * compare numerically when both are numbers and alphabetically otherwise.
 */
export function compareVersions(left: string, right: string): number {
    const a = parseVersion(left);
    const b = parseVersion(right);
    if (a === undefined || b === undefined) {
        return left.localeCompare(right);
    }

    const length = Math.max(a.numbers.length, b.numbers.length);
    for (let index = 0; index < length; index++) {
        const difference = (a.numbers[index] ?? 0) - (b.numbers[index] ?? 0);
        if (difference !== 0) {
            return difference;
        }
    }

    if (a.prerelease.length === 0 || b.prerelease.length === 0) {
        return a.prerelease.length === b.prerelease.length ? 0 : a.prerelease.length === 0 ? 1 : -1;
    }

    const prereleaseLength = Math.max(a.prerelease.length, b.prerelease.length);
    for (let index = 0; index < prereleaseLength; index++) {
        const aPart = a.prerelease[index];
        const bPart = b.prerelease[index];
        if (aPart === undefined || bPart === undefined) {
            return aPart === bPart ? 0 : aPart === undefined ? -1 : 1;
        }
        if (aPart === bPart) {
            continue;
        }

        const aNumber = /^\d+$/.test(aPart) ? Number(aPart) : undefined;
        const bNumber = /^\d+$/.test(bPart) ? Number(bPart) : undefined;
        if (aNumber !== undefined && bNumber !== undefined) {
            return aNumber - bNumber;
        }
        if (aNumber !== undefined) {
            return -1;
        }
        if (bNumber !== undefined) {
            return 1;
        }

        return aPart.localeCompare(bPart);
    }

    return 0;
}

/**
 * Returns the highest version of the list. Prerelease versions are skipped unless `includePrerelease` is true.
 */
export function pickLatestVersion(versions: readonly string[], includePrerelease = false): string | undefined {
    let latest: string | undefined;
    for (const version of versions) {
        if (!includePrerelease && version.includes("-")) {
            continue;
        }
        if (parseVersion(version) === undefined) {
            continue;
        }
        if (latest === undefined || compareVersions(version, latest) > 0) {
            latest = version;
        }
    }
    return latest;
}

/**
 * Reads the versions of the Socordia.Sdk package from NuGet and returns the latest one. The latest stable version is
 * preferred, falling back to the latest prerelease when the package has no stable version.
 */
export async function fetchLatestSdkVersion(includePrerelease = false): Promise<string> {
    const body = await getText(NuGetVersionsUrl);
    const parsed = JSON.parse(body) as { versions?: unknown };
    if (!Array.isArray(parsed.versions)) {
        throw new Error("NuGet returned no version list for " + SdkPackageName + ".");
    }

    const versions = parsed.versions.filter((version): version is string => typeof version === "string");
    const latest = pickLatestVersion(versions, includePrerelease) ?? pickLatestVersion(versions, true);
    if (latest === undefined) {
        throw new Error("NuGet returned no versions for " + SdkPackageName + ".");
    }
    return latest;
}

interface ParsedVersion {
    numbers: number[];
    prerelease: string[];
}

function parseVersion(version: string): ParsedVersion | undefined {
    const match = /^v?(\d+(?:\.\d+)*)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$/.exec(version.trim());
    if (match === null) {
        return undefined;
    }
    return {
        numbers: match[1].split(".").map(Number),
        prerelease: match[2] === undefined ? [] : match[2].split("."),
    };
}

function getText(url: string, redirects = 3): Promise<string> {
    return new Promise((resolve, reject) => {
        const request = https.get(url, {
            headers: {
                Accept: "application/json",
                "User-Agent": "Socordia-VSCode-Extension",
            },
        }, response => {
            const status = response.statusCode ?? 0;
            if (status >= 300 && status < 400 && response.headers.location && redirects > 0) {
                response.resume();
                resolve(getText(new URL(response.headers.location, url).toString(), redirects - 1));
                return;
            }
            if (status < 200 || status >= 300) {
                response.resume();
                reject(new Error(`NuGet returned HTTP ${status}.`));
                return;
            }

            const chunks: Buffer[] = [];
            response.on("data", (chunk: Buffer) => chunks.push(chunk));
            response.on("end", () => resolve(Buffer.concat(chunks).toString("utf8")));
            response.on("error", reject);
        });
        request.on("error", reject);
        request.setTimeout(15000, () => request.destroy(new Error("NuGet request timed out.")));
    });
}
