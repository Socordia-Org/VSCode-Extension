/**
 * Installs the Socordia compiler as a global .NET tool.
 */

import { runDotnet } from "./newProject";

/** The Socordia compiler package that is published as a .NET tool. */
export const CompilerToolPackage = "SocordiaC";

/** The command the compiler tool provides once installed. */
export const CompilerToolCommand = "scc";

/** Builds the `dotnet` arguments that install the compiler globally. */
export function compilerToolInstallArguments(): string[] {
    return ["tool", "install", CompilerToolPackage, "--global"];
}

/**
 * Installs the latest Socordia compiler tool globally. Rejects with the CLI output when `dotnet` fails.
 */
export async function installCompiler(run: typeof runDotnet = runDotnet): Promise<string> {
    const result = await run(compilerToolInstallArguments());
    if (result.exitCode !== 0) {
        const output = result.output.trim();
        throw new Error(output.length > 0
            ? `Could not install ${CompilerToolPackage}: ${output}`
            : `Could not install ${CompilerToolPackage}.`);
    }
    return result.output;
}
