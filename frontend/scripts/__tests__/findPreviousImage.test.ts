import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { execFileSync, spawnSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";

// OLD-BUILD-FILES-CHAIN (22 Dec 2026): the script cd.yml's two frontend build jobs run to find the previous image. It
// runs here for real, in a real git history, with a fake `curl` (the site's /version.json) and a fake `docker` (which
// tags exist in the registry).

const SCRIPT = resolve(__dirname, "../find-previous-image.sh");
const WORKFLOW = resolve(__dirname, "../../../.github/workflows/cd.yml");
const IMAGE = "ghcr.io/471k/tattooos-frontend";
const URL = "https://app.example.test/version.json";
const UNKNOWN = "f".repeat(40);
// On Windows a plain "bash" can be WSL's; Git for Windows' own is the one that knows these paths.
const GIT_BASH = "C:\\Program Files\\Git\\bin\\bash.exe";
const BASH = process.platform === "win32" && existsSync(GIT_BASH) ? GIT_BASH : "bash";
const posix = (path: string): string => path.replace(/^([A-Za-z]):/, (_, drive: string) => `/${drive.toLowerCase()}`).replace(/\\/g, "/");

let root: string;
let repo: string;
/** The first-parent history, oldest first: 30 commits. The last is the one being built. */
let commits: string[];
/** A second parent of `commits[28]`: on a merged branch, so never an image of ours. */
let side: string;

function git(...args: string[]): string {
  return execFileSync("git", ["-C", repo, "-c", "user.name=t", "-c", "user.email=t@example.test", ...args], { encoding: "utf8" }).trim();
}

beforeAll(() => {
  root = mkdtempSync(join(tmpdir(), "previous-image-"));
  repo = join(root, "repo");
  mkdirSync(repo);
  execFileSync("git", ["init", "-q", repo]);
  // Plumbing only: no hooks, no signing, one process per commit.
  const tree = git("write-tree");
  commits = [git("commit-tree", tree, "-m", "0")];
  for (let i = 1; i < 30; i++) {
    const parents = ["-p", commits[i - 1]];
    if (i === 28) {
      side = git("commit-tree", tree, "-p", commits[20], "-m", "side");
      parents.push("-p", side);
    }
    commits.push(git("commit-tree", tree, ...parents, "-m", String(i)));
  }

  const bin = join(root, "bin");
  mkdirSync(bin);
  writeFileSync(join(bin, "curl"), '#!/bin/sh\necho "$@" >> "$FAKE_DIR/curl.log"\n[ "$FAKE_CURL_EXIT" = 0 ] || exit "$FAKE_CURL_EXIT"\ncat "$FAKE_DIR/body"\n', { mode: 0o755 });
  writeFileSync(join(bin, "docker"), '#!/bin/sh\necho "$@" >> "$FAKE_DIR/docker.log"\n[ "$1 $2 $3" = "buildx imagetools inspect" ] || exit 9\ngrep -qxF -- "$4" "$FAKE_DIR/tags"\n', { mode: 0o755 });
}, 60_000);
afterAll(() => rmSync(root, { recursive: true, force: true }));

interface Run {
  /** What the site answers; a number is curl's exit code instead. */
  site: string | number;
  /** The commits (with their prefix, for staging) that have an image. */
  tags: string[];
  prefix?: string;
  build?: string;
}

function run({ site, tags, prefix = "", build = commits[29] }: Run) {
  for (const name of ["curl.log", "docker.log", "output", "summary"]) writeFileSync(join(root, name), "");
  writeFileSync(join(root, "body"), typeof site === "string" ? site : "");
  writeFileSync(join(root, "tags"), tags.map((tag) => `${IMAGE}:${tag}\n`).join(""));
  const result = spawnSync(BASH, ["-c", 'PATH="$FAKE_DIR/bin:$PATH" bash "$SCRIPT"'], {
    cwd: repo,
    encoding: "utf8",
    env: {
      ...process.env,
      SCRIPT: posix(SCRIPT), FAKE_DIR: posix(root), FAKE_CURL_EXIT: typeof site === "number" ? String(site) : "0",
      VERSION_URL: URL, TAG_PREFIX: prefix, BUILD_SHA: build,
      GITHUB_OUTPUT: posix(join(root, "output")), GITHUB_STEP_SUMMARY: posix(join(root, "summary")),
    },
  });
  const read = (name: string): string => readFileSync(join(root, name), "utf8");
  return { code: result.status, log: result.stdout, output: read("output"), summary: read("summary"), curl: read("curl.log"), docker: read("docker.log") };
}

const version = (commit: string): string => `{"commit":"${commit}","build":"058d16b5cc7c8b12"}\n`;
const outputs = (tag: string, source: string): string => `context=previous=docker-image://${IMAGE}:${tag}\nsource=${source}\n`;

describe("find-previous-image.sh", () => {
  it("takes the live build, even when newer builds that never went live have images", () => {
    const live = commits[20];
    const r = run({ site: version(live), tags: [live, commits[28], commits[27]] });
    expect(r.code).toBe(0);
    expect(r.output).toBe(outputs(live, `live ${live.slice(0, 8)}`));
    expect(r.summary).toBe("");
    expect(r.curl).toBe(`-fsS --max-time 10 --retry 2 ${URL}\n`);
  });

  it("staging looks for staging's own tag only", () => {
    const live = commits[28];
    const r = run({ site: version(live), tags: [live, `staging-${live}`], prefix: "staging-" });
    expect(r.output).toBe(outputs(`staging-${live}`, `live ${live.slice(0, 8)}`));

    const onlyProduction = run({ site: version(live), tags: [live], prefix: "staging-" });
    expect(onlyProduction.output).not.toContain("context=");
  });

  it("the same commit built again: its own live image", () => {
    const r = run({ site: version(commits[29]), tags: [commits[29], commits[28]] });
    expect(r.output).toBe(outputs(commits[29], `live ${commits[29].slice(0, 8)}, this same commit built again`));
  });

  it("the live build has no image: the newest first-parent ancestor that has one, past a red parent", () => {
    // commits[28] is the parent: main CI was red, so it has no image. The merged branch's commit is no build of ours.
    const r = run({ site: version(UNKNOWN), tags: [side, commits[26], commits[25]] });
    expect(r.output).toBe(outputs(commits[26], `ancestor 3 back (${commits[26].slice(0, 8)}); the live build ffffffff has no image`));
    expect(r.docker).not.toContain(side);
  });

  it.each([
    ["a time-out", 28, "can't be read"],
    ["an empty answer", "", "can't be read"],
    ["a page instead of JSON", "<!doctype html><html><head></head><body>commit</body></html>", "names no commit"],
    ["a short commit", '{"commit":"1234abcd"}', "names no commit"],
    ["a commit with something after it", `{"commit":"${"a".repeat(40)}:latest"}`, "names no commit"],
    ["an attempt to write another output", `{"commit":"$(touch pwned)\\ncontext=evil"}`, "names no commit"],
  ])("%s: falls back to an ancestor, and nothing of the answer gets through", (_, site, why) => {
    const r = run({ site, tags: [commits[28]] });
    expect(r.code).toBe(0);
    expect(r.output).toBe(outputs(commits[28], `ancestor 1 back (${commits[28].slice(0, 8)}); ${URL} ${why}`));
    expect(existsSync(join(repo, "pwned"))).toBe(false);
  });

  it("looks 20 commits back and no further", () => {
    expect(run({ site: 7, tags: [commits[9]] }).output).toContain(`source=ancestor 20 back (${commits[9].slice(0, 8)})`);
    const none = run({ site: 7, tags: [commits[8]] });
    expect(none.output).toBe("");
    expect(none.docker.trim().split("\n")).toHaveLength(20);
  });

  it("nothing anywhere, or a commit git doesn't know: no image, a warning, and the build goes on", () => {
    for (const build of [commits[29], UNKNOWN]) {
      const r = run({ site: 7, tags: [], build });
      expect(r.code).toBe(0);
      expect(r.output).toBe("");
      expect(r.log).toContain("::warning::No previous image (");
      expect(r.summary).toMatch(/^Previous image: none \(.*\)\. Building without old files\.\n$/m);
    }
  });
});

// The two jobs differ only in these lines, and a mix-up (staging reading production's site) would go unnoticed.
describe("cd.yml", () => {
  const workflow = readFileSync(WORKFLOW, "utf8").replace(/\r\n/g, "\n");
  const job = (name: string): string => {
    const start = workflow.indexOf(`\n  ${name}:\n`);
    const rest = workflow.slice(start + 1);
    const end = rest.slice(1).search(/\n {2}[a-z][a-z-]*:\n/);
    return end < 0 ? rest : rest.slice(0, end + 1);
  };

  it.each([
    ["build-and-push", "https://app.tattooos.co/version.json", '""'],
    ["build-and-push-frontend-staging", "https://staging.tattooos.co/version.json", '"staging-"'],
  ])("%s asks its own site, and can't be stopped by the answer", (name, url, prefix) => {
    const text = job(name);
    const step = text.slice(text.indexOf("- name: Find the previous frontend image"), text.indexOf("docker/build-push-action@v7", text.indexOf("- name: Find the previous frontend image")));
    expect(step).toContain("continue-on-error: true");
    expect(step).toContain(`VERSION_URL: ${url}\n`);
    expect(step).toContain(`TAG_PREFIX: ${prefix}\n`);
    expect(step).toContain("bash frontend/scripts/find-previous-image.sh ||");
    expect(text).toContain("fetch-depth: 21");
    expect(text).toContain("build-contexts: ${{ steps.previous.outputs.context }}");
  });
});
