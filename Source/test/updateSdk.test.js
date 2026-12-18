"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const {
  compareVersions,
  pickLatestVersion,
  referencesSocordiaSdk,
  updateSdkVersionInProject,
} = require("../out-test/updateSdk.js");

test("the Socordia.Sdk version in a project file is replaced", () => {
  const source = '<Project Sdk="Socordia.Sdk/0.2.1">\n    <PropertyGroup />\n</Project>\n';

  assert.equal(
    updateSdkVersionInProject(source, "0.3.0"),
    '<Project Sdk="Socordia.Sdk/0.3.0">\n    <PropertyGroup />\n</Project>\n');
});

test("a project that names the SDK without a version gets the version added", () => {
  const source = '<Project Sdk="Socordia.Sdk">\n</Project>\n';

  assert.equal(updateSdkVersionInProject(source, "0.3.0"), '<Project Sdk="Socordia.Sdk/0.3.0">\n</Project>\n');
});

test("single quotes and other attributes keep their form", () => {
  const source = "<Project ToolsVersion=\"17.0\" Sdk='Socordia.Sdk/0.2.1'>\n</Project>\n";

  assert.equal(
    updateSdkVersionInProject(source, "0.3.0"),
    "<Project ToolsVersion=\"17.0\" Sdk='Socordia.Sdk/0.3.0'>\n</Project>\n");
});

test("other SDKs and package references are left alone", () => {
  const source = '<Project Sdk="Microsoft.NET.Sdk">\n'
    + '  <ItemGroup><PackageReference Include="Socordia.Sdk" Version="0.1.0" /></ItemGroup>\n'
    + '</Project>\n';

  assert.equal(updateSdkVersionInProject(source, "0.3.0"), source);
});

test("which projects reference the Socordia SDK is detected", () => {
  assert.equal(referencesSocordiaSdk('<Project Sdk="Socordia.Sdk/0.2.1">'), true);
  assert.equal(referencesSocordiaSdk('<Project Sdk="Socordia.Sdk">'), true);
  assert.equal(referencesSocordiaSdk('<Project Sdk="Microsoft.NET.Sdk">'), false);
});

test("the latest stable version is picked and prereleases are skipped by default", () => {
  const versions = ["0.2.0", "0.9.0", "0.10.0", "0.11.0-alpha.1", "0.10.0-beta"];

  assert.equal(pickLatestVersion(versions), "0.10.0");
  assert.equal(pickLatestVersion(versions, true), "0.11.0-alpha.1");
});

test("versions compare numerically and prereleases sort before their release", () => {
  assert.ok(compareVersions("0.10.0", "0.9.0") > 0);
  assert.ok(compareVersions("1.0.0", "1.0.0-beta.1") > 0);
  assert.ok(compareVersions("1.0.0-beta.2", "1.0.0-beta.10") < 0);
  assert.equal(compareVersions("1.2.3", "1.2.3"), 0);
});
