/**
 * OLD-BUILD-FILES (21 Dec 2026). Build step (frontend/Dockerfile): adds the previous builds' `assets/` files to this
 * build's `dist/assets/`, so a tab opened before a deploy still finds the page code it asks for after it. Pages load on
 * demand (PAGES-ON-DEMAND), and a deploy used to replace every hashed file: such a tab got a 404 and reloaded.
 *
 * - The previous image (cd.yml: the image that is live now, `find-previous-image.sh`, as the Dockerfile's `previous`
 *   build context) is mounted at `<previousRoot>` = its `/usr/share/nginx`: `html/assets/` and `asset-history.json`.
 *   Without one (docker compose, a local build, ci.yml), `<previousRoot>` is empty and the result is this build's files
 *   with a one-entry history.
 * - The history lists, per build, its commit and its own `assets/` names, newest last. Only the last three builds'
 *   files are kept (this one and two before).
 * - The same commit built again (a CD re-run, with the first build already live) is one build, not two: its two file
 *   lists are joined. A changed build argument or base image can give the second build other names, and open tabs have
 *   the first build's.
 * - A build with exactly the file names of an earlier one (a deploy that changed only the API, or a revert) takes that
 *   build's place instead of one of the three: nothing is lost, the files are its own, and the older builds stay longer.
 * - A file already in `dist/assets/` is never overwritten: names carry a content hash, so the same name is the same
 *   bytes, and this build's copy wins.
 * - Nothing here fails the build: a missing or unreadable history, or a listed file that isn't in the previous image,
 *   is reported and skipped. The reload after a failed page load stays as the fallback.
 *
 * Run: `node scripts/merge-previous-assets.ts <distDir> <previousRoot> <historyOut> [commit]` (Node 22.6+ runs .ts).
 */
import { copyFileSync, existsSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";

/** This build and the two before it. */
export const KEEP_BUILDS = 3;

export interface HistoryEntry {
  commit: string;
  builtAt: string;
  files: string[];
}

export interface MergeResult {
  history: HistoryEntry[];
  /** Old files copied into `dist/assets/`, sorted. */
  carried: string[];
  /** The previous build's commit, or null when there was no previous build. */
  parent: string | null;
  /** The newest earlier build with the same page files, whose place this one took, or null. */
  sameFilesAs: string | null;
}

export interface MergeOptions {
  distDir: string;
  previousRoot: string;
  commit: string;
  builtAt: string;
  log: (message: string) => void;
}

/** A plain file name as Vite writes them: no folder, no "..". A history file is data; it never names a path. */
const SAFE_NAME = /^[A-Za-z0-9][A-Za-z0-9._@~-]*$/;

function filesIn(dir: string): string[] {
  if (!existsSync(dir)) return [];
  return readdirSync(dir, { withFileTypes: true })
    .filter((entry) => entry.isFile())
    .map((entry) => entry.name)
    .sort();
}

function isEntry(value: unknown): value is HistoryEntry {
  if (typeof value !== "object" || value === null) return false;
  const entry = value as Record<string, unknown>;
  return typeof entry.commit === "string"
    && typeof entry.builtAt === "string"
    && Array.isArray(entry.files)
    && entry.files.every((name) => typeof name === "string");
}

/** The previous image's history: empty, with a message, when it is missing or can't be read. */
export function readHistory(path: string, log: (message: string) => void): HistoryEntry[] {
  if (!existsSync(path)) return [];
  try {
    const parsed: unknown = JSON.parse(readFileSync(path, "utf8"));
    if (!Array.isArray(parsed) || !parsed.every(isEntry)) {
      log(`merge-previous-assets: ${path} is not a build history; treated as empty.`);
      return [];
    }
    return parsed;
  } catch {
    log(`merge-previous-assets: ${path} can't be read; treated as empty.`);
    return [];
  }
}

const sameFiles = (a: readonly string[], b: readonly string[]): boolean =>
  a.length === b.length && new Set([...a, ...b]).size === a.length;

export function mergePreviousAssets({ distDir, previousRoot, commit, builtAt, log }: MergeOptions): MergeResult {
  const assetsDir = join(distDir, "assets");
  const previousAssetsDir = join(previousRoot, "html", "assets");
  const own = filesIn(assetsDir);
  const previousFiles = filesIn(previousAssetsDir);

  let previous = readHistory(join(previousRoot, "asset-history.json"), log);
  if (previous.length === 0 && previousFiles.length > 0) {
    // An image from before this step (the first deploy with it) has files and no history: they are one build.
    log("merge-previous-assets: the previous image has no build history; its assets/ counts as one build.");
    previous = [{ commit: "unknown", builtAt: "", files: previousFiles }];
  }

  const sameBuild = new Set(previous.filter((entry) => entry.commit === commit).flatMap((entry) => entry.files));
  const others = previous.filter((entry) => entry.commit !== commit);
  const sameFilesAs = others.findLast((entry) => sameFiles(entry.files, own))?.commit ?? null;
  const older = others.filter((entry) => !sameFiles(entry.files, own)).slice(1 - KEEP_BUILDS);
  const have = new Set(own);
  const wanted = [...new Set([...older.flatMap((entry) => entry.files), ...sameBuild])].sort();
  const available = new Set(previousFiles);
  const carried: string[] = [];
  for (const name of wanted) {
    if (have.has(name)) continue;
    if (!SAFE_NAME.test(name)) {
      log(`merge-previous-assets: "${name}" is not a plain file name; skipped.`);
      continue;
    }
    if (!available.has(name)) {
      log(`merge-previous-assets: ${name} is in the history but not in the previous image; skipped.`);
      continue;
    }
    copyFileSync(join(previousAssetsDir, name), join(assetsDir, name));
    have.add(name);
    carried.push(name);
  }

  const files = [...new Set([...own, ...carried.filter((name) => sameBuild.has(name))])].sort();
  const history: HistoryEntry[] = [...older, { commit, builtAt, files }];
  return { history, carried, parent: previous.length > 0 ? previous[previous.length - 1].commit : null, sameFilesAs };
}

/** The line the build log shows: what was carried, from where. */
export function summary(result: MergeResult): string {
  if (result.parent === null) return "No previous build files: building without old files.";
  const reused = result.sameFilesAs === null ? "" : ` Same page files as ${result.sameFilesAs.slice(0, 8)}: that build's place is reused.`;
  const builds = result.history.slice(0, -1).map((entry) => entry.commit.slice(0, 8)).join(", ")
    || (reused ? "none older" : "this one, built again");
  return `Carried ${result.carried.length} old files from ${result.parent.slice(0, 8)} (builds: ${builds}).${reused}`;
}

function main(argv: string[]): void {
  const [distArg, previousArg, historyOut, commitArg] = argv;
  if (!distArg || !previousArg || !historyOut) {
    console.error("usage: node scripts/merge-previous-assets.ts <distDir> <previousRoot> <historyOut> [commit]");
    process.exit(2);
  }
  const result: MergeResult = mergePreviousAssets({
    distDir: resolve(distArg),
    previousRoot: resolve(previousArg),
    commit: commitArg || "local",
    builtAt: new Date().toISOString(),
    log: (message) => console.warn(message),
  });
  writeFileSync(historyOut, `${JSON.stringify(result.history, null, 2)}\n`);
  console.warn(summary(result));
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) main(process.argv.slice(2));
