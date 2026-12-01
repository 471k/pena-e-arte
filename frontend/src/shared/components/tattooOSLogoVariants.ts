/**
 * Brand master 1.0.0 (After Hours). The files under this root are package copies, byte for byte except
 * the eight `powered-by-*` and `stacked-*` lockups, patched in the app on 1 Dec 2026 (viewBox + <title>).
 * Never re-copy a brand release over them blindly; see docs/claude/architecture.md.
 *
 * Kept in its own module (not in TattooOSLogo.tsx) so the brand guard tests can iterate the REAL
 * table rather than a restated copy, without breaking fast refresh's component-only-module rule.
 */
export const TATTOOOS_LOGO_ASSET_ROOT = "/brand/after-hours/1.0.0";

/**
 * The package's variant table, verbatim. `width`/`height` are each SVG's own intrinsic size
 * (they go on the <img> so the browser reserves the right box before the file loads);
 * `displayHeight` is the size the package specifies for that use.
 *
 * Adding a variant here: `brandAssetGuards.test.tsx` checks that every file it points at exists and
 * has a `viewBox`, and that every SVG under this root has a `viewBox` and a `<title>`.
 */
export const TATTOOOS_LOGO_VARIANTS = {
  micro: { folder: "marks", file: "cartridge-micro", width: 128, height: 128, displayHeight: 20 },
  compact: { folder: "marks", file: "cartridge-compact", width: 128, height: 128, displayHeight: 32 },
  contour: { folder: "marks", file: "cartridge-contour", width: 128, height: 128, displayHeight: 96 },
  small: { folder: "lockups", file: "small", width: 141, height: 24, displayHeight: 24 },
  header: { folder: "lockups", file: "header", width: 189, height: 32, displayHeight: 32 },
  signature: { folder: "lockups", file: "signature", width: 321, height: 72, displayHeight: 72 },
  wordmark: { folder: "lockups", file: "wordmark", width: 458, height: 82, displayHeight: 40 },
  // 124 px wide by default: 124 * 28 / 104 = 33.38 px tall.
  poweredBy: { folder: "lockups", file: "powered-by", width: 104, height: 28, displayHeight: (124 * 28) / 104 },
} as const;

export type TattooOSLogoVariant = keyof typeof TATTOOOS_LOGO_VARIANTS;

/** The two tones the component ever renders: `<img>` gets one, the dark `<source>` the other. */
export const TATTOOOS_LOGO_TONES = ["light", "dark"] as const;

/** Path of one tone of a variant, e.g. `/brand/after-hours/1.0.0/lockups/small-on-dark.svg`. */
export function tattooOSLogoSrc(variant: TattooOSLogoVariant, tone: (typeof TATTOOOS_LOGO_TONES)[number]): string {
  const asset = TATTOOOS_LOGO_VARIANTS[variant];
  return `${TATTOOOS_LOGO_ASSET_ROOT}/${asset.folder}/${asset.file}-on-${tone}.svg`;
}
