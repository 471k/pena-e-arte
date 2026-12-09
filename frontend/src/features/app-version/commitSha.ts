// The commit id a build is made from, and how the app reads the one that is live (REL1, 8 Dec 2026).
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

/**
 * True only when both ids are known and differ. No id baked into this build (local dev, tests, an image built
 * without the build arg) or no id read from the server means there is nothing to compare, so no prompt.
 */
export function isDifferentBuildLive(buildCommit: string, liveCommit: string | null): boolean {
  if (!isCommitSha(buildCommit) || !isCommitSha(liveCommit)) return false;
  return buildCommit.toLowerCase() !== liveCommit.toLowerCase();
}
