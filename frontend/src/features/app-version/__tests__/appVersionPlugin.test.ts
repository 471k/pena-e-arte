import { describe, it, expect } from "vitest";
import type { ConfigEnv, Plugin, UserConfig } from "vite";
import {
  appVersionPlugin, computeBuildId, resolveBuildCommit, versionFileBody,
  BUILD_ID_LENGTH, BUILD_PLACEHOLDER, COMMIT_PLACEHOLDER, VERSION_FILE_NAME,
  type BuiltFile,
} from "../../../../scripts/app-version-plugin";
import { isBuildId, parseLiveCommit, parseLiveVersion } from "../commitSha";

const SHA = "82031d19c0ffee0123456789abcdef0123456789";
const OTHER_SHA = "9748d5ac00000000111111112222222233333333";

interface EmittedAsset { type: string; fileName?: string; source?: unknown }
type FakeEntry =
  | { type: "chunk"; fileName: string; code: string }
  | { type: "asset"; fileName: string; source: string | Uint8Array };

/** A build's output as generateBundle sees it: the app chunk carries the two stand-ins `define` put in. */
function fakeBundle(appCode = "console.info('app')"): Record<string, FakeEntry> {
  return {
    "index.html": { type: "asset", fileName: "index.html", source: '<script src="/assets/index-AbC123.js"></script>' },
    "assets/index-AbC123.js": {
      type: "chunk", fileName: "assets/index-AbC123.js",
      code: `${appCode};const c="${COMMIT_PLACEHOLDER}",b="${BUILD_PLACEHOLDER}";`,
    },
    "assets/vendor-Zz9.js": { type: "chunk", fileName: "assets/vendor-Zz9.js", code: "export const v=1;" },
    "assets/index-Q1.css": { type: "asset", fileName: "assets/index-Q1.css", source: "body{margin:0}" },
    "assets/logo-L0.png": { type: "asset", fileName: "assets/logo-L0.png", source: new Uint8Array([137, 80, 78, 71]) },
  };
}

// Runs the two hooks the plugin has, the way Vite does: `config` first, then `generateBundle` on the output.
// Returns what the bundle is told the constants are, the files the plugin wrote, and the bundle afterwards.
function runPlugin(plugin: Plugin, env: ConfigEnv, bundle: Record<string, FakeEntry> = fakeBundle()) {
  const configHook = plugin.config as (config: UserConfig, env: ConfigEnv) => UserConfig;
  const define = (configHook({}, env).define ?? {}) as Record<string, unknown>;

  const emitted: EmittedAsset[] = [];
  const hook = plugin.generateBundle as {
    order: string;
    handler: (this: { emitFile: (asset: EmittedAsset) => string }, options: unknown, bundle: Record<string, FakeEntry>) => void;
  };
  hook.handler.call({ emitFile: (asset) => { emitted.push(asset); return "ref"; } }, {}, bundle);

  return { define, emitted, bundle, order: hook.order };
}

const BUILD: ConfigEnv = { command: "build", mode: "production" };

const appCode = (bundle: Record<string, FakeEntry>) => (bundle["assets/index-AbC123.js"] as { code: string }).code;
const versionFile = (emitted: EmittedAsset[]) => String(emitted.find((a) => a.fileName === VERSION_FILE_NAME)?.source);
const filesOf = (bundle: Record<string, FakeEntry>): BuiltFile[] =>
  Object.values(bundle).map((e) => ({ fileName: e.fileName, content: e.type === "chunk" ? e.code : e.source }));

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

// REL2: the build id is a hash of the built files, so it changes when the frontend does and only then.
describe("computeBuildId", () => {
  it("is the same for the same files, whatever order they are listed in", () => {
    const files = filesOf(fakeBundle());
    const id = computeBuildId(files);

    expect(computeBuildId(filesOf(fakeBundle()))).toBe(id);
    expect(computeBuildId(files.slice().reverse())).toBe(id);
    expect(id).toMatch(new RegExp(`^[0-9a-f]{${BUILD_ID_LENGTH}}$`));
    expect(isBuildId(id)).toBe(true);
  });

  it("changes when one asset's content changes, a binary one included", () => {
    const id = computeBuildId(filesOf(fakeBundle()));

    const css = fakeBundle();
    css["assets/index-Q1.css"] = { type: "asset", fileName: "assets/index-Q1.css", source: "body{margin:1px}" };
    const png = fakeBundle();
    png["assets/logo-L0.png"] = { type: "asset", fileName: "assets/logo-L0.png", source: new Uint8Array([137, 80, 78, 72]) };

    expect(computeBuildId(filesOf(css))).not.toBe(id);
    expect(computeBuildId(filesOf(png))).not.toBe(id);
    expect(computeBuildId(filesOf(fakeBundle("console.info('app v2')")))).not.toBe(id);
  });

  it("changes when a file is renamed, added or removed", () => {
    const files = filesOf(fakeBundle());
    const id = computeBuildId(files);

    expect(computeBuildId(files.map((f) => f.fileName === "assets/vendor-Zz9.js" ? { ...f, fileName: "assets/vendor-Yy8.js" } : f))).not.toBe(id);
    expect(computeBuildId([...files, { fileName: "assets/extra-1.js", content: "" }])).not.toBe(id);
    expect(computeBuildId(files.slice(1))).not.toBe(id);
  });

  it("leaves version.json out, so the file it is written into does not change it", () => {
    const files = filesOf(fakeBundle());
    expect(computeBuildId([...files, { fileName: VERSION_FILE_NAME, content: '{"commit":"x"}' }])).toBe(computeBuildId(files));
  });

  it("does not let two files run together: moving bytes from one file's end to the next file's start is another build", () => {
    expect(computeBuildId([{ fileName: "a.js", content: "xy" }, { fileName: "b.js", content: "z" }]))
      .not.toBe(computeBuildId([{ fileName: "a.js", content: "x" }, { fileName: "b.js", content: "yz" }]));
  });
});

describe("appVersionPlugin", () => {
  it("builds with stand-ins, then writes the same commit and build id to the bundle and to version.json", () => {
    const before = filesOf(fakeBundle());
    const { define, emitted, bundle, order } = runPlugin(appVersionPlugin(SHA), BUILD);

    // The bundle is built with stand-ins, so neither its files nor their content-hashed names depend on the commit.
    expect(define.__APP_COMMIT__).toBe(JSON.stringify(COMMIT_PLACEHOLDER));
    expect(define.__APP_BUILD__).toBe(JSON.stringify(BUILD_PLACEHOLDER));
    // It runs after the other plugins have added their files (index.html), so the id covers them.
    expect(order).toBe("post");

    const build = computeBuildId(before);
    expect(emitted).toEqual([{ type: "asset", fileName: "version.json", source: `{"commit":"${SHA}","build":"${build}"}\n` }]);
    // The stand-ins are swapped for the real values in the code, and nothing else changes.
    expect(appCode(bundle)).toBe(`console.info('app');const c="${SHA}",b="${build}";`);
    expect((bundle["assets/vendor-Zz9.js"] as { code: string }).code).toBe("export const v=1;");

    // Read back the way the app reads it: the file names the commit and the build id the bundle carries.
    expect(parseLiveVersion(versionFile(emitted))).toEqual({ commit: SHA, build });
    expect(parseLiveCommit(versionFile(emitted))).toBe(SHA);
  });

  it("same frontend, another commit (an API-only or docs-only deploy): the same build id", () => {
    const first = runPlugin(appVersionPlugin(SHA), BUILD);
    const second = runPlugin(appVersionPlugin(OTHER_SHA), BUILD);

    const a = parseLiveVersion(versionFile(first.emitted));
    const b = parseLiveVersion(versionFile(second.emitted));
    expect(a.commit).not.toBe(b.commit);
    expect(a.build).toBe(b.build);
  });

  it("a changed asset: a new build id", () => {
    const first = runPlugin(appVersionPlugin(SHA), BUILD);
    const changed = fakeBundle();
    changed["assets/index-Q1.css"] = { type: "asset", fileName: "assets/index-Q1.css", source: "body{margin:2px}" };
    const second = runPlugin(appVersionPlugin(SHA), BUILD, changed);

    expect(parseLiveVersion(versionFile(second.emitted)).build).not.toBe(parseLiveVersion(versionFile(first.emitted)).build);
  });

  it("without a commit id: empty constants, no file and an untouched bundle, so the app's check is switched off", () => {
    const { define, emitted, bundle } = runPlugin(appVersionPlugin(undefined), BUILD);

    expect(define.__APP_COMMIT__).toBe('""');
    expect(define.__APP_BUILD__).toBe('""');
    expect(emitted).toEqual([]);
    expect(appCode(bundle)).toContain(COMMIT_PLACEHOLDER);
  });

  it("on the dev server: empty constants and no file, whatever the environment says", () => {
    const { define, emitted } = runPlugin(appVersionPlugin(SHA), { command: "serve", mode: "development" });

    expect(define.__APP_COMMIT__).toBe('""');
    expect(define.__APP_BUILD__).toBe('""');
    expect(emitted).toEqual([]);
  });

  it("names the file version.json, at the root of the build output", () => {
    expect(VERSION_FILE_NAME).toBe("version.json");
    expect(versionFileBody(SHA, "0123456789abcdef")).toBe(`{"commit":"${SHA}","build":"0123456789abcdef"}\n`);
  });

  it("the stand-ins are lower case, so a lower-casing step can't leave one the swap misses", () => {
    expect(BUILD_PLACEHOLDER).toBe(BUILD_PLACEHOLDER.toLowerCase());
    expect(COMMIT_PLACEHOLDER).toBe(COMMIT_PLACEHOLDER.toLowerCase());
  });
});
