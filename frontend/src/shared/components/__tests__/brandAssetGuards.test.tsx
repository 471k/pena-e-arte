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

// Brand guards (29 Nov 2026). Brand master 1.0.0 ships eight lockups with no `viewBox` and no
// `<title>`: the four `powered-by-*` and the four `stacked-*` (defect report and 1.0.1 request:
// claude-shared/handoffs/desktop-brand-1-0-1-request-2026-11-29.md). We do NOT fix them in the app:
// every brand file is a byte-exact package copy whose SHA-256 is checked against the package's
// deployment-map.json, so an edit here would break that check and be reverted by the next release.
//
// The defect is inert today because TattooOSLogo always sets BOTH dimensions (on the <img> and on its
// <picture> box) and supplies the accessible name itself. An SVG without a `viewBox` has no intrinsic
// aspect ratio, so a render that sets only one dimension would stretch or clip it. These guards make
// the two ways of hitting the defect by accident fail the build instead:
//   A. "simplifying" the component to set one dimension, or dropping its alt;
//   B. adding a variant (e.g. `stacked`) that points at a defective file while the package is 1.0.0.
//
// When 1.0.1 arrives (re-exported files with a `viewBox`), KNOWN_DEFECTIVE_1_0_0 and
// REVIEWED_IN_USE_EXEMPTIONS empty and Guard B becomes an unconditional assertion: every file the
// variant table points at must have a `viewBox`.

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

// The eight brand master 1.0.0 lockups with no `viewBox` (and no `<title>`). Pinned as still defective
// so that the day the app moves to 1.0.1 a test fails and says to empty these lists.
const KNOWN_DEFECTIVE_1_0_0: readonly string[] = [
  "/brand/after-hours/1.0.0/lockups/powered-by-mono-dark.svg",
  "/brand/after-hours/1.0.0/lockups/powered-by-mono-light.svg",
  "/brand/after-hours/1.0.0/lockups/powered-by-on-dark.svg",
  "/brand/after-hours/1.0.0/lockups/powered-by-on-light.svg",
  "/brand/after-hours/1.0.0/lockups/stacked-mono-dark.svg",
  "/brand/after-hours/1.0.0/lockups/stacked-mono-light.svg",
  "/brand/after-hours/1.0.0/lockups/stacked-on-dark.svg",
  "/brand/after-hours/1.0.0/lockups/stacked-on-light.svg",
];

// The subset of those eight the component already renders, reviewed on 29 Nov 2026 as safe ONLY
// because Guard A holds (both dimensions set, alt supplied). Deliberately NOT all eight: exempting the
// `stacked-*` files too would let a new `stacked` variant through, which is the trap this guard is for.
// Never add to this list to make a test pass; wait for 1.0.1 instead.
const REVIEWED_IN_USE_EXEMPTIONS: readonly string[] = [
  "/brand/after-hours/1.0.0/lockups/powered-by-on-dark.svg",
  "/brand/after-hours/1.0.0/lockups/powered-by-on-light.svg",
];

const HAS_VIEWBOX = /<svg\b[^>]*\bviewBox\s*=/;

const REFERENCED = VARIANT_NAMES.flatMap((variant) =>
  TATTOOOS_LOGO_TONES.map((tone) => ({ variant, tone, path: tattooOSLogoSrc(variant, tone) })),
);

describe("Guard B: no variant points at a viewBox-less file except the reviewed powered-by pair", () => {
  it("can see the brand folder (the glob is not silently empty)", () => {
    const underRoot = Object.keys(BRAND_SVGS).filter((p) => p.startsWith(`/public${TATTOOOS_LOGO_ASSET_ROOT}/`));
    expect(underRoot.length).toBeGreaterThanOrEqual(36);
  });

  it.each(REFERENCED)("$variant on-$tone: file exists and has a viewBox (or is a reviewed exemption)", ({ path }) => {
    const svg = svgAt(path);
    expect(svg, `${path} is referenced by the variant table but is not in public/brand`).toBeDefined();
    if (REVIEWED_IN_USE_EXEMPTIONS.includes(path)) return;
    expect(
      HAS_VIEWBOX.test(svg ?? ""),
      `${path} has no viewBox. Brand master 1.0.0 ships eight lockups without one (powered-by-*, ` +
        "stacked-*); do not edit the file, its SHA-256 is checked against the package's " +
        "deployment-map.json. See claude-shared/handoffs/desktop-brand-1-0-1-request-2026-11-29.md " +
        "and wait for brand master 1.0.1.",
    ).toBe(true);
  });

  it("every reviewed exemption is one of the known-defective eight and is actually rendered", () => {
    const rendered = new Set(REFERENCED.map((r) => r.path));
    for (const path of REVIEWED_IN_USE_EXEMPTIONS) {
      expect(KNOWN_DEFECTIVE_1_0_0).toContain(path);
      expect(rendered.has(path), `${path} is exempt but no variant renders it; remove the exemption`).toBe(true);
    }
  });

  it.each(KNOWN_DEFECTIVE_1_0_0)("%s is still defective (empty both lists once 1.0.1 fixes it)", (path) => {
    const svg = svgAt(path);
    // A file that has left the tree (the app moved to 1.0.1) no longer needs listing.
    expect(svg, `${path} is gone; remove it from KNOWN_DEFECTIVE_1_0_0`).toBeDefined();
    expect(HAS_VIEWBOX.test(svg ?? ""), `${path} now has a viewBox; remove it from both lists`).toBe(false);
  });
});
