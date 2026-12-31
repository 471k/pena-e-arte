import { test, expect, type Page } from "@playwright/test";
import { CLIENT_TOKEN, answerOutsideRequests, loginAs, mockApiFallback } from "./helpers";

// HEADER-TWO-ROWS (26 Dec 2026): at ordinary text size the logo and the links of the public pages' headers stood in two
// rows from 390 to 447px on Discover and from 416 to 471px on Home, Contact and the legal pages, because the logo with the
// name came back before there was room for it. One row from 360px up, signed out and signed in. At 320px four links don't fit
// beside any logo, so there it stays at two rows. With large text the header may still wrap (signed-in-shell.spec.ts and
// headerContainers.test.ts hold what it does then). 464 and 488px are where the logo with the name comes back: this runs
// on CI's Linux too, which rounds the letters' widths and needs about 3px more than Windows.

const WIDTHS = [320, 360, 390, 412, 430, 447, 448, 463, 464, 487, 488, 768] as const;

/** How far apart, vertically, the middles of the header's logo and links are, and how far the page moves sideways. */
const spread = (page: Page): Promise<{ rows: number; sideways: number }> => page.evaluate(() => {
  const header = document.querySelector("header:has(a[aria-label='TattooOS \u2014 Home'])")!;
  const middles: number[] = Array.from(header.querySelectorAll("a, button"))
    .map((e) => e.getBoundingClientRect()).filter((r) => r.width > 0 && r.height > 0).map((r) => r.top + r.height / 2);
  return {
    rows: Math.round(Math.max(...middles) - Math.min(...middles)),
    sideways: document.documentElement.scrollWidth - document.documentElement.clientWidth,
  };
});

async function prepare(page: Page): Promise<void> {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
}

async function expectOneRow(page: Page, path: string, signedIn: boolean): Promise<void> {
  await page.goto(path);
  const link = page.getByRole("navigation", { name: "Site navigation" });
  await expect(signedIn ? link.getByRole("button") : link.getByRole("link", { name: "Sign in" })).toBeVisible();
  for (const width of WIDTHS) {
    await page.setViewportSize({ width, height: 800 });
    if (width >= 360) await expect.poll(async () => (await spread(page)).rows, { message: `${path} at ${width}px` }).toBeLessThanOrEqual(2);
    expect((await spread(page)).sideways, `${path} at ${width}px`).toBeLessThanOrEqual(0);
  }
}

test("signed out: one row from 360px up", async ({ page }) => {
  await prepare(page);
  for (const path of ["/discover", "/", "/contact", "/privacy"]) await expectOneRow(page, path, false);
});

test("signed in: one row from 360px up", async ({ page }) => {
  await prepare(page);
  await loginAs(page, CLIENT_TOKEN, "ana@example.com", /^(?!.*\/login).+/);
  for (const path of ["/discover", "/contact", "/privacy"]) await expectOneRow(page, path, true);
});
