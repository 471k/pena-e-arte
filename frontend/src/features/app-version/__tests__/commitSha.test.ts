import { describe, it, expect } from "vitest";
import { isCommitSha, isDifferentBuildLive, parseLiveCommit } from "../commitSha";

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
