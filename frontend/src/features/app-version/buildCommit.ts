// Replaced at build time by scripts/app-version-plugin.ts (Vite `define`) with the commit id this bundle was
// built from, or "" when there is none: local dev, tests, an image built without the APP_COMMIT_SHA build arg.
declare const __APP_COMMIT__: string | undefined;

/**
 * The commit this running bundle was built from; "" means unknown, which switches the new-version check off.
 * A function, not a constant, so tests can stand in for a deployed build with `vi.mock`.
 */
export function buildCommit(): string {
  return typeof __APP_COMMIT__ === "string" ? __APP_COMMIT__ : "";
}
