const assert = require("node:assert/strict");
const test = require("node:test");
const path = require("node:path");
const {
    SupportedDotNetSdkChannel,
    SupportedDotNetSdkQuality,
    defaultDotNetInstallDirectory,
    dotNetInstallInvocation,
    dotNetInstallScriptUrl,
    installDotNetSdk,
    prependToPath,
} = require("../out-test/installDotNetSdk");

test("the .NET SDK install script targets the compiler's SDK channel", () => {
    assert.equal(SupportedDotNetSdkChannel, "11.0");
    assert.equal(SupportedDotNetSdkQuality, "GA");
});

test("the dotnet-install script URL depends on the platform", () => {
    assert.equal(dotNetInstallScriptUrl("win32"), "https://dot.net/v1/dotnet-install.ps1");
    assert.equal(dotNetInstallScriptUrl("linux"), "https://dot.net/v1/dotnet-install.sh");
    assert.equal(dotNetInstallScriptUrl("darwin"), "https://dot.net/v1/dotnet-install.sh");
});

test("the default install directory is the dotnet-install default for the platform", () => {
    assert.equal(
        defaultDotNetInstallDirectory("win32", { LOCALAPPDATA: "C:\\Users\\Test\\AppData\\Local" }, "C:\\Users\\Test"),
        "C:\\Users\\Test\\AppData\\Local\\Microsoft\\dotnet");
    assert.equal(
        defaultDotNetInstallDirectory("win32", {}, "C:\\Users\\Test"),
        "C:\\Users\\Test\\AppData\\Local\\Microsoft\\dotnet");
    assert.equal(defaultDotNetInstallDirectory("linux", {}, "/home/test"), "/home/test/.dotnet");
    assert.equal(defaultDotNetInstallDirectory("darwin", {}, "/Users/test"), "/Users/test/.dotnet");
});

test("the dotnet-install invocation requests the latest supported SDK without modifying PATH", () => {
    const script = path.join("temp", "dotnet-install.ps1");
    const installDirectory = "C:\\Users\\Test\\AppData\\Local\\Microsoft\\dotnet";
    const windows = dotNetInstallInvocation("win32", script, installDirectory);
    assert.equal(windows.command, "powershell.exe");
    assert.deepEqual(windows.args, [
        "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script,
        "-Channel", "11.0", "-Quality", "GA", "-InstallDir", installDirectory, "-NoPath",
    ]);

    const unix = dotNetInstallInvocation("linux", "/tmp/dotnet-install.sh", "/home/test/.dotnet");
    assert.equal(unix.command, "bash");
    assert.deepEqual(unix.args, [
        "/tmp/dotnet-install.sh",
        "--channel", "11.0", "--quality", "GA", "--install-dir", "/home/test/.dotnet", "--no-path",
    ]);
});

test("the install directory is put first in PATH without duplicates", () => {
    assert.equal(prependToPath("/usr/bin:/bin", "/home/test/.dotnet", ":"), "/home/test/.dotnet:/usr/bin:/bin");
    assert.equal(
        prependToPath("/home/test/.dotnet:/usr/bin:/bin", "/home/test/.dotnet", ":"),
        "/home/test/.dotnet:/usr/bin:/bin");
    assert.equal(
        prependToPath("C:\\Windows;C:\\Program Files\\dotnet", "c:\\Users\\Test\\AppData\\Local\\Microsoft\\dotnet", ";", true),
        "c:\\Users\\Test\\AppData\\Local\\Microsoft\\dotnet;C:\\Windows;C:\\Program Files\\dotnet");
    assert.equal(prependToPath(undefined, "/home/test/.dotnet", ":"), "/home/test/.dotnet");
});

test("the latest supported SDK is downloaded, installed and added to the extension PATH", async () => {
    const previousPath = process.env.PATH;
    let downloaded;
    let invocation;
    try {
        const result = await installDotNetSdk({
            platform: "linux",
            installDirectory: "/opt/dotnet",
            download: async (url, destination) => {
                downloaded = { url, destination };
            },
            run: async (command, args) => {
                invocation = { command, args };
                return { exitCode: 0, output: "Installed SDK 11.0.100" };
            },
        });

        assert.equal(downloaded.url, "https://dot.net/v1/dotnet-install.sh");
        assert.match(downloaded.destination, /dotnet-install\.sh$/);
        assert.equal(invocation.command, "bash");
        assert.ok(invocation.args.includes("--channel"));
        assert.ok(invocation.args.includes("11.0"));
        assert.equal(result.installDirectory, "/opt/dotnet");
        assert.equal(result.output, "Installed SDK 11.0.100");
        assert.ok(process.env.PATH.startsWith("/opt/dotnet:"));
    } finally {
        process.env.PATH = previousPath;
    }
});

test("a failed SDK installation reports the installer output and leaves PATH unchanged", async () => {
    const previousPath = process.env.PATH;
    try {
        await assert.rejects(installDotNetSdk({
            platform: "linux",
            installDirectory: "/opt/dotnet",
            download: async () => {},
            run: async () => ({ exitCode: 1, output: "Unable to download the SDK\n" }),
        }), /Could not install \.NET SDK 11\.0: Unable to download the SDK/);
        assert.equal(process.env.PATH, previousPath);
    } finally {
        process.env.PATH = previousPath;
    }
});
