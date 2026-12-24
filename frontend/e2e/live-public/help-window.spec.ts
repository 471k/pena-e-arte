import { test, expect, type Locator, type Page } from "@playwright/test";
import { collectErrors } from "./consoleErrors";

// SUPPORT-ASSISTANT 16.1 (24 Dec 2026): the help window on a deployed site, for a visitor. Read-only: it opens, searches
// and reads; nothing is sent. No studio is named here: the studio page is the first one on Discover. A site with none there
// (production, 24 Dec 2026) needs the end of a studio page's address in PLAYWRIGHT_STUDIO_SLUG.

async function open(page: Page): Promise<Locator> {
  await page.getByRole("button", { name: "Open help" }).click();
  const help = page.getByRole("dialog", { name: "Help" });
  await expect(help.getByRole("tab", { name: "All articles" })).toBeVisible();
  return help;
}

const isOnTop = (element: Locator): Promise<boolean> => element.evaluate((el) => {
  const r = el.getBoundingClientRect();
  const hit = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
  return hit !== null && (hit === el || el.contains(hit));
});

async function aStudioPage(page: Page): Promise<string> {
  if (process.env.PLAYWRIGHT_STUDIO_SLUG) return `/s/${process.env.PLAYWRIGHT_STUDIO_SLUG}`;
  const answer = await page.request.get("/api/v1/public/studios/nearby?lat=41.3275&lng=19.8187&radiusKm=20000");
  const studios = (await answer.json()) as { slug: string }[];
  expect(studios.length, "no studio on this site's Discover: set PLAYWRIGHT_STUDIO_SLUG").toBeGreaterThan(0);
  return `/s/${studios[0].slug}`;
}

/** Whether a visitor writes in the window here, or is led to the contact page. */
async function takesRequests(page: Page): Promise<boolean> {
  const answer = await page.request.get("/api/v1/support/guest/config");
  return ((await answer.json()) as { guestRequestsEnabled: boolean }).guestRequestsEnabled;
}

for (const name of ["Home", "Discover", "Pricing", "a studio page"] as const) {
  test(`${name}: Help opens, finds an article and leads to a person @phone`, async ({ page }) => {
    const errors: string[] = collectErrors(page);
    const path: string = name === "Home" ? "/" : name === "Discover" ? "/discover" : name === "Pricing" ? "/pricing" : await aStudioPage(page);
    await page.goto(path);
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();

    const help = await open(page);
    await help.getByRole("searchbox", { name: "Search help" }).fill("password");
    await help.getByRole("button", { name: /password/i }).first().click();
    await expect(help.locator("[data-article-title]")).toBeVisible();
    if (await takesRequests(page)) {
      await help.getByRole("button", { name: "Talk to a person" }).click();
      await expect(page.getByRole("dialog", { name: "Talk to a person" }).getByLabel("Your email")).toBeVisible();
    } else {
      await help.getByRole("link", { name: "Talk to a person" }).click();
      await expect(page).toHaveURL(/\/contact$/);
      await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
    }
    expect(errors).toEqual([]);
  });
}

test("a studio page: the help button leaves Book free, with the cookie notice open and closed @phone", async ({ page }) => {
  await page.goto(await aStudioPage(page));
  const book = page.getByRole("region", { name: "Quick book bar" }).getByRole("link");
  const notice = page.getByRole("button", { name: "Got it" });
  await expect(page.getByRole("button", { name: "Open help" })).toBeVisible();
  await expect(notice).toBeVisible();
  expect(await isOnTop(notice)).toBe(true);
  if (await book.isVisible()) expect(await isOnTop(book)).toBe(true);
  await notice.click();
  await expect(notice).toHaveCount(0);
  if (await book.isVisible()) await expect.poll(() => isOnTop(book)).toBe(true);
});

test("inside another site's frame there is no help button", async ({ page }) => {
  const studio: string = await aStudioPage(page);
  await page.goto(studio.replace(/^\/s\//, "/embed/"));
  await page.waitForLoadState("networkidle");
  await expect(page.locator("[data-help-button]")).toHaveCount(0);
});
