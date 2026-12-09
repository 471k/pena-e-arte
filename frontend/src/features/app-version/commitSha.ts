// The commit id a build is made from, and how the app reads the one that is live (REL1, 8 Dec 2026). REL2 (9 Dec):
// the build id too, a hash of the built frontend files, which is what a tab now compares.
// No imports on purpose: the Vite plugin (scripts/app-version-plugin.ts, Node) and the app both use this file,
// so the build and the browser agree on what a commit id looks like.

/** A git commit id: 7 to 64 hex characters (a full SHA-1 is 40, a SHA-256 object id is 64). */
const COMMIT_SHA = /^[0-9a-f]{7,64}$/i;

export function isCommitSha(value: unknown): value is string {
  return typeof value === "string" && COMMIT_SHA.test(value);
}

/**
 * The commit in a `/version.json` answer (`{ "commit": "<sha>" }`), or `null` when the body is anything else:
 * an HTML page (a dev server or a proxy answering with the app shell), broken JSON, an empty file, a JSON
 * value with no commit id in it. `null` means "unknown" and must never be treated as "a different version".
 */
export function parseLiveCommit(body: string): string | null {
  let parsed: unknown;
  try {
    parsed = JSON.parse(body);
  } catch {
    return null;
  }
  if (typeof parsed !== "object" || parsed === null) return null;
  const commit: unknown = (parsed as { commit?: unknown }).commit;
  return isCommitSha(commit) ? commit.toLowerCase() : null;
}

/** A build id: 8 to 64 hex characters (scripts/app-version-plugin.ts writes 16). */
const BUILD_ID = /^[0-9a-f]{8,64}$/i;

export function isBuildId(value: unknown): value is string {
  return typeof value === "string" && BUILD_ID.test(value);
}

/** What a `/version.json` answer names. `null` fields mean "unknown". */
export interface LiveVersionFile {
  commit: string | null;
  build: string | null;
}

/**
 * The commit and the build id in a `/version.json` answer (`{ "commit": "<sha>", "build": "<id>" }`, REL2).
 * Not a version file (see parseLiveCommit): both null. A version file from before REL2 has no build id: commit
 * only. A build id without a valid commit is not trusted either: the file is then not one this app wrote.
 */
export function parseLiveVersion(body: string): LiveVersionFile {
  const commit = parseLiveCommit(body);
  if (commit === null) return { commit: null, build: null };
  const build: unknown = (JSON.parse(body) as { build?: unknown }).build;
  return { commit, build: isBuildId(build) ? build.toLowerCase() : null };
}

/**
 * Whether the live version is another one than this tab's (REL2). When both sides carry a build id, the build ids
 * decide: a deploy that left the frontend files as they were (an API-only or docs-only change) has the same build
 * id under a new commit, so no reload is asked for. When either side has none (a version file from before REL2,
 * during one deploy's overlap or after a rollback), the commits decide, as before. Unknown is never "different".
 */
export function isNewVersionLive(
  own: { commit: string; build: string },
  live: { commit: string | null; build: string | null },
): boolean {
  if (isBuildId(own.build) && isBuildId(live.build)) return own.build.toLowerCase() !== live.build.toLowerCase();
  return isDifferentBuildLive(own.commit, live.commit);
}

/**
 * True only when both ids are known and differ. No id baked into this build (local dev, tests, an image built
 * without the build arg) or no id read from the server means there is nothing to compare, so no prompt.
 */
export function isDifferentBuildLive(buildCommit: string, liveCommit: string | null): boolean {
  if (!isCommitSha(buildCommit) || !isCommitSha(liveCommit)) return false;
  return buildCommit.toLowerCase() !== liveCommit.toLowerCase();
}
