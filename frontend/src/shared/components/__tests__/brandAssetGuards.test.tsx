import { describe, it, expect } from "vitest";
import { render } from "@testing-library/react";
import { TattooOSLogo } from "@/shared/components/TattooOSLogo";
import {
  TATTOOOS_LOGO_ASSET_ROOT,
  TATTOOOS_LOGO_TONES,
  TATTOOOS_LOGO_VARIANTS,
  tattooOSLogoSrc,
  type TattooOSLogoVariant,
} from "@/shared/components/tattooOSLogoVariants";

// Brand guards (29 Nov 2026, rewritten 1 Dec 2026). Brand master 1.0.0 shipped eight lockups with no
// `viewBox` and no `<title>`: the four `powered-by-*` and the four `stacked-*` (defect report and 1.0.1
// request: claude-shared/handoffs/desktop-brand-1-0-1-request-2026-11-29.md). On 30 Nov Phi chose to fix
// our copies in the app instead of waiting for 1.0.1: each got `viewBox="0 0 <width> <height>"` (its own
// intrinsic size, so the mapping is identity) and a `<title>` as first child, and nothing else in the
// file changed. Those eight no longer equal the package's bytes; the other files under the brand root
// still do. Nothing hashes the brand SVGs (only the OG image is hashed, in generateOgImage.test.ts).
//
// So the rule for the next brand release: do NOT re-copy the package over public/brand blindly. A
// package that still lacks a `viewBox` would silently revert the fix; Guard C below fails the build if
// it does. See docs/claude/architecture.md, "Brand master 1.0.0: eight lockups patched in the app".
//
// An SVG without a `viewBox` has no box to scale from, so a render that sizes it away from its
// intrinsic size draws a scaled bitmap rather than scaled vectors. TattooOSLogo also sets BOTH
// dimensions (on the <img> and on its <picture> box) and supplies the accessible name itself:
//   A. TattooOSLogo always sets both dimensions and a name (do not "simplify" it to one);
//   B. every file the variant table points at exists and has a `viewBox`, unconditionally;
//   C. every SVG under the brand root has a `viewBox` and a `<title>`, so the eight patched lockups
//      cannot quietly go back to the package's defective bytes.

const VARIANT_NAMES = Object.keys(TATTOOOS_LOGO_VARIANTS) as TattooOSLogoVariant[];

function imgOf(container: HTMLElement): HTMLImageElement {
  const img = container.querySelector("img");
  if (!img) throw new Error("no <img> rendered");
  return img;
}

describe("Guard A: TattooOSLogo always sets both dimensions and a name", () => {
  describe.each(VARIANT_NAMES)("variant %s (from the real variant table)", (variant) => {
    it("renders an <img> with positive width AND height attributes", () => {
      const { container } = render(<TattooOSLogo variant={variant} />);
      const img = imgOf(container);
      expect(Number(img.getAttribute("width"))).toBeGreaterThan(0);
      expect(Number(img.getAttribute("height"))).toBeGreaterThan(0);
    });

    it("sizes its <picture> box in both dimensions, including with a height override", () => {
      for (const height of [undefined, 48]) {
        const { container, unmount } = render(<TattooOSLogo variant={variant} height={height} />);
        const box = container.querySelector("picture") as HTMLElement;
        expect(parseFloat(box.style.width)).toBeGreaterThan(0);
        expect(parseFloat(box.style.height)).toBeGreaterThan(0);
        unmount();
      }
    });

    it("has a non-empty alt unless decorative", () => {
      const named = render(<TattooOSLogo variant={variant} />);
      expect(imgOf(named.container).getAttribute("alt")?.trim()).not.toBe("");
      named.unmount();
      const decorative = render(<TattooOSLogo variant={variant} decorative />);
      expect(imgOf(decorative.container).getAttribute("alt")).toBe("");
    });
  });
});

// Every SVG under public/brand, as raw text. `import.meta.glob` + `?raw` is the same Vite mechanism
// as planNamesInDocs.test.ts's `?raw` import, applied to a folder; no Node `fs` needed.
const BRAND_SVGS = import.meta.glob<string>("/public/brand/**/*.svg", {
  query: "?raw",
  import: "default",
  eager: true,
});

/** URL path (as the component builds it) -> raw file text. */
function svgAt(urlPath: string): string | undefined {
  return BRAND_SVGS[`/public${urlPath}`];
}

const HAS_VIEWBOX = /<svg\b[^>]*\bviewBox\s*=/;
const HAS_TITLE = /<svg\b[^>]*>\s*<title>[^<]+<\/title>/;

const REFERENCED = VARIANT_NAMES.flatMap((variant) =>
  TATTOOOS_LOGO_TONES.map((tone) => ({ variant, tone, path: tattooOSLogoSrc(variant, tone) })),
);

const UNDER_ROOT = Object.keys(BRAND_SVGS)
  .filter((p) => p.startsWith(`/public${TATTOOOS_LOGO_ASSET_ROOT}/`))
  .sort();

describe("Guard B: every file the variant table points at exists and has a viewBox", () => {
  it("can see the brand folder (the glob is not silently empty)", () => {
    expect(UNDER_ROOT.length).toBeGreaterThanOrEqual(36);
  });

  it.each(REFERENCED)("$variant on-$tone: file exists and has a viewBox", ({ path }) => {
    const svg = svgAt(path);
    expect(svg, `${path} is referenced by the variant table but is not in public/brand`).toBeDefined();
    expect(HAS_VIEWBOX.test(svg ?? ""), `${path} has no viewBox`).toBe(true);
  });
});

describe("Guard C: every brand SVG has a viewBox and a <title> (the 1 Dec patch stays applied)", () => {
  it.each(UNDER_ROOT)("%s", (file) => {
    const svg = BRAND_SVGS[file];
    const hint =
      "Brand master 1.0.0's powered-by-* and stacked-* were patched in the app on 1 Dec 2026 (viewBox + " +
      "<title>). If a brand release was just copied in, it reverted that; see docs/claude/architecture.md.";
    expect(HAS_VIEWBOX.test(svg), `${file} has no viewBox. ${hint}`).toBe(true);
    expect(HAS_TITLE.test(svg), `${file} has no <title> as the first child of <svg>. ${hint}`).toBe(true);
  });
});
