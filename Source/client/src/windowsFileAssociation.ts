import { execFile } from "child_process";

export const WINDOWS_FILE_ASSOCIATION_PROG_ID = "Socordia.scs";
const CLASSES_ROOT = "HKCU\\Software\\Classes";

export interface ShellCommand {
    file: string;
    args: string[];
}

export type CommandRunner = (command: ShellCommand) => Promise<void>;

function defaultEntry(key: string, value: string): ShellCommand {
    return { file: "reg.exe", args: ["add", key, "/ve", "/d", value, "/f"] };
}

function namedEntry(key: string, name: string, value: string): ShellCommand {
    return { file: "reg.exe", args: ["add", key, "/v", name, "/d", value, "/f"] };
}

// Registers .scs under the current user's classes. The shell looks up the default value of .scs for the ProgID and
// then the icon and open command of that ProgID.
export function registryCommands(executablePath: string, iconPath: string): ShellCommand[] {
    const progIdKey = `${CLASSES_ROOT}\\${WINDOWS_FILE_ASSOCIATION_PROG_ID}`;

    return [
        defaultEntry(`${CLASSES_ROOT}\\.scs`, WINDOWS_FILE_ASSOCIATION_PROG_ID),
        defaultEntry(progIdKey, "Socordia Source File"),
        namedEntry(progIdKey, "DefaultIcon", `"${iconPath}",0`),
        defaultEntry(`${progIdKey}\\shell\\open\\command`, `"${executablePath}" "%1"`)
    ];
}

// Tells Explorer that the associations changed, so a file that is already visible gets the new icon and double-click
// handler without a restart.
export function shellRefreshCommands(): ShellCommand[] {
    const changeNotify = [
        'Add-Type @"',
        "using System;",
        "using System.Runtime.InteropServices;",
        "public static class SocordiaShell {",
        '    [DllImport("shell32.dll")]',
        "    public static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);",
        "}",
        '"@',
        "[SocordiaShell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)"
    ].join("\n");

    return [
        { file: "powershell.exe", args: ["-NoProfile", "-NonInteractive", "-Command", changeNotify] },
        { file: "ie4uinit.exe", args: ["-show"] }
    ];
}

function runCommand(command: ShellCommand): Promise<void> {
    return new Promise((resolve, reject) => {
        execFile(command.file, command.args, { windowsHide: true }, error => {
            if (error) {
                reject(error);
            } else {
                resolve();
            }
        });
    });
}

export interface RegisterFileAssociationOptions {
    platform?: string;
    executablePath: string;
    iconPath: string;
    run?: CommandRunner;
}

// Registers the extension on Windows and returns whether it did. A failure to notify the shell does not undo a
// successful registry update; Explorer also notices the change on its own.
export async function registerWindowsFileAssociation(options: RegisterFileAssociationOptions): Promise<boolean> {
    if ((options.platform ?? process.platform) !== "win32") {
        return false;
    }

    const run = options.run ?? runCommand;

    for (const command of registryCommands(options.executablePath, options.iconPath)) {
        await run(command);
    }

    for (const command of shellRefreshCommands()) {
        try {
            await run(command);
        } catch {
            // The association is already written; refreshing the shell is best effort.
        }
    }

    return true;
}
