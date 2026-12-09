import { describe, it, expect } from "vitest";
import { readFileSync } from "node:fs";

// The new-version check fails SILENTLY when its delivery is wrong: no file, a cached file or a build without
// the commit id all look like "nothing to do", on every tab, for ever. These pin the pieces outside the app
// that it depends on. Paths are relative to frontend/, where vitest runs (locally and in CI).
// CI's "Smoke-test the frontend image's nginx" step checks the same things on the real image.

const nginx = readFileSync("nginx.conf.template", "utf8");
const serviceWorker = readFileSync("public/sw.js", "utf8");
const dockerfile = readFileSync("Dockerfile", "utf8");
const cd = readFileSync("../.github/workflows/cd.yml", "utf8");
const ci = readFileSync("../.github/workflows/ci.yml", "utf8");

/** The body of `location = /version.json { ... }`. */
function versionLocation(): string {
  const match = /location\s*=\s*\/version\.json\s*\{([^}]*)\}/.exec(nginx);
  expect(match, "nginx.conf.template must have an exact-match location for /version.json").not.toBeNull();
  return match![1];
}

describe("nginx serves /version.json", () => {
  it("with Cache-Control: no-store, on every answer", () => {
    expect(versionLocation()).toMatch(/add_header\s+Cache-Control\s+"no-store"\s+always;/);
  });

  it("as a file or a 404, never through the SPA fallback to index.html", () => {
    const body = versionLocation();
    expect(body).toMatch(/try_files\s+\$uri\s+=404;/);
    expect(body).not.toContain("index.html");
  });

  it("and keeps index.html revalidated on every load, so a reload gets the new bundle", () => {
    const spa = /location\s+\/\s*\{([^}]*)\}/.exec(nginx);
    expect(spa).not.toBeNull();
    expect(spa![1]).toMatch(/add_header\s+Cache-Control\s+"no-cache"\s+always;/);
  });
});

describe("the service worker", () => {
  it("leaves /version.json to the network (its cache-first branch would pin the first answer for ever)", () => {
    const bypass = serviceWorker.indexOf('url.pathname === "/version.json"');
    const cacheFirst = serviceWorker.indexOf("caches.match(event.request).then");
    expect(bypass).toBeGreaterThan(-1);
    expect(cacheFirst).toBeGreaterThan(-1);
    // The early return has to come before the branch that answers from the cache.
    expect(bypass).toBeLessThan(cacheFirst);
    expect(serviceWorker.slice(bypass, bypass + 80)).toMatch(/\{\s*return;\s*\}/);
  });
});

describe("the images are built with the commit id", () => {
  it("the Dockerfile takes APP_COMMIT_SHA before the build step", () => {
    const arg = dockerfile.indexOf("ARG APP_COMMIT_SHA");
    const build = dockerfile.indexOf("RUN pnpm build");
    expect(arg).toBeGreaterThan(-1);
    expect(build).toBeGreaterThan(arg);
  });

  it("cd.yml passes it to every frontend image it builds (production and staging)", () => {
    const frontendBuilds = cd.match(/file:\s*frontend\/Dockerfile/g) ?? [];
    const withCommit = cd.match(/^\s+APP_COMMIT_SHA=\$\{\{.+\}\}\s*$/gm) ?? [];
    expect(frontendBuilds).toHaveLength(2);
    expect(withCommit).toHaveLength(frontendBuilds.length);
    // Each is the commit the image is tagged with.
    expect(cd).toContain("APP_COMMIT_SHA=${{ github.event.workflow_run.head_sha }}");
    expect(cd).toContain("APP_COMMIT_SHA=${{ env.SHA }}");
  });

  it("ci.yml builds its image with one and checks the file, its header and the bundle", () => {
    expect(ci).toContain("APP_COMMIT_SHA=${{ github.sha }}");
    expect(ci).toContain(`has_header /version.json '^cache-control: no-store'`);
    expect(ci).toContain("the bundle must carry the same commit as /version.json");
  });

  it("ci.yml also checks the build id (REL2): in the file, in the bundle, and no stand-in left over", () => {
    expect(ci).toContain("a 16-hex build id");
    expect(ci).toContain("the bundle must carry the same build id as /version.json");
    expect(ci).toContain("a build-time stand-in was left in the bundle");
    // The stand-in prefix the smoke test looks for is the plugin's.
    expect(ci).toContain("grep -rlF -- '__tattooos_app_'");
  });
});
