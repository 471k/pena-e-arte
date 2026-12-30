import { test, expect, type Page } from "@playwright/test";
import { answerOutsideRequests, loginAs, makeJwt, mockApiFallback } from "./helpers";

// ADMIN-SUBSCRIPTIONS-320 (26 Dec 2026): the admin's lists on a small phone, also with text at 200% (WCAG 1.4.10). The
// Subscriptions page moved 96px sideways there: its search box was never narrower than 12rem. Invoices moved 468px with
// ordinary text: a label for screen readers stood outside its table's scrolling box. Long names, several pages of rows and
// every kind of button. What scrolls in its own box (the tables) may be wider. Light and dark. Sample data.

const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const LONG_NAME = "The Extraordinarily Long-Named Tattoo & Piercing Collective of Gjirokastra-Sarandë";
const LONG_SLUG = "the-extraordinarily-long-named-tattoo-and-piercing-collective";
const ENDED = "2026-12-20T11:00:00Z";
const id = (n: number): string => `00000000-0000-4000-8000-${String(n).padStart(12, "0")}`;
const KINDS = [
  { status: "Active", billedBy: "Cash", cashUnpaidSince: ENDED, cashMovesToFreeOn: "2026-12-27T11:00:00Z" },
  { status: "Active", billedBy: "Pok", pokSubscriptionPrefix: "a1b2c3d4", pokState: "active" },
  { status: "PastDue", billedBy: "Pok", pastDueSince: ENDED, pokSubscriptionPrefix: "a1b2c3d4", pokState: "past_due" },
  { status: "Trialing", billedBy: null, trialExpiresAt: "2099-01-20T11:00:00Z" },
  { status: "Active", billedBy: "Cash", isSuspended: true, cancelAtPeriodEnd: true, dunningExcludedManually: true },
];
const SUBSCRIPTIONS = Array.from({ length: 60 }, (_, n) => ({
  studioId: id(n), studioName: n % 2 ? `Studio ${n}` : `${LONG_NAME} ${n}`, studioSlug: n % 2 ? `studio-${n}` : `${LONG_SLUG}-${n}`,
  subscriptionId: `sub-${n}`, planName: "Premium", planId: "plan-premium", trialExpiresAt: null, currentPeriodEnd: "2099-01-20T11:00:00Z",
  isSuspended: false, cancelAtPeriodEnd: false, dunningExcludedManually: false, ...KINDS[n % KINDS.length],
}));
const STUDIOS = SUBSCRIPTIONS.slice(0, 25).map((s) => ({
  id: s.studioId, name: s.studioName, slug: s.studioSlug, city: "Gjirokastra", createdAt: "2026-01-10T09:00:00Z",
  trialExpiresAt: "2099-01-20T11:00:00Z", isActive: !s.isSuspended, subscriptionStatus: s.status, planName: s.planName, planId: s.planId,
  subscriptionTrialExpiresAt: s.trialExpiresAt, currentPeriodEnd: s.currentPeriodEnd, cancelAtPeriodEnd: s.cancelAtPeriodEnd, billedBy: s.billedBy,
}));
const INVOICES = Array.from({ length: 4 }, (_, n) => ({
  kind: "PokCharge", sourceId: id(100 + n), studioId: id(n), studioName: LONG_NAME, isTestStudio: n === 3, receivedAt: ENDED, dueBy: ENDED,
  status: n % 2 ? "Due" : "Overdue", buyer: { legalName: LONG_NAME, nipt: "L01234567A", address: "Rruga e Kavajës 10", city: "Tirana", countryCode: "AL" },
  planName: "Premium", interval: "Yearly", periodStart: ENDED, periodEnd: "2099-01-20T11:00:00Z", amount: 1290, currency: "EUR", amountLek: 120486,
  rate: 93.4, rateDate: "2026-12-19", correctsSourceId: null, correctsNivf: null, nivf: null, issuedOn: null, recordedAt: null, notNeededReason: null,
  paymentMethod: null,
}));
const REPORTS = Array.from({ length: 4 }, (_, n) => ({
  id: id(200 + n), type: n ? "SupportRequest" : "Bug", title: "Thecalendarshowsmyappointmentsonthewrongdaywhenitraveltoanothercountry",
  body: "A longer text about what happened, with an address like https://example.com/a/very/long/path/that/does/not/break/anywhere/at/all.",
  status: "Open", studioName: LONG_NAME, submitterRole: n === 3 ? "guest" : "owner", createdAt: ENDED, resolvedAt: null, attachmentUrls: [],
  removedPictureCount: 2, routedTo: "PlatformAdmin", chatReadAt: [ENDED], adminNote: null,
  guestEmail: n === 3 ? "somebody.with.a.very.long.address@a-long-domain-name.example.com" : null, category: "Other", source: "Assistant",
  aboutStudioOwner: true, assignedToUserId: null, hasChat: true,
}));

const ENTRIES = Array.from({ length: 4 }, (_, n) => ({
  id: id(300 + n), actorUserId: id(1), actorRole: "admin", action: "Subscription.DunningExclusionChanged", targetType: "Studio", targetId: id(n),
  studioId: id(n), metadata: "{}", createdAt: ENDED, studioName: LONG_NAME, actorName: "admin@tattooos.co", actorAccountDeleted: false,
}));

async function signIn(page: Page, width: number, text200: boolean): Promise<void> {
  await page.setViewportSize({ width, height: 800 });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/platform/subscriptions*", (r) => r.fulfill(json(SUBSCRIPTIONS)));
  await page.route("**/api/v1/platform/studios/search", (r) => r.fulfill(json({ items: STUDIOS, totalCount: 60, unfilteredCount: 60, page: 2, pageSize: 25 })));
  await page.route(/\/api\/v1\/platform\/invoices-to-issue(\?|$)/, (r) =>
    r.fulfill(json({ items: INVOICES, counts: { due: 2, overdue: 2, issued: 0, notNeeded: 0 } })));
  await page.route("**/api/v1/platform/invoices-to-issue/count", (r) => r.fulfill(json({ open: 4, overdue: 2 })));
  await page.route(/\/api\/v1\/platform\/feedback(\?|$)/, (r) => r.fulfill(json(REPORTS)));
  await page.route(/\/api\/v1\/platform\/audit-log(\?|$)/, (r) => r.fulfill(json({ items: ENTRIES, totalCount: 4, page: 1, pageSize: 25 })));
  await page.route("**/api/v1/platform/audit-log/vocabulary", (r) => r.fulfill(json({ actions: [], targetTypes: [] })));
  await loginAs(page, ADMIN_TOKEN, "admin@tattooos.co", /^(?!.*\/login).+/);
}

/** What ends right of the window, how far the page moves sideways, and which button stands on top of words. */
const sideways = (page: Page): Promise<string[]> => page.evaluate(() => {
  const width: number = document.documentElement.clientWidth;
  const scrollsByItself = (element: Element): boolean => {
    for (let e: Element | null = element; e && e.id !== "main-content"; e = e.parentElement) {
      if (["auto", "scroll", "hidden", "clip"].includes(getComputedStyle(e).overflowX)) return true;
    }
    return false;
  };
  const past: string[] = Array.from(document.querySelectorAll("#main-content *"))
    .filter((e) => { const r = e.getBoundingClientRect(); return r.width > 1 && r.right > width + 1 && !scrollsByItself(e); })
    .map((e) => `${Math.round(e.getBoundingClientRect().right - width)}px ${e.tagName} "${(e.textContent ?? "").trim().slice(0, 40)}"`);
  const moves: number = document.documentElement.scrollWidth - width;
  // A row that can't wrap puts its button on top of its words. That doesn't make the page wider.
  const words = Array.from(document.querySelectorAll("#main-content :is(p, h1, h2, h3, h4)")).flatMap((e) => {
    const range: Range = document.createRange();
    range.selectNodeContents(e);
    return Array.from(range.getClientRects()).map((r) => ({ e, r }));
  });
  const covered: string[] = Array.from(document.querySelectorAll("#main-content button")).flatMap((button) => {
    const b: DOMRect = button.getBoundingClientRect();
    return words
      .filter(({ e, r }) => !e.contains(button) && !button.contains(e) &&
        Math.min(b.right, r.right) - Math.max(b.left, r.left) > 2 && Math.min(b.bottom, r.bottom) - Math.max(b.top, r.top) > 2)
      .map(({ e }) => `"${(button.textContent ?? "").trim()}" covers "${(e.textContent ?? "").trim().slice(0, 40)}"`);
  });
  return [...(moves > 0 ? [`the page moves ${moves}px sideways`] : []), ...past, ...new Set(covered)];
});

const PAGES = [
  { path: "/platform/subscriptions", name: "Subscriptions", ready: "Page 1 of" },
  { path: "/platform/studios?page=2", name: "Studios", ready: "Page 2 of" },
  { path: "/platform/invoices", name: "Invoices to issue", ready: "Overdue" },
  { path: "/platform/feedback", name: "Feedback and support requests", ready: "Thecalendar" },
  { path: "/platform/audit-log", name: "Audit log", ready: "Subscription.Dunning" },
] as const;

for (const width of [320, 390] as const) {
  for (const text200 of [false, true]) {
    test(`the admin's lists at ${width}px with text at ${text200 ? 200 : 100}%: nothing runs past the window or over other words`, async ({ page }, info) => {
      await signIn(page, width, text200);
      for (const { path, name, ready } of PAGES) {
        await page.goto(path);
        await expect(page.locator("#main-content").getByText(ready).filter({ visible: true }).first()).toBeAttached();
        await page.screenshot({ path: info.outputPath(`${name}.png`), fullPage: true });
        await expect.soft.poll(() => sideways(page), { message: name }).toEqual([]);
      }
    });
  }
}
