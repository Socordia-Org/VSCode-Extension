"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const path = require("node:path");
const {
  newProjectArguments,
  projectTypes,
  validateProjectName,
} = require("../out-test/newProject.js");

test("each project type maps to its Socordia template short name", () => {
  const shortNames = Object.fromEntries(projectTypes.map(type => [type.label, type.shortName]));

  assert.deepEqual(shortNames, { Library: "library", Test: "mstest", App: "console" });
});

test("a project name must be a valid identifier", () => {
  assert.equal(validateProjectName("MyLib_2"), undefined);
  assert.equal(validateProjectName("  Trimmed  "), undefined);
  assert.ok(validateProjectName(""));
  assert.ok(validateProjectName("   "));
  assert.ok(validateProjectName("2Start"));
  assert.ok(validateProjectName("has-dash"));
});

test("the dotnet arguments name the project and write it into a folder of the same name", () => {
  const parent = path.join("work", "projects");
  const args = newProjectArguments(projectTypes[0], " Core ", parent);

  assert.deepEqual(args, [
    "new", "library",
    "--language", "Socordia",
    "--name", "Core",
    "--output", path.join(parent, "Core"),
  ]);
});
