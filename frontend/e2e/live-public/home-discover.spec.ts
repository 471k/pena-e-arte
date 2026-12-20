import { test, expect, type Page, type TestInfo } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { collectErrors } from "./consoleErrors";

// REDESIGN-INK P1.6 (18 Dec 2026): the live smoke checks for the ink Home and Discover, run by
// playwright.live.config.ts against a deployed site after each merge. Public pages only, signed out, read-only: the
// one form submitted here is the search, which only changes the address.

// The same WCAG tags as e2e/accessibility.spec.ts.
const WCAG_TAGS: string[] = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"];

function violationSummary(violations: { id: string; help: string; nodes: { target: unknown[] }[] }[]): string {
  return violations
    .map((v) => `- [${v.id}] ${v.help}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`)
    .join("\n");
}


async function scan(page: Page): Promise<void> {
  // A Sonner toast fades in; axe would read it mid-fade (see accessibility.spec.ts).
  await page.waitForFunction(() =>
    Array.from(document.querySelectorAll("[data-sonner-toast]")).every((el) => getComputedStyle(el).opacity === "1"));
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  expect(results.violations, violationSummary(results.violations)).toEqual([]);
}

const sideways = (page: Page): Promise<number> =>
  page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

test("Home answers 200: one h1, the ink scope, the on-dark logo, no console error, axe clean", async ({ page }) => {
  const errors: string[] = collectErrors(page);
  const response = await page.goto("/");
  expect(response?.status()).toBe(200);
  await expect(page.locator("h1")).toHaveCount(1);
  await expect(page.locator("h1")).toContainText("Find the right studio");
  await expect(page.locator('[data-theme="public-ink"]')).toHaveCount(1);
  const logos: string[] = await page.locator('header img[src*="/brand/after-hours/"]').evaluateAll((imgs) =>
    imgs.map((i) => (i as HTMLImageElement).currentSrc || i.getAttribute("src") || ""));
  expect(logos.length).toBeGreaterThan(0);
  for (const src of logos) expect(src).toMatch(/-on-dark\.svg$/);
  await page.waitForLoadState("networkidle");
  await scan(page);
  expect(errors).toEqual([]);
});

// Scoped to the For studios band's main button by its test id, so it can't match another page's trial link.
test("Home: Start your free trial points at /register", async ({ page }) => {
  await page.goto("/");
  const trial = page.getByTestId("home-studios-register");
  await expect(trial).toHaveText("Start your free trial");
  await expect(trial).toHaveAttribute("href", "/register");
});

/**
 * Presses a search form's own button with the suggestions list open, the way a visitor does: a click, or a tap on the
 * phone projects. Never forced: the button must be the topmost element at its centre (REDESIGN-INK-RELAND; on 18 Dec
 * the open list covered Home's button and this test's click timed out).
 */
async function pressWithListOpen(page: Page, testInfo: TestInfo, name: string): Promise<void> {
  const button = page.getByRole("button", { name, exact: true });
  await button.scrollIntoViewIfNeeded();
  await expect(page.getByRole("listbox", { name: "Suggestions" })).toBeVisible();
  const onTop: boolean = await button.evaluate((el) => {
    const r = el.getBoundingClientRect();
    const hit = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
    return hit !== null && (hit === el || el.contains(hit));
  });
  expect(onTop, `"${name}" is covered at its centre while the list is open`).toBe(true);
  if (testInfo.project.use.hasTouch) await button.tap();
  else await button.click();
}

test("Home: the one field reads a style and a city, says so, and opens Discover with them (P2) @phone", async ({ page }, testInfo) => {
  await page.goto("/");
  const field = page.getByRole("combobox", { name: "Search styles, artists or cities" });
  await field.fill("blackwork near Durrës");
  await expect(page.getByRole("list", { name: "Understood as" }).getByRole("button"))
    .toHaveText([/Style\s*Blackwork/, /City\s*Durrës/]);
  await pressWithListOpen(page, testInfo, "Discover studios");
  await expect(page).toHaveURL(/\/discover\?style=blackwork&where=Durr%C3%ABs$/);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Blackwork in Durrës");
});

test("Discover: the one field's Search button searches what was typed, with the list open (P2) @phone", async ({ page }, testInfo) => {
  await page.goto("/discover");
  await page.getByRole("combobox", { name: "Search styles, artists or cities" }).fill("blackwork near Durrës");
  await pressWithListOpen(page, testInfo, "Search");
  await expect.poll(() => Object.fromEntries(new URL(page.url()).searchParams)).toEqual({ style: "blackwork", where: "Durrës" });
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Blackwork in Durrës");
});

test("Home: every image under /images/home loads", async ({ page }) => {
  await page.goto("/");
  const images = page.locator('img[src*="/images/home/"]');
  await expect.poll(() => images.count()).toBeGreaterThan(0);
  for (const img of await images.all()) {
    await img.scrollIntoViewIfNeeded();
    const src: string = (await img.getAttribute("src")) ?? "";
    await expect.poll(() => img.evaluate((i) => (i as HTMLImageElement).complete && (i as HTMLImageElement).naturalWidth), {
      message: `${src} didn't load`,
    }).toBeGreaterThan(0);
  }
});

test("The header logo goes home", async ({ page }) => {
  for (const path of ["/", "/discover"]) {
    await page.goto(path);
    await expect(page.getByRole("link", { name: "TattooOS — Home" }).first()).toHaveAttribute("href", "/");
  }
});

test("Discover: the ink scope, the on-dark logo, no console error, axe clean", async ({ page }) => {
  const errors: string[] = collectErrors(page);
  const response = await page.goto("/discover");
  expect(response?.status()).toBe(200);
  await expect(page.locator('[data-theme="public-ink"]')).toHaveCount(1);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Find tattoo work");
  await expect(page.locator("[role='tablist']").first()).toBeVisible();
  // The shared footer (DISCOVER-FIXES D8).
  await expect(page.locator("footer").getByRole("link", { name: "Privacy Policy" })).toHaveAttribute("href", "/privacy");
  const logos: string[] = await page.locator('header img[src*="/brand/after-hours/"]').evaluateAll((imgs) =>
    imgs.map((i) => i.getAttribute("src") ?? ""));
  for (const src of logos) expect(src).toMatch(/-on-dark\.svg$/);
  await page.waitForLoadState("networkidle");
  // The map tiles come from a third party; the WCAG scan covers the page's own content.
  await scan(page);
  expect(errors).toEqual([]);
});

test("Discover: the selected tab has the violet bar and the other has no line @phone", async ({ page }) => {
  await page.goto("/discover");
  const selected = page.getByRole("tab", { selected: true }).first();
  await expect(selected).toBeVisible();
  const primary = await selected.evaluate((el) => {
    const probe = document.createElement("span");
    probe.style.color = "var(--color-primary)";
    el.appendChild(probe);
    const colour = getComputedStyle(probe).color;
    probe.remove();
    return colour;
  });
  await expect(selected).toHaveCSS("border-bottom-color", primary);
  await expect(page.getByRole("tab", { selected: false }).first()).toHaveCSS("border-bottom-color", "rgba(0, 0, 0, 0)");
});

// DISCOVER-FIXES Step 5 (19 Dec 2026): where the page looks is on screen in words, on phones too, and opens the picker.
test("Discover: the location button says where it looks and opens the picker @phone", async ({ page }) => {
  await page.goto("/discover");
  const button = page.getByTestId("location-button");
  await expect(button).toBeInViewport({ ratio: 1 });
  await expect(button).toHaveText(/^Near .+ · 50 km$/);
  await button.click();
  const picker = page.getByRole("dialog", { name: "Where should we look?" });
  await expect(picker.getByLabel("City or town")).toBeVisible();
  await expect(picker.getByRole("radio")).toHaveCount(5);
  await page.keyboard.press("Escape");
  await expect(picker).toHaveCount(0);
  await expect(button).toBeFocused();
});

// DISCOVER-FIXES Step 6 (19 Dec 2026). Whether there are studios to pin depends on the site, so only the map itself is asked for.
test("Discover: the Map view opens @phone", async ({ page }) => {
  await page.goto("/discover?tab=studios");
  await page.getByRole("group", { name: "View" }).getByRole("button", { name: "Map" }).filter({ visible: true }).click();
  await expect(page).toHaveURL(/view=map/);
  const region = page.getByRole("region", { name: "Map of studios" });
  await expect(region).toBeVisible();
  await expect(region.locator(".leaflet-container")).toBeVisible();
});

for (const path of ["/", "/discover"]) {
  test(`${path} at 320px: no sideways scroll`, async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 720 });
    await page.goto(path);
    await expect(page.locator("h1")).toHaveCount(1);
    await page.waitForLoadState("networkidle");
    expect(await sideways(page)).toBeLessThanOrEqual(0);
  });
}
