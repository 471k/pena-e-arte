import { test, expect, type Page } from "@playwright/test";
import { mockApiFallback } from "./helpers";

// SIGNUP-FIXES (20 Dec 2026): what only a real browser shows on the sign-up's studio step: Leaflet's own keyboard
// panning, the mouse wheel over the map, and a real reload. Nothing here reaches a map or geocoding service.

async function openStudioStep(page: Page): Promise<void> {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await page.route("https://*.tile.openstreetmap.org/**", (route) => route.abort());
  // No answer to "where is this visitor?": the map would fly there, and move and zoom by itself during a test.
  await page.route("https://ipapi.co/**", (route) => route.abort());
  await page.route("https://nominatim.openstreetmap.org/**", (route) => route.fulfill({
    status: 200, contentType: "application/json",
    body: JSON.stringify({ address: { city: "Durr\u00ebs", country: "Albania", country_code: "al", road: "Rruga Taulantia" } }),
  }));
  await page.goto("/register");
  await goToStudioStep(page);
}

async function goToStudioStep(page: Page): Promise<void> {
  await page.getByLabel("Password", { exact: true }).fill("Password123!");
  await page.getByLabel("Confirm password", { exact: true }).fill("Password123!");
  if (await page.getByLabel("Email").inputValue() === "") await page.getByLabel("Email").fill("owner@tinta-alma.com");
  await page.getByRole("button", { name: "Next: your studio" }).click();
  await expect(page.locator(".leaflet-container")).toBeVisible();
}

test("the pin can be placed with the keyboard alone: arrow keys move the map, a button pins its centre", async ({ page }) => {
  await openStudioStep(page);
  const map = page.getByRole("region", { name: "Map: move it to your studio, then pin the centre" });
  const pane = page.locator(".leaflet-map-pane");
  const before = await pane.evaluate((el) => getComputedStyle(el).transform);

  await map.focus();
  await page.keyboard.press("ArrowRight");
  await expect.poll(() => pane.evaluate((el) => getComputedStyle(el).transform)).not.toBe(before);

  const pin = page.getByRole("button", { name: "Pin the centre of the map" });
  for (let i = 0; i < 6 && !(await pin.evaluate((el) => el === document.activeElement)); i++) await page.keyboard.press("Tab");
  await expect(pin).toBeFocused();
  await page.keyboard.press("Enter");

  await expect(page.locator(".leaflet-marker-icon")).toBeVisible();
  await expect(page.getByLabel("City")).toHaveValue("Durr\u00ebs");
  await expect(page.getByLabel("Street address")).toHaveValue("Rruga Taulantia");
});

test("the mouse wheel over the map scrolls the page, not the map", async ({ page }) => {
  await openStudioStep(page);
  const map = page.locator(".leaflet-container");
  await map.evaluate((el) => el.scrollIntoView({ block: "center" }));
  const zoomed = page.locator(".leaflet-tile-pane .leaflet-tile-container");
  const before = { y: await page.evaluate(() => window.scrollY), layers: await zoomed.count() };

  await map.hover();
  await page.mouse.wheel(0, 200);

  await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(before.y);
  expect(await zoomed.count()).toBe(before.layers);
});

test("a refresh keeps the studio's answers and the email, not the password", async ({ page }) => {
  await openStudioStep(page);
  await page.getByLabel("Studio name").fill("Tinta & Alma");
  await page.locator(".leaflet-container").click();
  await expect(page.getByLabel("City")).toHaveValue("Durr\u00ebs");

  await page.reload();

  await expect(page.getByLabel("Email")).toHaveValue("owner@tinta-alma.com");
  await expect(page.getByLabel("Password", { exact: true })).toHaveValue("");
  await goToStudioStep(page);
  await expect(page.getByLabel("Studio name")).toHaveValue("Tinta & Alma");
  await expect(page.getByLabel("City")).toHaveValue("Durr\u00ebs");
  await expect(page.locator(".leaflet-marker-icon")).toBeVisible();
});
