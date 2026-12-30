import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { answerOutsideRequests, mockApiFallback, mockPublicStudio } from "./helpers";

// COOKIE-NOTICE-200 (26 Dec 2026): on a small phone with text at 200% the plain cookie notice took 465 of 568 pixels until
// "Got it" was pressed. Now it takes half the window at most: the words scroll in their own box, the button stays in view,
// and the end of every page can still be reached above it. The words are Legal's and unchanged. Light and dark.

const notice = (page: Page) => page.getByRole("region", { name: "Cookie consent" });

async function open(page: Page, path: string, size: { width: number; height: number }, text200: boolean): Promise<void> {
  await page.setViewportSize(size);
  if (text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await mockPublicStudio(page);
  await page.goto(path);
  await expect(notice(page)).toBeVisible();
}

test("a small phone with text at 200%: half the window at most, the words scroll, the button stays", async ({ page }, info) => {
  await open(page, "/", { width: 320, height: 568 }, true);
  const bar = (await notice(page).boundingBox())!;
  const button = (await notice(page).getByRole("button", { name: "Got it" }).boundingBox())!;
  expect(bar.height).toBeLessThanOrEqual(284);
  expect(button.y).toBeGreaterThanOrEqual(bar.y);
  expect(button.y + button.height, "the button is in view").toBeLessThanOrEqual(568);
  await expect(notice(page).locator("svg")).toBeHidden();
  const words = notice(page).getByRole("group", { name: "About cookies" });
  expect((await words.boundingBox())!.height, "at least two lines of 32px can be read at once").toBeGreaterThanOrEqual(64);
  await page.screenshot({ path: info.outputPath("notice-320-200.png") });

  await words.focus();
  await page.keyboard.press("End");
  await expect.poll(() => words.evaluate((el) => Math.round(el.scrollHeight - el.clientHeight - el.scrollTop))).toBeLessThanOrEqual(1);
  await expect(notice(page).getByRole("link", { name: "Privacy Policy" })).toBeInViewport();
  const { violations } = await new AxeBuilder({ page }).include("[data-cookie-banner]")
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"]).analyze();
  expect(violations.map((v) => v.id)).toEqual([]);

  await page.keyboard.press("Tab");
  await page.keyboard.press("Tab");
  await expect(notice(page).getByRole("button", { name: "Got it" })).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(notice(page)).toBeHidden();
});

test("a phone on its side with text at 200%: two lines of the words and the button", async ({ page }, info) => {
  await open(page, "/", { width: 568, height: 320 }, true);
  await page.evaluate(() => window.scrollTo(0, 400)); // the page's header isn't pinned in a window this low
  const button = (await notice(page).getByRole("button", { name: "Got it" }).boundingBox())!;
  expect(button.y + button.height, "the button is in view").toBeLessThanOrEqual(320);
  const words = (await notice(page).getByRole("group", { name: "About cookies" }).boundingBox())!;
  expect(words.height).toBeGreaterThanOrEqual(63);
  expect(words.y + words.height, "the button covers no words").toBeLessThanOrEqual(button.y);
  expect((await notice(page).boundingBox())!.height).toBeLessThanOrEqual(210);
  await page.screenshot({ path: info.outputPath("notice-568x320-200.png") });
});

for (const path of ["/", "/pricing", "/discover", "/s/tinta-alma", "/book?studio=tinta-alma"]) {
  test(`the end of ${path} stands clear of the notice at 320px and 200%`, async ({ page }) => {
    await open(page, path, { width: 320, height: 568 }, true);
    // The last text or control of the page, wherever the page puts it. Polled: parts of the page arrive later.
    await expect.poll(() => page.evaluate(() => {
      window.scrollTo(0, document.documentElement.scrollHeight);
      const bar = document.querySelector("[data-cookie-banner]")!;
      const last: number = Array.from(document.querySelectorAll("#root a, #root button, #root p, #root input, #root textarea, #root li"))
        .filter((e) => !bar.contains(e) && !e.closest("[aria-hidden=true]") && !hangsOnTheWindow(e))
        .map((e) => e.getBoundingClientRect()).filter((r) => r.width > 1 && r.height > 1)
        .reduce((most, r) => Math.max(most, r.bottom), -Infinity);
      return last === -Infinity ? "nothing found" : Math.max(0, Math.round(last - bar.getBoundingClientRect().top));

      function hangsOnTheWindow(element: Element): boolean {
        for (let e: Element | null = element; e; e = e.parentElement) if (getComputedStyle(e).position === "fixed") return true;
        return false;
      }
    }), "pixels the notice covers at the end of the page").toBe(0);
  });
}

// With ordinary text nothing changes. How often the words wrap differs from machine to machine (121px on Windows, 137px on
// GitHub's Linux at 390px), so no height is written down here: the notice is measured as it is, and once more in the same
// moment without the two limits, which is how it stood before.
for (const { width, height } of [{ width: 390, height: 844 }, { width: 1280, height: 800 }]) {
  test(`unchanged at ${width}px with ordinary text`, async ({ page }) => {
    await open(page, "/", { width, height }, false);
    const { now, before } = await notice(page).evaluate((bar) => {
      const words: HTMLElement = bar.querySelector("p")!.parentElement!;
      const limited: number = bar.getBoundingClientRect().height;
      for (const box of [bar, words]) {
        box.style.maxHeight = "none";
        box.style.overflow = "visible";
      }
      return { now: limited, before: bar.getBoundingClientRect().height };
    });
    expect(now).toBe(before);
    await expect(notice(page).getByRole("group")).toHaveCount(0);
    await expect(notice(page).locator("svg")).toBeVisible();
  });
}
