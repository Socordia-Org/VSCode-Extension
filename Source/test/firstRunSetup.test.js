"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const {
  hasSupportedDotNetSdk,
  runFirstRunSetup,
  setupPrompt,
  setupSteps,
  setupSummary,
} = require("../out-test/firstRunSetup.js");

// Records the calls the setup makes and fails the ones named in `fail` with the given message.
function createActions({ dotNetSdkInstalled = false, compilerInstalled = false, fail = {} } = {}) {
  const calls = [];
  const action = (name, result) => async () => {
    calls.push(name);
    if (fail[name]) {
      throw new Error(fail[name]);
    }
    return result;
  };

  return {
    calls,
    actions: {
      isDotNetSdkInstalled: async () => { calls.push("isDotNetSdkInstalled"); return dotNetSdkInstalled; },
      installDotNetSdk: action("installDotNetSdk"),
      installSocordiaSdk: action("installSocordiaSdk", { version: "1.0.95" }),
      isCompilerInstalled: async () => { calls.push("isCompilerInstalled"); return compilerInstalled; },
      installCompiler: action("installCompiler"),
      installTemplates: action("installTemplates"),
      registerFileAssociation: action("registerFileAssociation"),
    },
  };
}

function find(results, id) {
  return results.find(result => result.id === id);
}

test("the setup installs every step on Windows, in the order they depend on each other", async () => {
  const { actions, calls } = createActions();
  const results = await runFirstRunSetup(actions, { platform: "win32" });

  assert.deepEqual(calls, [
    "isDotNetSdkInstalled", "installDotNetSdk", "installSocordiaSdk",
    "isCompilerInstalled", "installCompiler", "installTemplates", "registerFileAssociation",
  ]);
  assert.deepEqual(results.map(result => result.id),
    ["dotnetSdk", "socordiaSdk", "compiler", "templates", "fileAssociation"]);
  assert.ok(results.every(result => result.status === "installed"));
  assert.equal(find(results, "socordiaSdk").detail, "1.0.95");
});

test("the .scs file association is Windows only", async () => {
  const { actions, calls } = createActions();
  const results = await runFirstRunSetup(actions, { platform: "linux" });

  assert.deepEqual(results.map(result => result.id), ["dotnetSdk", "socordiaSdk", "compiler", "templates"]);
  assert.ok(!calls.includes("registerFileAssociation"));
});

test("an installed .NET SDK and compiler are not installed again", async () => {
  const { actions, calls } = createActions({ dotNetSdkInstalled: true, compilerInstalled: true });
  const results = await runFirstRunSetup(actions, { platform: "linux" });

  assert.ok(!calls.includes("installDotNetSdk"));
  assert.ok(!calls.includes("installCompiler"));
  assert.equal(find(results, "dotnetSdk").status, "skipped");
  assert.equal(find(results, "compiler").status, "skipped");
  assert.equal(find(results, "socordiaSdk").status, "installed");
  assert.equal(find(results, "templates").status, "installed");
});

test("a failed step does not keep the others from being installed", async () => {
  const { actions } = createActions({ dotNetSdkInstalled: true, fail: { installTemplates: "nuget.org is not reachable" } });
  const results = await runFirstRunSetup(actions, { platform: "linux" });

  assert.deepEqual(find(results, "templates"),
    { id: "templates", label: "project templates", status: "failed", detail: "nuget.org is not reachable" });
  assert.equal(find(results, "socordiaSdk").status, "installed");
  assert.equal(find(results, "compiler").status, "installed");
});

test("when the .NET SDK cannot be installed the steps that need dotnet are skipped", async () => {
  const { actions, calls } = createActions({ fail: { installDotNetSdk: "no network" } });
  const results = await runFirstRunSetup(actions, { platform: "win32" });

  assert.deepEqual(find(results, "dotnetSdk"),
    { id: "dotnetSdk", label: ".NET SDK 11.0", status: "failed", detail: "no network" });
  for (const id of ["socordiaSdk", "compiler", "templates"]) {
    assert.deepEqual(find(results, id).status, "skipped");
    assert.equal(find(results, id).detail, "the .NET SDK is missing");
  }
  assert.ok(!calls.includes("installSocordiaSdk"));
  assert.ok(!calls.includes("installCompiler"));
  assert.ok(!calls.includes("installTemplates"));
  assert.equal(find(results, "fileAssociation").status, "installed");
});

test("the progress reports every step with its position", async () => {
  const { actions } = createActions();
  const steps = [];
  await runFirstRunSetup(actions, {
    platform: "win32",
    onStep: (step, index, total) => steps.push(`${index + 1}/${total} ${step.id}`),
  });

  assert.deepEqual(steps, ["1/5 dotnetSdk", "2/5 socordiaSdk", "3/5 compiler", "4/5 templates", "5/5 fileAssociation"]);
});

test("the steps list the file association on Windows only", () => {
  assert.deepEqual(setupSteps("win32").map(step => step.label),
    [".NET SDK 11.0", "Socordia SDK", "Socordia compiler (scc)", "project templates", ".scs file association"]);
  assert.deepEqual(setupSteps("darwin").map(step => step.label),
    [".NET SDK 11.0", "Socordia SDK", "Socordia compiler (scc)", "project templates"]);
});

test("only a .NET SDK of the supported channel or newer can build Socordia projects", () => {
  assert.equal(hasSupportedDotNetSdk([]), false);
  assert.equal(hasSupportedDotNetSdk([{ version: "10.0.100" }]), false);
  assert.equal(hasSupportedDotNetSdk([{ version: "11.0.101" }]), true);
  assert.equal(hasSupportedDotNetSdk([{ version: "8.0.400" }, { version: "12.0.100" }]), true);
});

test("the prompt lists what the setup installs", () => {
  assert.equal(setupPrompt("win32"),
    "Socordia can install the tools it needs: .NET SDK 11.0, Socordia SDK, Socordia compiler (scc), project templates and .scs file association.");
  assert.equal(setupPrompt("linux"),
    "Socordia can install the tools it needs: .NET SDK 11.0, Socordia SDK, Socordia compiler (scc) and project templates.");
});

test("the summary names what was installed", async () => {
  const { actions } = createActions({ dotNetSdkInstalled: true, compilerInstalled: true });
  const results = await runFirstRunSetup(actions, { platform: "win32" });

  assert.deepEqual(setupSummary(results), {
    ok: true,
    message: "Socordia is set up. Installed Socordia SDK (1.0.95), project templates and .scs file association.",
  });
});

test("the summary reports problems with the reason", async () => {
  const { actions } = createActions({ fail: { installDotNetSdk: "no network" } });
  const results = await runFirstRunSetup(actions, { platform: "win32" });

  assert.deepEqual(setupSummary(results), {
    ok: false,
    message: "Socordia setup finished with problems: .NET SDK 11.0 (no network).",
  });
});

test("a setup where everything is present reports nothing to install", () => {
  const results = [
    { id: "dotnetSdk", label: ".NET SDK 11.0", status: "skipped", detail: "already installed" },
    { id: "compiler", label: "Socordia compiler (scc)", status: "skipped", detail: "already installed" },
  ];

  assert.deepEqual(setupSummary(results), { ok: true, message: "Socordia is already set up." });
});
