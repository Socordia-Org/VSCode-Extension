"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const {
  WINDOWS_FILE_ASSOCIATION_PROG_ID,
  registerWindowsFileAssociation,
  registryCommands,
  shellRefreshCommands,
} = require("../out-test/windowsFileAssociation.js");

const executablePath = "C:\\Program Files\\Microsoft VS Code\\Code.exe";
const iconPath = "C:\\Users\\me\\.vscode\\extensions\\furesoft.socordia-1.2.0\\media\\logo.ico";

test("the registry commands associate .scs, its icon and the VS Code open command", () => {
  assert.deepEqual(registryCommands(executablePath, iconPath), [
    {
      file: "reg.exe",
      args: ["add", "HKCU\\Software\\Classes\\.scs", "/ve", "/d", WINDOWS_FILE_ASSOCIATION_PROG_ID, "/f"],
    },
    {
      file: "reg.exe",
      args: ["add", `HKCU\\Software\\Classes\\${WINDOWS_FILE_ASSOCIATION_PROG_ID}`, "/ve", "/d", "Socordia Source File", "/f"],
    },
    {
      file: "reg.exe",
      args: [
        "add", `HKCU\\Software\\Classes\\${WINDOWS_FILE_ASSOCIATION_PROG_ID}`, "/v", "DefaultIcon",
        "/d", `"${iconPath}",0`, "/f",
      ],
    },
    {
      file: "reg.exe",
      args: [
        "add", `HKCU\\Software\\Classes\\${WINDOWS_FILE_ASSOCIATION_PROG_ID}\\shell\\open\\command`,
        "/ve", "/d", `"${executablePath}" "%1"`, "/f",
      ],
    },
  ]);
});

test("the shell refresh notifies Explorer and clears the icon cache", () => {
  const commands = shellRefreshCommands();

  assert.equal(commands[0].file, "powershell.exe");
  assert.ok(commands[0].args.at(-1).includes("SHChangeNotify(0x08000000"));
  assert.deepEqual(commands[1], { file: "ie4uinit.exe", args: ["-show"] });
});

test("other platforms do not touch the registry", async () => {
  const calls = [];

  const registered = await registerWindowsFileAssociation({
    platform: "linux",
    executablePath,
    iconPath,
    run: async command => { calls.push(command); },
  });

  assert.equal(registered, false);
  assert.deepEqual(calls, []);
});

test("Windows writes the registry and refreshes the shell", async () => {
  const calls = [];

  const registered = await registerWindowsFileAssociation({
    platform: "win32",
    executablePath,
    iconPath,
    run: async command => { calls.push(command); },
  });

  assert.equal(registered, true);
  assert.deepEqual(calls, [...registryCommands(executablePath, iconPath), ...shellRefreshCommands()]);
});

test("a failed shell refresh does not fail the registration", async () => {
  const calls = [];

  const registered = await registerWindowsFileAssociation({
    platform: "win32",
    executablePath,
    iconPath,
    run: async command => {
      calls.push(command);
      if (command.file === "powershell.exe") {
        throw new Error("PowerShell is blocked");
      }
    },
  });

  assert.equal(registered, true);
  assert.ok(calls.some(command => command.file === "ie4uinit.exe"));
});

test("a failed registry update rejects the registration", async () => {
  await assert.rejects(
    registerWindowsFileAssociation({
      platform: "win32",
      executablePath,
      iconPath,
      run: async () => { throw new Error("Access denied"); },
    }),
    /Access denied/);
});
