"use strict";

const { test } = require("node:test");
const assert = require("node:assert/strict");
const { assetFor, downloadUrl, publishedDigest } = require("../out-test/netcoredbg.js");

// The asset for each platform must be the build that matches it, or the install would run a wrong binary.
test("each supported platform maps to its own release asset", () => {
  assert.deepEqual(assetFor("win32", "x64"), { fileName: "netcoredbg-win64.zip", executableName: "netcoredbg.exe" });
  assert.deepEqual(assetFor("linux", "x64"), { fileName: "netcoredbg-linux-amd64.tar.gz", executableName: "netcoredbg" });
  assert.deepEqual(assetFor("linux", "arm64"), { fileName: "netcoredbg-linux-arm64.tar.gz", executableName: "netcoredbg" });
  assert.deepEqual(assetFor("darwin", "arm64"), { fileName: "netcoredbg-osx-arm64.zip", executableName: "netcoredbg" });
});

// netcoredbg publishes no Intel macOS build, so there is no asset to install for it.
test("a platform without a build has no asset", () => {
  assert.equal(assetFor("darwin", "x64"), null);
  assert.equal(assetFor("win32", "arm64"), null);
});

// The download is taken from the release that was looked up, so the URL carries that release's tag.
test("the download URL is the asset of the given release", () => {
  const url = downloadUrl("9.9.9-test", assetFor("win32", "x64"));
  assert.equal(url, "https://github.com/Samsung/netcoredbg/releases/download/9.9.9-test/netcoredbg-win64.zip");
});

// The digest is read from the release's own assets, and an asset without one yields nothing to verify against.
test("the digest comes from the release that is installed", () => {
  const release = {
    tag: "1.0.0",
    assets: [{ name: "netcoredbg-win64.zip", digest: "sha256:abc123" }],
  };
  assert.equal(publishedDigest(release, "netcoredbg-win64.zip"), "abc123");
  assert.equal(publishedDigest(release, "netcoredbg-linux-amd64.tar.gz"), undefined);
});
