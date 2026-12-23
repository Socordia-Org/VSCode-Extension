"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const {
  CompilerToolPackage,
  compilerToolInstallArguments,
  installCompiler,
} = require("../out-test/installCompiler.js");

test("the compiler is installed as a global dotnet tool", async () => {
  let args;
  const output = await installCompiler(async candidateArgs => {
    args = candidateArgs;
    return { exitCode: 0, output: "installed" };
  });

  assert.deepEqual(args, ["tool", "install", CompilerToolPackage, "--global"]);
  assert.equal(output, "installed");
  assert.deepEqual(compilerToolInstallArguments(), ["tool", "install", "SocordiaC", "--global"]);
});

test("a failed installation reports the dotnet output", async () => {
  await assert.rejects(
    installCompiler(async () => ({ exitCode: 1, output: "Tool 'socordiac' is already installed." })),
    /SocordiaC: Tool 'socordiac' is already installed\./);
});
