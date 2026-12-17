import * as path from "path";
import { DebugConfiguration, DebugConfigurationProvider, ProgressLocation, WorkspaceFolder, window } from "vscode";
import {
    assetFor, fetchLatestRelease, installedRelease, installNetcoredbg, NetcoredbgFolderName, NetcoredbgRelease,
} from "./netcoredbg";

/**
 * Makes sure netcoredbg is installed before a Socordia debug session starts, so the debug adapter does not fail with
 * "netcoredbg was not found". The user is asked first, as the other tools are; declining leaves the session to report
 * the missing debugger.
 */
export class SocordiaDebugConfigurationProvider implements DebugConfigurationProvider {
    constructor(private readonly extensionRoot: string) {}

    async resolveDebugConfiguration(_folder: WorkspaceFolder | undefined,
        config: DebugConfiguration): Promise<DebugConfiguration> {
        await this.ensureNetcoredbg();
        return config;
    }

    private async ensureNetcoredbg(): Promise<void> {
        const asset = assetFor(process.platform, process.arch);
        if (!asset) {
            // No netcoredbg build for this platform. Say so once, so the user knows why debugging cannot start.
            await window.showWarningMessage(
                `netcoredbg has no build for ${process.platform} ${process.arch}, so Socordia debugging is not available here.`);
            return;
        }

        const adapterDirectory = path.join(this.extensionRoot, "debugAdapter");

        // The newest release is always the target. An install is needed when netcoredbg is missing or when the release
        // recorded at install time is not the newest one.
        const latest = await fetchLatestRelease();
        const installed = await installedRelease(adapterDirectory);
        if (installed === latest.tag) {
            return;
        }

        const action = installed === undefined ? "Install" : "Update";
        const choice = await window.showInformationMessage(
            `netcoredbg ${latest.tag} is needed to debug Socordia programs. ${action} it now?`,
            action, "Not now");
        if (choice !== action) {
            return;
        }

        const result = await window.withProgress(
            { location: ProgressLocation.Notification, title: `Installing netcoredbg ${latest.tag}` },
            () => installNetcoredbg(adapterDirectory, latest, asset));
        if (result.isErr) {
            await window.showErrorMessage(`netcoredbg could not be installed. ${result.unwrapErr().message}`);
            return;
        }

        await window.showInformationMessage(
            `netcoredbg ${latest.tag} installed in ${path.join(adapterDirectory, NetcoredbgFolderName)}.`);
    }
}
