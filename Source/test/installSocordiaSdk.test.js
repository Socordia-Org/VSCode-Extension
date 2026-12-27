const assert = require("node:assert/strict");
const test = require("node:test");
const fs = require("node:fs/promises");
const os = require("node:os");
const path = require("node:path");
const zlib = require("node:zlib");
const {
    elevatedInstallCommand,
    elevatedInstallScript,
    extractNuGetPackage,
    installSocordiaSdk,
    parseDotNetSdkList,
    pickHighestSdkVersion,
    socordiaSdkPackageUrl,
    socordiaSdkPath,
} = require("../out-test/installSocordiaSdk");

// The extractor does not verify CRC32 values, so zeros are enough for the test archives.
function createZip(entries) {
    const localParts = [];
    const centralParts = [];
    let offset = 0;
    for (const entry of entries) {
        const name = Buffer.from(entry.name, "utf8");
        const data = Buffer.from(entry.data ?? "", "utf8");
        const method = entry.method ?? 8;
        const compressed = method === 8 ? zlib.deflateRawSync(data) : data;

        const local = Buffer.alloc(30);
        local.writeUInt32LE(0x04034b50, 0);
        local.writeUInt16LE(20, 4);
        local.writeUInt16LE(method, 8);
        local.writeUInt32LE(compressed.length, 18);
        local.writeUInt32LE(data.length, 22);
        local.writeUInt16LE(name.length, 26);
        localParts.push(local, name, compressed);

        const central = Buffer.alloc(46);
        central.writeUInt32LE(0x02014b50, 0);
        central.writeUInt16LE(20, 4);
        central.writeUInt16LE(20, 6);
        central.writeUInt16LE(method, 10);
        central.writeUInt32LE(compressed.length, 20);
        central.writeUInt32LE(data.length, 24);
        central.writeUInt16LE(name.length, 28);
        central.writeUInt32LE(offset, 42);
        centralParts.push(central, name);

        offset += 30 + name.length + compressed.length;
    }

    const directory = Buffer.concat(centralParts);
    const end = Buffer.alloc(22);
    end.writeUInt32LE(0x06054b50, 0);
    end.writeUInt16LE(entries.length, 8);
    end.writeUInt16LE(entries.length, 10);
    end.writeUInt32LE(directory.length, 12);
    end.writeUInt32LE(offset, 16);
    return Buffer.concat([...localParts, directory, end]);
}

function createSocordiaSdkPackage() {
    return createZip([
        { name: "_rels/.rels", data: "<Relationships/>" },
        { name: "Socordia.Sdk.nuspec", data: "<package/>" },
        { name: "[Content_Types].xml", data: "<Types/>" },
        { name: ".signature.p7s", data: "signature" },
        { name: "package/services/metadata/core-properties/nuget.psmdcp", data: "<core/>" },
        { name: "Sdk/Sdk.props", data: "<Project/>" },
        { name: "Sdk\\Sdk.targets", data: "<Project/>" },
        { name: "Core/", data: "", method: 0 },
        { name: "Core/Socordia.Core.dll", data: "binary", method: 0 },
        { name: "Tasks/Socordia.Build.Tasks.dll", data: "binary" },
    ]);
}

async function exists(target) {
    try {
        await fs.stat(target);
        return true;
    } catch {
        return false;
    }
}

test("dotnet --list-sdks output is parsed into versions and directories", () => {
    const sdks = parseDotNetSdkList(
        "8.0.428 [C:\\Program Files\\dotnet\\sdk]\r\n9.0.321 [C:\\Program Files\\dotnet\\sdk]\r\n11.0.101 [/usr/share/dotnet/sdk]\n");
    assert.deepEqual(sdks, [
        { version: "8.0.428", directory: "C:\\Program Files\\dotnet\\sdk" },
        { version: "9.0.321", directory: "C:\\Program Files\\dotnet\\sdk" },
        { version: "11.0.101", directory: "/usr/share/dotnet/sdk" },
    ]);
    assert.deepEqual(parseDotNetSdkList(""), []);
});

test("the highest installed .NET SDK version is selected", () => {
    assert.equal(pickHighestSdkVersion([{ version: "8.0.428" }, { version: "11.0.101" }, { version: "9.0.321" }]), "11.0.101");
    assert.equal(pickHighestSdkVersion([{ version: "10.0.100-rc.2" }, { version: "9.0.321" }]), "10.0.100-rc.2");
    assert.equal(pickHighestSdkVersion([]), undefined);
});

test("the Socordia SDK package URL points to the NuGet flat container", () => {
    assert.equal(
        socordiaSdkPackageUrl("0.2.2"),
        "https://api.nuget.org/v3-flatcontainer/socordia.sdk/0.2.2/socordia.sdk.0.2.2.nupkg");
});

test("the Socordia SDK is installed into the Sdks folder of a .NET SDK", () => {
    assert.equal(
        socordiaSdkPath({ version: "11.0.101", directory: path.join("C:\\", "Program Files", "dotnet", "sdk") }),
        path.join("C:\\", "Program Files", "dotnet", "sdk", "11.0.101", "Sdks", "Socordia.Sdk"));
});

test("a NuGet package is extracted without its metadata and backslash entry names are normalized", async () => {
    const root = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-sdk-extract-"));
    try {
        const archive = path.join(root, "package.nupkg");
        await fs.writeFile(archive, createSocordiaSdkPackage());
        const destination = path.join(root, "out");
        await extractNuGetPackage(archive, destination);

        assert.equal(await fs.readFile(path.join(destination, "Sdk", "Sdk.props"), "utf8"), "<Project/>");
        assert.equal(await fs.readFile(path.join(destination, "Sdk", "Sdk.targets"), "utf8"), "<Project/>");
        assert.equal(await fs.readFile(path.join(destination, "Core", "Socordia.Core.dll"), "utf8"), "binary");
        assert.equal(await fs.readFile(path.join(destination, "Tasks", "Socordia.Build.Tasks.dll"), "utf8"), "binary");
        for (const skipped of ["_rels", "package", "Socordia.Sdk.nuspec", "[Content_Types].xml", ".signature.p7s"]) {
            assert.equal(await exists(path.join(destination, skipped)), false, skipped);
        }

        const unsafeArchive = path.join(root, "unsafe.nupkg");
        await fs.writeFile(unsafeArchive, createZip([{ name: "../evil.txt", data: "evil" }]));
        await assert.rejects(extractNuGetPackage(unsafeArchive, destination), /Refusing to extract unsafe package entry/);
        assert.equal(await exists(path.join(root, "evil.txt")), false);
    } finally {
        await fs.rm(root, { recursive: true, force: true });
    }
});

test("the newest Socordia.Sdk is installed into the newest .NET SDK and replaces the old installation", async () => {
    const root = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-sdk-test-"));
    try {
        const sdkDirectory = path.join(root, "sdk");
        for (const version of ["10.0.405", "11.0.101"]) {
            await fs.mkdir(path.join(sdkDirectory, version, "Sdks", "Microsoft.NET.Sdk"), { recursive: true });
        }
        // 12.0.100 has no Sdks folder, so it is not a usable .NET SDK.
        await fs.mkdir(path.join(sdkDirectory, "12.0.100"), { recursive: true });
        await fs.mkdir(path.join(sdkDirectory, "11.0.101", "Sdks", "Socordia.Sdk", "Sdk"), { recursive: true });
        await fs.writeFile(path.join(sdkDirectory, "11.0.101", "Sdks", "Socordia.Sdk", "Sdk", "old.txt"), "old");

        const commands = [];
        const downloads = [];
        const packageBytes = createSocordiaSdkPackage();
        const result = await installSocordiaSdk({
            platform: "linux",
            run: async (command, args) => {
                commands.push(`${command} ${args.join(" ")}`);
                return {
                    exitCode: 0,
                    output: ["10.0.405", "11.0.101", "12.0.100"].map(version => `${version} [${sdkDirectory}]`).join("\n"),
                };
            },
            download: async (url, destination) => {
                downloads.push({ url, destination });
                await fs.writeFile(destination, packageBytes);
            },
            fetchLatestVersion: async () => "0.2.2",
        });

        const target = path.join(sdkDirectory, "11.0.101", "Sdks", "Socordia.Sdk");
        assert.equal(result.version, "0.2.2");
        assert.deepEqual(result.targets, [target]);
        assert.deepEqual(result.warnings, []);
        assert.equal(result.elevated, false);
        assert.equal(downloads.length, 1);
        assert.equal(downloads[0].url, "https://api.nuget.org/v3-flatcontainer/socordia.sdk/0.2.2/socordia.sdk.0.2.2.nupkg");

        assert.equal(await fs.readFile(path.join(target, "Sdk", "Sdk.props"), "utf8"), "<Project/>");
        assert.equal(await fs.readFile(path.join(target, "Sdk", "Sdk.targets"), "utf8"), "<Project/>");
        assert.equal(await fs.readFile(path.join(target, "Core", "Socordia.Core.dll"), "utf8"), "binary");
        assert.equal(await exists(path.join(target, "Sdk", "old.txt")), false);
        for (const skipped of ["_rels", "package", "Socordia.Sdk.nuspec", "[Content_Types].xml", ".signature.p7s"]) {
            assert.equal(await exists(path.join(target, skipped)), false, skipped);
        }
        assert.equal(await exists(`${target}.old`), false);
        assert.equal(await exists(`${target}.staging`), false);
        assert.equal(await exists(path.join(sdkDirectory, "10.0.405", "Sdks", "Socordia.Sdk")), false);
        assert.ok(commands.includes("dotnet build-server shutdown"));
        assert.equal(await exists(downloads[0].destination), false);
        assert.equal(await exists(path.dirname(downloads[0].destination)), false);
    } finally {
        await fs.rm(root, { recursive: true, force: true });
    }
});

test("a package without Sdk/Sdk.props is rejected", async () => {
    const root = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-sdk-test-"));
    try {
        const sdkDirectory = path.join(root, "sdk");
        await fs.mkdir(path.join(sdkDirectory, "11.0.101", "Sdks", "Microsoft.NET.Sdk"), { recursive: true });
        const packageBytes = createZip([{ name: "Core/Socordia.Core.dll", data: "binary" }]);
        let destination;

        await assert.rejects(installSocordiaSdk({
            platform: "linux",
            run: async () => ({ exitCode: 0, output: `11.0.101 [${sdkDirectory}]` }),
            download: async (url, file) => {
                destination = file;
                await fs.writeFile(file, packageBytes);
            },
            fetchLatestVersion: async () => "0.2.2",
        }), /does not contain Sdk\/Sdk\.props/);

        assert.equal(await exists(path.dirname(destination)), false);
        assert.equal(await exists(path.join(sdkDirectory, "11.0.101", "Sdks", "Socordia.Sdk")), false);
    } finally {
        await fs.rm(root, { recursive: true, force: true });
    }
});

test("missing .NET SDKs point to the .NET SDK install command", async () => {
    await assert.rejects(
        installSocordiaSdk({ run: async () => { throw new Error("spawn dotnet ENOENT"); } }),
        /dotnet was not found in PATH.*Install \.NET SDK/);
    await assert.rejects(
        installSocordiaSdk({ run: async () => ({ exitCode: 0, output: "" }) }),
        /No \.NET SDKs were found/);
    await assert.rejects(
        installSocordiaSdk({ run: async () => ({ exitCode: 1, output: "The command could not be loaded\n" }) }),
        /Could not list the installed \.NET SDKs: The command could not be loaded/);
});

test("without write access to a system-wide .NET SDK the install fails outside Windows", async () => {
    const root = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-sdk-test-"));
    try {
        const sdkDirectory = path.join(root, "sdk");
        await fs.mkdir(path.join(sdkDirectory, "11.0.101", "Sdks", "Microsoft.NET.Sdk"), { recursive: true });

        await assert.rejects(installSocordiaSdk({
            platform: "linux",
            run: async () => ({ exitCode: 0, output: `11.0.101 [${sdkDirectory}]` }),
            download: async (url, destination) => {
                await fs.writeFile(destination, createSocordiaSdkPackage());
            },
            fetchLatestVersion: async () => "0.2.2",
            isWritable: async () => false,
        }), /No write access to .*Socordia\.Sdk.*Start VS Code with sudo\./);

        assert.equal(await exists(path.join(sdkDirectory, "11.0.101", "Sdks", "Socordia.Sdk")), false);
    } finally {
        await fs.rm(root, { recursive: true, force: true });
    }
});

test("without write access on Windows the install runs elevated and reports warnings", async () => {
    const root = await fs.mkdtemp(path.join(os.tmpdir(), "socordia-sdk-test-"));
    try {
        const sdkDirectory = path.join(root, "sdk");
        await fs.mkdir(path.join(sdkDirectory, "11.0.101", "Sdks", "Microsoft.NET.Sdk"), { recursive: true });
        const elevateCalls = [];
        let destination;

        const result = await installSocordiaSdk({
            platform: "win32",
            run: async () => ({ exitCode: 0, output: `11.0.101 [${sdkDirectory}]` }),
            download: async (url, file) => {
                destination = file;
                await fs.writeFile(file, createSocordiaSdkPackage());
            },
            fetchLatestVersion: async () => "0.2.2",
            isWritable: async () => false,
            elevate: async (source, targets) => {
                elevateCalls.push({
                    source,
                    targets,
                    props: await fs.readFile(path.join(source, "Sdk", "Sdk.props"), "utf8"),
                    nuspec: await exists(path.join(source, "Socordia.Sdk.nuspec")),
                });
                return ["The previous installation 'C:\\dotnet\\old' could not be removed. Delete it manually."];
            },
        });

        const target = path.join(sdkDirectory, "11.0.101", "Sdks", "Socordia.Sdk");
        assert.equal(result.version, "0.2.2");
        assert.deepEqual(result.targets, [target]);
        assert.equal(result.elevated, true);
        assert.deepEqual(result.warnings,
            ["The previous installation 'C:\\dotnet\\old' could not be removed. Delete it manually."]);
        assert.equal(elevateCalls.length, 1);
        assert.deepEqual(elevateCalls[0].targets, [target]);
        assert.equal(elevateCalls[0].props, "<Project/>");
        assert.equal(elevateCalls[0].nuspec, false);

        // The elevation replaces the folder, so the test itself leaves the target untouched.
        assert.equal(await exists(target), false);
        assert.equal(await exists(path.dirname(destination)), false);
        assert.equal(await exists(elevateCalls[0].source), false);
    } finally {
        await fs.rm(root, { recursive: true, force: true });
    }
});

test("the elevated install script quotes the targets and reports the locked installation message", () => {
    const script = elevatedInstallScript(
        "C:\\temp\\O'Brien\\package",
        ["C:\\dotnet\\sdk\\11.0.101\\Sdks\\Socordia.Sdk"],
        "C:\\temp\\O'Brien\\install.log");

    assert.ok(script.includes("$logPath = 'C:\\temp\\O''Brien\\install.log'"));
    assert.ok(script.includes("$source = 'C:\\temp\\O''Brien\\package'"));
    assert.ok(script.includes("$targets = @('C:\\dotnet\\sdk\\11.0.101\\Sdks\\Socordia.Sdk')"));
    assert.ok(script.includes("$staging = \"$target.staging\""));
    assert.ok(script.includes("files in it are in use. Close Visual Studio and running builds, then run the command again."));
    assert.ok(script.includes("exit 1"));
    assert.ok(script.includes("exit 0"));
});

test("the elevated install command prompts for administrator rights and passes the exit code on", () => {
    const command = elevatedInstallCommand("C:\\temp\\O'Brien\\install-socordia-sdk.ps1");

    assert.ok(command.includes("-Verb RunAs"));
    assert.ok(command.includes("-Wait"));
    assert.ok(command.includes("exit $process.ExitCode"));
    assert.ok(command.includes("''Brien"));
    assert.ok(!/\n/.test(command));
});
