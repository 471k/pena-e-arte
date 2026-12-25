import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, mockApiFallback, loginAs, answerOutsideRequests } from "./helpers";

// SUBSCRIBE-PRICE-TOO-WIDE (25 Dec 2026): on Billing → Subscribe the launch offer's sentence stood in the price's column,
// which wasn't allowed to get narrower than its longest line. At 390px the page was 540px wide and moved sideways, with the
// price outside its card. jsdom has no layout, so this measures it. The light and dark projects give both schemes.
// Sample data; the amounts are long on purpose (lek, yearly).

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
// Far away, so the offer still runs whenever this does; September is the longest month name.
const OFFER_ENDS = "2099-09-25T22:00:00Z";

const plan = (id: string, name: string, monthly: number) => ({
  id, name, currency: "EUR", yearlyDiscountPercent: 0, yearlySavingAmount: null, yearlyMonthsFree: null,
  allowBrandingRemoval: false, maxArtists: null, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: null,
  maxLocations: null, allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
  prices: [{ id: `price-${id}`, interval: "Monthly", price: monthly / 100, isActive: true, isPurchasable: monthly === 0 }],
  pokPrices: monthly === 0 ? [] : [
    { interval: "Monthly", amount: monthly, currency: "ALL" }, { interval: "Yearly", amount: monthly * 10, currency: "ALL" },
  ],
  pokOffer: monthly === 0 ? null : {
    percentOff: 80, endsAtUtc: OFFER_ENDS,
    prices: [{ interval: "Monthly", amount: monthly / 5, currency: "ALL" }, { interval: "Yearly", amount: monthly * 2, currency: "ALL" }],
  },
});
const PLANS = [plan("plan-free", "Free", 0), plan("plan-solo", "Solo", 2000), plan("plan-studio", "Studio", 4500), plan("plan-plus", "Studio Plus", 9900)];
const SUB = {
  id: "sub-1", studioId: STUDIO_ID, planId: "plan-free", billingInterval: "Monthly", pendingPlanId: null, pendingBillingInterval: null,
  status: "Active", trialExpiresAt: null, currentPeriodEnd: "2099-02-01T11:00:00Z", gracePeriodEnd: "2099-02-01T11:00:00Z",
  cancelAtPeriodEnd: false, billingProvider: "Pok", pokCurrency: "ALL", pokSubscriptionState: null, pastDueSince: null, pokBilled: false,
};

async function openSubscribe(page: Page, sub: object, text200: boolean) {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/billing/subscription", (r) => r.fulfill(json(sub)));
  await page.route("**/api/v1/billing/plans", (r) => r.fulfill(json(PLANS)));
  await page.route("**/api/v1/billing/usage", (r) => r.fulfill(json(null)));
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.goto("/billing/subscribe");
}

/** The page's sideways scroll, every text line of a plan card that ends right of its card, and what runs past the window. */
const measure = (page: Page) => page.evaluate(() => {
  const past: string[] = [];
  let widest = -Infinity;
  for (const card of Array.from(document.querySelectorAll<HTMLElement>("main button.w-full.text-left"))) {
    const edge = card.getBoundingClientRect().right;
    const walker = document.createTreeWalker(card, NodeFilter.SHOW_TEXT);
    for (let n = walker.nextNode(); n; n = walker.nextNode()) {
      if (n.parentElement?.closest(".sr-only")) continue;
      const range = document.createRange();
      range.selectNodeContents(n);
      const right = Math.max(...Array.from(range.getClientRects(), (r) => r.right));
      widest = Math.max(widest, right - edge);
      if (right > edge + 0.5) past.push(`"${(n.textContent ?? "").trim().slice(0, 40)}" ends ${Math.round(right - edge)}px past its card`);
    }
  }
  const root = document.documentElement;
  for (const el of Array.from(document.querySelectorAll("#main-content *, main *"))) {
    if (el.closest(".sr-only")) continue;
    // The text too: a line that doesn't wrap leaves its box without moving the box (the button under the plans did).
    const range = document.createRange();
    range.selectNodeContents(el);
    const right = Math.max(el.getBoundingClientRect().right, ...Array.from(range.getClientRects(), (r) => r.right));
    if (right > root.clientWidth + 0.5) past.push(`<${el.tagName.toLowerCase()}> "${(el.textContent ?? "").trim().slice(0, 40)}" runs ${Math.round(right - root.clientWidth)}px past the window`);
  }
  return { cards: document.querySelectorAll("main button.w-full.text-left").length, sideways: root.scrollWidth - root.clientWidth, past, widest };
});

for (const text200 of [false, true]) {
  test(`every plan card holds its own text and the page never moves sideways, at ${text200 ? 200 : 100}% text`, async ({ page }) => {
    await openSubscribe(page, SUB, text200);
    for (const cycle of ["Monthly", "Yearly"] as const) {
      const toggle = page.getByRole("group", { name: "Billing cycle" }).getByRole("button", { name: cycle });
      await toggle.click();
      await expect(toggle).toHaveAttribute("aria-pressed", "true");
      await expect(page.getByTestId("offer-standard-price")).toHaveCount(3);
      for (const width of [320, 375, 390, 768, 1280]) {
        await page.setViewportSize({ width, height: 800 });
        const found = await measure(page);
        const label = `${cycle}, ${width}px`;
        console.log(`subscribe ${text200 ? 200 : 100}% ${label}: sideways ${found.sideways}, nearest text to the card's edge ${Math.round(found.widest)}`);
        expect(found.cards, label).toBe(4);
        expect.soft(found.past, label).toEqual([]);
        expect.soft(found.sideways, label).toBeLessThanOrEqual(0);
      }
    }
  });
}

test("a card plan that's set to end: the sentence Billing has, no cash words, no plans, no Continue", async ({ page }) => {
  await openSubscribe(page, { ...SUB, planId: "plan-solo", cancelAtPeriodEnd: true, pokSubscriptionState: "cancelling", pokBilled: true }, false);
  const main = page.getByRole("main");
  await expect(page.getByTestId("pok-plan-ending")).toContainText("Your plan ends on 1 Feb 2099; then your studio moves to the Free plan.");
  await expect(main.getByText(/cash/i)).toHaveCount(0);
  await expect(main.getByRole("group", { name: "Billing cycle" })).toHaveCount(0);
  await expect(main.getByRole("button", { name: /continue/i })).toHaveCount(0);
  await page.setViewportSize({ width: 320, height: 800 });
  expect((await measure(page)).sideways).toBeLessThanOrEqual(0);
  const results = await new AxeBuilder({ page }).include("main").withTags(["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"]).analyze();
  expect(results.violations.map((v) => v.id)).toEqual([]);
});
