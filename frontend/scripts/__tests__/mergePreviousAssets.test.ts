import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { mergePreviousAssets, summary, type HistoryEntry, type MergeResult } from "../merge-previous-assets.ts";

// OLD-BUILD-FILES (21 Dec 2026): each frontend image keeps the last three builds' assets/ files. These tests build
// real folders: a fresh `dist/assets/` and the previous image's `/usr/share/nginx` (html/assets + asset-history.json).

let root: string;
let messages: string[];

beforeEach(() => {
  root = mkdtempSync(join(tmpdir(), "merge-assets-"));
  messages = [];
});
afterEach(() => rmSync(root, { recursive: true, force: true }));

function writeFiles(dir: string, files: Record<string, string>): void {
  mkdirSync(dir, { recursive: true });
  for (const [name, body] of Object.entries(files)) writeFileSync(join(dir, name), body);
}

/** A fresh build's dist, as `pnpm build` leaves it. */
function dist(name: string, files: Record<string, string>): string {
  const dir = join(root, name, "dist");
  writeFiles(join(dir, "assets"), files);
  return dir;
}

/** An image's /usr/share/nginx: its html/assets and, unless null, its history. */
function image(name: string, files: Record<string, string>, history: HistoryEntry[] | string | null): string {
  const dir = join(root, name, "nginx");
  writeFiles(join(dir, "html", "assets"), files);
  if (history !== null) {
    writeFileSync(join(dir, "asset-history.json"), typeof history === "string" ? history : JSON.stringify(history));
  }
  return dir;
}

function merge(distDir: string, previousRoot: string, commit: string): MergeResult {
  return mergePreviousAssets({ distDir, previousRoot, commit, builtAt: "2026-12-21T10:00:00.000Z", log: (m) => messages.push(m) });
}

const assets = (distDir: string): string[] => readdirSync(join(distDir, "assets")).sort();
const read = (distDir: string, name: string): string => readFileSync(join(distDir, "assets", name), "utf8");

/** Turns a merged dist into the next image, as the Dockerfile's runtime stage does. */
function asImage(name: string, distDir: string, history: HistoryEntry[]): string {
  const files = Object.fromEntries(assets(distDir).map((file) => [file, read(distDir, file)]));
  return image(name, files, history);
}

describe("merge-previous-assets", () => {
  it("no previous image: this build's files only, a one-entry history, and says so", () => {
    const d = dist("a", { "index-a1.js": "A", "Page-a2.js": "A2" });

    const result = merge(d, join(root, "empty"), "aaaaaaaa1111");

    expect(assets(d)).toEqual(["Page-a2.js", "index-a1.js"]);
    expect(result.history).toEqual([{ commit: "aaaaaaaa1111", builtAt: "2026-12-21T10:00:00.000Z", files: ["Page-a2.js", "index-a1.js"] }]);
    expect(result.carried).toEqual([]);
    expect(summary(result)).toBe("No previous build files: building without old files.");
  });

  it("previous files are added; a name both builds have keeps this build's bytes", () => {
    const previous = image("prev", { "index-a1.js": "A", "shared-s1.js": "OLD BYTES" }, [
      { commit: "aaaaaaaa1111", builtAt: "x", files: ["index-a1.js", "shared-s1.js"] },
    ]);
    const d = dist("b", { "index-b1.js": "B", "shared-s1.js": "NEW BYTES" });

    const result = merge(d, previous, "bbbbbbbb2222");

    expect(assets(d)).toEqual(["index-a1.js", "index-b1.js", "shared-s1.js"]);
    expect(read(d, "shared-s1.js")).toBe("NEW BYTES");
    expect(read(d, "index-a1.js")).toBe("A");
    expect(result.carried).toEqual(["index-a1.js"]);
    expect(result.history.map((e) => e.commit)).toEqual(["aaaaaaaa1111", "bbbbbbbb2222"]);
    expect(summary(result)).toBe("Carried 1 old files from aaaaaaaa (builds: aaaaaaaa).");
  });

  it("four builds in a row: the fourth keeps the last three builds' files, and the oldest's own go", () => {
    const a = dist("a", { "index-a.js": "A", "shared.js": "S" });
    const ra = merge(a, join(root, "none"), "a000000000");
    const b = dist("b", { "index-b.js": "B", "shared.js": "S" });
    const rb = merge(b, asImage("imgA", a, ra.history), "b000000000");
    const c = dist("c", { "index-c.js": "C", "shared.js": "S" });
    const rc = merge(c, asImage("imgB", b, rb.history), "c000000000");
    const d = dist("d", { "index-d.js": "D", "shared.js": "S" });

    const rd = merge(d, asImage("imgC", c, rc.history), "d000000000");

    expect(assets(b)).toEqual(["index-a.js", "index-b.js", "shared.js"]);
    expect(rb.history).toHaveLength(2);
    expect(assets(d)).toEqual(["index-b.js", "index-c.js", "index-d.js", "shared.js"]);
    expect(rd.history.map((e) => e.commit)).toEqual(["b000000000", "c000000000", "d000000000"]);
    expect(summary(rd)).toBe("Carried 2 old files from c0000000 (builds: b0000000, c0000000).");
  });

  // OLD-BUILD-FILES-CHAIN (22 Dec 2026): a CD re-run finds its own first build live. Other build arguments or a new base
  // image can give the second build other names; open tabs have the first build's.
  it("the same commit built again: both sets of names are kept, as one build, and three builds stay three", () => {
    const live = image("live", { "index-a.js": "A", "index-b.js": "B", "index-c1.js": "C1", "same.js": "S" }, [
      { commit: "a000000000", builtAt: "x", files: ["index-a.js"] },
      { commit: "b000000000", builtAt: "x", files: ["index-b.js"] },
      { commit: "c000000000", builtAt: "x", files: ["index-c1.js", "same.js"] },
    ]);
    const d = dist("c2", { "index-c2.js": "C2", "same.js": "S" });

    const result = merge(d, live, "c000000000");

    expect(assets(d)).toEqual(["index-a.js", "index-b.js", "index-c1.js", "index-c2.js", "same.js"]);
    expect(result.history.map((e) => e.commit)).toEqual(["a000000000", "b000000000", "c000000000"]);
    expect(result.history[2]).toEqual({
      commit: "c000000000", builtAt: "2026-12-21T10:00:00.000Z", files: ["index-c1.js", "index-c2.js", "same.js"],
    });
    expect(summary(result)).toBe("Carried 3 old files from c0000000 (builds: a0000000, b0000000).");

    // The next build still carries both sets.
    const next = dist("d", { "index-d.js": "D" });
    merge(next, asImage("imgC2", d, result.history), "d000000000");
    expect(assets(next)).toEqual(["index-b.js", "index-c1.js", "index-c2.js", "index-d.js", "same.js"]);
  });

  // OLD-BUILD-FILES-IDENTICAL (23 Dec 2026): five quick deploys on 22 Dec, most of them of the API only, used up the three
  // places and pushed out files that open pages still asked for.
  describe("a build with the page files of an earlier one takes that build's place", () => {
    const files = { a: { "index-a.js": "A", "same.js": "S" }, b: { "index-b.js": "B", "same.js": "S" }, c: { "index-c.js": "C", "same.js": "S" } };
    const entry = (commit: string, build: keyof typeof files): HistoryEntry => ({ commit, builtAt: "x", files: Object.keys(files[build]) });

    it("the newest one's: the two before it stay", () => {
      const live = image("live", { ...files.a, ...files.b, ...files.c }, [entry("a000000000", "a"), entry("b000000000", "b"), entry("c000000000", "c")]);
      const d = dist("d", files.c);

      const result = merge(d, live, "d000000000");

      expect(assets(d)).toEqual(["index-a.js", "index-b.js", "index-c.js", "same.js"]);
      expect(result.history.map((e) => e.commit)).toEqual(["a000000000", "b000000000", "d000000000"]);
      expect(result.parent).toBe("c000000000");
      expect(summary(result)).toBe("Carried 2 old files from c0000000 (builds: a0000000, b0000000). Same page files as c0000000: that build's place is reused.");
    });

    it("an older one's, after a revert (A, B, A): B's files stay, and A counts once", () => {
      const live = image("live", { ...files.a, ...files.b, ...files.c }, [entry("c000000000", "c"), entry("a000000000", "a"), entry("b000000000", "b")]);
      const d = dist("a2", files.a);

      const result = merge(d, live, "a200000000");

      expect(assets(d)).toEqual(["index-a.js", "index-b.js", "index-c.js", "same.js"]);
      expect(result.history.map((e) => e.commit)).toEqual(["c000000000", "b000000000", "a200000000"]);
      expect(summary(result)).toContain("Same page files as a0000000: that build's place is reused.");
    });

    it("one other name is another build: the oldest goes, as before", () => {
      const live = image("live", { ...files.a, ...files.b, ...files.c }, [entry("a000000000", "a"), entry("b000000000", "b"), entry("c000000000", "c")]);
      const d = dist("d", { "index-c.js": "C", "same2.js": "S2" });

      const result = merge(d, live, "d000000000");

      expect(assets(d)).toEqual(["index-b.js", "index-c.js", "same.js", "same2.js"]);
      expect(result.history.map((e) => e.commit)).toEqual(["b000000000", "c000000000", "d000000000"]);
      expect(result.sameFilesAs).toBeNull();
      expect(summary(result)).not.toContain("Same page files");
    });

    it("a file more or a file less is another build too", () => {
      const live = image("live", files.a, [entry("a000000000", "a")]);

      expect(merge(dist("more", { ...files.a, "extra.js": "E" }), live, "b000000000").history).toHaveLength(2);
      expect(merge(dist("less", { "same.js": "S" }), live, "b000000000").history).toHaveLength(2);
    });

    it("the same commit built again with other names keeps both sets, whatever the others hold", () => {
      const live = image("live", { ...files.a, ...files.b }, [entry("a000000000", "a"), entry("b000000000", "b")]);
      const d = dist("b2", { "index-b2.js": "B2" });

      const result = merge(d, live, "b000000000");

      expect(assets(d)).toEqual(["index-a.js", "index-b.js", "index-b2.js", "same.js"]);
      expect(result.history.map((e) => e.commit)).toEqual(["a000000000", "b000000000"]);
      expect(result.history[1].files).toEqual(["index-b.js", "index-b2.js", "same.js"]);
      expect(result.sameFilesAs).toBeNull();
    });

    it("a history that already holds three equal builds becomes one, and the next change keeps the last of it", () => {
      const live = image("live", files.a, [entry("a100000000", "a"), entry("a200000000", "a"), entry("a300000000", "a")]);
      const again = dist("a4", files.a);

      const result = merge(again, live, "a400000000");

      expect(assets(again)).toEqual(["index-a.js", "same.js"]);
      expect(result.history.map((e) => e.commit)).toEqual(["a400000000"]);
      expect(summary(result)).toBe("Carried 0 old files from a3000000 (builds: none older). Same page files as a3000000: that build's place is reused.");

      const next = dist("b", files.b);
      merge(next, asImage("imgA4", again, result.history), "b000000000");
      expect(assets(next)).toEqual(["index-a.js", "index-b.js", "same.js"]);
    });

    it("an empty history: nothing to take the place of", () => {
      const result = merge(dist("a", files.a), join(root, "empty"), "a000000000");

      expect(result.sameFilesAs).toBeNull();
      expect(result.history.map((e) => e.commit)).toEqual(["a000000000"]);
    });
  });

  it("the first build ever, built again: its own two sets, still one build", () => {
    const live = image("live", { "index-a1.js": "A1" }, [{ commit: "a000000000", builtAt: "x", files: ["index-a1.js", "gone.js"] }]);
    const d = dist("a2", { "index-a2.js": "A2" });

    const result = merge(d, live, "a000000000");

    // A listed file the image doesn't hold isn't listed again.
    expect(result.history).toEqual([{ commit: "a000000000", builtAt: "2026-12-21T10:00:00.000Z", files: ["index-a1.js", "index-a2.js"] }]);
    expect(summary(result)).toBe("Carried 1 old files from a0000000 (builds: this one, built again).");
  });

  it("a corrupt history is treated as empty, with a message: the previous image's files count as one build", () => {
    const previous = image("prev", { "index-a1.js": "A" }, "{ not json");
    const d = dist("b", { "index-b1.js": "B" });

    const result = merge(d, previous, "bbbbbbbb2222");

    expect(messages.some((m) => m.includes("can't be read; treated as empty"))).toBe(true);
    expect(assets(d)).toEqual(["index-a1.js", "index-b1.js"]);
    expect(result.history.map((e) => e.commit)).toEqual(["unknown", "bbbbbbbb2222"]);
  });

  it("a history of the wrong shape is treated as empty, with a message", () => {
    const previous = image("prev", { "index-a1.js": "A" }, JSON.stringify([{ commit: 1, files: "x" }]));
    const d = dist("b", { "index-b1.js": "B" });

    merge(d, previous, "bbbbbbbb2222");

    expect(messages.some((m) => m.includes("is not a build history; treated as empty"))).toBe(true);
    expect(assets(d)).toEqual(["index-a1.js", "index-b1.js"]);
  });

  it("an image from before this step (files, no history): its files are carried as one build", () => {
    const previous = image("prev", { "index-a1.js": "A", "Page-a2.js": "A2" }, null);
    const d = dist("b", { "index-b1.js": "B" });

    const result = merge(d, previous, "bbbbbbbb2222");

    expect(assets(d)).toEqual(["Page-a2.js", "index-a1.js", "index-b1.js"]);
    expect(result.history[0]).toEqual({ commit: "unknown", builtAt: "", files: ["Page-a2.js", "index-a1.js"] });
    expect(messages).toEqual(["merge-previous-assets: the previous image has no build history; its assets/ counts as one build."]);
  });

  it("a file in the history but not in the previous image is skipped, with a message", () => {
    const previous = image("prev", { "index-a1.js": "A" }, [
      { commit: "aaaaaaaa1111", builtAt: "x", files: ["index-a1.js", "gone-a9.js"] },
    ]);
    const d = dist("b", { "index-b1.js": "B" });

    const result = merge(d, previous, "bbbbbbbb2222");

    expect(assets(d)).toEqual(["index-a1.js", "index-b1.js"]);
    expect(result.carried).toEqual(["index-a1.js"]);
    expect(messages).toEqual(["merge-previous-assets: gone-a9.js is in the history but not in the previous image; skipped."]);
  });

  it("a history naming a path, not a file, copies nothing from outside the assets folder", () => {
    writeFiles(join(root, "prev", "nginx", "html"), { "index.html": "secret-ish" });
    const previous = image("prev", { "index-a1.js": "A" }, [
      { commit: "aaaaaaaa1111", builtAt: "x", files: ["index-a1.js", "../index.html"] },
    ]);
    const d = dist("b", { "index-b1.js": "B" });

    merge(d, previous, "bbbbbbbb2222");

    expect(assets(d)).toEqual(["index-a1.js", "index-b1.js"]);
    expect(messages).toEqual(['merge-previous-assets: "../index.html" is not a plain file name; skipped.']);
  });

  it("the same build with the same previous image gives the same files and history", () => {
    const previous = image("prev", { "index-a1.js": "A" }, [{ commit: "aaaaaaaa1111", builtAt: "x", files: ["index-a1.js"] }]);
    const first = dist("b1", { "index-b1.js": "B" });
    const second = dist("b2", { "index-b1.js": "B" });

    const r1 = merge(first, previous, "bbbbbbbb2222");
    const r2 = merge(second, previous, "bbbbbbbb2222");

    expect(assets(first)).toEqual(assets(second));
    expect(r1.history).toEqual(r2.history);
  });
});
