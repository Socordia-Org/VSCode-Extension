#!/usr/bin/env node
import path from "node:path";
import { fileURLToPath } from "node:url";
import { readZipEntries } from "./package-extension.mjs";
import { serverTargets, targetByRid, targetByVsceTarget } from "./server-targets.mjs";

export function verifyVsix(vsixPath, target) {
  const entries = readZipEntries(vsixPath);
  const names = entries.map(entry => entry.name);
  const serverPrefix = `extension/server/${target.rid}/`;
  const binaryEntry = `${serverPrefix}${target.executable}`;
  const coreRuntimeEntry = `${serverPrefix}${target.coreRuntime}`;

  const failures = [];
  const requireEntry = name => {
    if (!names.includes(name)) {
      failures.push(`missing required entry: ${name}`);
    }
  };

  requireEntry("extension/package.json");
  requireEntry("extension/dist/extension.js");
  requireEntry(binaryEntry);
  requireEntry(coreRuntimeEntry);

  const serverEntries = names.filter(name => name.startsWith("extension/server/"));
  if (serverEntries.length === 0) {
    failures.push("no server entries were packaged");
  }
  for (const name of serverEntries) {
    if (!name.startsWith(serverPrefix)) {
      failures.push(`packaged server file from another target: ${name}`);
    }
  }

  for (const forbiddenPrefix of ["extension/.vscode-test/", "extension/bin/", "extension/client/src/", "extension/out-test/", "extension/test/"]) {
    const found = names.find(name => name.startsWith(forbiddenPrefix));
    if (found) {
      failures.push(`unexpected local/development file: ${found}`);
    }
  }
  const debugFile = names.find(name => name.toLowerCase().endsWith(".pdb"));
  if (debugFile) {
    failures.push(`unexpected debug symbol: ${debugFile}`);
  }
  const vsixFile = names.find(name => name.toLowerCase().endsWith(".vsix"));
  if (vsixFile) {
    failures.push(`unexpected nested VSIX: ${vsixFile}`);
  }

  if (target.platform !== "win32") {
    const binary = entries.find(entry => entry.name === binaryEntry);
    if (binary) {
      const permissions = binary.mode & 0o777;
      if ((permissions & 0o111) !== 0o111 || permissions !== 0o755) {
        failures.push(`server binary is not executable with mode 755 in the VSIX: ${binaryEntry} (mode ${permissions.toString(8)})`);
      }
    }
  } else if (!target.executable.endsWith(".exe")) {
    failures.push(`Windows server binary does not end with .exe: ${target.executable}`);
  }

  return { entries, serverEntries, failures };
}

function main(argv) {
  const targetArgIndex = argv.indexOf("--target");
  const targetArg = targetArgIndex >= 0 ? argv.splice(targetArgIndex, 2)[1] : undefined;
  if (argv.length !== 1) {
    throw new Error("Usage: node scripts/verify-vsix.mjs <file.vsix> --target <vsce-target-or-rid>");
  }

  const vsixPath = path.resolve(argv[0]);
  const target = targetArg
    ? (serverTargets.find(t => t.vsceTarget === targetArg || t.rid === targetArg) ?? (() => {
        // Reuse the shared resolver only to keep the error message consistent.
        targetByVsceTarget(targetArg);
        return targetByRid(targetArg);
      })())
    : (() => {
        const matches = serverTargets.filter(t => path.basename(vsixPath).includes(`-${t.vsceTarget}.vsix`));
        if (matches.length !== 1) {
          throw new Error("Could not infer the VSIX target; pass --target <vsce-target-or-rid>.");
        }
        return matches[0];
      })();

  const { serverEntries, failures } = verifyVsix(vsixPath, target);
  if (failures.length > 0) {
    for (const failure of failures) {
      console.error(`FAIL: ${failure}`);
    }
    process.exitCode = 1;
    return;
  }

  console.log(`OK: ${path.basename(vsixPath)} contains ${serverEntries.length} ${target.rid} server files (${target.executable}).`);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    main(process.argv.slice(2));
  } catch (error) {
    console.error(error instanceof Error ? error.message : String(error));
    process.exitCode = 1;
  }
}
