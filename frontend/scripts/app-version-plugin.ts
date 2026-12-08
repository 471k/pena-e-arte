/**
 * Vite plugin: one commit id, written to two places from the same value (REL1, 8 Dec 2026).
 *
 *  - the bundle, as the constant `__APP_COMMIT__` (read by src/features/app-version/buildCommit.ts);
 *  - `/version.json` in the build output, as `{"commit":"<sha>"}`.
 *
 * An open tab compares the two: when the file on the server names another commit than the one the tab's own
 * bundle was built from, a new version is live and the app shows its "TattooOS has been updated" bar.
 *
 * The id comes from the `APP_COMMIT_SHA` environment variable (frontend/Dockerfile's build arg, set by
 * .github/workflows/cd.yml). Without it the constant is "" and no file is written, and the app's check is then
 * switched off: that is local `vite build`, `docker compose`, the dev server and the tests. The dev server and
 * the tests are "" even when the variable happens to be set, because neither serves a version.json.
 *
 * No Node imports and no `process` here, so the vitest suite can import this file; vite.config.ts passes the
 * environment variable in.
 */
import type { Plugin } from "vite";
import { isCommitSha } from "../src/features/app-version/commitSha.ts";

export const VERSION_FILE_NAME = "version.json";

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

export function versionFileBody(commit: string): string {
  return `${JSON.stringify({ commit })}\n`;
}

export function appVersionPlugin(rawCommit: string | undefined): Plugin {
  let commit = "";
  return {
    name: "tattooos-app-version",
    config(_config, env) {
      commit = resolveBuildCommit(rawCommit, env.command, env.mode);
      return { define: { __APP_COMMIT__: JSON.stringify(commit) } };
    },
    generateBundle() {
      if (commit === "") return;
      this.emitFile({ type: "asset", fileName: VERSION_FILE_NAME, source: versionFileBody(commit) });
    },
  };
}
