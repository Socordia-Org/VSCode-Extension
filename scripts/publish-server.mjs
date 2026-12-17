#!/usr/bin/env node
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { serverDirectoryFor, serverTargets, targetByRid } from "./server-targets.mjs";

const scriptPath = fileURLToPath(import.meta.url);
const repositoryRoot = path.resolve(path.dirname(scriptPath), "..");
const projectFile = path.join(repositoryRoot, "LSP", "LSP-Server.csproj");

export function publishServer(target, options = {}) {
  const root = options.root ?? repositoryRoot;
  const project = options.project ?? projectFile;
  const dotnet = options.dotnet ?? process.env.DOTNET_HOST_PATH ?? "dotnet";
  const output = options.output ?? serverDirectoryFor(path.join(root, "Source"), target.rid);

  const publishArgs = [
    "publish",
    project,
    "--configuration", "Release",
    "--runtime", target.rid,
    "--self-contained", "true",
    "--output", output,
    "--nologo",
    // Repeated here so a plain `dotnet publish` cannot silently re-enable them either.
    "--property:PublishSingleFile=false",
    "--property:PublishTrimmed=false",
  ];

  if (options.log !== false) {
    console.log(`Publishing ${target.rid} -> ${output}`);
  }

  const result = spawnSync(dotnet, publishArgs, {
    cwd: root,
    stdio: options.stdio ?? "inherit",
    env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: "1" },
  });

  if (result.error) {
    throw new Error(`Could not start '${dotnet}' to publish ${target.rid}: ${result.error.message}`);
  }
  if (result.status !== 0) {
    throw new Error(`dotnet publish failed for ${target.rid} with exit code ${result.status}.`);
  }

  const binary = path.join(output, target.executable);
  const coreRuntime = path.join(output, target.coreRuntime);
  for (const required of [binary, coreRuntime, path.join(output, "LSP-Server.dll")]) {
    if (!fs.existsSync(required)) {
      throw new Error(`Publish for ${target.rid} did not produce ${required}.`);
    }
  }

  // The SDK writes the apphost without the executable bit on some archive/cross-publish setups.
  // Only touch permissions on the host OS the target belongs to; VSIX packaging for Unix targets must run on Unix.
  if (process.platform !== "win32" && target.platform !== "win32") {
    const mode = fs.statSync(binary).mode;
    if ((mode & 0o111) !== 0o111) {
      fs.chmodSync(binary, 0o755);
    }
  }

  return { output, binary };
}

function main(argv) {
  const requested = argv.length === 0 ? serverTargets.map(target => target.rid) : argv;
  for (const rid of requested) {
    publishServer(targetByRid(rid));
  }
}

if (process.argv[1] && path.resolve(process.argv[1]) === scriptPath) {
  try {
    main(process.argv.slice(2));
  } catch (error) {
    console.error(error instanceof Error ? error.message : String(error));
    process.exitCode = 1;
  }
}
