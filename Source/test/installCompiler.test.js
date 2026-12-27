"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const {
  CompilerToolPackage,
  compilerToolInstallArguments,
  installCompiler,
  listsCompilerTool,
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

test("the installed tools are searched for the compiler", () => {
  const listed = [
    "Package Id      Version      Commands",
    "-------------------------------------",
    "dotnet-ef       9.0.0        dotnet-ef",
    "socordiac       1.0.94       scc",
    "",
  ].join("\r\n");

  assert.equal(listsCompilerTool(listed), true);
  assert.equal(listsCompilerTool("Package Id      Version      Commands\n---\ndotnet-ef       9.0.0        dotnet-ef\n"), false);
  assert.equal(listsCompilerTool("socordiac-extra 1.0.0 scc"), false);
  assert.equal(listsCompilerTool(""), false);
});
