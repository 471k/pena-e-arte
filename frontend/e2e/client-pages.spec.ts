import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import {
  answerOutsideRequests, CLIENT_TOKEN, loginAs, mockApiFallback, mockPublicArtist, mockPublicStudio,
  PUBLIC_ARTIST_FIXTURE, PUBLIC_STUDIO_FIXTURE,
} from "./helpers";

// STUDIO-ARTIST-BOOK (23 Dec 2026): a studio's and an artist's page in Home's ink look. What they say is in the unit
// tests; here is what only a browser knows: sizes, edges, what is pinned, what moves and contrast. Both Chromium projects
// run this, so every check is made on a light and on a dark device.

const json = (value: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(value) });
const STUDIO = "/s/tinta-alma";
const ARTIST = "/artist/rafaela-costa";
const INK = "rgb(18, 15, 21)";

const studioIs = (page: Page, change: object) =>
  page.route("**/api/v1/public/studios/tinta-alma", (route) => route.fulfill(json({ ...PUBLIC_STUDIO_FIXTURE, ...change })));
const artistIs = (page: Page, change: object) =>
  page.route("**/api/v1/public/artists/rafaela-costa", (route) => route.fulfill(json({ ...PUBLIC_ARTIST_FIXTURE, ...change })));
const noServices = (page: Page) => page.route("**/api/v1/public/studios/tinta-alma/booking/services", (route) => route.fulfill(json([])));
const BARE = { coverImageUrl: null, logoUrl: null, description: null, galleryImages: [], reviewCount: 0, averageRating: null };
const NOBODY = { artists: [], showBookingCta: false };

/** Every state the design shows: [name, address, what the server says, h1]. */
const STATES: ReadonlyArray<readonly [name: string, path: string, set: (page: Page) => Promise<void>, h1: string]> = [
  ["a studio with everything", STUDIO, async () => undefined, PUBLIC_STUDIO_FIXTURE.name],
  ["a studio that is just starting, one artist", STUDIO, async (page) => {
    await noServices(page);
    await studioIs(page, { ...BARE, hours: [], artists: [PUBLIC_STUDIO_FIXTURE.artists[1]], socialLinks: [], phoneNumber: null, upcomingClosures: [] });
  }, PUBLIC_STUDIO_FIXTURE.name],
  ["a studio where nobody can be booked", STUDIO, async (page) => { await studioIs(page, { ...BARE, ...NOBODY }); }, PUBLIC_STUDIO_FIXTURE.name],
  ["an artist with everything", ARTIST, async () => undefined, PUBLIC_ARTIST_FIXTURE.name],
  ["an artist without a portfolio", ARTIST, async (page) => { await artistIs(page, { portfolioImages: [], reviewCount: 0, averageRating: null }); }, PUBLIC_ARTIST_FIXTURE.name],
  ["an artist who can't be booked, on their own page", ARTIST, async (page) => {
    await artistIs(page, { portfolioImages: [], isOwnProfile: true, listedOnDiscover: false, bio: null, showBookingCta: false });
  }, PUBLIC_ARTIST_FIXTURE.name],
  ["a studio that isn't there", STUDIO, async (page) => {
    await page.route("**/api/v1/public/studios/tinta-alma", (route) => route.fulfill(json({ status: 404 }, 404)));
  }, "We can’t find this studio"],
  ["an artist who isn't there", ARTIST, async (page) => {
    await page.route("**/api/v1/public/artists/rafaela-costa", (route) => route.fulfill(json({ status: 404 }, 404)));
  }, "We can’t find this artist"],
  ["a page that didn't load", STUDIO, async (page) => {
    await page.route("**/api/v1/public/studios/tinta-alma", (route) => route.fulfill(json({ status: 500 }, 500)));
  }, "This page didn’t load"],
];

async function open(page: Page, [, path, set, h1]: (typeof STATES)[number], { notice = false, text = "100%" } = {}) {
  if (!notice) await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.addInitScript((size) => {
    document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = size; });
  }, text);
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await mockPublicStudio(page);
  await mockPublicArtist(page);
  await set(page);
  await page.goto(path);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(h1);
  await page.waitForLoadState("networkidle");
  await page.evaluate(() => document.fonts.ready);
}

const settle = (page: Page) => page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));

/** Every box and every line of text that ends past the screen, hidden text aside. */
const pastTheScreen = (page: Page) => page.evaluate(() => {
  const vw = document.documentElement.clientWidth;
  const past: string[] = [];
  const say = (node: Node) => (node.textContent ?? "").trim().slice(0, 30);
  for (const el of document.body.querySelectorAll("*")) {
    if (el.closest(".sr-only")) continue;
    const box = el.getBoundingClientRect();
    if (box.width > 0 && box.right > vw + 0.5) past.push(`${el.tagName} "${say(el)}"`);
  }
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n = walker.nextNode(); n; n = walker.nextNode()) {
    if (n.parentElement?.closest(".sr-only, script, style")) continue;
    const range = document.createRange();
    range.selectNodeContents(n);
    if ([...range.getClientRects()].some((r) => r.width > 0 && r.right > vw + 0.5)) past.push(`text "${say(n)}"`);
  }
  if (document.documentElement.scrollWidth > vw) past.push("the page scrolls sideways");
  return past;
});

for (const state of STATES) {
  test(`${state[0]}: ink, on the logo's line, 44px targets, 14px text at least, nothing past the screen`, async ({ page }) => {
    await open(page, state);
    const wrong: string[] = [];
    for (const width of [1440, 1100, 1099, 768, 390, 320]) {
      await page.setViewportSize({ width, height: 900 });
      await settle(page);
      const found = await page.evaluate(() => {
        const shown = (el: Element) => el.getClientRects().length > 0 && !el.closest(".sr-only") && getComputedStyle(el).visibility !== "hidden";
        const left = (el: Element) => el.getBoundingClientRect().left;
        const header = document.querySelector("header")!;
        const logo = [...header.querySelectorAll('a[aria-label^="TattooOS"] span')].find(shown)!;
        // The name stands beside a square or a photo where there is one: then that is what stands on the line.
        const h1 = document.querySelector("h1")!;
        const row = h1.parentElement!.parentElement!;
        const first = getComputedStyle(row).display === "flex" || row.firstElementChild?.contains(h1) === false ? row.firstElementChild! : h1;
        // A link in a sentence is as tall as its line; everything else is a target of its own.
        const small = [...document.querySelectorAll<HTMLElement>("a, button, summary, select, textarea")]
          .filter((el) => shown(el) && !el.closest("p"))
          .filter((el) => el.getBoundingClientRect().height < 43.5)
          .map((el) => `${el.textContent?.trim().slice(0, 40) || el.ariaLabel} ${Math.round(el.getBoundingClientRect().height)}px`);
        const tiny = new Set<string>();
        const walker = document.createTreeWalker(document.querySelector("main")!, NodeFilter.SHOW_TEXT);
        for (let n = walker.nextNode(); n; n = walker.nextNode()) {
          const parent = n.parentElement!;
          if (n.textContent?.trim() && shown(parent) && parseFloat(getComputedStyle(parent).fontSize) < 14) tiny.add(n.textContent.trim().slice(0, 30));
        }
        return {
          ground: getComputedStyle(document.querySelector("[data-client-page]")!).backgroundColor,
          header: Math.round(header.getBoundingClientRect().height),
          offLine: Math.round(Math.abs(left(logo) - left(first))),
          small, tiny: [...tiny],
        };
      });
      const all = { ...found, past: await pastTheScreen(page) };
      if (JSON.stringify(all) !== JSON.stringify({ ground: INK, header: 65, offLine: 0, small: [], tiny: [], past: [] })) wrong.push(`${width}px: ${JSON.stringify(all)}`);
    }
    expect(wrong).toEqual([]);
  });

  test(`${state[0]}: axe finds nothing, wide and on a phone`, async ({ page }) => {
    await open(page, state);
    for (const width of [1440, 390]) {
      await page.setViewportSize({ width, height: 900 });
      const summary = page.locator("details:not([open]) summary").first();
      if (await summary.isVisible()) await summary.click();
      const { violations } = await new AxeBuilder({ page })
        .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"]).analyze();
      expect(violations.map((v) => `${width}px ${v.id}: ${v.nodes.map((n) => n.html.slice(0, 160)).join(" | ")}`)).toEqual([]);
    }
  });

  test(`${state[0]}: at 200% text nothing runs past a small phone`, async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 640 });
    await open(page, state, { text: "200%" });
    const summary = page.locator("details summary").first();
    if (await summary.isVisible()) await summary.click();
    for (const width of [320, 360]) {
      await page.setViewportSize({ width, height: 640 });
      await settle(page);
      expect(await pastTheScreen(page), `${width}px`).toEqual([]);
    }
  });
}

const [FULL_STUDIO, , , FULL_ARTIST] = STATES;

/** What is left between what is pinned at the top and what stands at the bottom, scrolled into the page. */
const freeSpace = (page: Page) => page.evaluate(async () => {
  window.scrollTo(0, 900);
  await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
  const box = (selector: string) => {
    const el = document.querySelector(selector);
    return el && el.getClientRects().length > 0 ? el.getBoundingClientRect() : null;
  };
  const top = Math.max(0, box("header")!.bottom);
  const bottom = Math.min(window.innerHeight, ...["[aria-label='Quick book bar']", "[aria-label='Cookie consent']"].map((s) => box(s)?.top ?? window.innerHeight));
  return bottom - top;
});

for (const state of [FULL_STUDIO, FULL_ARTIST]) {
  // Before, the header, the Book bar and the notice left 6px of a small phone at 200% text.
  for (const [width, height, text, notice, atLeast] of [
    [320, 568, "100%", true, 280], [320, 568, "200%", true, 100], [320, 568, "200%", false, 568],
    [390, 664, "100%", true, 380], [390, 664, "200%", true, 250], [390, 664, "200%", false, 664],
  ] as const) {
    test(`${state[1]} at ${width}×${height}, ${text} text, cookie notice ${notice ? "open" : "closed"}: at least ${atLeast}px of the page`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await open(page, state, { notice, text });
      const region = page.getByRole("region", { name: "Cookie consent" });
      await expect(region).toHaveCount(notice ? 1 : 0);
      expect(await freeSpace(page)).toBeGreaterThanOrEqual(atLeast);

      // At the very end, the footer ends above whatever stands at the bottom.
      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
      await settle(page);
      expect(await page.evaluate(() => {
        const tops = ["[aria-label='Quick book bar']", "[aria-label='Cookie consent']"].map((s) => document.querySelector(s))
          .filter((el): el is Element => !!el && el.getClientRects().length > 0).map((el) => el.getBoundingClientRect().top);
        return document.querySelector("footer")!.getBoundingClientRect().bottom - Math.min(window.innerHeight, ...tops);
      }), "the footer ends under something").toBeLessThanOrEqual(0.5);

      if (notice) {
        await region.getByRole("button", { name: "Got it" }).click(); // refused if anything covers it
        await expect(region).toBeHidden();
      }
    });
  }

  test(`${state[1]}: exactly one Book button at every width and text size, always there on a phone`, async ({ page }) => {
    await open(page, state);
    const name = state[1] === STUDIO ? "Book an appointment" : "Book with Rafaela";
    const wrong: string[] = [];
    for (const width of [320, 390, 768, 1099, 1100, 1440]) {
      for (const size of ["100%", "125%", "150%", "200%"]) {
        await page.setViewportSize({ width, height: 800 });
        await page.evaluate((value) => { document.documentElement.style.fontSize = value; }, size);
        await settle(page);
        const count = await page.getByRole("link", { name, exact: true }).locator("visible=true").count();
        if (count !== 1) wrong.push(`${width}px at ${size}: ${count}`);
      }
    }
    expect(wrong).toEqual([]);
  });

  // Both a visitor on the studio's clock and one on another: only the second is told whose time it is.
  for (const timezoneId of ["Europe/Tirane", "UTC"]) test.describe(`from ${timezoneId}`, () => {
    test.use({ timezoneId });
    test(`${state[1]}: the Book button stands still when the next open time arrives`, async ({ page }) => {
      for (const width of [1440, 390]) {
        let release: () => void = () => undefined;
        const held = new Promise<void>((resolve) => { release = resolve; });
        await page.setViewportSize({ width, height: 900 });
        await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
        await answerOutsideRequests(page);
        await mockApiFallback(page);
        await mockPublicStudio(page);
        await mockPublicArtist(page);
        await page.route("**/booking/available-slots*", async (route) => {
          await held;
          await route.fulfill(json({ slots: [], nextAvailable: "2026-12-23T09:00:00Z" }));
        });
        await page.goto(state[1]);
        await expect(page.getByTestId("next-open-time-loading").locator("visible=true")).toHaveCount(1);
        await page.evaluate(() => document.fonts.ready);
        // What stands under the time: the Book button in the card; on a phone the hours, or the portfolio.
        const under = width === 1440
          ? page.getByRole("link", { name: /^Book (an appointment|with Rafaela)$/ }).locator("visible=true").first()
          : page.locator("details summary, #portfolio-heading").first();
        const before = await under.boundingBox();
        release();
        await expect(page.getByText("Wed 23 Dec, 10:00").locator("visible=true")).toHaveCount(1);
        expect(await under.boundingBox(), `${width}px`).toEqual(before);
      }
    });
  });
}

// The header asks for its width in rem, so whatever makes it wrap (a narrow window or large text) also lets it go: never
// pinned on two rows, and always pinned from the width ClientPageHeader names.
for (const [signedIn, pinnedFrom] of [[false, 20], [true, 12]] as const) {
  test(`the header is pinned only while it is one row, ${signedIn ? "signed in" : "signed out"}`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await answerOutsideRequests(page);
    await mockApiFallback(page);
    await mockPublicStudio(page);
    if (signedIn) await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto(STUDIO);
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
    await page.evaluate(() => document.fonts.ready);
    const wrong: string[] = [];
    for (const size of [100, 125, 150, 175, 200]) {
      await page.evaluate((value) => { document.documentElement.style.fontSize = `${value}%`; }, size);
      for (const width of [320, 336, 344, 360, 376, 382, 386, 390, 412, 430, 480, 560, 638, 642, 720, 800]) {
        await page.setViewportSize({ width, height: 900 });
        await settle(page);
        const { rows, pinned, past } = await page.evaluate(() => {
          const header = document.querySelector("header")!;
          const items = [...header.querySelectorAll("a, button")].filter((el) => el.getClientRects().length > 0).map((el) => el.getBoundingClientRect());
          // One row: all their middles are on one line. (Not "they overlap": the logo's tap area reaches a little into
          // the row under it.)
          const middles = items.map((r) => (r.top + r.bottom) / 2);
          return {
            rows: Math.max(...middles) - Math.min(...middles) < 8 ? 1 : 2,
            pinned: getComputedStyle(header).position === "sticky",
            past: items.some((r) => r.right > document.documentElement.clientWidth + 0.5),
          };
        });
        const rem = width / (16 * size / 100);
        if (past || (rem >= pinnedFrom && !pinned) || (pinned && rows > 1)) {
          wrong.push(`${width}px at ${size}% (${rem.toFixed(1)}rem): ${rows} row(s), pinned ${pinned}, past the screen ${past}`);
        }
      }
    }
    expect(wrong).toEqual([]);
  });
}

test("Try again keeps the keyboard's place while it works, and the page comes when the server answers", async ({ page }) => {
  await open(page, STATES[8]);
  let release: () => void = () => undefined;
  const held = new Promise<void>((resolve) => { release = resolve; });
  await page.route("**/api/v1/public/studios/tinta-alma", async (route) => {
    await held;
    await route.fulfill(json(PUBLIC_STUDIO_FIXTURE));
  });
  await page.getByRole("button", { name: "Try again" }).focus();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("button", { name: "Trying again…" })).toBeFocused();
  release();
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(PUBLIC_STUDIO_FIXTURE.name);
});

test("an artist's photo opens large and closes with a button big enough to tap", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await open(page, FULL_ARTIST);
  await page.getByRole("button", { name: "View portfolio image 1 of 6" }).click();
  const dialog = page.getByRole("dialog");
  await expect(dialog).toBeVisible();
  const close = dialog.getByRole("button", { name: /close/i }).locator("visible=true").first();
  const box = (await close.boundingBox())!;
  expect(Math.min(box.width, box.height)).toBeGreaterThanOrEqual(44);
  const { violations } = await new AxeBuilder({ page }).include('[role="dialog"]').analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes[0]?.html}`)).toEqual([]);
  await close.click();
  await expect(dialog).toBeHidden();
});
