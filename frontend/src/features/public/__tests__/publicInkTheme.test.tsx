import { describe, it, expect, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
// `?raw` (declared by vite/client) returns the stylesheet's source text, untransformed.
import indexCss from "../../../index.css?raw";
import { CookieConsentBanner } from "@/shared/components/CookieConsentBanner";

// REDESIGN-INK P1.2 (18 Dec 2026): the ink scope for Home and Discover. Same approach as
// layouts/__tests__/afterHoursTheme.test.ts: jsdom cannot resolve the cascade, so this pins the stylesheet's contract
// and recomputes every WCAG pair from the hex values in index.css; the real-browser proof is accessibility.spec.ts.

const norm = (s: string): string => s.replace(/\s+/g, " ").trim();

interface Block { path: string[]; decls: Map<string, string> }

function parseBlocks(css: string): Block[] {
  const src: string = css.replace(/\/\*[\s\S]*?\*\//g, "");
  const blocks: Block[] = [];
  const stack: string[] = [];
  let buf = "";
  for (const ch of src) {
    if (ch === "{") {
      stack.push(norm(buf.slice(buf.lastIndexOf(";") + 1).replace(/^[\s\S]*\}/, "")));
      buf = "";
    } else if (ch === "}") {
      const header: string | undefined = stack.pop();
      if (header === undefined) throw new Error("unbalanced braces in index.css");
      const decls = new Map<string, string>();
      for (const part of buf.split(";")) {
        const i: number = part.indexOf(":");
        if (i > 0) decls.set(part.slice(0, i).trim(), norm(part.slice(i + 1)));
      }
      blocks.push({ path: [...stack, header], decls });
      buf = "";
    } else {
      buf += ch;
    }
  }
  return blocks;
}

const blocks: Block[] = parseBlocks(indexCss);
const INK = '[data-theme="public-ink"]';
const isInkHeader = (h: string): boolean => norm(h).startsWith(INK);
const ink: Block | undefined = blocks.find((b) => b.path.length === 1 && isInkHeader(b.path[0]) && b.decls.has("--color-background"));

function must<T>(v: T | undefined, what: string): T {
  if (v === undefined) throw new Error(`index.css: ${what} not found`);
  return v;
}

type Rgb = [number, number, number];
function hexToRgb(value: string): Rgb {
  const m: RegExpExecArray | null = /^#([0-9a-f]{6})$/i.exec(value.trim());
  if (!m) throw new Error(`expected a #RRGGBB value, got "${value}"`);
  const n: number = parseInt(m[1], 16);
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255];
}
const channel = (c: number): number => { const s = c / 255; return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4; };
const luminance = ([r, g, b]: Rgb): number => 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b);
function contrast(a: Rgb, b: Rgb): number {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}
const over = (fg: Rgb, alpha: number, bg: Rgb): Rgb =>
  [0, 1, 2].map((i) => Math.round(fg[i] * alpha + bg[i] * (1 - alpha))) as Rgb;

const c = (token: string): Rgb => hexToRgb(must(must(ink, "ink block").decls.get(token), token));

afterEach(() => { cleanup(); localStorage.clear(); });

describe("public-ink scope (index.css)", () => {
  it("is one plain attribute-scoped block that reaches portals, the toaster and the cookie banner", () => {
    const selectors: string[] = norm(must(ink, "ink block").path[0]).split(",").map((s) => s.trim());
    expect(selectors).toEqual([
      INK,
      'body:has([data-theme="public-ink"]) > :not(#root)',
      'body:has([data-theme="public-ink"]) [data-sonner-toaster]',
      'body:has([data-theme="public-ink"]) [data-cookie-banner]',
    ]);
    expect(blocks.some((b) => b.path.length > 1 && b.path.includes("@theme"))).toBe(false);
  });

  it("is always dark (D2): no prefers-color-scheme twin, and color-scheme dark on the scope", () => {
    const inMedia = blocks.filter((b) => b.path.length > 1 && b.path.some(isInkHeader) && /prefers-color-scheme/.test(b.path[0]));
    expect(inMedia).toEqual([]);
    expect(must(ink, "ink block").decls.get("color-scheme")).toBe("dark");
  });

  it("sets its text colour in @layer base, for the same reach", () => {
    const layered = blocks.find((b) => b.path[0] === "@layer base" && b.path.length === 2 && isInkHeader(b.path[1]));
    expect(must(layered, "@layer base ink colour").decls.get("color")).toBe("var(--color-foreground)");
    expect(norm(must(layered, "layer").path[1])).toContain("[data-cookie-banner]");
  });

  it("registers the paper tokens in @theme with neutral defaults, and the ivory values in the scope", () => {
    const theme = must(blocks.find((b) => b.path.length === 1 && b.path[0] === "@theme"), "@theme").decls;
    expect(theme.get("--color-paper")).toBe("hsl(0 0% 100%)");
    expect(theme.get("--color-paper-foreground")).toBe("hsl(240 10% 3.9%)");
    expect(theme.get("--color-paper-link")).toBe("hsl(240 5.9% 10%)");
    const d = must(ink, "ink").decls;
    expect(d.get("--color-paper")).toBe("#F5F1E8");
    expect(d.get("--color-paper-foreground")).toBe("#19161D");
    expect(d.get("--color-paper-link")).toBe("#6430A8");
  });

  it("uses the prompt's values: the After Hours dark set on the #120F15 ground", () => {
    const d = must(ink, "ink").decls;
    expect(Object.fromEntries(["--color-background", "--color-card", "--color-foreground", "--color-muted-foreground",
      "--color-border", "--color-input", "--color-rule", "--color-primary", "--color-primary-hover",
      "--color-primary-foreground", "--color-ring", "--color-link", "--color-accent"].map((t) => [t, d.get(t)]))).toEqual({
      "--color-background": "#120F15", "--color-card": "#211D26", "--color-foreground": "#F5F1E8",
      "--color-muted-foreground": "#BBB3C4", "--color-border": "#877A93", "--color-input": "#877A93",
      "--color-rule": "#514758", "--color-primary": "#863BFF", "--color-primary-hover": "#7130DC",
      "--color-primary-foreground": "#FFFFFF", "--color-ring": "#CBB6F3", "--color-link": "#CBB6F3",
      "--color-accent": "#332A40",
    });
  });

  it("darkens the map tiles inside the scope whatever the scheme", () => {
    const tiles = blocks.find((b) => b.path.length === 1 && norm(b.path[0]) === `${INK} .leaflet-tile-pane`);
    expect(must(tiles, "ink leaflet rule").decls.get("filter")).toContain("invert(92%)");
  });

  it("keeps the public block's accents exactly as they were (only a new block beside it)", () => {
    const pub = blocks.find((b) => b.path.length === 1 && norm(b.path[0]).startsWith('[data-theme="public"],'));
    expect(Object.fromEntries(must(pub, "public block").decls)).toEqual({
      "--color-primary": "#751FFF", "--color-primary-foreground": "#FFFFFF", "--color-primary-hover": "#7130DC",
      "--color-ring": "#6430A8", "--color-link": "#6430A8", "--color-accent": "#EEE7FA",
      "--color-accent-foreground": "#19161D", "--home-plate-bg": "#120F15", "--home-plate-border": "#514657",
      "--home-plate-fg": "#F5F1E8", "--home-plate-muted": "#C2B7CE",
    });
  });

  describe("every meaningful pair reaches WCAG AA", () => {
    const ground = (): Rgb => c("--color-background");
    const surface = (): Rgb => c("--color-card");
    const backdrops = (): ReadonlyArray<readonly [string, Rgb]> => [["ground", ground()], ["surface", surface()]];

    it("text >= 4.5:1 on the ground and the surface", () => {
      for (const [name, bg] of backdrops()) {
        for (const token of ["--color-foreground", "--color-muted-foreground", "--color-link", "--color-destructive-text",
          "--color-success-text", "--color-warning-text", "--color-info-text"]) {
          expect(contrast(c(token), bg), `${token} on ${name}`).toBeGreaterThanOrEqual(4.5);
        }
      }
      for (const bg of ["--color-muted", "--color-secondary", "--color-accent"]) {
        expect(contrast(c("--color-muted-foreground"), c(bg)), `muted text on ${bg}`).toBeGreaterThanOrEqual(4.5);
        expect(contrast(c("--color-link"), c(bg)), `link on ${bg}`).toBeGreaterThanOrEqual(4.5);
      }
      expect(contrast(c("--color-accent-foreground"), c("--color-accent"))).toBeGreaterThanOrEqual(4.5);
      expect(contrast(c("--color-popover-foreground"), c("--color-popover"))).toBeGreaterThanOrEqual(4.5);
    });

    it("white on the primary, its hover and the translucent hovers >= 4.5:1; link on tinted primary >= 4.5:1", () => {
      const on: Rgb = c("--color-primary-foreground");
      expect(contrast(on, c("--color-primary"))).toBeGreaterThanOrEqual(4.5);
      expect(contrast(on, c("--color-primary-hover"))).toBeGreaterThanOrEqual(4.5);
      for (const [name, bg] of backdrops()) {
        for (const alpha of [0.9, 0.8]) {
          expect(contrast(on, over(c("--color-primary"), alpha, bg)), `white on primary/${alpha * 100} over ${name}`).toBeGreaterThanOrEqual(4.5);
        }
        for (const alpha of [0.05, 0.1, 0.2, 0.4]) {
          expect(contrast(c("--color-link"), over(c("--color-primary"), alpha, bg)), `link on primary/${alpha * 100} over ${name}`).toBeGreaterThanOrEqual(4.5);
        }
      }
    });

    it("ring, control boundary and primary fill >= 3:1 (non-text); the rule stays decorative", () => {
      for (const [name, bg] of backdrops()) {
        for (const token of ["--color-ring", "--color-border", "--color-input", "--color-primary"]) {
          expect(contrast(c(token), bg), `${token} vs ${name}`).toBeGreaterThanOrEqual(3);
        }
      }
      expect(contrast(c("--color-border"), c("--color-muted"))).toBeGreaterThanOrEqual(3);
      expect(c("--color-rule")).not.toEqual(c("--color-border"));
    });

    it("paper: text and link >= 4.5:1 on ivory (the paper link is also the focus ring there, >= 3)", () => {
      expect(contrast(c("--color-paper-foreground"), c("--color-paper"))).toBeGreaterThanOrEqual(4.5);
      expect(contrast(c("--color-paper-link"), c("--color-paper"))).toBeGreaterThanOrEqual(4.5);
    });

    it("the For studios band: white text >= 4.5:1, its ink button text >= 4.5:1 and the button vs the band >= 3:1", () => {
      const band: Rgb = c("--ink-band");
      expect(contrast(c("--color-primary-foreground"), band)).toBeGreaterThanOrEqual(4.5);
      expect(contrast(c("--color-foreground"), ground())).toBeGreaterThanOrEqual(4.5);
      expect(contrast(ground(), band)).toBeGreaterThanOrEqual(3);
    });
  });
});

describe("CookieConsentBanner on the ink pages", () => {
  it("carries the stable data-cookie-banner hook the ink block selects", () => {
    render(<CookieConsentBanner />);
    expect(screen.getByRole("region", { name: /cookie consent/i })).toHaveAttribute("data-cookie-banner");
  });
});
