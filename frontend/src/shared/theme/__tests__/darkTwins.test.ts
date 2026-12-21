import { describe, it, expect } from "vitest";
// `?raw`: the stylesheet's own source, so the rules checked are the ones that ship.
import indexCss from "../../../index.css?raw";
import { parseCssBlocks, type CssBlock } from "@/test/contrast";

// OWNER-DASHBOARD 3.2, the twin rule: every dark rule exists twice, once under the device's dark media query
// ("unless Light is chosen") and once outside it ("Dark chosen"), with the same declarations. A new dark value goes
// in both; this test fails if one is missing, differs, or a dark rule ignores the choice.

const MEDIA = "@media (prefers-color-scheme: dark)";
const NO_LIGHT = ':not([data-color-scheme="light"])';
const DARK = '[data-color-scheme="dark"]';

const blocks = parseCssBlocks(indexCss);
const mediaRules = blocks.filter((b) => b.path.length === 2 && b.path[0] === MEDIA);
const twins = blocks.filter((b) => b.path.length === 1 && b.path[0].includes(DARK));
const selectors = (header: string) => header.split(/,\s*/);
const asList = (b: CssBlock) => [...b.decls.entries()];

describe("dark sets: the media rule and its Dark-chosen twin (3.2)", () => {
  it("finds every dark rule (7 media blocks in index.css)", () => {
    expect(blocks.filter((b) => b.path.length === 1 && b.path[0] === MEDIA)).toHaveLength(7);
    expect(mediaRules.length).toBeGreaterThanOrEqual(8);
  });

  it("every selector inside a dark media block steps aside when Light is chosen", () => {
    for (const rule of mediaRules) {
      for (const s of selectors(rule.path[1])) {
        expect(s === ':root:where(' + NO_LIGHT + ')' || s.startsWith(':where(:root' + NO_LIGHT + ') '), s).toBe(true);
      }
    }
  });

  it("each media rule has a twin with the same declarations, one for one, and no twin stands alone", () => {
    const expected = mediaRules.map((r) => r.path[1].split(':root:where(' + NO_LIGHT + ')').join(':root:where(' + DARK + ')')
      .split(':where(:root' + NO_LIGHT + ')').join(':where(:root' + DARK + ')'));
    // Two dark `:root` rules share a twin header, so pair them in source order: each twin is used once.
    const unused = [...twins];
    for (const [i, rule] of mediaRules.entries()) {
      const at = unused.findIndex((t) => t.path[0] === expected[i]);
      const twin = at >= 0 ? unused.splice(at, 1)[0] : undefined;
      expect(twin, `no Dark-chosen twin for: ${rule.path[1]}`).toBeDefined();
      expect(asList(twin!)).toEqual(asList(rule));
      expect(rule.decls.size).toBeGreaterThan(0);
    }
    expect(twins.map((t) => t.path[0]).sort()).toEqual([...expected].sort());
  });

  it("the twins come after their media block, so they win over the light sets by order as the media rules do", () => {
    const src = indexCss.replace(/\/\*[\s\S]*?\*\//g, "");
    for (const rule of mediaRules) {
      const twinAt = src.indexOf(selectors(rule.path[1])[0].split(NO_LIGHT).join(DARK));
      const mediaAt = src.indexOf(selectors(rule.path[1])[0]);
      expect(twinAt).toBeGreaterThan(mediaAt);
    }
  });

  it("Tailwind's dark: variant follows the same choice", () => {
    expect(indexCss).toMatch(/@custom-variant dark \{[\s\S]*?@media \(prefers-color-scheme: dark\)[\s\S]*?:root:not\(\[data-color-scheme="light"\]\) \*[\s\S]*?:root\[data-color-scheme="dark"\] \*/);
  });

  it("color-scheme follows the choice: dark exactly where the dark set applies, and nowhere else on <html> (COLOR-SCHEME-NATIVE)", () => {
    // Scroll bars and the browser's own controls follow the palette. The only color-scheme rules on the root are the
    // dark pair (media + Dark-chosen twin; the twin rule above keeps them equal) and the ink pages' own dark.
    const withScheme = blocks.filter((b) => b.decls.has("color-scheme"));
    const onRoot = withScheme.filter((b) => b.path[b.path.length - 1].startsWith(":root"));
    expect(onRoot.map((b) => [b.path.join(" > "), b.decls.get("color-scheme")])).toEqual([
      [MEDIA + " > :root:where(" + NO_LIGHT + ")", "dark"],
      [":root:where(" + DARK + ")", "dark"],
    ]);
    // Light chosen sets nothing (normal, drawn light), and no rule sets a light scheme on the whole page.
    expect(withScheme.filter((b) => b.path.join(" ").includes('[data-color-scheme="light"]') && !b.path.join(" ").includes(NO_LIGHT))).toEqual([]);
    expect(withScheme.some((b) => b.path.includes('html:has([data-theme="public-ink"])') && b.decls.get("color-scheme") === "dark")).toBe(true);
  });
});

