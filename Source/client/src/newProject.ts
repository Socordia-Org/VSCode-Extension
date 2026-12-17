/**
 * Creates a new Socordia project from the Socordia.Templates package.
 */

import { spawn } from "child_process";
import * as path from "path";

/**
 * The NuGet package that provides the Socordia templates.
 */
export const TemplatePackage = "Socordia.Templates";

/**
 * A project type the user can choose, with the short name of its template.
 */
export interface ProjectType {
    readonly label: string;
    readonly description: string;
    readonly shortName: string;
}

export const projectTypes: readonly ProjectType[] = [
    { label: "Library", description: "Class library", shortName: "library" },
    { label: "Test", description: "MSTest test project", shortName: "mstest" },
    { label: "App", description: "Console application", shortName: "console" },
];

/**
 * Checks a project name. A name must start with a letter or underscore and continue with letters, digits, or
 * underscores, because it becomes the assembly and namespace name.
 * @returns The problem with the name, or undefined when the name is valid.
 */
export function validateProjectName(name: string): string | undefined {
    const trimmed = name.trim();
    if (trimmed.length === 0) {
        return "Enter a project name.";
    }
    if (!/^[A-Za-z_][A-Za-z0-9_]*$/.test(trimmed)) {
        return "Use only letters, digits and underscores, and start with a letter or underscore.";
    }
    return undefined;
}

/**
 * Builds the `dotnet new` arguments for a project type. The output folder is a sub-folder named after the project.
 */
export function newProjectArguments(type: ProjectType, name: string, parentDirectory: string): string[] {
    // Without the language, `dotnet new` picks the built-in C# template that shares the short name.
    return [
        "new", type.shortName,
        "--language", "Socordia",
        "--name", name.trim(),
        "--output", path.join(parentDirectory, name.trim()),
    ];
}

/**
 * Runs the dotnet CLI and resolves with its exit code and output. Rejects when the CLI cannot be started.
 */
export function runDotnet(args: string[], cwd?: string): Promise<{ exitCode: number; output: string }> {
    return new Promise((resolve, reject) => {
        const child = spawn("dotnet", args, { cwd, windowsHide: true });
        let output = "";
        child.stdout.on("data", chunk => output += chunk.toString());
        child.stderr.on("data", chunk => output += chunk.toString());
        child.on("error", reject);
        child.on("close", code => resolve({ exitCode: code ?? -1, output }));
    });
}

/**
 * Installs the Socordia templates package so `dotnet new` knows the Socordia short names.
 */
export async function installTemplates(): Promise<void> {
    const result = await runDotnet(["new", "install", TemplatePackage]);
    if (result.exitCode !== 0) {
        throw new Error(`Could not install ${TemplatePackage}: ${result.output.trim()}`);
    }
}

/**
 * Creates the project from its template and returns the folder it was written to.
 */
export async function createProject(type: ProjectType, name: string, parentDirectory: string): Promise<string> {
    const args = newProjectArguments(type, name, parentDirectory);
    const result = await runDotnet(args);
    if (result.exitCode !== 0) {
        throw new Error(`dotnet new ${type.shortName} failed: ${result.output.trim()}`);
    }
    return path.join(parentDirectory, name.trim());
}
