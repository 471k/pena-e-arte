import { describe, it, expect } from "vitest";
import type { ConfigEnv, Plugin, UserConfig } from "vite";
import { appVersionPlugin, resolveBuildCommit, versionFileBody, VERSION_FILE_NAME } from "../../../../scripts/app-version-plugin";
import { parseLiveCommit } from "../commitSha";

const SHA = "82031d19c0ffee0123456789abcdef0123456789";

interface EmittedAsset { type: string; fileName?: string; source?: unknown }

// Runs the two hooks the plugin has, the way Vite does: `config` first, then `generateBundle`.
// Returns what the bundle is told the constant is, and the files the plugin wrote.
function runPlugin(plugin: Plugin, env: ConfigEnv): { define: Record<string, unknown>; emitted: EmittedAsset[] } {
  const configHook = plugin.config as (config: UserConfig, env: ConfigEnv) => UserConfig;
  const define = (configHook({}, env).define ?? {}) as Record<string, unknown>;

  const emitted: EmittedAsset[] = [];
  const generateBundle = plugin.generateBundle as (this: { emitFile: (asset: EmittedAsset) => string }) => void;
  generateBundle.call({ emitFile: (asset) => { emitted.push(asset); return "ref"; } });

  return { define, emitted };
}

const BUILD: ConfigEnv = { command: "build", mode: "production" };

describe("resolveBuildCommit", () => {
  it("is the commit id on a real build", () => {
    expect(resolveBuildCommit(SHA, "build", "production")).toBe(SHA);
    expect(resolveBuildCommit(`  ${SHA.toUpperCase()}\n`, "build", "production")).toBe(SHA);
  });

  it("is empty when no commit id is given (local build, docker compose)", () => {
    expect(resolveBuildCommit(undefined, "build", "production")).toBe("");
    expect(resolveBuildCommit("", "build", "production")).toBe("");
    expect(resolveBuildCommit("   ", "build", "production")).toBe("");
  });

  it("is empty on the dev server and in tests even when the variable is set: neither serves a version file", () => {
    expect(resolveBuildCommit(SHA, "serve", "development")).toBe("");
    expect(resolveBuildCommit(SHA, "serve", "test")).toBe("");
    expect(resolveBuildCommit(SHA, "build", "test")).toBe("");
  });

  it("fails the build on a value that is not a commit id, instead of switching the check off quietly", () => {
    expect(() => resolveBuildCommit("latest", "build", "production")).toThrow(/APP_COMMIT_SHA must be a git commit id/);
  });
});

describe("appVersionPlugin", () => {
  it("writes the same commit to the bundle constant and to version.json", () => {
    const { define, emitted } = runPlugin(appVersionPlugin(SHA), BUILD);

    expect(define.__APP_COMMIT__).toBe(JSON.stringify(SHA));
    expect(emitted).toEqual([{ type: "asset", fileName: "version.json", source: `{"commit":"${SHA}"}\n` }]);

    // Read back the way the app reads it: the file and the constant name one and the same commit.
    const file = emitted[0];
    expect(parseLiveCommit(String(file.source))).toBe(JSON.parse(String(define.__APP_COMMIT__)));
  });

  it("without a commit id: an empty constant and no file, so the app's check is switched off", () => {
    const { define, emitted } = runPlugin(appVersionPlugin(undefined), BUILD);

    expect(define.__APP_COMMIT__).toBe('""');
    expect(emitted).toEqual([]);
  });

  it("on the dev server: an empty constant and no file, whatever the environment says", () => {
    const { define, emitted } = runPlugin(appVersionPlugin(SHA), { command: "serve", mode: "development" });

    expect(define.__APP_COMMIT__).toBe('""');
    expect(emitted).toEqual([]);
  });

  it("names the file version.json, at the root of the build output", () => {
    expect(VERSION_FILE_NAME).toBe("version.json");
    expect(versionFileBody(SHA)).toBe(`{"commit":"${SHA}"}\n`);
  });
});
