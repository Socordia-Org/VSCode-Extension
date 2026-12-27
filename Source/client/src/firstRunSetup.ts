'use strict';

import { SupportedDotNetSdkChannel } from './installDotNetSdk';

export type SetupStepId = "dotnetSdk" | "socordiaSdk" | "compiler" | "templates" | "fileAssociation";

// A step that was already installed or could not run is skipped; only a failed step is a problem.
export type SetupStepStatus = "installed" | "skipped" | "failed";

export interface SetupStep {
    readonly id: SetupStepId;
    readonly label: string;
}

export interface SetupStepResult extends SetupStep {
    readonly status: SetupStepStatus;
    // The installed SDK version, or the reason the step was skipped or failed.
    readonly detail?: string;
}

// The installs behind the steps. They are passed in so the order and the error handling can be tested without
// installing anything.
export interface SetupActions {
    isDotNetSdkInstalled(): Promise<boolean>;
    installDotNetSdk(): Promise<void>;
    installSocordiaSdk(): Promise<{ version: string }>;
    isCompilerInstalled(): Promise<boolean>;
    installCompiler(): Promise<void>;
    installTemplates(): Promise<void>;
    registerFileAssociation(): Promise<void>;
}

export interface RunSetupOptions {
    platform?: string;
    onStep?: (step: SetupStep, index: number, total: number) => void;
}

export interface SetupSummary {
    readonly ok: boolean;
    readonly message: string;
}

// The steps that need `dotnet`, so they cannot run when the .NET SDK is missing.
const dotNetSteps: readonly SetupStepId[] = ["socordiaSdk", "compiler", "templates"];

// The steps in the order they depend on each other. The .scs file association is a Windows feature.
export function setupSteps(platform: string = process.platform): readonly SetupStep[] {
    const steps: SetupStep[] = [
        { id: "dotnetSdk", label: `.NET SDK ${SupportedDotNetSdkChannel}` },
        { id: "socordiaSdk", label: "Socordia SDK" },
        { id: "compiler", label: "Socordia compiler (scc)" },
        { id: "templates", label: "project templates" },
    ];
    if (platform === "win32") {
        steps.push({ id: "fileAssociation", label: ".scs file association" });
    }
    return steps;
}

// The compilers and the templates target net11.0, so an older .NET SDK is not enough.
export function hasSupportedDotNetSdk(sdks: readonly { readonly version: string }[]): boolean {
    const supportedMajor = Number(SupportedDotNetSdkChannel.split(".")[0]);
    return sdks.some(sdk => Number(sdk.version.split(".")[0]) >= supportedMajor);
}

// The question of the first-start dialog, listing everything the setup installs.
export function setupPrompt(platform: string = process.platform): string {
    const labels = setupSteps(platform).map(step => step.label);
    return `Socordia can install the tools it needs: ${joinList(labels)}.`;
}

// Runs the steps in order. A failed step does not stop the others, so one missing tool does not keep the rest from
// being installed; when the .NET SDK cannot be installed, the steps that need `dotnet` are skipped.
export async function runFirstRunSetup(actions: SetupActions, options: RunSetupOptions = {}): Promise<SetupStepResult[]> {
    const steps = setupSteps(options.platform);
    const results: SetupStepResult[] = [];
    let dotNetMissing = false;

    for (const [index, step] of steps.entries()) {
        options.onStep?.(step, index, steps.length);

        if (dotNetMissing && dotNetSteps.includes(step.id)) {
            results.push({ ...step, status: "skipped", detail: "the .NET SDK is missing" });
            continue;
        }

        const result = await runStep(step, actions);
        dotNetMissing = result.id === "dotnetSdk" && result.status === "failed";
        results.push(result);
    }

    return results;
}

// Sums the results up in one message for the notification that follows the setup.
export function setupSummary(results: readonly SetupStepResult[]): SetupSummary {
    const failures = results.filter(result => result.status === "failed");
    if (failures.length > 0) {
        return {
            ok: false,
            message: `Socordia setup finished with problems: ${failures.map(describe).join("; ")}.`,
        };
    }

    const installed = results.filter(result => result.status === "installed").map(describe);
    if (installed.length === 0) {
        return { ok: true, message: "Socordia is already set up." };
    }
    return { ok: true, message: `Socordia is set up. Installed ${joinList(installed)}.` };
}

async function runStep(step: SetupStep, actions: SetupActions): Promise<SetupStepResult> {
    try {
        switch (step.id) {
            case "dotnetSdk":
                if (await actions.isDotNetSdkInstalled()) {
                    return { ...step, status: "skipped", detail: "already installed" };
                }
                await actions.installDotNetSdk();
                return { ...step, status: "installed" };
            case "socordiaSdk": {
                const sdk = await actions.installSocordiaSdk();
                return { ...step, status: "installed", detail: sdk.version };
            }
            case "compiler":
                if (await actions.isCompilerInstalled()) {
                    return { ...step, status: "skipped", detail: "already installed" };
                }
                await actions.installCompiler();
                return { ...step, status: "installed" };
            case "templates":
                await actions.installTemplates();
                return { ...step, status: "installed" };
            case "fileAssociation":
                await actions.registerFileAssociation();
                return { ...step, status: "installed" };
        }
    } catch (error) {
        return { ...step, status: "failed", detail: error instanceof Error ? error.message : String(error) };
    }
}

function describe(result: SetupStepResult): string {
    return result.detail ? `${result.label} (${result.detail})` : result.label;
}

function joinList(items: readonly string[]): string {
    if (items.length <= 1) {
        return items.join("");
    }
    return `${items.slice(0, -1).join(", ")} and ${items[items.length - 1]}`;
}
