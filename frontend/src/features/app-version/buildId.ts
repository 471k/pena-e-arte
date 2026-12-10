// Replaced at build time by scripts/app-version-plugin.ts (Vite `define`, then the stand-in swapped in the written
// files) with this bundle's build id, a hash of the built frontend files (REL2), or "" when there is none: local
// dev, tests, an image built without the APP_COMMIT_SHA build arg.
declare const __APP_BUILD__: string | undefined;

/**
 * The build id of this running bundle; "" means unknown, and the tab then compares commits instead.
 * A function, not a constant, so tests can stand in for a deployed build with `vi.mock`. Its own module, apart
 * from buildCommit.ts, so a test that mocks only the commit keeps working (its build id is then "").
 */
export function buildId(): string {
  return typeof __APP_BUILD__ === "string" ? __APP_BUILD__ : "";
}
