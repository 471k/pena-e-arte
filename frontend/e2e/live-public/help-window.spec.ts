import { test, expect, type Locator, type Page } from "@playwright/test";
import { collectErrors } from "./consoleErrors";

// SUPPORT-ASSISTANT 16.1 (24 Dec 2026): the help window on a deployed site, for a visitor. Read-only: it opens, searches
// and reads; nothing is sent. No studio is named here: the studio page is the first one Discover links to.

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

/** The address of the first studio on Discover, whatever is published there. */
async function aStudioPage(page: Page): Promise<string> {
  await page.goto("/discover");
  const link = page.locator('a[href^="/s/"]').first();
  await expect(link).toBeAttached();
  return new URL((await link.getAttribute("href"))!, page.url()).pathname;
}

for (const name of ["Home", "Discover", "Pricing", "a studio page"] as const) {
  test(`${name}: Help opens, finds an article and leads to a person @phone`, async ({ page }) => {
    const errors: string[] = collectErrors(page);
    const path: string = name === "Home" ? "/" : name === "Discover" ? "/discover" : name === "Pricing" ? "/pricing" : await aStudioPage(page);
    await page.goto(path);
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();

    const help = await open(page);
    await help.getByRole("searchbox", { name: "Search help" }).fill("deposit");
    await help.getByRole("button", { name: /deposit/i }).first().click();
    await expect(help.locator("[data-article-title]")).toBeVisible();
    await help.getByRole("link", { name: "Talk to a person" }).click();

    await expect(page).toHaveURL(/\/contact$/);
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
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
