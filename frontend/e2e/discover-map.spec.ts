import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { HOME_STUDIOS, mockApiFallback, mockHomeRows } from "./helpers";

// DISCOVER-FIXES Step 6 (D7, 19 Dec 2026): Discover's List / Map switch with the real Leaflet, which jsdom can't run. The
// tiles are answered here (a 1px picture), so nothing leaves the machine. Light and dark come from the two projects.

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const PIXEL = Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==", "base64");

// Six studios listed near Tirana, and one more the list doesn't have.
const MAP = [...HOME_STUDIOS.map((s, i) => ({
  id: s.studioId, name: s.name, slug: s.slug, city: s.city, latitude: 41.2 + i * 0.05, longitude: 19.6 + i * 0.08,
})), { id: "elsewhere", name: "Not In The List", slug: "elsewhere", city: "Shkodër", latitude: 41.4, longitude: 19.7 }];

async function setUp(page: Page): Promise<void> {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await mockHomeRows(page, 6);
  await page.route("**/api/v1/studios/map", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(MAP) }));
  await page.route("https://*.tile.openstreetmap.org/**", (route) => route.fulfill({ status: 200, contentType: "image/png", body: PIXEL }));
}

/** Every rule on the whole page, the map included. Pins of studios close together overlap on a phone, so for target size
 *  alone they are left out: WCAG 2.5.8 excepts a target whose links are on the page elsewhere at full size, and the list
 *  under the map is that. */
async function violations(page: Page): Promise<string[]> {
  const all = await new AxeBuilder({ page }).withTags(WCAG_TAGS).disableRules(["target-size"]).analyze();
  const sizes = await new AxeBuilder({ page }).withRules(["target-size"]).exclude(".leaflet-marker-pane").analyze();
  return [...all.violations, ...sizes.violations].map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`);
}

for (const size of [{ width: 1280, height: 900 }, { width: 390, height: 844 }] as const) {
  test(`Map at ${size.width}px: the list's studios as pins, a popup, and no violations`, async ({ page }) => {
    await setUp(page);
    await page.setViewportSize(size);
    await page.goto("/discover?tab=studios");
    // One switch on screen at any width.
    const map = page.getByRole("group", { name: "View" }).getByRole("button", { name: "Map" }).filter({ visible: true });
    await expect(map).toHaveCount(1);
    await map.click();
    await expect(page).toHaveURL(/tab=studios&view=map/);
    const region = page.getByRole("region", { name: "Map of studios" });
    await expect(region).toBeVisible();
    await expect(region.locator(".leaflet-marker-icon")).toHaveCount(6);
    await expect(page.getByText("6 studios on the map")).toBeVisible();
    expect(await violations(page)).toEqual([]);

    // With the keyboard: a pin is a button with the studio's name.
    const pin = region.getByRole("button", { name: "Black Lotus Tattoo Collective 3" });
    await pin.focus();
    await page.keyboard.press("Enter");
    const popup = region.locator(".leaflet-popup");
    await expect(popup.getByRole("link", { name: "View studio →" })).toHaveAttribute("href", "/s/black-lotus-3");
    await expect(popup).toHaveCSS("opacity", "1");
    expect(await violations(page)).toEqual([]);
  });
}

test("Map stays under the page's header when the page scrolls", async ({ page }) => {
  await setUp(page);
  await page.setViewportSize({ width: 1280, height: 700 });
  await page.goto("/discover?tab=studios&view=map");
  const region = page.getByRole("region", { name: "Map of studios" });
  await expect(region.locator(".leaflet-marker-icon")).toHaveCount(6);
  await region.evaluate((el) => window.scrollTo(0, el.getBoundingClientRect().top + window.scrollY));
  // The zoom buttons (Leaflet z-index 1000) end up behind the sticky header.
  const onTop: boolean = await page.evaluate(() => {
    const header = document.querySelector("header")!;
    const box = document.querySelector('section[aria-label="Map of studios"]')!.getBoundingClientRect();
    const hit = document.elementFromPoint(box.left + 25, 25);
    return hit !== null && header.contains(hit);
  });
  expect(onTop, "the map covers the header").toBe(true);
});

for (const width of [320, 360] as const) {
  test(`Map at ${width}px and 200% text: no sideways scroll, and the list of studios fits`, async ({ page }) => {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
    await setUp(page);
    await page.setViewportSize({ width, height: 800 });
    await page.goto("/discover?tab=studios&view=map");
    const list = page.getByTestId("map-studios");
    await expect(list).toBeVisible();
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth),
      { message: "the page scrolls sideways" }).toBeLessThanOrEqual(0);
    const past: string[] = await page.evaluate(() => {
      const vw = document.documentElement.clientWidth;
      return Array.from(document.querySelectorAll('main *'))
        .filter((el) => el.closest(".leaflet-container") === null)
        .filter((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.right > vw + 0.5; })
        .map((el) => `${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
    });
    expect(past).toEqual([]);
  });
}
