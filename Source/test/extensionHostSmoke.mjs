import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { runTests } from "@vscode/test-electron";
import { extractZip } from "../../scripts/package-extension.mjs";
import { serverTargets, targetByRid, targetByVsceTarget } from "../../scripts/server-targets.mjs";
import { verifyVsix } from "../../scripts/verify-vsix.mjs";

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

function minimumVsCodeVersion() {
  if (process.env.SOCORDIA_VSCODE_VERSION) {
    return process.env.SOCORDIA_VSCODE_VERSION;
  }
  const manifest = JSON.parse(fs.readFileSync(path.join(extensionRoot, "package.json"), "utf8"));
  const engine = manifest?.engines?.vscode;
  const match = typeof engine === "string" ? /^[~^>=]*(\d+\.\d+\.\d+)$/.exec(engine.trim()) : null;
  if (!match) {
    throw new Error(`Could not determine minimum VS Code version from engines.vscode: ${String(engine)}`);
  }
  return match[1];
}

async function main() {
  const { vsixPath, target } = findVsix();
  if (!vsixPath || !target) {
    const message = `No packaged VSIX found for this platform (${hostPlatform()}-${process.arch}). Build it with npm run package:vsix -- <target>.`;
    if (process.env.SOCORDIA_VSIX) {
      throw new Error(message);
    }
    console.log(`SKIP: ${message}`);
    return;
  }

  if (!fs.existsSync(vsixPath)) {
    throw new Error(`VSIX not found: ${vsixPath}`);
  }

  const host = hostTarget();
  if (!host || host.rid !== target.rid) {
    console.log(`SKIP: Cannot launch the ${target.vsceTarget} VSIX in an Extension Host on ${hostPlatform()}-${process.arch}.`);
    return;
  }

  const { failures } = verifyVsix(vsixPath, target);
  if (failures.length > 0) {
    throw new Error(`VSIX verification failed before Extension Host smoke:\n${failures.join("\n")}`);
  }

  const version = minimumVsCodeVersion();
  const cachePath = process.env.SOCORDIA_VSCODE_TEST_CACHE ?? path.join(extensionRoot, ".vscode-test");
  fs.mkdirSync(cachePath, { recursive: true });
  // The temp directory of a Windows runner is an 8.3 path (`RUNNER~1`), while the server reports files by their long
  // path. The workspace uses the long one, so the URIs the smoke test compares are spelled alike.
  const smokeRoot = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "socordia-extension-host-")));
  const extractDirectory = path.join(smokeRoot, "vsix");
  const workspaceDirectory = path.join(smokeRoot, "workspace");
  const userDataDirectory = path.join(smokeRoot, "user-data");
  const extensionsDirectory = path.join(smokeRoot, "extensions");

  fs.mkdirSync(workspaceDirectory, { recursive: true });
  fs.mkdirSync(userDataDirectory, { recursive: true });
  fs.mkdirSync(extensionsDirectory, { recursive: true });

  const documentPath = path.join(workspaceDirectory, "use.scs");
  const documentText = [
    "import Beta;",
    "import Alpha;",
    "",
    "func triple(v: i32) -> i32 { return v * 3; }",
    "",
    "func use() -> i32 { let count = triple(1); return triple(count); }",
    "func usesExternal() -> i32 { return watchedExternal(); }",
    "",
  ].join("\n");
  fs.writeFileSync(documentPath, documentText, "utf8");
  fs.writeFileSync(path.join(workspaceDirectory, "Socordia.scsproj"), '<Project Sdk="Socordia.Sdk" />\n', "utf8");

  try {
    extractZip(vsixPath, extractDirectory);
    const extensionDevelopmentPath = path.join(extractDirectory, "extension");
    const extensionTestsPath = path.join(testDirectory, "extensionHost", "smoke.cjs");

    console.log(`Running Extension Host smoke for ${path.basename(vsixPath)} on VS Code ${version}...`);
    await runTests({
      version,
      cachePath,
      extensionDevelopmentPath,
      extensionTestsPath,
      extensionTestsEnv: {
        SOCORDIA_SMOKE_DOCUMENT: documentPath,
      },
      launchArgs: [
        workspaceDirectory,
        "--disable-extensions",
        "--disable-workspace-trust",
        "--skip-welcome",
        "--skip-release-notes",
        "--extensions-dir",
        extensionsDirectory,
        "--user-data-dir",
        userDataDirectory,
      ],
    });
  } finally {
    fs.rmSync(smokeRoot, { recursive: true, force: true });
  }
}

main().catch(error => {
  console.error(error instanceof Error ? error.stack ?? error.message : String(error));
  process.exitCode = 1;
});
