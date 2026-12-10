/**
 * Vite plugin: the build's version, written to two places from the same values (REL1, 8 Dec 2026; REL2, 9 Dec).
 *
 *  - the bundle, as the constants `__APP_COMMIT__` and `__APP_BUILD__` (read by src/features/app-version/
 *    buildCommit.ts and buildId.ts);
 *  - `/version.json` in the build output, as `{"commit":"<sha>","build":"<build id>"}`.
 *
 * An open tab compares the two: when the file on the server names another build than the one the tab's own
 * bundle carries, a new version of the app is live and the app shows its "TattooOS has been updated" bar.
 *
 * REL2: the build id is a hash of the built frontend files, not the commit. A deploy that changes only the API or
 * the docs builds the same files, so the same build id, and open tabs are not asked to reload. The tab still
 * compares commits when either side has no build id (a version file from before REL2, during one deploy's
 * overlap or after a rollback).
 *
 * How the build id is made without the bundle depending on itself: the bundle is built with stand-ins for the
 * two constants (BUILD_PLACEHOLDER, COMMIT_PLACEHOLDER), so neither the files nor the names Vite content-hashes
 * them into depend on the commit. Once every file is written, the build id is the hash of all their names and
 * contents (version.json excluded), and the stand-ins are then replaced in the files' code. Same sources (and
 * the same VITE_* settings): same files, same build id. Any changed module: another build id. Files in public/
 * are copied outside the bundle and are not part of it: they are fetched directly and never need a tab reload.
 * No source maps are built; if they ever are, keep each stand-in as long as its value.
 *
 * The commit comes from the `APP_COMMIT_SHA` environment variable (frontend/Dockerfile's build arg, set by
 * .github/workflows/cd.yml). Without it both constants are "" and no file is written, and the app's check is then
 * switched off: that is local `vite build`, `docker compose`, the dev server and the tests. The dev server and the
 * tests are "" even when the variable happens to be set, because neither serves a version.json.
 *
 * No `process` here: vite.config.ts passes the environment variable in.
 */
import { createHash } from "node:crypto";
import type { Plugin } from "vite";
import { isCommitSha } from "../src/features/app-version/commitSha.ts";

export const VERSION_FILE_NAME = "version.json";

/** Hex characters of the build id: 64 bits of a SHA-256, plenty to tell builds apart. */
export const BUILD_ID_LENGTH = 16;

/** The stand-ins the bundle is built with, replaced in the written files once the build id is known. Lower case
 *  on purpose: the app lower-cases ids, and a minifier that folded such a call on a stand-in would otherwise leave a
 *  copy the replacement can't find. */
export const BUILD_PLACEHOLDER = "__tattooos_app_build_id__";
export const COMMIT_PLACEHOLDER = "__tattooos_app_commit_id__";

/** The commit this run bakes in: "" unless it is a real build with a commit id. A value that is set but is not
 *  a commit id fails the build, because a silently switched-off check would hide a broken pipeline. */
export function resolveBuildCommit(raw: string | undefined, command: "build" | "serve", mode: string): string {
  if (command !== "build" || mode === "test") return "";
  const value = (raw ?? "").trim();
  if (value === "") return "";
  if (!isCommitSha(value)) {
    throw new Error(`APP_COMMIT_SHA must be a git commit id (7 to 64 hex characters), got "${value}"`);
  }
  return value.toLowerCase();
}

export function versionFileBody(commit: string, build: string): string {
  return `${JSON.stringify({ commit, build })}\n`;
}

/** One written file, as the build id sees it. */
export interface BuiltFile {
  fileName: string;
  content: string | Uint8Array;
}

/**
 * The build id: a SHA-256 over every file's name and content, in file-name order (so the order Vite happens to
 * list them in does not matter), version.json excluded. Each name and content is length-prefixed, so no two
 * different sets of files can run together into the same bytes.
 */
export function computeBuildId(files: readonly BuiltFile[]): string {
  const hash = createHash("sha256");
  const utf8 = new TextEncoder();
  const sorted = files
    .filter((f) => f.fileName !== VERSION_FILE_NAME)
    .slice()
    .sort((a, b) => (a.fileName < b.fileName ? -1 : a.fileName > b.fileName ? 1 : 0));
  for (const file of sorted) {
    const name = utf8.encode(file.fileName);
    const content = typeof file.content === "string" ? utf8.encode(file.content) : file.content;
    hash.update(`${name.length}:`).update(name).update(`${content.length}:`).update(content);
  }
  return hash.digest("hex").slice(0, BUILD_ID_LENGTH);
}

/** The bundle as generateBundle receives it, reduced to what this plugin reads and writes. */
type BundleEntry =
  | { type: "chunk"; fileName: string; code: string }
  | { type: "asset"; fileName: string; source: string | Uint8Array };

export function appVersionPlugin(rawCommit: string | undefined): Plugin {
  let commit = "";
  return {
    name: "tattooos-app-version",
    config(_config, env) {
      commit = resolveBuildCommit(rawCommit, env.command, env.mode);
      const stamped = commit !== "";
      return {
        define: {
          __APP_COMMIT__: JSON.stringify(stamped ? COMMIT_PLACEHOLDER : ""),
          __APP_BUILD__: JSON.stringify(stamped ? BUILD_PLACEHOLDER : ""),
        },
      };
    },
    generateBundle: {
      // After every other plugin has added its files (index.html included), so the build id covers them all.
      order: "post",
      handler(_options, bundle) {
        if (commit === "") return;
        const entries = Object.values(bundle) as BundleEntry[];
        const build = computeBuildId(entries.map((e) => ({
          fileName: e.fileName,
          content: e.type === "chunk" ? e.code : e.source,
        })));
        for (const entry of entries) {
          if (entry.type !== "chunk") continue;
          if (!entry.code.includes(BUILD_PLACEHOLDER) && !entry.code.includes(COMMIT_PLACEHOLDER)) continue;
          entry.code = entry.code.split(BUILD_PLACEHOLDER).join(build).split(COMMIT_PLACEHOLDER).join(commit);
        }
        this.emitFile({ type: "asset", fileName: VERSION_FILE_NAME, source: versionFileBody(commit, build) });
      },
    },
  };
}
