import { test, expect, type Page } from "@playwright/test";
import { answerOutsideRequests, mockApiFallback } from "./helpers";

// A page opened by its address starts at its top, whatever was open in the tab before (25 Dec 2026: Home opened halfway
// down after Pricing). Inside the app, going back still returns to where the reader was.

const depth = (page: Page): Promise<number> => page.evaluate(() => Math.round(window.scrollY));

/** Scrolls until the page is really that deep: its sections load one after another and make it longer. */
async function scrollDown(page: Page): Promise<number> {
  await expect.poll(async () => {
    await page.evaluate(() => window.scrollTo({ top: 900, behavior: "instant" }));
    return depth(page);
  }).toBeGreaterThan(600);
  return depth(page);
}

test("opened by address: at the top; back inside the app: where the reader was", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);

  await page.goto("/privacy");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await scrollDown(page);

  // Home is in the first script, so its full height is there at once: the page the old position could reach.
  await page.goto("/");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  // The old position came a moment after the page itself, so "still at the top" needs a moment too.
  await page.waitForFunction(() => window.history.scrollRestoration === "manual");
  await page.waitForTimeout(700);
  expect(await depth(page)).toBe(0);

  // Inside the app: a link starts at the top, back returns to the depth it was left at.
  const left = await scrollDown(page);
  await page.getByRole("contentinfo").getByRole("link", { name: "Contact" }).first().evaluate((link: HTMLElement) => link.click());
  await expect(page).toHaveURL(/\/contact$/);
  await expect.poll(() => depth(page)).toBe(0);
  await page.goBack();
  await expect(page).toHaveURL(/\/$/);
  await expect.poll(() => depth(page)).toBeGreaterThan(left - 200);
});
