import { describe, expect, it } from "vitest";

// HEADER-PINNED-200 (23 Dec 2026): a pinned header lets go of the top where it wraps, and it learns that from its page's
// root, which must be a size container (`@container`). Without one the header stays pinned at large text and covers the page,
// with no error anywhere. So every page that draws one of these headers is found here by itself.
const sources = import.meta.glob<string>(["/src/**/*.tsx", "!/src/**/__tests__/**"], { query: "?raw", import: "default", eager: true });

/** Drawn by the page that owns the root. */
const SHARED = /<(?:PublicPageHeader|StudioPageHeader|ClientPageHeader|GuestAuthHeader)\b/g;
/** Pages with a header of their own that lets go. */
const OWN: ReadonlyArray<[string, RegExp]> = [
  ["/src/features/public/components/DiscoverPage.tsx", /<header\b/g],
  ["/src/features/clients/components/ClientDetailPage.tsx", /<header className=\{HEADER\}/g],
  ["/src/features/billing/components/SubscribePage.tsx", /<header className=\{HEADER\}/g],
  ["/src/features/platform/components/SubscriptionOversightPage.tsx", /<header\b/g],
];

/** The headers of a file that have no container above them, as "file: header". Above = in the same returned element. */
function withoutContainer(path: string, header: RegExp): { found: number; wrong: string[] } {
  const source = sources[path];
  const found = [...source.matchAll(header)];
  const wrong = found
    .filter((m) => !/className="@container /.test(source.slice(Math.max(source.lastIndexOf("return (", m.index), source.lastIndexOf(": (", m.index)), m.index)))
    .map((m) => `${path}: ${m[0]}`);
  return { found: found.length, wrong };
}

describe("a header that lets go where it wraps stands in a size container", () => {
  it("on every page that draws one of the shared headers", () => {
    const pages = Object.keys(sources).map((path) => withoutContainer(path, SHARED)).filter((page) => page.found > 0);
    expect(pages.length).toBeGreaterThanOrEqual(8);
    expect(pages.flatMap((page) => page.wrong)).toEqual([]);
  });

  it.each(OWN)("on %s, which has its own", (path, header) => {
    const page = withoutContainer(path, header);
    expect(page.found).toBeGreaterThan(0);
    expect(page.wrong).toEqual([]);
  });

  it("knows every file with such a header", () => {
    const files = Object.entries(sources).filter(([, source]) => /sticky[^;]*?@max-\[[\d.]+rem\]:relative/s.test(source)).map(([path]) => path).sort();
    expect(files).toEqual([
      ...OWN.map(([path]) => path),
      "/src/features/public/components/ClientPageHeader.tsx",
      "/src/features/public/components/PublicPageHeader.tsx",
      "/src/features/public/components/StudioPageHeader.tsx",
      "/src/shared/components/GuestAuthHeader.tsx",
    ].sort());
  });
});
