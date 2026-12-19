import { test, expect, type Locator, type Page } from "@playwright/test";
import { STUDIO_ID, OWNER_TOKEN, mockApiFallback, mockHomeRows, loginAs } from "./helpers";

// Border-colour classes paint (19 Dec 2026). The app's default border colour used to be an unlayered
// `* { border-color }` rule in index.css, and an unlayered rule beats every cascade layer, so no border-colour utility
// ever applied: active tabs had no violet bar, inactive ones a grey line, and the status outlines were all grey. The
// rule is now in `@layer base`. Computed styles only: jsdom has no cascade layers, and axe doesn't check borders.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });

/** What a colour token resolves to at that element, so the test follows the scope and the scheme without naming a hex. */
function token(at: Locator, name: string): Promise<string> {
  return at.evaluate((el, n) => {
    const probe = document.createElement("span");
    probe.style.color = `var(${n})`;
    el.appendChild(probe);
    const colour = getComputedStyle(probe).color;
    probe.remove();
    return colour;
  }, name);
}

const borderOf = (at: Locator, side: "top" | "bottom" | "left"): Promise<string> =>
  at.evaluate((el, s) => getComputedStyle(el).getPropertyValue(`border-${s}-color`), side);

async function quiet(page: Page): Promise<void> {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
}

test("/discover: the selected tab has the violet bar and the other has no line", async ({ page }) => {
  await quiet(page);
  await mockHomeRows(page, 3);
  await page.goto("/discover");
  const selected = page.getByRole("tab", { selected: true }).first();
  const other = page.getByRole("tab", { selected: false }).first();
  await expect(selected).toBeVisible();
  // toHaveCSS waits, because the tabs animate their colours.
  await expect.soft(selected).toHaveCSS("border-bottom-color", await token(selected, "--color-primary"));
  await expect.soft(other).toHaveCSS("border-bottom-color", "rgba(0, 0, 0, 0)");
});

test("/login: an invalid field's border is the readable red, not the button red", async ({ page }) => {
  await quiet(page);
  await page.goto("/login");
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  const email = page.getByRole("textbox", { name: "Email" });
  await expect(email).toHaveAttribute("aria-invalid", "true");
  const form = page.locator("form").first();
  await expect(email).toHaveCSS("border-top-color", await token(form, "--color-destructive-text"));
});

test("owner day: Requested, No show and Confirmed outlines, and the rules, take their own colours", async ({ page }) => {
  const day = new Intl.DateTimeFormat("en-CA", { timeZone: "Europe/Tirane" }).format(new Date());
  const appt = (id: string, hour: string, until: string, status: string) => ({
    id, studioId: STUDIO_ID, artistId: "a1", clientId: `c-${id}`, date: `${day}T${hour}:00Z`, endDate: `${day}T${until}:00Z`,
    durationMinutes: 60, status, depositStatus: "Paid", depositAmount: 0, notes: null, createdAt: `${day}T07:00:00Z`,
    clientName: `Client ${id}`, serviceName: null,
  });
  await quiet(page);
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.route("**/api/v1/studios/me", (route) =>
    route.fulfill(json({ id: STUDIO_ID, name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "ALL", countryCode: "AL" })));
  await page.route(/\/api\/v1\/artists(\?.*)?$/, (route) => route.fulfill(json([{
    id: "a1", studioId: STUDIO_ID, userId: null, firstName: "Ardit", lastName: "Hoxha", email: "a1@tinta-alma.com",
    specializations: [], hourlyRate: null, isActive: true, avatarUrl: null, portfolioImages: [], slug: null,
    createdAt: "2026-01-01T00:00:00Z", updatedAt: "2026-01-01T00:00:00Z",
  }])));
  await page.route("**/api/v1/appointments?*", (route) => route.fulfill(json([
    appt("1", "09:00", "10:30", "Pending"), appt("2", "11:00", "12:30", "NoShow"), appt("3", "13:00", "14:30", "Confirmed"),
  ])));
  await page.route("**/api/v1/dashboard/exceptions", (route) =>
    route.fulfill(json({ generatedAt: `${day}T08:00:00Z`, windowDays: 7, maxItemsPerGroup: 10, groups: [] })));
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /\/dashboard/);

  const timeline = page.getByTestId("day-timeline");
  await expect(timeline).toBeVisible();
  for (const [status, name] of [["Pending", "--color-link"], ["NoShow", "--color-warning-text"], ["Confirmed", "--color-foreground"]]) {
    const block = timeline.locator(`[data-testid="timeline-block"][data-status="${status}"]`).getByRole("link");
    await expect.soft(block, status).toHaveCSS("border-top-color", await token(timeline, name));
  }
  const lanes = timeline.locator("ul.border-rule").first();
  expect.soft(await borderOf(lanes, "top")).toBe(await token(lanes, "--color-rule"));
  expect(await token(lanes, "--color-rule")).not.toBe(await token(lanes, "--color-border"));
});
