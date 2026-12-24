import { test, expect, type Locator, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, makeJwt, mockApiFallback, loginAs, answerOutsideRequests } from "./helpers";

// CASH-PLANS step 2 (24 Dec 2026): a month paid in cash or by bank transfer that ended with no payment recorded, where the
// owner and the admin read it. The words are the unit tests' part; this measures what jsdom can't lay out: nothing runs
// past the window at 1440, 390 and 320px at 200% text, the buttons are 44px, and axe finds nothing. The light and dark
// projects give both schemes. Sample data, no real people.

const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });

// Noon in Tirana, so the day is the same in every zone the browser may run in.
const ENDED = "2026-12-20T11:00:00Z";
const MOVES = "2026-12-27T11:00:00Z";
const SOLO = {
  id: "plan-solo", name: "Solo", currency: "EUR", yearlyDiscountPercent: null, yearlySavingAmount: null, yearlyMonthsFree: null,
  allowBrandingRemoval: false, subscriberCount: 1, maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null,
  maxStorageGb: 5, maxLocations: null, allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
  prices: [{ id: "price-solo", interval: "Monthly", price: 19, isActive: true }],
};
const OWNER_SUB = {
  id: "sub-1", studioId: STUDIO_ID, planId: SOLO.id, billingInterval: "Monthly", pendingPlanId: null, pendingBillingInterval: null,
  status: "Active", trialExpiresAt: null, currentPeriodEnd: ENDED, gracePeriodEnd: ENDED, cancelAtPeriodEnd: false,
  billingProvider: "Pok", pokCurrency: "EUR", pokSubscriptionState: null, pastDueSince: null, pokBilled: false,
  cashUnpaidSince: ENDED, cashMovesToFreeOn: MOVES,
};
const row = (n: number, name: string, change: object = {}) => ({
  studioId: `00000000-0000-4000-8000-00000000000${n}`, studioName: name, studioSlug: `studio-${n}`, subscriptionId: `sub-${n}`,
  status: "Active", planName: "Solo", planId: SOLO.id, trialExpiresAt: null, currentPeriodEnd: ENDED, isSuspended: false,
  cancelAtPeriodEnd: false, billedBy: "Cash", dunningExcludedManually: false, ...change,
});
const ADMIN_SUBS = [
  row(1, "Tinta & Alma Tattoo Collective", { cashUnpaidSince: ENDED, cashMovesToFreeOn: MOVES }),
  row(2, "Harbour Ink", { cashUnpaidSince: ENDED, cashMovesToFreeOn: null, dunningExcludedManually: true }),
  row(3, "Northline", { currentPeriodEnd: "2099-01-20T11:00:00Z" }),
];

async function prepare(page: Page, text200: boolean) {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await answerOutsideRequests(page);
  await mockApiFallback(page);
}

async function signInAsOwner(page: Page, text200 = false) {
  await prepare(page, text200);
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json({
    id: STUDIO_ID, slug: "tinta-alma", name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL", isActive: true,
  })));
  await page.route("**/api/v1/billing/subscription", (r) => r.fulfill(json(OWNER_SUB)));
  await page.route("**/api/v1/billing/plans", (r) => r.fulfill(json([SOLO])));
  await page.route("**/api/v1/billing/usage", (r) => r.fulfill(json(null)));
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
}

async function signInAsAdmin(page: Page, text200 = false) {
  await prepare(page, text200);
  await page.route("**/api/v1/platform/subscriptions*", (r) => r.fulfill(json(ADMIN_SUBS)));
  await page.route("**/api/v1/platform/plans", (r) => r.fulfill(json([SOLO])));
  await loginAs(page, ADMIN_TOKEN, "admin@tattooos.co", /^(?!.*\/login).+/);
}

const sideways = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

/** Inside the window, with nothing of its own cut off or running out of it. */
async function expectFits(page: Page, part: Locator, label: string) {
  await expect.poll(() => sideways(page), { message: `${label}: the page scrolls sideways` }).toBeLessThanOrEqual(0);
  const { left, right, window, inner } = await part.evaluate((el) => {
    const box = el.getBoundingClientRect();
    return { left: box.left, right: box.right, window: document.documentElement.clientWidth, inner: el.scrollWidth - el.clientWidth };
  });
  expect(left, label).toBeGreaterThanOrEqual(0);
  expect(right, label).toBeLessThanOrEqual(window + 0.5);
  expect(inner, label).toBeLessThanOrEqual(0);
}

async function violations(page: Page, selector: string): Promise<string[]> {
  const results = await new AxeBuilder({ page }).include(selector).withTags(WCAG_TAGS).analyze();
  return results.violations.map((v) => `${v.id}: ${v.nodes.map((x) => x.target.join(" ")).join(", ")}`);
}

test("Billing: the notice fits, its buttons are 44px, and each way to pay stands once", async ({ page }) => {
  await signInAsOwner(page);
  await page.goto("/billing");
  const notice = page.getByTestId("cash-plan-unpaid");
  await expect(notice).toContainText("Your paid month ended on 20 Dec 2026. Pay the next month by 27 Dec 2026 to keep Solo.");
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 900 });
    await expectFits(page, notice, `${width}px`);
    for (const control of [notice.getByRole("button", { name: "Switch to card billing" }), notice.getByRole("link", { name: "Contact us" })])
      expect((await control.boundingBox())!.height, `${width}px`).toBeGreaterThanOrEqual(44);
  }
  await expect(page.getByRole("button", { name: /switch to card billing/i })).toHaveCount(1);
  await expect(page.getByRole("main").getByRole("link", { name: "Contact us" })).toHaveCount(1);
  expect(await violations(page, "main")).toEqual([]);
});

test("Billing at 320px and 200% text: the notice still fits", async ({ page }) => {
  await signInAsOwner(page, true);
  await page.setViewportSize({ width: 320, height: 800 });
  await page.goto("/billing");
  const notice = page.getByTestId("cash-plan-unpaid");
  await expect(notice).toContainText("Nothing is deleted.");
  await expectFits(page, notice, "320px at 200%");
});

test("the owner's dashboard says it too, and leads to Billing", async ({ page }) => {
  await signInAsOwner(page);
  await page.goto("/dashboard");
  const text = page.getByText("Your Solo month has ended. Pay by 27 Dec 2026 to keep it.");
  await expect(text).toBeVisible();
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 900 });
    await expectFits(page, text, `${width}px`);
  }
  await page.getByRole("button", { name: "Open billing" }).click();
  await expect(page).toHaveURL(/\/billing$/);
  await expect(page.getByTestId("cash-plan-unpaid")).toBeVisible();
});

test("the owner's dashboard at 320px and 200% text: the banner still fits", async ({ page }) => {
  await signInAsOwner(page, true);
  await page.setViewportSize({ width: 320, height: 800 });
  await page.goto("/dashboard");
  const text = page.getByText("Your Solo month has ended. Pay by 27 Dec 2026 to keep it.");
  await expect(text).toBeVisible();
  await expectFits(page, text, "320px at 200%");
});

test("the admin's list: the Unpaid chip shows exactly the unpaid plans, at 1440 and 390", async ({ page }) => {
  await signInAsAdmin(page);
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto("/platform/subscriptions?status=Unpaid");
    const main = page.locator("#main-content");
    await expect(main.getByText("Unpaid since 20 Dec 2026 · Free on 27 Dec 2026").filter({ visible: true })).toHaveCount(1);
    await expect(main.getByText("Unpaid since 20 Dec 2026 · excluded").filter({ visible: true })).toHaveCount(1);
    await expect(main.getByText("Northline").filter({ visible: true })).toHaveCount(0);
    expect(await sideways(page), `${width}px`).toBeLessThanOrEqual(0);
    expect(await violations(page, "#main-content"), `${width}px`).toEqual([]);
  }
});

// Not the whole page: its search field, sort list and older buttons already ran past the edge at this size.
test("the admin's list at 320px and 200% text: what an unpaid plan adds stays inside the window", async ({ page }) => {
  await signInAsAdmin(page, true);
  await page.setViewportSize({ width: 320, height: 800 });
  await page.goto("/platform/subscriptions?status=Unpaid");
  const main = page.locator("#main-content");
  for (const added of [
    main.getByText("Unpaid since 20 Dec 2026 · Free on 27 Dec 2026"),
    main.getByRole("button", { name: /^Exclude From Dunning: / }),
    main.getByText(/^Exclude From Dunning: no emails/),
  ]) {
    await expect(added).toHaveCount(1);
    await expect.poll(() => added.evaluate((el) => el.getBoundingClientRect().right - window.innerWidth)).toBeLessThanOrEqual(0);
  }
});
