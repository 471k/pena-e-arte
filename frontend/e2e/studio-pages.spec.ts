import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { answerOutsideRequests, mockApiFallback } from "./helpers";

// STUDIO-PAGES (22 Dec 2026): the six pages for studios in the ink look, with their own header, and the new /features.
// What a page says is in the unit tests; here is what only a browser knows: sizes, edges, order of focus and contrast.

const PAGES = ["/features", "/pricing", "/faq", "/use/booking", "/use/deposits", "/use/consent-forms"];
const WIDTHS = [1440, 1024, 768, 390, 320];

const plan = (name: string, monthly: number, extra: Record<string, unknown> = {}) => ({
  name, currency: "ALL", prices: monthly === 0 ? [{ interval: "Monthly", price: 0 }] : [{ interval: "Monthly", price: monthly }, { interval: "Yearly", price: monthly * 10 }],
  yearlyMonthsFree: monthly === 0 ? null : 2, allowBrandingRemoval: monthly > 2000, allowMarketingCampaigns: monthly > 2000, allowApiAccess: monthly > 4500,
  maxArtists: 1, maxAppointmentsPerMonth: monthly === 0 ? 20 : null, maxNotificationsPerMonth: 150, maxStorageGb: 5, maxLocations: null, ...extra,
});

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/public/plans", (route) => route.fulfill({
    status: 200, contentType: "application/json",
    body: JSON.stringify([plan("Free", 0), plan("Solo", 2000), plan("Studio", 4500, { maxArtists: 5 }), plan("Studio Plus", 9000, { maxArtists: null })]),
  }));
});

const h1 = (page: Page) => page.getByRole("heading", { level: 1 });
async function open(page: Page, path: string) {
  await page.goto(path);
  await expect(h1(page)).toBeVisible();
  if (path === "/pricing") await expect(page.getByRole("heading", { level: 2, name: "Studio Plus" })).toBeVisible();
  await page.evaluate(() => document.fonts.ready);
}

for (const path of PAGES) {
  test(`${path}: nothing runs past the screen, one header row, the logo and the h1 on one line, 44px links`, async ({ page }) => {
    await open(page, path);
    const wrong: string[] = [];
    for (const width of WIDTHS) {
      await page.setViewportSize({ width, height: 900 });
      const found = await page.evaluate((wide) => {
        const left = (el: Element) => el.getBoundingClientRect().left;
        const header = document.querySelector("header")!;
        const logo = Array.from(header.querySelectorAll('a[aria-label^="TattooOS"] span')).find((el) => el.getClientRects().length > 0)!;
        // A link in a sentence is as tall as its line; everything else is a target of its own.
        const small = Array.from(document.querySelectorAll<HTMLElement>("a, button"))
          .filter((el) => el.getClientRects().length > 0 && !el.closest("p, dd, [role=region]") && !el.classList.contains("sr-only"))
          .filter((el) => el.getBoundingClientRect().height < 43.5)
          .map((el) => `${el.textContent?.trim().slice(0, 40)} ${Math.round(el.getBoundingClientRect().height)}px`);
        return {
          sideways: document.documentElement.scrollWidth - document.documentElement.clientWidth,
          header: Math.round(header.getBoundingClientRect().height),
          offLine: wide ? Math.round(Math.abs(left(logo) - left(document.querySelector("h1")!))) : 0,
          small,
        };
      }, width >= 900);
      const asked = { sideways: 0, header: width >= 900 ? 65 : 57, offLine: 0, small: [] };
      if (JSON.stringify(found) !== JSON.stringify(asked)) wrong.push(`${width}px: ${JSON.stringify(found)}`);
    }
    expect(wrong).toEqual([]);
  });

  test(`${path}: axe finds nothing, wide and on a phone`, async ({ page }) => {
    await open(page, path);
    for (const width of [1440, 390]) {
      await page.setViewportSize({ width, height: 900 });
      const { violations } = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]).analyze();
      expect(violations.map((v) => `${width}px ${v.id}: ${v.nodes[0]?.html}`)).toEqual([]);
    }
  });
}

test("the first Tab stop skips the header", async ({ page }) => {
  await open(page, "/faq");
  await page.keyboard.press("Tab");
  await expect(page.getByRole("link", { name: "Skip to content" })).toBeFocused();
  await page.keyboard.press("Enter");
  await page.keyboard.press("Tab");
  await expect(page.getByRole("main").getByRole("button").first()).toBeFocused();
});

test("/features: the buttons are on the first screen", async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 650 });
  await open(page, "/features");
  const main = page.getByRole("main");
  await expect(main.getByRole("link", { name: "Start your free trial" }).first()).toBeInViewport({ ratio: 1 });
  await expect(main.getByRole("link", { name: "See pricing" }).first()).toBeInViewport({ ratio: 1 });
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(main.getByRole("link", { name: "Start your free trial" }).first()).toBeInViewport({ ratio: 1 });
});

for (const [width, height] of [[1440, 900], [390, 844]] as const) {
  test(`/features at ${width}px: each jump link lands with its heading in sight, under the header`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await open(page, "/features");
    for (const name of ["Get booked", "Get paid", "Prepare the session", "Run the studio"]) {
      await page.evaluate(() => window.scrollTo(0, 0));
      await page.getByRole("navigation", { name: "On this page" }).getByRole("link", { name }).click();
      const heading = page.getByRole("heading", { level: 2, name });
      await expect(heading).toBeFocused();
      await expect(heading).toBeInViewport({ ratio: 1 });
      const header = (await page.getByRole("banner").boundingBox())!;
      expect((await heading.boundingBox())!.y, name).toBeGreaterThanOrEqual(header.y + header.height);
    }
  });
}

// Which of the lazy pictures further down are fetched before any scrolling is the browser's choice: Chromium looks 1,250px
// ahead on a good connection and 3,000px on one it doesn't know yet.
test("/features on a phone: the first screen's picture weighs at most 60 KB, the others wait, and each loads", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  const loaded = new Map<string, number>();
  page.on("response", async (response) => {
    if (response.url().includes("/images/")) loaded.set(new URL(response.url()).pathname, (await response.body()).length);
  });
  await open(page, "/features");
  await page.waitForLoadState("networkidle");
  const shown = page.locator("main img:visible");
  const onFirstScreen = await shown.evaluateAll((images: HTMLImageElement[]) => images
    .filter((img) => img.getBoundingClientRect().top < innerHeight || img.loading !== "lazy")
    .map((img) => new URL(img.currentSrc).pathname));
  expect(onFirstScreen).toEqual(["/images/features/schedule-phone-780.webp"]);
  expect(loaded.get(onFirstScreen[0])).toBeLessThanOrEqual(60_000);

  for (let i = 0; i < await shown.count(); i++) {
    await shown.nth(i).scrollIntoViewIfNeeded();
    await expect.poll(() => shown.nth(i).evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth > 0)).toBe(true);
  }
  // The second picture of a pair isn't shown on a phone, so it isn't fetched either.
  expect(loaded.has("/images/features/services-780.webp")).toBe(false);
  expect(loaded.has("/images/features/consent-form-780.webp")).toBe(false);
});
