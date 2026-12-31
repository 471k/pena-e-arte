import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { MS_ROLE_CLAIM, STUDIO_ID, makeJwt, mockApiFallback, loginAs } from "./helpers";

// OWNER-DASHBOARD 2.14: the owner's home in a real browser, which jsdom can't lay out. The numbers row, the setup list
// and the empty states at 1440, 1024, 390 and 320px at 200% text with nothing scrolling sideways; the 40px rhythm between
// sections and 12px under each heading, measured; the cookie bar in After Hours' palette, never covering the end of the
// page; axe clean. The light and dark projects give both schemes. Sample data, no real people.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];

function ownerToken(): string {
  const enc = (o: unknown) => Buffer.from(JSON.stringify(o)).toString("base64");
  return `${enc({ alg: "HS256", typ: "JWT" })}.${enc({
    sub: "user-id-owner", email: "owner@tinta-alma.com", given_name: "owner", tenant_id: STUDIO_ID,
    [MS_ROLE_CLAIM]: "owner", exp: Math.floor(Date.now() / 1000) + 3 * 86_400,
  })}.fakesig`;
}

// The longest title and badge the list has: an artist without working hours.
const SETUP = {
  areas: [
    { area: "Artists", state: "NotConfigured", reviewedAt: null, detail: "NoWorkingHours" },
    { area: "Services", state: "NotConfigured", reviewedAt: null },
    { area: "BookingPage", state: "NotConfigured", reviewedAt: null },
    { area: "DepositRules", state: "Reviewed", reviewedAt: "2026-12-01T10:00:00Z" },
    { area: "Hours", state: "DefaultUnreviewed", reviewedAt: null },
    { area: "PayModel", state: "DefaultUnreviewed", reviewedAt: null },
    { area: "Contact", state: "NotConfigured", reviewedAt: null },
  ],
};
const HOURS = [0, 1, 2, 3, 4, 5, 6].map((d) => ({ dayOfWeek: d, startTime: "09:00:00", endTime: "18:00:00", isOpen: d >= 1 && d <= 5 }));

async function openOwnerHome(page: Page, width: number, height: number, opts: { cookieBar?: boolean; text200?: boolean } = {}) {
  if (!opts.cookieBar) await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (opts.text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await page.setViewportSize({ width, height });
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) =>
    route.fulfill(json({ id: STUDIO_ID, slug: "tinta-alma", name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL" })));
  await page.route("**/api/v1/studios/me/setup-readiness", (route) => route.fulfill(json(SETUP)));
  await page.route(`**/api/v1/studios/${STUDIO_ID}/hours`, (route) => route.fulfill(json(HOURS)));
  await page.route("**/api/v1/reports/revenue-summary?*", (route) => route.fulfill(json({
    monthlyTrend: [], perArtist: [], currency: "EUR", excludedOtherCurrencyCount: 0, periodTotal: 205, periodPaymentCount: 3,
  })));
  await page.route("**/api/v1/dashboard/exceptions", (route) => route.fulfill(json({
    generatedAt: new Date().toISOString(), windowDays: 7, maxItemsPerGroup: 10, groups: [],
  })));
  await loginAs(page, ownerToken(), "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.goto("/dashboard");
  await expect(page.getByTestId("tile-revenue")).toHaveAttribute("data-state", "ready");
  await expect(page.getByTestId("setup-checklist")).toBeVisible();
  await expect(page.getByTestId("day-empty")).toBeVisible();
}

async function sideways(page: Page): Promise<number> {
  return page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
}

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  return results.violations.map((v) => `${v.id}: ${v.nodes.map((x) => x.target.join(" ")).join(", ")}`);
}

test("owner home: four numbers, setup and empty states, nothing sideways at 1440/1024/390, axe clean", async ({ page }) => {
  await openOwnerHome(page, 1440, 900);
  await expect(page.getByTestId("tile-revenue")).toContainText("3 payments");
  await expect(page.getByTestId("tile-requests")).toContainText("New requests show here");
  // The header's; the empty day has the second one.
  await expect(page.getByRole("button", { name: "Book an appointment", exact: true }).first()).toBeVisible();
  await expect(page.getByTestId("setup-hours-note")).toContainText("Mon–Fri 09:00–18:00");
  await expect(page.getByTestId("setup-checklist").getByRole("heading", { level: 3 }).first()).toHaveText("Set your artist's working hours");

  for (const width of [1440, 1024, 390]) {
    await page.setViewportSize({ width, height: 900 });
    expect(await sideways(page), `the page scrolls sideways at ${width}px`).toBeLessThanOrEqual(0);
    // The tiles never overflow their row.
    const right = await page.getByTestId("numbers-row").evaluate((el) => Math.max(...Array.from(el.querySelectorAll("li")).map((li) => li.getBoundingClientRect().right)));
    expect(right).toBeLessThanOrEqual(width);
  }
  await page.setViewportSize({ width: 1440, height: 900 });
  expect(await violations(page)).toEqual([]);
});

test("owner home rhythm at 1440: 40px between sections, 12px from each heading to its content", async ({ page }) => {
  await openOwnerHome(page, 1440, 900);
  const gaps = await page.getByTestId("dashboard-main").evaluate((main) => {
    const kids = Array.from(main.children).filter((c) => (c as HTMLElement).offsetHeight > 0);
    return kids.slice(1).map((c, i) => Math.round(c.getBoundingClientRect().top - kids[i].getBoundingClientRect().bottom));
  });
  test.info().annotations.push({ type: "section gaps (px)", description: gaps.join(", ") });
  expect(gaps.length).toBeGreaterThanOrEqual(4);
  for (const g of gaps) expect(g).toBe(40);

  const under = await page.evaluate(() => ["today-by-artist", "needs-you-heading"].map((id) => {
    const h = document.getElementById(id)!;
    const next = h.nextElementSibling!;
    return Math.round(next.getBoundingClientRect().top - h.getBoundingClientRect().bottom);
  }).concat((() => {
    const week = document.querySelector('[data-testid="this-week"] h2')!;
    return Math.round(document.querySelector('[data-testid="week-total"]')!.getBoundingClientRect().top - week.getBoundingClientRect().bottom);
  })()));
  test.info().annotations.push({ type: "heading to content (px)", description: under.join(", ") });
  for (const g of under) expect(g).toBe(12);

  // Every section heading is the same size (text-2xl).
  const sizes = await page.locator("[data-testid='dashboard-main'] h2").evaluateAll((hs) => hs.map((h) => getComputedStyle(h).fontSize));
  expect(new Set(sizes).size).toBe(1);
});

test("owner home at 320px and 200% text: nothing runs past the screen", async ({ page }) => {
  await openOwnerHome(page, 320, 844, { text200: true });
  expect(await sideways(page)).toBeLessThanOrEqual(0);
  for (const id of ["tile-revenue", "tile-week", "setup-checklist", "day-empty"]) {
    const box = (await page.getByTestId(id).boundingBox())!;
    expect(box.x + box.width, `${id} runs past the edge`).toBeLessThanOrEqual(320);
  }
});

for (const [width, height] of [[1280, 800], [390, 844]] as const) {
  test(`cookie bar at ${width}x${height}: After Hours' palette, and the end of the page scrolls clear of it`, async ({ page }) => {
    await openOwnerHome(page, width, height, { cookieBar: true });
    const bar = page.locator("[data-cookie-banner]");
    await expect(bar).toBeVisible();
    await expect(bar.getByRole("button", { name: "Got it" })).toBeVisible();
    // Its colours come from the signed-in shell's palette, not the app's default one.
    const palettes = await page.evaluate(() => {
      const shell = document.querySelector('[data-theme="after-hours"]')!;
      const banner = document.querySelector("[data-cookie-banner]")!;
      const v = (el: Element, name: string) => getComputedStyle(el).getPropertyValue(name).trim();
      return { shell: [v(shell, "--color-background"), v(shell, "--color-foreground")], bar: [v(banner, "--color-background"), v(banner, "--color-foreground")] };
    });
    expect(palettes.bar).toEqual(palettes.shell);

    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
    const last = await page.getByTestId("dashboard-main").evaluate((main) => {
      const kids = Array.from(main.children).filter((c) => (c as HTMLElement).offsetHeight > 0);
      return kids[kids.length - 1].getBoundingClientRect().bottom;
    });
    const barTop = (await bar.boundingBox())!.y;
    expect(last, "the last section ends under the cookie bar").toBeLessThanOrEqual(barTop);
    expect(await violations(page)).toEqual([]);
  });
}

test("the account menu at 1440: a menu with its items, Escape returns focus to the button", async ({ page }) => {
  await openOwnerHome(page, 1440, 900);
  const trigger = page.getByRole("button", { name: /user menu$/i });
  await trigger.click();
  const menu = page.getByRole("menu");
  await expect(menu).toBeVisible();
  await expect(menu.getByRole("menuitem", { name: "Studio settings" })).toBeVisible();
  await expect(menu.getByRole("menuitem", { name: "Log out" })).toBeVisible();
  const box = (await menu.boundingBox())!;
  expect(box.width).toBe(288);
  expect(await violations(page)).toEqual([]);
  await page.keyboard.press("Escape");
  await expect(menu).toBeHidden();
  await expect(trigger).toBeFocused();
});

test("admin /platform at 1440 still lays out and passes axe with the shared header changes", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.setViewportSize({ width: 1440, height: 900 });
  await mockApiFallback(page);
  await loginAs(page, makeJwt("admin", "user-id-admin", "admin@tattooos.test"), "admin@tattooos.test", /^(?!.*\/login).+/);
  await page.goto("/platform");
  await expect(page.getByRole("button", { name: /user menu$/i })).toBeVisible();
  expect(await sideways(page)).toBeLessThanOrEqual(0);
  expect(await violations(page)).toEqual([]);
});
