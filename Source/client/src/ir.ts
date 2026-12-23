/**
 * Runs the Socordia compiler as a .NET tool to emit the IR of a single file.
 */

import { spawn } from "child_process";
import * as path from "path";
import { CompilerToolCommand } from "./installCompiler";

/** The output and exit code of an IR compilation. */
export interface IrCompilerResult {
    readonly exitCode: number;
    readonly stdout: string;
    readonly stderr: string;
}

/** Builds the compiler arguments that print the IR of a file. */
export function irCompilerArguments(file: string): string[] {
    return ["--emit-ir", file];
}

/** Runs the compiler for a file and resolves with its output and exit code. Rejects when the tool cannot be started. */
export function compileToIr(file: string): Promise<IrCompilerResult> {
    return new Promise((resolve, reject) => {
        const child = spawn(CompilerToolCommand, irCompilerArguments(file), {
            cwd: path.dirname(file),
            windowsHide: true,
        });
        let stdout = "";
        let stderr = "";
        child.stdout.on("data", chunk => stdout += chunk.toString());
        child.stderr.on("data", chunk => stderr += chunk.toString());
        child.on("error", reject);
        child.on("close", code => resolve({ exitCode: code ?? -1, stdout, stderr }));
    });
}

/** Describes why the compiler did not emit IR, including the diagnostics it printed. */
export function irFailureMessage(result: IrCompilerResult): string {
    const details = (result.stderr || result.stdout).trim();
    return details.length > 0
        ? `The compiler could not emit IR: ${details}`
        : `The compiler could not emit IR (exit code ${result.exitCode}).`;
}

/** The message shown when the compiler tool is not installed. */
export function missingCompilerMessage(): string {
    return `The Socordia compiler (${CompilerToolCommand}) is not installed. Install it with "Socordia: Install Compiler as Global Tool".`;
}
