import { randomUUID } from "node:crypto";
import { mkdirSync } from "node:fs";
import { test, expect, type BrowserContext, type Page } from "@playwright/test";
import { RESULTS_DIR, STAGING_BASE_URL } from "./staging";

/**
 * STAGING-TEST-ADMIN, Phase 3 (18 Dec 2026): the platform admin's billing flows from #684–#690, run in the real
 * staging UI as the staging-only test admin. One serial run: a failed flow stops the ones after it, with a screenshot.
 *
 *   (b) a paid manual activation asks for the business details first, then succeeds with method Cash
 *   (e) "How the studio paid" is required for a paid plan; Cash says the invoice is due now; the receipt links to
 *       Invoices to issue (#690)
 *   (c) Invoices to issue: the row is there, Overdue at once (cash), with the plan's amount; Copy for SelfCare copies
 *       the NIPT and the amount
 *   (d) record a NIVF, edit it, and the audit log shows the old and the new one
 *   (f) the inbox's lists for support requests, on a combination that is always empty (SUPPORT-ASSISTANT 17.2)
 *   (g) Support figures, with the questions people asked taken out before the page gets them
 *   (h) Policy notices: switched off, with the earliest date (PRIVACY-NOTICE)
 *
 * The studio comes from the public owner sign-up (the same two API calls the sign-up page makes), named
 * "QA staging studio <run id>", with fixture values only. A new studio is in its trial, and a cash activation starts
 * only from NoSubscription, PastDue, GracePeriod or Cancelled (subscriptionKnowledge.ts), so the admin first cancels
 * the trial from the same page. The studio stays on staging (listed in the run report).
 * Nothing here prints, screenshots or stores the admin password (D8).
 */

const ADMIN_EMAIL = process.env.STAGING_TEST_ADMIN_EMAIL ?? "";
const ADMIN_PASSWORD = process.env.STAGING_TEST_ADMIN_PASSWORD ?? "";
const RUN_ID = process.env.GITHUB_RUN_ID ?? String(Date.now());

// Fixture values, unique per run. A NIPT is a letter, 8 digits and a letter; registration refuses one already in use.
const DIGITS = RUN_ID.replace(/\D/g, "").slice(-8).padStart(8, "0");
const NIPT = `Q${DIGITS}Z`;
const STUDIO_NAME = `QA staging studio ${RUN_ID}`;
const SLUG = `qa-staging-studio-${RUN_ID}`;
const OWNER_EMAIL = `delivered+qa-${RUN_ID}@resend.dev`; // Resend's test sink: staging sends real email
const NIVF_FIRST = `QA-${RUN_ID}-A`;
const NIVF_EDITED = `QA-${RUN_ID}-B`;
const SHOTS = `${RESULTS_DIR}/screenshots`;

test.skip(!ADMIN_EMAIL || !ADMIN_PASSWORD, "STAGING_TEST_ADMIN_EMAIL or STAGING_TEST_ADMIN_PASSWORD is not set");
test.describe.configure({ mode: "serial" });

let context: BrowserContext;
let page: Page;
let studioId = "";
let monthlyPrice = "";

async function shot(name: string): Promise<void> {
  // Never the sign-in page: its password field is filled there (D8).
  if (new URL(page.url()).pathname.startsWith("/login")) return;
  await page.screenshot({ path: `${SHOTS}/${name}.png`, fullPage: true });
}

/** A new account's first page: the onboarding tour, then its closing notice (12 Dec lesson: they block clicks). */
async function dismissTour(): Promise<void> {
  for (const name of ["Skip tour", "Got it"]) {
    const button = page.getByRole("button", { name, exact: true });
    try {
      await button.waitFor({ state: "visible", timeout: 4_000 });
      await button.click();
    } catch {
      // Not shown on this page.
    }
  }
}

function invoiceRow() {
  return page.locator("tr", { hasText: STUDIO_NAME }).first();
}

test.beforeAll(async ({ browser, playwright }) => {
  mkdirSync(SHOTS, { recursive: true });

  // The public owner sign-up, as RegisterStudioPage does it: the studio and its owner's account in one request
  // (SIGNUP-CLEANUP, 21 Dec 2026: the old two calls, POST /studios then /auth/register as owner, are gone).
  const api = await playwright.request.newContext({ baseURL: STAGING_BASE_URL });
  try {
    const signUp = await api.post("/api/v1/auth/register/studio-owner", {
      data: {
        studio: {
          name: STUDIO_NAME, slug: SLUG, city: "Tirana", latitude: 41.3275, longitude: 19.8187,
          ownerEmail: OWNER_EMAIL, nipt: NIPT, addressLine1: "Rruga e Testit 1",
          countryCode: "AL", currency: "ALL", timezone: "Europe/Tirane",
        },
        password: `${randomUUID()}Aa1`,
      },
    });
    expect(signUp.ok(), `owner sign-up answered ${signUp.status()}`).toBeTruthy();
    studioId = ((await signUp.json()) as { id: string }).id;
  } finally {
    await api.dispose();
  }

  context = await browser.newContext({
    baseURL: STAGING_BASE_URL,
    viewport: { width: 1366, height: 900 },
    colorScheme: "light",
    permissions: ["clipboard-read", "clipboard-write"],
  });
  await context.addInitScript(() => window.localStorage.setItem("cookie-consent", "accepted"));
  page = await context.newPage();

  // The real sign-in form is part of what is checked.
  await page.goto("/login");
  await page.locator("#email").fill(ADMIN_EMAIL);
  await page.locator("#password").fill(ADMIN_PASSWORD);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await page.waitForURL((url) => url.pathname.startsWith("/platform"), { timeout: 30_000 });
  await dismissTour();
});

// A failed flow leaves a screenshot of where it stopped (never the sign-in page, see shot()).
test.afterEach(async ({ browserName }, info) => {
  if (page && info.status !== info.expectedStatus) {
    await shot(`FAILED-${info.title.slice(1, 2)}-${browserName}`).catch(() => undefined);
  }
});

test.afterAll(async () => {
  await context?.close();
});

test("(e) a paid plan needs how the studio paid, and the business details are asked first", async () => {
  await page.goto(`/platform/studios/${studioId}`);
  await dismissTour();

  // Out of the trial first, so this activation starts from a subscription that has ended.
  await page.getByRole("button", { name: "Cancel Subscription", exact: true }).click();
  await page.getByRole("button", { name: "Cancel subscription", exact: true }).click();
  const activate = page.getByRole("button", { name: "Activate", exact: true });
  await expect(activate).toBeVisible({ timeout: 20_000 });
  await shot("e0-trial-cancelled");
  await activate.click();

  const plan = page.getByLabel("Plan", { exact: true });
  const options = (await plan.locator("option").allTextContents()).map((o) => o.trim());
  const paid = options.find((o) => o === "Starter") ?? options.find((o) => o !== "" && !/^select|^free/i.test(o));
  expect(paid, `a paid plan among: ${options.join(", ")}`).toBeTruthy();
  await plan.selectOption({ label: paid as string });

  await expect(page.getByText("How the studio paid", { exact: true })).toBeVisible();
  await expect(page.getByText("Invoice details", { exact: true })).toBeVisible();

  const happens = (await page.getByText(/ a month, paid through /).first().textContent()) ?? "";
  monthlyPrice = /, at (.+?) a month/.exec(happens)?.[1] ?? "";
  expect(monthlyPrice, `the plan's monthly price in: ${happens}`).not.toBe("");

  await page.getByRole("button", { name: "Activate subscription" }).click();
  await expect(page.getByText("Choose how the studio paid: cash or bank transfer.")).toBeVisible();
  await shot("e1-method-required");
});

test("(b) with Cash and the business details filled in, the activation succeeds", async () => {
  await page.getByRole("radio", { name: /^Cash/ }).check();
  await expect(page.getByText(/^Paid in cash: the invoice is due now\./)).toBeVisible();

  await page.locator("#activation-billing-detail-billingName").fill(STUDIO_NAME);
  await page.locator("#activation-billing-detail-addressLine").fill("Rruga e Testit 1");
  await page.locator("#activation-billing-detail-city").fill("Tirana");
  await page.getByRole("radio", { name: "My studio has a NIPT" }).check();
  await page.locator("#activation-billing-detail-nipt").fill(NIPT);
  await shot("b1-details-filled");

  await page.getByRole("button", { name: "Activate subscription" }).click();
  await expect(page.getByText(`Subscription activated for ${STUDIO_NAME}`)).toBeVisible({ timeout: 20_000 });
  await shot("b2-activated");
});

test("(e) the receipt says the cash invoice is due now and links to Invoices to issue", async () => {
  await expect(page.getByText(
    "Cash invoice: issue it on SelfCare now, at the moment of payment, and hand it to the studio.")).toBeVisible();
  await expect(page.getByRole("link", { name: "Open Invoices to issue" })).toHaveAttribute("href", "/platform/invoices");
  await shot("e2-receipt");
});

test("(c) Invoices to issue: overdue at once, the plan's amount, and Copy for SelfCare", async () => {
  await page.getByRole("link", { name: "Open Invoices to issue" }).click();
  await page.waitForURL((url) => url.pathname === "/platform/invoices");

  const row = invoiceRow();
  await expect(row).toBeVisible({ timeout: 20_000 });
  await expect(row).toContainText("Cash activation");
  await expect(row).toContainText("Cash invoice: issue now, at the moment of payment");
  await expect(row).toContainText("Overdue");
  await expect(row).toContainText(monthlyPrice);
  await expect(row).toContainText(NIPT);

  await row.getByRole("button", { name: "Copy for SelfCare" }).click();
  const copied = await page.evaluate(() => navigator.clipboard.readText());
  expect(copied).toContain(NIPT);
  expect(copied).toContain(`Buyer: ${STUDIO_NAME}`);
  expect(copied).toMatch(/^Amount: .+/m);
  expect(copied).toContain(monthlyPrice);
  await shot("c-invoices-to-issue");
});

test("(d) a NIVF is recorded, then edited, and the audit log shows the old and the new", async () => {
  await invoiceRow().getByRole("button", { name: "Record NIVF" }).click();
  const recordForm = page.getByTestId("nivf-form");
  await recordForm.getByLabel("NIVF", { exact: true }).fill(NIVF_FIRST);
  await recordForm.getByRole("button", { name: "Record NIVF" }).click();
  await expect(page.getByText("NIVF recorded: the invoice is issued.")).toBeVisible();

  await page.goto("/platform/invoices?status=Issued");
  await expect(invoiceRow()).toContainText(`NIVF ${NIVF_FIRST}`, { timeout: 20_000 });
  await invoiceRow().getByRole("button", { name: "Edit NIVF" }).click();
  const editForm = page.getByTestId("nivf-form");
  await editForm.getByLabel("NIVF", { exact: true }).fill(NIVF_EDITED);
  await editForm.getByRole("button", { name: "Save NIVF" }).click();
  await expect(page.getByText("NIVF updated.")).toBeVisible();
  await expect(invoiceRow()).toContainText(`NIVF ${NIVF_EDITED}`);
  await shot("d1-nivf-edited");

  await page.goto(`/platform/audit-log?action=FiscalInvoice.NivfEdited&studioId=${studioId}`);
  await page.getByRole("button", { name: /Show details for FiscalInvoice\.NivfEdited/ }).first().click();
  const details = page.locator("pre").first();
  await expect(details).toContainText(NIVF_FIRST);
  await expect(details).toContainText(NIVF_EDITED);
  await shot("d2-audit-old-and-new");
});

// The results of this run can be downloaded, so nothing a person wrote may be on a page here: not in a screenshot, and not
// in the text Playwright keeps of a failed page. A visitor's request always goes to the TattooOS team, so this list is empty.
test("(f) the inbox narrows support requests by reader, source and admin", async () => {
  const answered = page.waitForResponse((r) => r.url().includes("/platform/feedback?") && r.url().includes("reader=StudioOwner"));
  await page.goto("/platform/feedback?status=all&reader=StudioOwner&source=Guest");
  expect((await answered).status()).toBe(200);
  await expect(page.getByLabel("Read by")).toHaveValue("StudioOwner");
  await expect(page.getByLabel("Sent with")).toHaveValue("Guest");
  await expect(page.getByLabel("Assigned to").locator("option", { hasText: /^Me \(/ })).toHaveCount(1);
  await expect(page.getByText("Nothing matches these filters.")).toBeVisible();
  await shot("f-inbox-lists");
});

test("(g) Support figures shows the numbers for each period", async () => {
  await page.route("**/api/v1/platform/support-figures?**", async (route) => {
    const response = await route.fetch();
    const figures = (await response.json()) as { unanswered: unknown[] };
    expect(Array.isArray(figures.unanswered)).toBe(true);
    await route.fulfill({ response, json: { ...figures, unanswered: [] } });
  });
  await page.getByRole("link", { name: "Support figures", exact: true }).click();
  await page.waitForURL((url) => url.pathname === "/platform/support-figures");
  for (const label of ["Chats", "Solved without a person", "Questions without an answer", "Thumbs up", "Cost this month"]) {
    await expect(page.getByText(label, { exact: true })).toBeVisible();
  }
  await page.getByRole("button", { name: "90 days" }).click();
  await expect(page.getByText("In the last 90 days")).toBeVisible();
  await expect(page.getByText(/pauses at \$30\.00$/)).toBeVisible();
  await shot("g-support-figures");
});

test("(h) Policy notices is switched off and names the earliest date", async () => {
  await page.getByRole("link", { name: "Policy notices", exact: true }).click();
  await page.waitForURL((url) => url.pathname === "/platform/policy-notices");
  await expect(page.getByText(/^Not switched on\. If the first emails go out tomorrow, the policy can change on \d{1,2} \w+ \d{4} at the earliest\.$/)).toBeVisible();
  await expect(page.getByText("Emails are switched", { exact: true })).toBeVisible();
  await expect(page.locator("[data-policy-notice]")).toHaveCount(0);
  await shot("h-policy-notices");
});
