import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { mockApiFallback, loginAs, OWNER_TOKEN, STUDIO_ID } from "./helpers";

// REL1: the "TattooOS has been updated" bar in a real browser, in both colour schemes (the two projects).
// The dev server has no commit id baked in, so the version check is off here (as it is for every developer);
// the bar is raised the other way it can be: an API answer carrying CLIENT_RELOAD_REQUIRED. What this spec
// adds to the vitest suite is everything jsdom cannot see: layout, overlap, contrast, real focus, a real reload.

const MESSAGE = "TattooOS has been updated. Reload to get the latest version.";
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];

const json = (b: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(b) });
const reloadRequired = {
  status: 422,
  contentType: "application/json",
  body: JSON.stringify({ status: 422, message: "Please reload this page, then choose the file again.", code: "CLIENT_RELOAD_REQUIRED" }),
};
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false,
  isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
};

const bar = (page: Page) => page.locator("[data-app-update-bar='shown']");
const reloadButton = (page: Page) => bar(page).getByRole("button", { name: "Reload" });

/** An owner on /schedule whose every page load gets one API answer that asks for a reload. */
async function ownerWithTheBar(page: Page, width: number, height: number) {
  await page.setViewportSize({ width, height });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json(STUDIO)));
  // Every layout asks for this on load. Refused with the code, it raises the bar (and starts no tour).
  await page.route("**/api/v1/onboarding/tour-status*", (r) => r.fulfill(reloadRequired));
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.goto("/schedule");
  await expect(bar(page)).toBeVisible();
  // The layout and its bar are there before the page's code is (PAGES-ON-DEMAND). When the page arrives, the router puts
  // the scroll position back where it belongs, so a test that scrolls has to wait for it.
  await expect(page.locator("#main-content").getByText("Schedule", { exact: true }).first()).toBeVisible();
}

async function expectNoSidewaysScroll(page: Page) {
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  expect(overflow, "the page must not scroll sideways").toBeLessThanOrEqual(0);
}

async function expectNoAxeViolations(page: Page) {
  const results = await new AxeBuilder({ page }).include("[data-app-update-bar]").withTags(WCAG_TAGS).analyze();
  const summary = results.violations.map((v) => `[${v.id}] ${v.help}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`).join("\n");
  expect(results.violations, summary).toEqual([]);
}

for (const [width, height] of [[1280, 800], [390, 844], [320, 568]] as const) {
  test(`signed in, ${width}px: the bar sits above the shell header and covers nothing`, async ({ page }) => {
    await ownerWithTheBar(page, width, height);

    await expect(bar(page)).toContainText(MESSAGE);
    await expect(reloadButton(page)).toBeVisible();
    // Exactly the sentence, in the one polite status region of the bar.
    await expect(bar(page).getByRole("status")).toHaveText(MESSAGE);

    const barBox = (await bar(page).boundingBox())!;
    const headerBox = (await page.locator("header[data-pinned-shell]").boundingBox())!;
    const buttonBox = (await reloadButton(page).boundingBox())!;

    // First thing on the page, full width, and the header starts where the bar ends: nothing is covered.
    expect(barBox.y).toBe(0);
    expect(barBox.width).toBe(width);
    expect(headerBox.y).toBeGreaterThanOrEqual(barBox.y + barBox.height - 0.5);
    // The button is whole and inside the window, at every width.
    expect(buttonBox.x).toBeGreaterThanOrEqual(0);
    expect(buttonBox.x + buttonBox.width).toBeLessThanOrEqual(width);
    expect(buttonBox.y + buttonBox.height).toBeLessThanOrEqual(barBox.y + barBox.height + 0.5);
    await expectNoSidewaysScroll(page);

    await expectNoAxeViolations(page);
  });
}

test("signed in: the bar scrolls away with the page and the pinned header stays usable", async ({ page }) => {
  await ownerWithTheBar(page, 390, 844);
  // Make the page tall enough to scroll, whatever the schedule shows. The spacer goes inside the page's main
  // content, so it lies inside the layout that the header is pinned in (sticky only works inside its parent).
  await page.locator("#main-content").evaluate((main) => {
    const spacer = document.createElement("div");
    spacer.style.height = "3000px";
    main.appendChild(spacer);
  });

  await page.mouse.move(195, 600);
  await page.mouse.wheel(0, 1200);
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(1000);

  // The header is pinned at the very top, with nothing of the bar over it.
  await expect.poll(async () => (await page.locator("header[data-pinned-shell]").boundingBox())!.y).toBe(0);
  const barBox = (await bar(page).boundingBox())!;
  expect(barBox.y + barBox.height).toBeLessThanOrEqual(0);
});

test("signed in: Reload is the first Tab stop, shows its focus, and the skip link follows it", async ({ page }) => {
  await ownerWithTheBar(page, 1280, 800);

  await page.keyboard.press("Tab");
  await expect(reloadButton(page)).toBeFocused();
  const ring = await reloadButton(page).evaluate((el) => getComputedStyle(el).boxShadow);
  expect(ring, "a visible focus ring").not.toBe("none");

  await page.keyboard.press("Tab");
  const next = await page.evaluate(() => document.activeElement?.textContent ?? "");
  expect(next).toMatch(/skip to/i);
});

test("signed in: nothing reloads by itself, and Reload reloads the page", async ({ page }) => {
  await ownerWithTheBar(page, 1280, 800);
  let loads = 0;
  page.on("load", () => { loads += 1; });
  await page.evaluate(() => { (window as unknown as { __sameDocument?: boolean }).__sameDocument = true; });

  // The bar is up. Give an automatic reload every chance to happen: a route change, a focus, time.
  await page.getByRole("link", { name: "Dashboard", exact: true }).first().click();
  await expect(page).toHaveURL(/\/dashboard$/);
  await page.evaluate(() => window.dispatchEvent(new Event("focus")));
  await page.waitForTimeout(1500);
  expect(loads, "no reload without the button").toBe(0);
  expect(await page.evaluate(() => (window as unknown as { __sameDocument?: boolean }).__sameDocument)).toBe(true);
  // The route changed inside the same document, and the bar came along.
  await expect(bar(page)).toBeVisible();

  await reloadButton(page).click();

  await expect.poll(() => loads).toBe(1);
  expect(await page.evaluate(() => (window as unknown as { __sameDocument?: boolean }).__sameDocument)).toBeUndefined();
});

test("signed out, 320px: the same bar on a public page, above the page and readable", async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 568 });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await page.route("**/api/v1/auth/login", (r) => r.fulfill(reloadRequired));
  await page.goto("/login");
  // No bar until an answer asks for it: the dev server has no version to compare.
  await expect(page.locator("[data-app-update-bar='idle']")).toHaveCount(1);
  // And no empty status region of its own, so page-wide getByRole("status") in other specs stays unambiguous.
  await expect(page.locator("[data-app-update-bar] [role='status']")).toHaveCount(0);
  await expect(bar(page)).toHaveCount(0);
  await expect(page.getByText(MESSAGE)).toHaveCount(0);

  await page.getByLabel("Email").fill("owner@tinta-alma.com");
  await page.getByLabel("Password", { exact: true }).fill("Password123!");
  await page.getByRole("button", { name: "Sign in" }).click();

  await expect(bar(page)).toBeVisible();
  await expect(bar(page).getByRole("status")).toHaveText(MESSAGE);
  await expect(reloadButton(page)).toBeVisible();
  // A refused sign-in moves the focus to its message, and on a window this small the browser scrolls to show all of it
  // (36px). That is right for the person and moves the bar out of the place measured here, so: wait for the focus, which
  // ends the scrolling, then measure from the top of the page.
  await expect(page.getByRole("main").getByRole("alert")).toBeFocused();
  await page.evaluate(() => window.scrollTo(0, 0));
  const barBox = (await bar(page).boundingBox())!;
  expect(barBox.y).toBe(0);
  expect(barBox.width).toBe(320);
  // The sign-in form starts below the bar.
  const emailBox = (await page.getByLabel("Email").boundingBox())!;
  expect(emailBox.y).toBeGreaterThanOrEqual(barBox.height);
  await expectNoSidewaysScroll(page);
  await expectNoAxeViolations(page);
});
