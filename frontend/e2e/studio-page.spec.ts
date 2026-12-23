import { test, expect, type Page } from "@playwright/test";
import { ARTIST_ID, mockApiFallback, mockPublicStudio, PUBLIC_STUDIO_FIXTURE } from "./helpers";

// STUDIO-PAGE (22 Dec 2026): what only a real layout can show about /s/<slug>. Its words and states are unit-tested
// in StudioPortfolioPage.test.tsx; its sideways-scroll widths at normal text are in public-page-breakpoints.spec.ts.

const json = (value: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(value) });

async function open(page: Page, width: number, height: number, textSize?: string) {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (textSize) {
    await page.addInitScript((size) => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = size; });
    }, textSize);
  }
  await page.setViewportSize({ width, height });
  await mockApiFallback(page);
  await mockPublicStudio(page);
  await page.goto("/s/tinta-alma");
  await expect(page.getByRole("heading", { level: 1, name: PUBLIC_STUDIO_FIXTURE.name })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Services" })).toBeVisible();
}

test("on a 1366×768 laptop the pinned card ends inside the window, with the next open time, seven days and a closure", async ({ page }) => {
  await open(page, 1366, 768);
  const panel = page.locator('[class*="page-lg:sticky"]');
  await expect(panel.getByText("Wed 23 Dec, 10:00")).toBeVisible();
  await expect(panel.getByRole("region", { name: "Hours" }).getByRole("listitem")).toHaveCount(7);
  await expect(panel.getByText("Open until 19:00")).toBeVisible();
  await expect(panel.getByText("Closed 24–26 Dec")).toBeVisible();
  // Scrolled into the page, where the panel is pinned: a panel taller than the window would hide its own end.
  await page.evaluate(() => window.scrollTo(0, 600));
  await expect.poll(() => panel.evaluate((side) => {
    const box = side.getBoundingClientRect();
    return box.top >= document.querySelector("header")!.getBoundingClientRect().bottom && box.bottom <= window.innerHeight;
  }), { message: "the panel is cut off" }).toBe(true);
});

// White text on a photo that may be white itself. axe reports text over an image as "can't tell", so this measures it:
// every line of text in the top must lie on the flat dark layer, and that layer must be dark enough over pure white.
test("over a cover photo, every line of the top sits on a layer that keeps white text above 4.5:1", async ({ page }) => {
  for (const width of [1440, 390]) {
    await open(page, width, 900);
    const { alpha, outside } = await page.locator("h1").evaluate((h1) => {
      let layer: HTMLElement | null = h1.parentElement;
      while (layer && getComputedStyle(layer).backgroundColor === "rgba(0, 0, 0, 0)") layer = layer.parentElement;
      const canvas = document.createElement("canvas");
      canvas.width = canvas.height = 1;
      const context = canvas.getContext("2d")!;
      context.fillStyle = getComputedStyle(layer!).backgroundColor; // may be written as color-mix or oklab
      context.fillRect(0, 0, 1, 1);
      const box = layer!.getBoundingClientRect();
      const walker = document.createTreeWalker(layer!, NodeFilter.SHOW_TEXT);
      const outside: string[] = [];
      for (let n = walker.nextNode(); n; n = walker.nextNode()) {
        const range = document.createRange();
        range.selectNodeContents(n);
        if ([...range.getClientRects()].some((r) => r.top < box.top || r.bottom > box.bottom + 0.5)) outside.push(n.textContent ?? "");
      }
      return { alpha: context.getImageData(0, 0, 1, 1).data[3] / 255, outside };
    });
    expect(outside, `text outside the dark layer at ${width}px`).toEqual([]);
    const channel = (1 - alpha) * 255 / 255;                       // black at `alpha` over pure white
    const luminance = channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
    expect(1.05 / (luminance + 0.05), `white on the layer (alpha ${alpha.toFixed(2)})`).toBeGreaterThanOrEqual(4.5);
  }
});

test("at 200% text nothing scrolls sideways, from a phone to a wide screen", async ({ page }) => {
  await open(page, 320, 900, "200%");
  await page.locator("details summary").click();
  for (const width of [320, 390, 1099, 1100, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth), `at ${width}px`)
      .toBeLessThanOrEqual(0);
  }
});

test("a phone gets its three buttons, the next open time and the hours before anything else, all big enough to tap", async ({ page }) => {
  await open(page, 390, 844);
  const top = page.getByRole("main");
  await expect(top.getByText("Wed 23 Dec, 10:00").locator("visible=true")).toBeInViewport({ ratio: 1 });
  for (const control of [
    top.getByRole("link", { name: "Call", exact: true }),
    top.getByRole("link", { name: "Directions (opens Google Maps)" }),
    top.getByRole("button", { name: "Share" }).locator("visible=true"),
    page.locator("details summary"),
  ]) {
    await expect(control).toBeVisible();
    const box = (await control.boundingBox())!;
    expect(box.height).toBeGreaterThanOrEqual(44);
    expect(box.y + box.height, "above the fold").toBeLessThan(844);
  }
});

test("Book next to a service opens the form with it chosen; Book with an artist, with that artist", async ({ page }) => {
  await open(page, 1440, 900);
  await page.route("**/api/v1/public/studios/tinta-alma/booking/artists", (route) => route.fulfill(json([
    { artistId: ARTIST_ID, name: "Rafaela Costa", specializations: ["fineline"], hourlyRate: 80, avatarUrl: null },
  ])));
  await page.getByRole("link", { name: /^Small tattoo/ }).click();
  await expect(page).toHaveURL(/\/book\?studio=tinta-alma&service=svc-small$/);
  await expect(page.getByRole("combobox", { name: /service/i })).toContainText("Small tattoo");
  // Loaded again rather than "back": under the dev server's StrictMode the form counts as touched by itself, link or not,
  // and asks before leaving. The production build doesn't.
  await page.goto("/s/tinta-alma");
  await page.getByRole("link", { name: "Book with Rafaela" }).click();
  await expect(page).toHaveURL(/&artist=rafaela-costa$/);
  await expect(page.getByRole("combobox", { name: /artist/i })).toContainText("Rafaela Costa");
});
