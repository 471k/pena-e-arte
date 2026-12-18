import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { mockApiFallback, mockHomeRows } from "./helpers";

// REDESIGN-INK P2: the one search field (a combobox with suggestions and chips) on Home and Discover, in a real
// browser: WCAG 2.2 AA with the list open, reflow at 320px and at 400 % zoom (320x256), the no-results block, and
// the keyboard. Runs in the light and dark projects (both pages are ink in both).

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const FIELD = { name: "Search styles, artists or cities" } as const;

const ARTISTS = {
  artists: [
    { name: "Ardit Hoxha", slug: "ardit-hoxha", studioName: "Studio Hije", city: "Durrës", specializations: ["blackwork", "realism"] },
    { name: "Klea Toska", slug: "klea-toska", studioName: "Ink Room", city: "Durrës", specializations: ["blackwork", "fineline"] },
  ],
};

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });

async function setUp(page: Page, studios: number = 3): Promise<void> {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await mockHomeRows(page, studios);
  await page.route("**/api/v1/public/search/suggestions*", (route) => route.fulfill(json(ARTISTS)));
  await page.route("https://nominatim.openstreetmap.org/**", (route) =>
    route.fulfill(json([{ lat: "41.1125", lon: "20.0822", display_name: "Elbasan, Elbasan County, Albania" }])));
}

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).exclude(".leaflet-container").analyze();
  return results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`);
}

async function sideways(page: Page): Promise<number> {
  return page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
}

/** Types a search that fills every part of the list: the full search, two artists, the style and the city alone. */
async function openList(page: Page): Promise<void> {
  await page.getByRole("combobox", FIELD).fill("blackwork ardit near Durrës");
  const list = page.getByRole("listbox", { name: "Suggestions" });
  await expect(list).toBeVisible();
  await expect(list.getByRole("option", { name: /Ardit Hoxha/ })).toBeVisible();
}

test("Home: the open list and the chips have no WCAG 2.2 AA violations", async ({ page }) => {
  await setUp(page);
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.goto("/");
  await openList(page);
  await expect(page.getByRole("list", { name: "Understood as" }).getByRole("button")).toHaveCount(3);
  // The list draws over the cartridge and the h1, never under them.
  const covered: boolean = await page.evaluate(() => {
    const option = document.querySelector('[role="option"]')!.getBoundingClientRect();
    const hit = document.elementFromPoint(option.left + 10, option.top + option.height / 2);
    return hit !== null && hit.closest('[role="option"]') !== null;
  });
  expect(covered).toBe(true);
  expect(await violations(page)).toEqual([]);
});

test("Home at 320px: the open list and the chips stay on screen, every chip is a 44px target", async ({ page }) => {
  await setUp(page);
  await page.setViewportSize({ width: 320, height: 720 });
  await page.goto("/");
  await openList(page);
  const list = await page.getByRole("listbox", { name: "Suggestions" }).boundingBox();
  expect(list!.x).toBeGreaterThanOrEqual(0);
  expect(list!.x + list!.width).toBeLessThanOrEqual(320);
  for (const chip of await page.getByRole("list", { name: "Understood as" }).getByRole("button").all()) {
    const box = await chip.boundingBox();
    expect(box!.height).toBeGreaterThanOrEqual(44);
    expect(box!.x + box!.width).toBeLessThanOrEqual(320);
  }
  expect(await sideways(page)).toBeLessThanOrEqual(0);
  expect(await violations(page)).toEqual([]);
});

test("Home at 400 % (320x256): the field is reachable, the list scrolls inside itself, nothing runs sideways", async ({ page }) => {
  await setUp(page);
  await page.setViewportSize({ width: 320, height: 256 });
  await page.goto("/");
  const field = page.getByRole("combobox", FIELD);
  await field.focus();
  await openList(page);
  const box = await field.boundingBox();
  expect(box!.y).toBeGreaterThanOrEqual(0);
  expect(box!.y + box!.height).toBeLessThanOrEqual(256);
  const listHeight: number = await page.getByRole("listbox", { name: "Suggestions" }).evaluate((el) => el.getBoundingClientRect().height);
  expect(listHeight).toBeLessThanOrEqual(256 / 2 + 1);
  expect(await sideways(page)).toBeLessThanOrEqual(0);
});

test("Home: ↓ moves through the list and Enter picks; Esc closes it and Enter then searches the text", async ({ page }) => {
  await setUp(page);
  await page.goto("/");
  await openList(page);
  const field = page.getByRole("combobox", FIELD);
  // Last option: the city alone ("Durrës · Every style").
  await field.press("ArrowUp");
  await expect(field).toHaveAttribute("aria-activedescendant", /.+/);
  await field.press("Enter");
  await expect(page).toHaveURL(/\/discover\?where=Durr%C3%ABs$/);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Studios in Durrës");

  const discoverField = page.getByRole("combobox", FIELD);
  await discoverField.fill("japonez në Elbasan");
  await discoverField.press("Escape");
  await expect(discoverField).toHaveAttribute("aria-expanded", "false");
  await discoverField.press("Enter");
  await expect.poll(() => Object.fromEntries(new URL(page.url()).searchParams)).toEqual({ style: "japanese", where: "Elbasan" });
});

test("Discover: no results reads the search back, offers three ways out, and is clean at 1280 and 320px", async ({ page }) => {
  await setUp(page, 0);
  await page.goto("/discover?tab=studios&style=japanese&where=Elbasan");
  const block = page.getByTestId("no-search-results");
  await expect(block.getByRole("heading", { level: 2 })).toHaveText("No studios in Elbasan do Japanese yet");
  await expect(block.getByRole("link")).toHaveText(["Japanese in every city", "Every studio in Elbasan", "Browse all studios"]);
  await expect(page.getByRole("list", { name: "Understood as" }).getByRole("button")).toHaveCount(2);
  expect(await violations(page)).toEqual([]);

  await page.setViewportSize({ width: 320, height: 720 });
  await expect(block).toBeVisible();
  expect(await sideways(page)).toBeLessThanOrEqual(0);
  expect(await violations(page)).toEqual([]);
});
