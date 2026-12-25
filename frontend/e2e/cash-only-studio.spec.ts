import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import {
  APPT_ID, ARTIST_ID, CLIENT_ID, CLIENT_TOKEN, OWNER_TOKEN, PAYMENT_ID, SETTINGS_OPEN_MS, STUDIO_ID, answerOutsideRequests, loginAs,
  mockApiFallback, mockStudioSettings, mockStudioZone,
} from "./helpers";

// CASH-ONLY-STUDIO (25 Dec 2026): every new studio starts without POK. Its clients got an open "Card" tab with "Card payments
// are temporarily unavailable" in red, while Help promised them cash only. Here: cash at once and not a word about cards, on a
// phone and on a computer, and no card order is asked for. The light and dark projects give both schemes. Sample data.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const NO_POK = {
  cardPaymentsAvailable: false, pokEnvironment: null, currency: "EUR", cardUnavailableReason: "provider_not_connected",
  savedCardsAvailable: false, giftCardAndPackageSalesAvailable: false,
};
const BOOKING = {
  id: APPT_ID, studioId: STUDIO_ID, artistId: ARTIST_ID, clientId: CLIENT_ID, date: "2099-03-05T10:00:00Z", endDate: "2099-03-05T12:00:00Z",
  durationMinutes: 120, status: "Pending", depositStatus: "Pending", depositAmount: 50, notes: null, createdAt: "2026-12-01T10:00:00Z",
};

/** Answers for a studio without POK. Returns the card orders that were asked for: there must be none. */
async function studioWithoutPok(page: Page): Promise<string[]> {
  const cardOrders: string[] = [];
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await mockStudioZone(page);
  await page.route("**/api/v1/payments/capabilities", (r) => r.fulfill(json(NO_POK)));
  await page.route("**/api/v1/payments/appointment/*", (r) => r.fulfill(json(null)));
  await page.route("**/api/v1/payments/deposit", (r) => { cardOrders.push(r.request().url()); return r.fulfill(json({})); });
  return cardOrders;
}

const sideways = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);

for (const width of [390, 1280]) {
  test(`My bookings at ${width}px: the deposit is cash only, with no tabs and no word about cards`, async ({ page }, info) => {
    await page.setViewportSize({ width, height: 800 });
    const cardOrders = await studioWithoutPok(page);
    await page.route("**/api/v1/appointments/mine", (r) => r.fulfill(json([BOOKING])));
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);

    await page.getByRole("button", { name: /^Pay deposit/ }).click();
    await expect(page.getByText("Pay at the studio")).toBeVisible();
    await expect(page.getByRole("button", { name: /pay cash at the studio/i })).toBeVisible();
    await expect(page.getByRole("button", { name: /^(card|cash|new card|saved card)$/i })).toHaveCount(0);
    await expect(page.getByText(/unavailable|by card|card payment/i)).toHaveCount(0);
    expect(await sideways(page)).toBe(0);
    expect(cardOrders).toEqual([]);
    expect((await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]).analyze()).violations).toEqual([]);
    await page.screenshot({ path: info.outputPath(`cash-only-${width}.png`) });
  });
}

test("a card link of a studio that stopped taking cards says to pay in cash", async ({ page }, info) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await studioWithoutPok(page);
  await page.route(`**/api/v1/payments/${PAYMENT_ID}/client-token`, (r) => r.fulfill(json({ clientToken: "order-sample", amount: 50, currency: "EUR" })));
  await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
  await page.goto(`/pay/${PAYMENT_ID}`);

  await expect(page.getByText("You can't pay this deposit by card. Pay it in cash at the studio.")).toBeVisible();
  await expect(page.getByText(/temporarily/i)).toHaveCount(0);
  await page.screenshot({ path: info.outputPath("cash-only-link.png") });
});

test("the owner's New payment says why, and leads to where POK is connected", async ({ page }, info) => {
  await page.setViewportSize({ width: 390, height: 800 });
  await studioWithoutPok(page);
  await mockStudioSettings(page); // the link at the end leads there
  await page.route(/\/api\/v1\/appointments(\?|$)/, (r) => r.fulfill(json([BOOKING])));
  await page.route(/\/api\/v1\/clients(\?|$)/, (r) => r.fulfill(json([{ id: CLIENT_ID, firstName: "Ana", lastName: "Silva", email: "ana@example.com" }])));
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.goto("/payments/new");

  await page.getByRole("button", { name: /Ana Silva/ }).click();
  await expect(page.getByText(/Connect POK to take cards\. Until then, record deposits in cash\./)).toBeVisible();
  await expect(page.getByText(/temporarily/i)).toHaveCount(0);
  await page.screenshot({ path: info.outputPath("cash-only-owner.png") });
  await page.getByRole("link", { name: "Connect POK" }).click();
  await expect(page, "the address changes once Studio Settings is there").toHaveURL(/\/studios\/me\?section=money/, { timeout: SETTINGS_OPEN_MS });
  await expect(page.getByText("Card deposits — POK")).toBeVisible({ timeout: SETTINGS_OPEN_MS });
});
