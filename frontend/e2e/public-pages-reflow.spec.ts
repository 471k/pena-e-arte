import { test, expect, type Page } from "@playwright/test";
import { ARTIST_ID, mockApiFallback, mockHomeRows, mockStudioPageExtras, PUBLIC_STUDIO_FIXTURE } from "./helpers";

// FU2 + FU11 (6 Dec 2026): the public pages' BODIES at 320px and 200% text. LP3 pinned the headers; the bodies still
// ran past the screen: the studio page's h1, an artist name and "Sign in to leave a review" on /s/<slug>, and every
// /pricing plan card (scrollWidth 413 at 320px: the price can't break). This pins, for each page, that nothing at all
// (no element box, no line of text) ends past the screen, and that the document doesn't scroll sideways. Long names
// on purpose: real studio and artist names are often one long word ("Tattoostudio Schwarzwaldkunst").

const LONG_STUDIO = "Tattoostudio Schwarzwaldkunstwerkstatt";
const LONG_ARTIST = "Maximilianoalessandro Bertolinifontana";

const STUDIO = {
  ...PUBLIC_STUDIO_FIXTURE,
  name: LONG_STUDIO,
  artists: [{ ...PUBLIC_STUDIO_FIXTURE.artists[0], name: LONG_ARTIST, slug: "maxi-bertolini" }],
};

const ARTIST = {
  artistId: ARTIST_ID, name: LONG_ARTIST, slug: "maxi-bertolini", bio: "Fine line and botanicals.", profileImageUrl: null,
  portfolioImages: [], specializations: ["Fine line", "Blackwork"], hourlyRate: 80, averageRating: 4.9, reviewCount: 8,
  studioName: LONG_STUDIO, studioSlug: "tinta-alma", studioCity: "Tirana", studioTimezone: "Europe/Tirane",
  showBookingCta: true, isOwnProfile: false, socialLinks: [],
  currency: "ALL", countryCode: "AL",
};

const REVIEWS = {
  averageRating: 4.8, reviewCount: 1,
  reviews: [{ id: "r1", authorName: "Anastasiaalexandrovna K.", rating: 5, body: "Wonderful.", createdAt: "2026-11-01T10:00:00Z",
    isVerifiedBooking: true, ownerResponse: "Thank you, see you at the next session!", ownerResponseAt: "2026-11-02T10:00:00Z" }],
};

const PLANS = [
  { name: "Free", prices: [{ interval: "Monthly", price: 0 }], yearlyMonthsFree: null, maxArtists: 1, maxAppointmentsPerMonth: 20, maxNotificationsPerMonth: 40, maxStorageGb: 1 },
  { name: "Solo", prices: [{ interval: "Monthly", price: 2000 }, { interval: "Yearly", price: 20000 }], yearlyMonthsFree: 2, maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 150, maxStorageGb: 5 },
  { name: "Studio", prices: [{ interval: "Monthly", price: 4500 }, { interval: "Yearly", price: 45000 }], yearlyMonthsFree: 2, maxArtists: 5, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 600, maxStorageGb: 20 },
  { name: "Studio Plus", prices: [{ interval: "Monthly", price: 9000 }, { interval: "Yearly", price: 90000 }], yearlyMonthsFree: 2, maxArtists: null, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 2000, maxStorageGb: 100 },
].map((p) => ({ currency: "ALL", allowBrandingRemoval: p.name !== "Solo" && p.name !== "Free", allowMarketingCampaigns: p.name !== "Solo" && p.name !== "Free", allowApiAccess: p.name === "Studio Plus", maxLocations: null, ...p }));

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });

async function setUp(page: Page) {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.setViewportSize({ width: 320, height: 800 });
  await page.addInitScript(() => {
    document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
  });
  await mockApiFallback(page);
  await mockHomeRows(page, 3);
  await mockStudioPageExtras(page);
  await page.route("**/api/v1/public/studios/tinta-alma", (route) => route.fulfill(json(STUDIO)));
  await page.route("**/api/v1/public/studios/tinta-alma/reviews", (route) => route.fulfill(json(REVIEWS)));
  await page.route("**/api/v1/public/artists/maxi-bertolini", (route) => route.fulfill(json(ARTIST)));
  await page.route("**/api/v1/public/artists/maxi-bertolini/reviews", (route) => route.fulfill(json(REVIEWS)));
  await page.route("**/api/v1/public/plans", (route) => route.fulfill(json(PLANS)));
}

/** Every element box and every line of text that ends past the screen, plus the document's sideways scroll. */
function overflowsPastScreen(): string[] {
  const vw = document.documentElement.clientWidth;
  const past: string[] = [];
  // A deliberate sideways strip (Discover's style chips: overflow-x auto) scrolls inside itself, so what it clips is
  // not past the screen. Only the strip's own box counts.
  // Visually hidden text (the sr-only pattern: an absolutely positioned box of at most 1px that hides its overflow) is
  // drawn nowhere, so it cannot run past the screen, although its unwrapped glyphs still have layout rects that do.
  // Discover's h1 is one such element once a location is known. Only that exact pattern is exempt.
  const visuallyHidden = (el: Element): boolean => {
    const style = getComputedStyle(el);
    const box = el.getBoundingClientRect();
    return style.position === "absolute" && style.overflowX === "hidden" && box.width <= 1 && box.height <= 1;
  };
  const clipped = (node: Node): boolean => {
    for (let a = node.parentElement; a && a !== document.body; a = a.parentElement) {
      const ox = getComputedStyle(a).overflowX;
      if (ox === "auto" || ox === "scroll") return true;
      if (visuallyHidden(a)) return true;
    }
    return false;
  };
  for (const el of Array.from(document.body.querySelectorAll("*"))) {
    if (clipped(el)) continue;
    const r = el.getBoundingClientRect();
    if (r.width > 0 && r.right > vw + 0.5) past.push(`${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}" ends at ${Math.round(r.right)}`);
  }
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n = walker.nextNode(); n; n = walker.nextNode()) {
    if (clipped(n)) continue;
    const range = document.createRange();
    range.selectNodeContents(n);
    if (Array.from(range.getClientRects()).some((r) => r.width > 0 && r.right > vw + 0.5)) past.push(`text "${(n.textContent ?? "").trim().slice(0, 30)}"`);
  }
  const scroll = document.documentElement.scrollWidth - vw;
  if (scroll > 0) past.push(`the page scrolls sideways by ${scroll}px`);
  return past;
}

const PAGES: ReadonlyArray<{ path: string; ready: (page: Page) => Promise<void> }> = [
  { path: "/", ready: async (page) => { await expect(page.getByRole("heading", { level: 2, name: "Latest work" })).toBeVisible(); } },
  { path: "/pricing", ready: async (page) => { await expect(page.getByRole("heading", { level: 2, name: "Studio Plus" })).toBeVisible(); } },
  { path: "/s/tinta-alma", ready: async (page) => { await expect(page.getByRole("heading", { level: 1, name: LONG_STUDIO })).toBeVisible(); } },
  { path: "/artist/maxi-bertolini", ready: async (page) => { await expect(page.getByRole("heading", { level: 1, name: LONG_ARTIST })).toBeVisible(); } },
  { path: "/discover", ready: async (page) => { await expect(page.getByRole("navigation", { name: "Site navigation" })).toBeVisible(); } },
];

for (const p of PAGES) {
  test(`${p.path} at 320px and 200% text: nothing runs past the screen`, async ({ page }) => {
    await setUp(page);
    await page.goto(p.path);
    await p.ready(page);
    await page.waitForLoadState("networkidle");
    await expect.poll(() => page.evaluate(overflowsPastScreen), { message: "something runs past the screen" }).toEqual([]);
  });
}

// FU1 (6 Dec 2026): the public header's links were 32px tall. 44px is the app's own standard (min-h-11) and WCAG
// 2.5.5 (AAA); 2.5.8 (AA) asks for 24px, which 32px already met. The hit area grows through min-height and negative
// margins, not font size, so the header keeps its height (measured on main before the change, signed out at 390px:
// 57px, with links 32px tall and "For studios" 36px).
test("public header at 390px: every link is at least 44px tall and the header keeps its height", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.setViewportSize({ width: 390, height: 800 });
  await mockApiFallback(page);
  await page.goto("/contact"); // /pricing has the header for studios: studio-pages.spec.ts measures that one
  const nav = page.getByRole("navigation", { name: "Site navigation" });
  await expect(nav).toBeVisible();
  const heights = await nav.getByRole("link").evaluateAll((links) =>
    links.map((a) => ({ name: (a.textContent ?? "").trim(), height: a.getBoundingClientRect().height })));
  expect(heights.map((h) => h.name)).toEqual(["Discover", "Sign in", "Sign up", "For studios"]);
  for (const h of heights) expect(h.height, `${h.name} is ${h.height}px tall`).toBeGreaterThanOrEqual(44);
  const header = await page.locator("header").first().evaluate((el) => el.getBoundingClientRect().height);
  expect(header, "the header's own height").toBe(57);
});
