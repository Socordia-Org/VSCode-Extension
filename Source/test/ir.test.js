"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const {
  irCompilerArguments,
  irFailureMessage,
  missingCompilerMessage,
} = require("../out-test/ir.js");

test("the compiler is asked to emit the IR of the file", () => {
  assert.deepEqual(irCompilerArguments("C:\\src\\hello.scs"), ["--emit-ir", "C:\\src\\hello.scs"]);
});

test("a failed IR compilation reports the compiler diagnostics", () => {
  const message = irFailureMessage({ exitCode: 1, stdout: "", stderr: "Error: SOC001: Unknown type.\r\n" });
  assert.match(message, /SOC001: Unknown type\./);
});

test("a failed IR compilation without output mentions the exit code", () => {
  assert.equal(irFailureMessage({ exitCode: 2, stdout: "", stderr: "" }), "The compiler could not emit IR (exit code 2).");
});

test("a missing compiler points to the install command", () => {
  assert.match(missingCompilerMessage(), /Socordia: Install Compiler as Global Tool/);
});
