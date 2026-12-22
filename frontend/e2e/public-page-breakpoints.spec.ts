import { test, expect, type Page } from "@playwright/test";
import { mockApiFallback, mockStudioPageExtras } from "./helpers";

// Slice 6e moved the public product pages (artist portfolio, studio portfolio, Discover, the feed) onto the
// package's page breakpoints, so a client sees the same layout on an artist's work signed in or out (6c had
// moved the signed-in pages). These pin the two bands that visibly changed and run the overflow pass.
//
// The artist page's fixed "Book with ..." bar, the padding that clears it and the side column holding the
// booking button change TOGETHER at 1100: the bar shows exactly while that column is stacked. Measured from
// computed styles (grid tracks, column count), not positions, so placeholder images can't move the answer.
// Like page-breakpoints.spec.ts, the pairs sit ON the boundary with zero margin on purpose; a sudden failure
// with nothing relevant in the diff is most likely a classic vertical scrollbar, not a layout regression.

const PNG = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=", "base64");
const json = (b: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(b) });
const IMG = (i: number) => ({ imageId: `img-${i}`, imageUrl: `https://cdn.example.com/p${i}.jpg`, style: i % 2 ? "blackwork" : "fine-line", category: null });
const ARTIST = {
  artistId: "artist-001", name: "Maria Silva Hoxhaj", slug: "maria-silva", bio: "Neo-traditional and blackwork, mostly large colour pieces.",
  profileImageUrl: null, portfolioImages: Array.from({ length: 9 }, (_, i) => IMG(i)), specializations: ["blackwork", "neo-traditional"],
  hourlyRate: 120, averageRating: 4.5, reviewCount: 8, studioName: "Tinta & Alma Tattoo Collective", studioSlug: "tinta-alma",
  showBookingCta: true, isOwnProfile: false, socialLinks: [], currency: "EUR",
};
const STUDIO = {
  studioId: "studio-001", name: "Tinta & Alma Tattoo Collective", slug: "tinta-alma", city: "Tirana", latitude: 41.33, longitude: 19.82,
  description: "A collective of five artists in central Tirana.", coverImageUrl: null, phoneNumber: "+355 69 123 4567",
  averageRating: 4.7, reviewCount: 12, galleryImages: Array.from({ length: 6 }, (_, i) => `https://cdn.example.com/g${i}.jpg`),
  artists: Array.from({ length: 4 }, (_, i) => ({
    artistId: `artist-00${i}`, name: `Anastasia Kolonjari ${i}`, slug: `artist-${i}`, bio: "Fine line and lettering.",
    profileImageUrl: null, specializations: ["fine-line"], averageRating: 4.9, reviewCount: 8,
  })),
  showBookingCta: true, socialLinks: [], hours: [{ dayOfWeek: 1, startTime: "09:00:00", endTime: "18:00:00", isOpen: true }],
  timezone: "Europe/Tirane", showPlatformBranding: true, addressLine1: "Rruga Myslym Shyri 42", addressLine2: null, postalCode: "1001",
  currency: "EUR", countryCode: "AL",
};
const FEED = Array.from({ length: 9 }, (_, i) => ({
  ...IMG(i), artistName: "Maria Silva Hoxhaj", artistSlug: "maria-silva", studioName: "Tinta & Alma Tattoo Collective", studioSlug: "tinta-alma",
  averageRating: 4.5, reviewCount: 8, imageAverageRating: null, imageReviewCount: 0, distanceKm: 1.2, viewCount: 40,
}));
const NEARBY = Array.from({ length: 6 }, (_, i) => ({
  studioId: `s-${i}`, name: `Tinta & Alma Tattoo Collective ${i}`, slug: `s-${i}`, city: "Tirana", coverImageUrl: null,
  distanceKm: 1.5 + i, artistCount: 5, averageRating: 4.6, reviewCount: 20,
}));

test.use({ geolocation: { latitude: 41.33, longitude: 19.82 }, permissions: ["geolocation"] });

async function mocks(page: Page) {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await mockStudioPageExtras(page); // services on the studio page, and its clock pinned: it shows "Open now"
  // The fixtures' images are served locally (a 1x1 PNG): an unresolvable host made each load wait on DNS.
  await page.route("https://cdn.example.com/**", (r) => r.fulfill({ status: 200, contentType: "image/png", body: PNG }));
  await page.route("**/api/v1/public/artists/maria-silva", (r) => r.fulfill(json(ARTIST)));
  await page.route("**/api/v1/public/artists/maria-silva/reviews", (r) => r.fulfill(json({ reviews: [], averageRating: 4.5, reviewCount: 8 })));
  await page.route("**/api/v1/public/studios/tinta-alma", (r) => r.fulfill(json(STUDIO)));
  await page.route("**/api/v1/public/studios/tinta-alma/reviews", (r) => r.fulfill(json({ reviews: [], averageRating: 4.7, reviewCount: 12 })));
  await page.route("**/api/v1/public/portfolio/feed*", (r) => r.fulfill(json(FEED)));
  await page.route("**/api/v1/public/studios/nearby*", (r) => r.fulfill(json(NEARBY)));
}

const overflow = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
const tracks = (page: Page, selector: string) =>
  page.locator(selector).first().evaluate((el) => getComputedStyle(el).gridTemplateColumns.split(" ").filter(Boolean).length);

test("artist page: the side column, the quick-book bar and its padding switch together at 1100", async ({ page }) => {
  await mocks(page);
  for (const [width, beside] of [[1099, false], [1100, true]] as const) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto("/artist/maria-silva");
    await expect(page.getByRole("heading", { name: ARTIST.name })).toBeVisible();
    const layout = page.locator("aside").first().locator("..");
    expect(await layout.evaluate((el) => getComputedStyle(el).gridTemplateColumns.split(" ").length), `two columns at ${width}`).toBe(beside ? 2 : 1);
    const bar = page.getByLabel("Quick book bar");
    if (beside) await expect(bar).toBeHidden(); else await expect(bar).toBeVisible();
    // The bar's spacer ends the page and is exactly the bar's height while the bar shows, gone when it doesn't
    // (QuickBookBar; it replaced the content's pb-20, which padded the content rather than the footer).
    const spacer = page.getByTestId("quick-book-spacer");
    expect(await spacer.evaluate((el) => getComputedStyle(el).display), `spacer at ${width}`).toBe(beside ? "none" : "block");
    if (!beside) {
      const height = (sel: string) => page.locator(sel).evaluate((el) => el.getBoundingClientRect().height);
      expect(await height('[data-testid="quick-book-spacer"]')).toBe(await height('[aria-label="Quick book bar"]'));
    }
    expect(await overflow(page)).toBeLessThanOrEqual(0);
  }
});

test("artist page: the portfolio is two columns below 800 and three from 800, the same as signed in", async ({ page }) => {
  await mocks(page);
  for (const [width, cols] of [[799, "2"], [800, "3"]] as const) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto("/artist/maria-silva");
    await expect(page.getByRole("heading", { name: ARTIST.name })).toBeVisible();
    const masonry = page.locator('[class*="columns-2"]').first();
    expect(await masonry.evaluate((el) => getComputedStyle(el).columnCount), `columns at ${width}`).toBe(cols);
  }
});

test("Discover: studio cards are one column below 800, two from 800, three from 1100", async ({ page }) => {
  await mocks(page);
  for (const [width, n] of [[799, 1], [800, 2], [1099, 2], [1100, 3]] as const) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto("/discover");
    await page.getByRole("tab", { name: /studios/i }).click();
    await expect(page.getByText(NEARBY[0].name, { exact: true })).toBeVisible();
    expect(await tracks(page, '[class*="page-md:grid-cols-2"]'), `tracks at ${width}`).toBe(n);
  }
});

// REDESIGN-INK P1 (18 Dec 2026): Home joined. Its cartridge runs off the window's edge on purpose, inside an
// overflow-x: clip wrapper, so the page itself must never scroll sideways at any of the ten widths.
const ROUTES = ["/artist/maria-silva", "/s/tinta-alma", "/discover", "/"] as const;
const QUICK_BOOK_ROUTES: readonly string[] = ["/artist/maria-silva", "/s/tinta-alma"];
const WIDTHS = [320, 390, 420, 768, 799, 800, 1024, 1099, 1100, 1440] as const;

// Each route loads once and is then resized through the ten widths (media queries re-evaluate on resize, as in
// page-breakpoints.spec.ts). Thirty full loads in a row made the Windows dev server stall, leaving a white page.
test("public product pages: no sideways scroll at ten widths", async ({ page }) => {
  test.setTimeout(180_000);
  const errors: string[] = [];
  page.on("pageerror", (e) => errors.push(e.message));
  await mocks(page);
  for (const route of ROUTES) {
    await page.setViewportSize({ width: WIDTHS[0], height: 900 });
    await page.goto(route);
    await expect(page.getByRole("heading").first(), `${route} rendered nothing; page errors: ${errors.join(" | ")}`).toBeVisible({ timeout: 15_000 });
    await page.waitForLoadState("networkidle");
    for (const width of WIDTHS) {
      await page.setViewportSize({ width, height: 900 });
      await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
      expect(await overflow(page), `${route} at ${width}`).toBeLessThanOrEqual(0);
    }
  }
  expect(errors, "page errors").toEqual([]);
});

// WCAG 2.4.11: the public headers unpin on a SHORT viewport (short-viewport, max-height 30rem in index.css), not a
// narrow one. 400% zoom on 1280x1024 (320x256) and a landscape phone (844x390) unpin; a portrait phone (390x844)
// keeps its pinned header. 479/481 sit on either side of the 480px threshold. The quick-book bar stays fixed
// in every case: it is the booking path.
const HEIGHT_CASES = [
  { name: "400% zoom", width: 320, height: 256, pinned: false },
  { name: "landscape phone", width: 844, height: 390, pinned: false },
  { name: "just under the threshold", width: 390, height: 479, pinned: false },
  { name: "just over the threshold", width: 390, height: 481, pinned: true },
  { name: "portrait phone", width: 390, height: 844, pinned: true },
] as const;

test("public headers pin by viewport height, and the quick-book bar always stays pinned", async ({ page }) => {
  test.setTimeout(120_000);
  await mocks(page);
  const position = (sel: string) => page.locator(sel).first().evaluate((el) => getComputedStyle(el).position);
  for (const route of ROUTES) {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(route);
    await expect(page.getByRole("heading").first()).toBeVisible({ timeout: 15_000 });
    for (const c of HEIGHT_CASES) {
      await page.setViewportSize({ width: c.width, height: c.height });
      await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
      expect(await position("header"), `${route} header, ${c.name} (${c.width}x${c.height})`).toBe(c.pinned ? "sticky" : "relative");
      if (QUICK_BOOK_ROUTES.includes(route) && c.width < 1100) {
        expect(await position('[aria-label="Quick book bar"]'), `${route} quick-book bar, ${c.name}`).toBe("fixed");
      }
    }
  }
});

// 6e's tail: the studio page had no booking button on screen below 1100 (its Book button sits in the aside, which
// stacks after the portfolio); the artist page did. Both now use one QuickBookBar. Scrolled to the very bottom, the
// footer must sit above the bar, not under it, at both text sizes.
const QUICK_BOOK_PAGES = [
  { name: "artist", path: "/artist/maria-silva", label: "Book with Maria" },
  { name: "studio", path: "/s/tinta-alma", label: "Book an appointment" },
] as const;

for (const p of QUICK_BOOK_PAGES) {
  for (const [width, present] of [[1099, true], [1100, false]] as const) {
    test(`${p.name} page at ${width}px: the quick-book bar is ${present ? "shown" : "not shown"}`, async ({ page }) => {
      await page.setViewportSize({ width, height: 900 });
      await mocks(page);
      await page.goto(p.path);
      const bar = page.getByLabel("Quick book bar");
      if (present) {
        await expect(bar).toBeVisible();
        await expect(bar.getByRole("link", { name: p.label })).toBeVisible();
      } else {
        await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
        await expect(bar).toBeHidden();
      }
    });
  }

  for (const textSize of ["100%", "200%"] as const) {
    test(`${p.name} page at 390px, ${textSize} text: scrolled to the bottom, the footer sits above the bar`, async ({ page }) => {
      await page.setViewportSize({ width: 390, height: 800 });
      await page.addInitScript((size) => {
        document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = size; });
      }, textSize);
      await mocks(page);
      await page.goto(p.path);
      const bar = page.getByLabel("Quick book bar");
      await expect(bar).toBeVisible();
      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
      await page.waitForTimeout(200);
      const { footerBottom, barTop } = await page.evaluate(() => ({
        footerBottom: document.querySelector("footer")!.getBoundingClientRect().bottom,
        barTop: document.querySelector('[aria-label="Quick book bar"]')!.getBoundingClientRect().top,
      }));
      expect(footerBottom, "the footer ends under the bar").toBeLessThanOrEqual(barTop + 0.5);
    });

    // COOKIE-BAR-UNDER-BOOK-BAR (21 Dec): every other test here accepts the cookie notice first (mocks), which hid this.
    // On a phone the bar (z-[90]) covered the notice's last line, its Privacy Policy link and Got it; a tap meant for
    // Got it opened booking. Now the bar sits on top of the notice while it shows, and drops back once it's accepted.
    test(`${p.name} page at 390px, ${textSize} text: the bar sits on top of the cookie notice, and Got it is reachable`, async ({ page }) => {
      await page.setViewportSize({ width: 390, height: 800 });
      await page.addInitScript((size) => {
        document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = size; });
      }, textSize);
      await mocks(page);
      await page.addInitScript(() => localStorage.removeItem("cookie-consent")); // runs after mocks' accept: notice shows
      await page.goto(p.path);
      const notice = page.getByRole("region", { name: "Cookie consent" });
      const bar = page.getByLabel("Quick book bar");
      await expect(notice).toBeVisible();
      await expect(bar).toBeVisible();

      const layout = await page.evaluate(() => {
        // Per line box: at 200% text the link wraps ("Privacy / Policy"), and the middle of its overall box then falls
        // between the two pieces, on the paragraph.
        const topAt = (el: Element) => [...el.getClientRects()].every((r) => {
          const hit = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
          return !!hit && (hit === el || el.contains(hit));
        });
        const region = document.querySelector('[aria-label="Cookie consent"]')!;
        const gotIt = [...region.querySelectorAll("button")].find((b) => b.textContent?.trim() === "Got it")!;
        const privacy = region.querySelector('a[href="/privacy"]')!;
        return {
          gotItOnTop: topAt(gotIt), privacyOnTop: topAt(privacy),
          noticeTop: region.getBoundingClientRect().top, noticeBottom: region.getBoundingClientRect().bottom,
          barBottom: document.querySelector('[aria-label="Quick book bar"]')!.getBoundingClientRect().bottom,
          viewport: window.innerHeight,
        };
      });
      expect(layout.gotItOnTop, "nothing covers Got it").toBe(true);
      expect(layout.privacyOnTop, "nothing covers the Privacy Policy link").toBe(true);
      expect(layout.barBottom, "the bar ends where the notice starts").toBeCloseTo(layout.noticeTop, 0);
      expect(layout.noticeBottom, "the notice keeps the bottom of the screen").toBeCloseTo(layout.viewport, 0);

      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
      await page.waitForTimeout(200);
      const end = await page.evaluate(() => ({
        footerBottom: document.querySelector("footer")!.getBoundingClientRect().bottom,
        barTop: document.querySelector('[aria-label="Quick book bar"]')!.getBoundingClientRect().top,
      }));
      expect(end.footerBottom, "scrolled to the end, the footer clears both bars").toBeLessThanOrEqual(end.barTop + 0.5);

      // A real pointer click: Playwright refuses it if another element would receive it.
      await notice.getByRole("button", { name: "Got it" }).click();
      await expect(notice).toBeHidden();
      await expect.poll(() => bar.evaluate((el) => Math.round(window.innerHeight - el.getBoundingClientRect().bottom)),
        { message: "with the notice gone, the bar is back at the bottom" }).toBe(0);
    });
  }
}

test("studio page: no quick-book bar when the studio has the booking button turned off", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await mocks(page);
  await page.route("**/api/v1/public/studios/tinta-alma", (r) => r.fulfill(json({ ...STUDIO, showBookingCta: false })));
  await page.goto("/s/tinta-alma");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await expect(page.getByLabel("Quick book bar")).toHaveCount(0);
});
