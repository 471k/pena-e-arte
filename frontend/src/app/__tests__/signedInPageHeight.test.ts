import { describe, it, expect } from "vitest";
import routerSource from "../router.tsx?raw";
import css from "../../index.css?raw";

// MESSAGES-PAGE step 1 (22 Dec 2026): the signed-in shell owns the window's height. A page root says `min-h-page` and a
// pinned page header says `top-[var(--shell-top,0px)]`; index.css gives both their values inside [data-app-shell] and
// today's fallback outside it. A page that says `min-h-screen` is 56px too tall, and one that says `top-0` slides its
// header under the top bar. The list of pages is the router's own, so a new page can't slip past this test.
const sources = import.meta.glob<string>("/src/{app,features}/**/*.tsx", { query: "?raw", import: "default" });
const layouts = import.meta.glob<string>("/src/layouts/*Layout.tsx", { query: "?raw", import: "default", eager: true });

const signedIn = routerSource.slice(routerSource.indexOf("element: <AppRoot />"), routerSource.indexOf('{ path: "*"'));
const pages = [...new Set([...signedIn.matchAll(/import\("@\/([^"]+)"\)/g)].map((m) => `/src/${m[1]}.tsx`))];
// Not imported by a route, but drawn as a whole page inside the shell.
const alsoPages = [
  "/src/app/PageFallback.tsx",
  "/src/features/public/components/NotFoundPage.tsx",
  "/src/features/booking/components/BookingWidget.tsx",
];

const BROKEN: ReadonlyArray<[string, RegExp]> = [
  ["min-h-screen (use min-h-page)", /(?<![\w:-])min-h-screen(?![\w-])/],
  ["sticky top-0 (use top-[var(--shell-top,0px)])", /\bsticky\b[^"'`]*(?<![\w:-])top-0(?![\w-])/],
  ["--admin-nav-height (gone: use --shell-top)", /--admin-nav-height/],
];

describe("the height of the signed-in pages", () => {
  it("reads the page list from the router", () => {
    expect(signedIn.length).toBeGreaterThan(1000);
    expect(pages.length).toBeGreaterThan(75);
  });

  it.each([...pages, ...alsoPages])("%s leaves the height to the shell", async (path) => {
    const load = sources[path];
    expect(load, `${path} is in the router but not on disk`).toBeDefined();
    const source = await load();
    expect(BROKEN.filter(([, pattern]) => pattern.test(source)).map(([what]) => what)).toEqual([]);
  });

  it("marks every signed-in layout as the shell, and the sidebar with it", async () => {
    expect(Object.keys(layouts).length).toBe(4);
    for (const [path, source] of Object.entries(layouts)) {
      expect(source, path).toMatch(/<div data-theme="after-hours" data-app-shell className="flex flex-1 flex-col /);
      expect(source, path).not.toContain("min-h-screen");
    }
    const sidebar = (await import("../../shared/components/AppSidebar.tsx?raw")).default;
    expect(sidebar).toContain("data-app-sidebar");
    // The policy notice stands above both, so the sidebar gives up that much too, or every short page scrolls by it.
    expect(sidebar).toContain("h-[calc(100dvh-3.5rem-var(--policy-notice-h,0px))]");
  });

  // The two numbers have to stay the layouts' header (`h-14` = 3.5rem), which headerSpacing.test.ts reads from the layouts.
  it("takes both values from the shell's own header height", () => {
    expect(css).toMatch(/\[data-app-shell\] \{\s*--shell-top: 3\.5rem;/);
    expect(css).toContain("--page-min-h: calc(100dvh - 3.5rem - var(--cookie-bar-h, 0px) - var(--page-notice-h, 0px) - var(--policy-notice-h, 0px));");
    for (const [path, source] of Object.entries(layouts)) expect(source, path).toMatch(/data-pinned-shell className="[^"]*\bh-14\b/);
  });
});
