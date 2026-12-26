import { test, expect, type Page } from "@playwright/test";
import {
  STUDIO_ID, OWNER_TOKEN, CLIENT_TOKEN, ARTIST_TOKEN, makeJwt, mockApiFallback, mockStudioSettings, loginAs, answerOutsideRequests,
} from "./helpers";

// MESSAGES-PAGE step 1 (22 Dec 2026): every signed-in page fits the window, and its own header is pinned directly under
// the top bar. Before, each page was 56px too tall and its header slid under the bar on scroll; on 15 admin and billing
// pages it stopped 8px too low. src/app/__tests__/signedInPageHeight.test.ts holds the classes; this measures the result.
//
// Pages are opened inside the app, not with page.goto: more than about six full loads in one test makes Chromium drop
// some of the dev server's module requests, and the page stays blank.

const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const SHELL = 56; // the layouts' h-14 header
const json = (b: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(b) });
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false,
  isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
};

// What the catch-all's `[]` breaks. An empty answer where the page has one; the others never answer, so those pages are
// measured in their loading state.
const EMPTY: Record<string, unknown> = {
  "billing/usage": null,
  "artists/*/schedule": { schedule: [], timeOff: [] },
  "platform/policy-notices": {
    key: "privacy-2027-01", effectiveDate: null, emailDeadlineUtc: null, emailsEnabled: false, openAccounts: 0, sent: 0, waiting: 0, // gitleaks:allow
    failed: 0, notNeeded: 0, dismissed: 0, firstSentAt: null, lastSentAt: null, maxEmailsPerDay: 40, earliestEffectiveDate: "2027-01-04",
    state: "Off",
  },
  "platform/audit-log": { items: [], totalCount: 0, page: 1, pageSize: 25 },
  "platform/audit-log?*": { items: [], totalCount: 0, page: 1, pageSize: 25 },
  "platform/audit-log/vocabulary": { actions: [], targetTypes: [] },
  "platform/help-search-insights*": { totalSearches: 0, days: 30, topQueries: [], zeroResultQueries: [] },
  "reports/my-earnings*": {
    monthlyTrend: [], periodTotal: 0, clientPaidTotal: 0, payments: [], currency: "ALL", excludedOtherCurrencyCount: 0,
    shareIsKnown: true, arrangement: "Commission", commissionRate: 50, flatFeePerSession: null,
  },
};
const LOADING = [
  "billing/subscription", "platform/health*", "platform/invoices-to-issue*", "platform/launch-offer/**", "platform/pok/plans*",
  "platform/reports/**", "platform/plan-usage-report*", "platform/traffic/**", "clients/me", "clients/me/profile",
];

/** The bar above the top bar that says a legal text changes (PRIVACY-NOTICE): each page gives up its height. */
const POLICY_NOTICE = {
  key: "privacy-2027-01", effectiveDate: "2027-01-05", // gitleaks:allow
  message: "Our Privacy Policy changes on 5 January 2027. It now covers support requests and their pictures. We’ll also ask before using Meta’s ad cookies, and they stay off unless you allow them.",
};

interface Role { token: string; email: string; pages: ReadonlyArray<[path: string, header: string]> }
const ACCOUNT: Role["pages"] = [
  ["/account/change-password", "Change Password"], ["/account/devices", "Signed-in devices"], ["/account/change-email", "Change Email"],
];
const ROLES: Record<string, Role> = {
  owner: {
    token: OWNER_TOKEN, email: "owner@tinta-alma.com",
    pages: [
      ["/schedule", "Schedule"], ["/schedule/availability", "Working hours"], ["/artists", "Artists"], ["/artists/new", "Artists"],
      ["/clients", "Clients"], ["/clients/new", "Clients"], ["/designs", "Designs"], ["/designs/new", "Designs"],
      ["/services", "Services"], ["/services/new", "Services"], ["/deposit-rules", "Deposit Rules"], ["/deposit-rules/new", "Deposit Rules"],
      ["/waitlist", "Waitlist"], ["/booth-rent", "Booth Rent"], ["/gift-cards", "Gift Cards"], ["/packages", "Packages"],
      ["/intake-form-builder", "Intake Form Builder"], ["/promo-codes", "Promo Codes"], ["/promo-codes/new", "Promo Codes"],
      ["/forms/intake", "Intake Forms"], ["/forms/consent", "Consent Forms"], ["/notifications", "Notification Log"],
      ["/billing", ""], ["/billing/subscribe", "Choose a Plan"], ["/campaigns", "Marketing Campaigns"], ["/earnings", "Earnings"],
      ["/conduct-reports", "Client conduct"], ["/messages", "Messages"], ["/payments", "Payments"], ["/payments/new", "Payments"], ...ACCOUNT,
    ],
  },
  artist: {
    token: ARTIST_TOKEN, email: "rafaela@tinta-alma.com",
    pages: [
      ["/schedule", "Schedule"], ["/schedule/availability", "Working hours"], ["/earnings", "Earnings"], ["/clients", "Clients"],
      ["/designs", "Designs"], ["/services", "Services"], ["/deposit-rules", "Deposit Rules"], ["/waitlist", "Waitlist"],
      ["/forms/intake", "Intake Forms"], ["/forms/consent", "Consent Forms"], ["/notifications", "Notification Log"],
      ["/conduct-reports", "Reports About Me"], ["/messages", "Messages"], ["/artists", "Artists"], ...ACCOUNT,
    ],
  },
  client: {
    token: makeJwt("client", "user-id-client", "ana@example.com", STUDIO_ID, { email_verified: "true" }), email: "ana@example.com",
    pages: [
      ["/my-studios", "My Studios"], ["/designs", "Designs"], ["/forms/intake", "Intake Forms"], ["/forms/consent", "Consent Forms"],
      ["/forms/intake/new", "Intake Form"], ["/forms/consent/new", "Consent Form"], ["/packages/buy", "Packages"],
      ["/waitlist/mine", "My Waitlist"], ["/messages", "Messages"], ["/clients/me", "My Profile"],
      ["/clients/me/payment-methods", "Payment Methods"], ...ACCOUNT,
    ],
  },
  admin: {
    token: ADMIN_TOKEN, email: "admin@tattooos.co",
    pages: [
      ["/platform/traffic", "Live Traffic"], ["/platform/health", "Health"], ["/platform/studios", "Studios"], ["/platform/plans", "Plans"],
      ["/platform/plans/new", "New plan"], ["/platform/subscriptions", "Subscriptions"], ["/platform/launch-offer-step-ups", "Offer step-ups"],
      ["/platform/invoices", "Invoices to issue"], ["/platform/referrals", "Referral Codes"], ["/platform/reports", "Industry Reports"],
      ["/platform/feedback", "Feedback Inbox"], ["/platform/help-insights", "Help Search Insights"], ["/platform/audit-log", "Audit Log"],
      ["/platform/policy-notices", "Policy notices"],
      ["/platform/conduct-reports", "Conduct Reports"], ...ACCOUNT,
    ],
  },
};

interface SignInOptions { width?: number; height?: number; cookieBar?: boolean; tour?: boolean; policyNotice?: boolean }
async function signIn(page: Page, role: Role, { width = 1440, height = 1400, cookieBar = false, tour = false, policyNotice = false }: SignInOptions = {}) {
  await page.setViewportSize({ width, height });
  if (!cookieBar) await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json(STUDIO)));
  for (const [url, body] of Object.entries(EMPTY)) await page.route(`**/api/v1/${url}`, (r) => r.fulfill(json(body)));
  for (const url of LOADING) await page.route(`**/api/v1/${url}`, () => {});
  if (policyNotice) await page.route("**/api/v1/policy-notice", (r) => r.fulfill(json(POLICY_NOTICE)));
  if (tour) {
    await page.route("**/api/v1/onboarding/tour-status*", (r) => r.fulfill(json({ hasCompletedTour: false })));
    // The owner's tour opens Studio Settings. Usually it has moved on before the page is there; when it isn't faster, the
    // page needs answers it can show, or it falls over and takes the tour's target with it.
    await mockStudioSettings(page);
  }
  await loginAs(page, role.token, role.email, /^(?!.*\/login).+/);
}

/** Opens a page of the app without loading the document again. `header`: words of its header, or "" for one that has none. */
async function open(page: Page, path: string, header: string) {
  await page.evaluate((to) => {
    history.pushState({}, "", to);
    dispatchEvent(new PopStateEvent("popstate", { state: {} }));
  }, path);
  const head = page.locator("#main-content header").first();
  // The page before stays until this one's code has arrived, and the dev server compiles it on the first visit.
  if (header) await expect(head, path).toContainText(header, { timeout: 20_000 });
  else await expect(head, path).toHaveText("", { timeout: 20_000 });
  await expect(head, path).toBeVisible();
  await expect(page.locator("#main-content"), path).not.toContainText("Something went wrong");
}

/** How far the document scrolls, and where the page's header stands once a long page is scrolled. */
const measure = (page: Page) => page.evaluate(() => {
  const root = document.documentElement;
  const extra = root.scrollHeight - root.clientHeight;
  const head = document.querySelector<HTMLElement>("#main-content header")!;
  // Messages is never longer than the window (its list and conversation scroll: messages-page.spec.ts).
  // So both notices stay above it: the page's own, and the policy notice above the top bar.
  const notice = [...document.querySelectorAll<HTMLElement>("#main-content > [data-page-notice], [data-policy-notice]")]
    .reduce((sum, bar) => sum + bar.getBoundingClientRect().height, 0);
  if (head.closest("[data-fill-viewport]")) return { extra, headerTop: Math.round(head.getBoundingClientRect().top - notice), scrolled: true };
  const spacer = document.createElement("div");
  spacer.style.cssText = "height:3000px;flex-shrink:0";
  head.parentElement!.append(spacer);
  window.scrollTo(0, 1500);
  const result = { extra, headerTop: Math.round(head.getBoundingClientRect().top), scrolled: window.scrollY > 1000 };
  spacer.remove();
  window.scrollTo(0, 0);
  return result;
});

// An unconfirmed email shows a notice above every client page, and the page gives up that much of its height. The token of
// helpers.ts says nothing about the email, which counts as unconfirmed.
const UNCONFIRMED: Role = { ...ROLES.client, token: CLIENT_TOKEN };
const FITS: ReadonlyArray<[name: string, role: Role, size: SignInOptions]> = [
  ...Object.entries(ROLES).map(([name, role]) => [name, role, {}] as [string, Role, SignInOptions]),
  ["client with an unconfirmed email", UNCONFIRMED, {}],
  ["client with an unconfirmed email, on a phone", UNCONFIRMED, { width: 390 }],
  ["owner with a policy notice", ROLES.owner, { policyNotice: true }],
  ["admin with a policy notice", ROLES.admin, { policyNotice: true }],
  ["client with an unconfirmed email and a policy notice, on a phone", UNCONFIRMED, { width: 390, policyNotice: true }],
];
for (const [name, role, size] of FITS) {
  test(`${name}: every short page fits the window, and its header is pinned right under the top bar`, async ({ page }) => {
    test.setTimeout(120_000);
    await signIn(page, role, size);
    const notice = page.locator("#main-content > [data-page-notice]");
    const wrong: string[] = [];
    for (const [path, header] of role.pages) {
      await open(page, path, header);
      await expect(notice, path).toHaveCount(role === UNCONFIRMED ? 1 : 0);
      await expect(page.locator("[data-policy-notice]"), path).toHaveCount(size.policyNotice ? 1 : 0);
      const fits = { extra: 0, headerTop: SHELL, scrolled: true };
      // Polled: a list can still be arriving when its header already stands.
      await expect.poll(async () => JSON.stringify(await measure(page)), { timeout: 5_000 }).toBe(JSON.stringify(fits))
        .catch(async () => { wrong.push(`${path}: ${JSON.stringify(await measure(page))}`); });
    }
    expect(wrong).toEqual([]);
  });
}

test("a list that is still loading fits too", async ({ page }) => {
  await signIn(page, ROLES.owner);
  await page.route(/\/api\/v1\/(clients|payments)(\?.*)?$/, () => {});
  for (const [path, header] of [["/clients", "Clients"], ["/payments", "Payments"]] as const) {
    await open(page, path, header);
    expect(await measure(page), path).toEqual({ extra: 0, headerTop: SHELL, scrolled: true });
  }
});

test("with the cookie bar showing: the page still fits, and nothing of it sits under the bar", async ({ page }) => {
  await signIn(page, ROLES.owner, { cookieBar: true });
  const bar = page.locator("[data-cookie-banner]");
  for (const [path, header] of [["/clients", "Clients"], ["/billing", ""]] as const) {
    await open(page, path, header);
    await expect(bar).toBeVisible();
    expect((await measure(page)).extra, path).toBe(0);
    const pageEnd = await page.locator("#main-content header").first().evaluate((h) => h.parentElement!.getBoundingClientRect().bottom);
    expect(pageEnd, path).toBeLessThanOrEqual((await bar.boundingBox())!.y + 1);
  }
});

test("844 x 390, a phone on its side: the page header scrolls away and gives its room back", async ({ page }) => {
  await signIn(page, ROLES.owner, { width: 844, height: 390 });
  for (const [path, header] of [["/clients", "Clients"], ["/billing", ""], ["/schedule", "Schedule"]] as const) {
    await open(page, path, header);
    expect(await page.locator("#main-content header").first().evaluate((h) => getComputedStyle(h).position), path).toBe("relative");
    expect((await measure(page)).headerTop, path).toBeLessThan(0);
  }
});

// The scroll padding is measured a frame after a page appears; a link to a section scrolls before that. It used to land
// under the page's header on the way in and right only the second time (SettingsGroup's SCROLL_MARGIN).
test("a link to one section of Studio Settings lands just below the page header, from another page and from the same one", async ({ page }) => {
  await signIn(page, ROLES.owner, { height: 900 });
  await mockStudioSettings(page);
  const landing = (id: string) => page.evaluate((section) => {
    const head = document.querySelector<HTMLElement>("#main-content header")!.getBoundingClientRect();
    const gap = Math.round(document.getElementById(`settings-group-${section}`)!.getBoundingClientRect().top - head.bottom);
    const atTheEnd = window.scrollY + window.innerHeight >= document.documentElement.scrollHeight - 2;
    if (gap < 0) return `${gap}px: under the header`;
    return gap <= 40 || atTheEnd ? "below the header" : `${gap}px: too far down`;
  }, id);
  const lands = async (id: string) => {
    await open(page, `/studios/me?section=${id}`, "Studio Settings");
    // Polled: the jump follows the opening of the group.
    await expect.poll(() => landing(id), { message: id }).toBe("below the header");
  };
  await lands("hours");
  await lands("money");
  await open(page, "/clients", "Clients");
  await lands("money");
});

test("admin, one studio: the side column stops below the page header, not under it", async ({ page }) => {
  await signIn(page, ROLES.admin, { height: 900 });
  await page.route(`**/api/v1/studios/${STUDIO_ID}`, (r) => r.fulfill(json({ ...STUDIO, subscriptionStatus: "Active", pastDueSince: null })));
  await page.route(`**/api/v1/platform/studios/${STUDIO_ID}/summary`, (r) => r.fulfill(json({
    ownerEmail: "owner@tinta-alma.com", ownerDisplayName: "Rafaela Costa", artistCount: 5, clientCount: 214, appointmentCount: 1203, recentRefunds: [],
  })));
  await open(page, `/platform/studios/${STUDIO_ID}`, "Tinta & Alma");
  await expect(page.getByText("Actions", { exact: true })).toBeVisible();
  const gap = await page.evaluate(() => {
    const head = document.querySelector<HTMLElement>("#main-content header")!;
    const side = document.querySelector<HTMLElement>("[class*='page-lg:sticky']")!;
    // A left column long enough for the side column to stick.
    side.parentElement!.firstElementChild!.append(Object.assign(document.createElement("div"), { style: "height:3000px" }));
    window.scrollTo(0, 1200);
    return Math.round(side.getBoundingClientRect().top - head.getBoundingClientRect().bottom);
  });
  expect(gap).toBeGreaterThanOrEqual(0);
  expect(gap).toBeLessThanOrEqual(24);
});

// Each role's tour points at the menu and the top bar, which sit in the shell. The tour skips a stop whose target isn't
// there: a client without bookings has no "details" link, and the dev server sends Studio Settings slower than the tour
// waits for its four cards. Nothing else may be skipped, and every stop shown is on something inside the window.
const STOPS_ON_A_PAGE: Record<string, number> = { owner: 4, artist: 0, client: 1, admin: 0 };
const TOURS = Object.entries(ROLES).flatMap(([name, role]) => [false, true].map((policyNotice) => ({ name, role, policyNotice })));
for (const { name, role, policyNotice } of TOURS) {
  test(`${name}${policyNotice ? " with a policy notice" : ""}: the tour still finds every stop in the menu and the top bar`, async ({ page }) => {
    test.setTimeout(60_000);
    await signIn(page, role, { height: 1000, tour: true, policyNotice });
    await expect(page.locator("[data-policy-notice]")).toHaveCount(policyNotice ? 1 : 0);
    const tour = page.locator("[data-onboarding-tour]");
    const counter = tour.getByText(/^\d+ \/ \d+$/);
    await expect(counter).toBeVisible({ timeout: 10_000 });
    const seen: number[] = [];
    let total = 0;
    while (await tour.count()) {
      await expect(counter).toBeVisible({ timeout: 15_000 });
      const [stop, of] = (await counter.textContent())!.split("/").map(Number);
      total = of;
      seen.push(stop);
      const spot = (await page.getByTestId("tour-spotlight").boundingBox())!;
      expect(spot.width, `stop ${stop}`).toBeGreaterThan(10);
      expect(spot.y < 1000 && spot.y + spot.height > 0, `stop ${stop} is in the window`).toBe(true);
      await tour.getByRole("button", { name: /^(next|done|finish|got it)/i }).click();
      if (stop === of) await expect(tour).toHaveCount(0);
      else await expect(counter).not.toHaveText(`${stop} / ${of}`, { timeout: 15_000 });
    }
    expect(seen.at(-1), "the tour reached its last stop").toBe(total);
    expect(total - seen.length, `stops shown: ${seen.join(", ")} of ${total}`).toBeLessThanOrEqual(STOPS_ON_A_PAGE[name]);
  });
}

// iPhones zoom the whole page into a text box smaller than 16px (index.css, `pointer: coarse`).
const CONVERSATION = {
  id: "conv-1", otherUserId: "u-1", otherRole: "client", otherDisplayName: "Ana Hoxha", otherAvatarUrl: null,
  lastMessageAt: new Date().toISOString(), lastMessagePreview: "Hello", lastMessageFromMe: false, unreadCount: 0, createdAt: "2026-11-01T00:00:00Z",
};
const TEXT_BOXES = 'input:not([type="checkbox"],[type="radio"],[type="range"],[type="file"],[type="hidden"]), textarea, select';
const boxSizes = (page: Page) => page.locator(TEXT_BOXES).evaluateAll((els) =>
  els.filter((el) => (el as HTMLElement).offsetParent !== null).map((el) => Number.parseFloat(getComputedStyle(el).fontSize)));

test.describe("text boxes on a touch screen", () => {
  test.use({ isMobile: true, hasTouch: true, viewport: { width: 390, height: 844 } });

  for (const width of [390, 320]) {
    test(`${width}px: every text box is at least 16px, with no sideways scroll`, async ({ page }) => {
      const check = async (where: string) => {
        const sizes = await boxSizes(page);
        expect(sizes.length, `${where} has a text box`).toBeGreaterThan(0);
        expect(Math.min(...sizes), where).toBeGreaterThanOrEqual(16);
        expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth), where).toBeLessThanOrEqual(0);
      };
      await signIn(page, ROLES.owner, { width, height: 844 });
      await page.route("**/api/v1/conversations", (r) => r.fulfill(json([CONVERSATION])));
      await open(page, "/clients/new", "Clients");
      await check("/clients/new");
      await open(page, "/notifications", "Notification Log");
      await check("/notifications");
      await open(page, "/messages?conversation=conv-1", "Messages");
      await expect(page.getByRole("textbox", { name: /message to ana hoxha/i })).toBeVisible();
      await check("/messages");
      await page.evaluate(() => { localStorage.clear(); sessionStorage.clear(); });
      await page.goto("/login");
      await expect(page.getByLabel("Email")).toBeVisible();
      await check("/login");
    });
  }
});

test("a mouse keeps the 14px text boxes", async ({ page }) => {
  await signIn(page, ROLES.owner);
  await open(page, "/clients/new", "Clients");
  expect(Math.min(...(await boxSizes(page)))).toBe(14);
});
