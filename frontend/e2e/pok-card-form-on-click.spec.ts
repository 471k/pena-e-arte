import { test, expect, type Page, type Request } from "@playwright/test";
import { CLIENT_TOKEN, PAYMENT_ID, mockApiFallback, mockAuthLogin, loginAs } from "./helpers";

// RUN16 (counsel's signed answer 5.10, 16 Dec 2026). POK's card form contacts POK and third parties (CyberSource, a
// Visa company, and Google Analytics) as soon as it loads, before the payer types anything. So a checkout loads it
// only after the payer clicks "Pay by card". In a real browser, with POK's real SDK (unit tests mock it): before the
// click, not one request leaves for POK's form hosts or the services its form loads; after the click, the form calls
// POK (the positive control that shows this listener would have seen a form loading early).
// Every such request is aborted, so the test never reaches POK's servers.

const POK_FORM_HOSTS =
  /(^|\.)(pokpay\.io|cardinalcommerce\.com|cardinaltrusted\.com|online-metrix\.net|cybersource\.com|google-analytics\.com|googletagmanager\.com)$/;

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });

/** Records every request to POK's form hosts and aborts it. */
async function recordPokRequests(page: Page): Promise<string[]> {
  const toPok: string[] = [];
  page.on("request", (request: Request) => {
    const host = new URL(request.url()).hostname;
    if (POK_FORM_HOSTS.test(host)) toPok.push(host);
  });
  await page.route((url: URL) => POK_FORM_HOSTS.test(url.hostname), (route) => route.abort());
  return toPok;
}

const NOTICE = "The card form is provided by POK. Opening it shares technical data with POK and its payment providers.";

test("deposit checkout: nothing reaches POK's card form hosts until the payer clicks Pay by card", async ({ page }) => {
  const toPok = await recordPokRequests(page);
  await mockApiFallback(page);
  await mockAuthLogin(page, CLIENT_TOKEN);
  await page.route(`**/api/v1/payments/${PAYMENT_ID}/client-token`, (route) =>
    route.fulfill(json({ clientToken: "order-e2e-run16", amount: 50, currency: "EUR" })));
  await page.route("**/api/v1/payments/capabilities", (route) =>
    route.fulfill(json({
      cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null,
      savedCardsAvailable: false,
    })));

  // C01: a client lands on their bookings, /my-appointments.
  await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
  await page.goto(`/pay/${PAYMENT_ID}`);

  const payByCard = page.getByRole("button", { name: "Pay by card" });
  await expect(payByCard).toBeVisible();
  await expect(page.getByText(NOTICE)).toBeVisible();
  await page.waitForLoadState("networkidle");
  expect(toPok, "requests to POK's form hosts before the click").toEqual([]);

  await payByCard.click();
  await expect.poll(() => toPok.length, { message: "the form calls POK once opened" }).toBeGreaterThan(0);
  await expect(payByCard).toBeHidden();
});

// SAVED-CARD-GATE (22 Dec 2026): the same rule for the form that saves a card.
test("Payment Methods: nothing reaches POK's card form hosts until the client clicks Add a card", async ({ page }) => {
  const toPok = await recordPokRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/payments/capabilities", (route) =>
    route.fulfill(json({
      cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null,
      savedCardsAvailable: true,
    })));

  await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
  await page.goto("/clients/me/payment-methods");

  const addCard = page.getByRole("button", { name: "Add a card" });
  await expect(addCard).toBeVisible();
  await expect(page.getByText(NOTICE)).toBeVisible();
  await page.waitForLoadState("networkidle");
  expect(toPok, "requests to POK's form hosts before the click").toEqual([]);

  await addCard.click();
  await expect.poll(() => toPok.length, { message: "the form calls POK once opened" }).toBeGreaterThan(0);
  await expect(addCard).toBeHidden();
});
