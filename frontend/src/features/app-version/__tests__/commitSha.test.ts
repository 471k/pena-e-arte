import { describe, it, expect } from "vitest";
import { isBuildId, isCommitSha, isDifferentBuildLive, isNewVersionLive, parseLiveCommit, parseLiveVersion } from "../commitSha";

const SHA_A = "82031d19c0ffee0123456789abcdef0123456789";
const SHA_B = "9748d5ac00000000111111112222222233333333";

describe("isCommitSha", () => {
  it("accepts a full and a short git commit id", () => {
    expect(isCommitSha(SHA_A)).toBe(true);
    expect(isCommitSha("82031d1")).toBe(true);
  });

  it("refuses everything that is not a commit id", () => {
    for (const value of ["", "dev", "latest", "82031d", "82031d19 ", "zz031d19", "<!doctype html>", null, undefined, 12345678, {}]) {
      expect(isCommitSha(value), String(value)).toBe(false);
    }
  });
});

describe("parseLiveCommit", () => {
  it("reads the commit from a version file", () => {
    expect(parseLiveCommit(`{"commit":"${SHA_A}"}\n`)).toBe(SHA_A);
    expect(parseLiveCommit(`{ "commit": "${SHA_A}" }`)).toBe(SHA_A);
  });

  it("lower-cases it, so a differently cased id is not a different version", () => {
    expect(parseLiveCommit(`{"commit":"${SHA_A.toUpperCase()}"}`)).toBe(SHA_A);
  });

  it("answers null (unknown) for the app shell, which a dev server or a misrouted proxy sends with 200", () => {
    expect(parseLiveCommit('<!doctype html><html><body><div id="root"></div></body></html>')).toBeNull();
  });

  it("answers null (unknown) for anything else that is not a version file", () => {
    for (const body of ["", "   ", "not json", "null", "[]", '"abc1234"', "{}", '{"commit":null}', '{"commit":42}', '{"commit":""}', '{"commit":"dev"}', '{"sha":"82031d19"}']) {
      expect(parseLiveCommit(body), body).toBeNull();
    }
  });
});

describe("isDifferentBuildLive", () => {
  it("is false when the server names the commit this bundle was built from", () => {
    expect(isDifferentBuildLive(SHA_A, SHA_A)).toBe(false);
    expect(isDifferentBuildLive(SHA_A, SHA_A.toUpperCase())).toBe(false);
  });

  it("is true when the server names another commit", () => {
    expect(isDifferentBuildLive(SHA_A, SHA_B)).toBe(true);
  });

  it("is false when this bundle has no commit (local dev, tests): nothing to compare", () => {
    expect(isDifferentBuildLive("", SHA_B)).toBe(false);
  });

  it("is false when the live commit is unknown: unknown is never 'different'", () => {
    expect(isDifferentBuildLive(SHA_A, null)).toBe(false);
  });
});

// REL2 (9 Dec 2026): the build id, a hash of the built frontend files, is what a tab compares.
const BUILD_A = "0123456789abcdef";
const BUILD_B = "fedcba9876543210";

describe("isBuildId", () => {
  it("accepts the plugin's 16 hex characters, any case", () => {
    expect(isBuildId(BUILD_A)).toBe(true);
    expect(isBuildId(BUILD_A.toUpperCase())).toBe(true);
  });

  it("refuses everything else", () => {
    for (const value of ["", "dev", "0123456", "0123456789abcdeg", "<html>", "__tattooos_app_build_id__", null, undefined, 1234567890, {}]) {
      expect(isBuildId(value), String(value)).toBe(false);
    }
  });
});

describe("parseLiveVersion", () => {
  it("reads the commit and the build id, lower-cased", () => {
    expect(parseLiveVersion(`{"commit":"${SHA_A}","build":"${BUILD_A.toUpperCase()}"}\n`)).toEqual({ commit: SHA_A, build: BUILD_A });
  });

  it("a version file from before REL2 has a commit and no build id", () => {
    expect(parseLiveVersion(`{"commit":"${SHA_A}"}`)).toEqual({ commit: SHA_A, build: null });
  });

  it("a build field that is not a build id counts as none", () => {
    expect(parseLiveVersion(`{"commit":"${SHA_A}","build":"latest"}`)).toEqual({ commit: SHA_A, build: null });
    expect(parseLiveVersion(`{"commit":"${SHA_A}","build":42}`)).toEqual({ commit: SHA_A, build: null });
  });

  it("not a version file, or a build id without a valid commit: both unknown", () => {
    for (const body of ["", "<!doctype html>", "{}", `{"build":"${BUILD_A}"}`, `{"commit":"dev","build":"${BUILD_A}"}`]) {
      expect(parseLiveVersion(body), body).toEqual({ commit: null, build: null });
    }
  });
});

describe("isNewVersionLive", () => {
  it("same build, different commit (an API-only or docs-only deploy): not new", () => {
    expect(isNewVersionLive({ commit: SHA_A, build: BUILD_A }, { commit: SHA_B, build: BUILD_A })).toBe(false);
    expect(isNewVersionLive({ commit: SHA_A, build: BUILD_A }, { commit: SHA_B, build: BUILD_A.toUpperCase() })).toBe(false);
  });

  it("different build: new, whatever the commits say", () => {
    expect(isNewVersionLive({ commit: SHA_A, build: BUILD_A }, { commit: SHA_B, build: BUILD_B })).toBe(true);
    expect(isNewVersionLive({ commit: SHA_A, build: BUILD_A }, { commit: SHA_A, build: BUILD_B })).toBe(true);
  });

  it("no build field on the live side: the commits decide", () => {
    expect(isNewVersionLive({ commit: SHA_A, build: BUILD_A }, { commit: SHA_B, build: null })).toBe(true);
    expect(isNewVersionLive({ commit: SHA_A, build: BUILD_A }, { commit: SHA_A, build: null })).toBe(false);
  });

  it("no build id in this bundle: the commits decide", () => {
    expect(isNewVersionLive({ commit: SHA_A, build: "" }, { commit: SHA_B, build: BUILD_A })).toBe(true);
    expect(isNewVersionLive({ commit: SHA_A, build: "" }, { commit: SHA_A, build: BUILD_A })).toBe(false);
  });

  it("nothing known: not new (local dev, tests, an unreadable answer)", () => {
    expect(isNewVersionLive({ commit: "", build: "" }, { commit: SHA_B, build: BUILD_B })).toBe(false);
    expect(isNewVersionLive({ commit: SHA_A, build: BUILD_A }, { commit: null, build: null })).toBe(false);
  });
});
