import { test, expect, type Page } from "@playwright/test";
import { ARTIST_ID, ARTIST_TOKEN, CLIENT_ID, STUDIO_ID, OWNER_TOKEN, makeJwt, mockApiFallback, loginAs } from "./helpers";

// Slice 6c moved page-level layout to the package's page breakpoints (420/800/1100). These two pin the bands where
// behaviour visibly changed: a side column now joins at 1100, not 1024 (so a 1024-1099px window gets the stacked
// layout), and Messages shows list and thread side by side from 800, not 640 (a 320px list left 320-479px for the
// thread). The full ten-width, two-theme pass is recorded in the PR.
//
// Both tests assert ON the boundary (1100 and 800 exactly), with zero margin, on purpose: that is where the
// breakpoint is. If one starts failing with nothing relevant in the diff, suspect a classic (space-taking)
// vertical scrollbar first: a page that newly scrolls vertically loses its width from the layout viewport, so 800
// becomes ~785 and the query no longer matches. That is a scrollbar, not a layout regression.

const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const json = (b: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(b) });
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma Tattoo Collective", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, allowApiAccess: false, isActive: true, slugLockedAt: null,
  isSolo: false, isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL", currencyLocked: true,
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: "2026-01-01T00:00:00Z",
  phoneNumber: "+355691234567", instagramHandle: "tinta.alma", nipt: "L01234567A", subscriptionStatus: "Active",
  pastDueSince: null, addressLine1: "Rruga Myslym Shyri 42", addressLine2: null, postalCode: "1001",
};
const CONVERSATIONS = Array.from({ length: 4 }, (_, i) => ({
  id: `conv-${i}`, otherUserId: `u-${i}`, otherRole: "client", otherDisplayName: `Anastasia Hoxhaj ${i}`, otherAvatarUrl: null,
  lastMessageAt: new Date().toISOString(), lastMessagePreview: "Can we move the session to Thursday afternoon?",
  lastMessageFromMe: false, unreadCount: i % 2, createdAt: "2026-11-01T00:00:00Z",
}));

async function as(page: Page, token: string, w: number) {
  await page.setViewportSize({ width: w, height: 900 });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json(STUDIO)));
  await page.route(`**/api/v1/studios/${STUDIO_ID}`, (r) => r.fulfill(json(STUDIO)));
  await page.route(`**/api/v1/platform/studios/${STUDIO_ID}/summary`, (r) => r.fulfill(json({
    ownerEmail: "owner@tinta-alma.com", ownerDisplayName: "Rafaela Costa", artistCount: 5, clientCount: 214, appointmentCount: 1203, recentRefunds: [],
  })));
  await page.route("**/api/v1/conversations", (r) => r.fulfill(json(CONVERSATIONS)));
  await page.route("**/api/v1/platform/stats", (r) => r.fulfill(json({
    totalStudios: 128, activeSubscriptions: 96, trialStudios: 14, gracePeriodStudios: 3, pastDueStudios: 5, cancelledStudios: 7,
    suspendedStudios: 3, mrr: 4321.5, mrrGrowthPercent: 4.2, trialConversionRate: 0.61, newStudiosThisMonth: 9, payingStudios: 96,
    atRiskMrr: 210, scheduledChurnMrr: 99, pausedMrr: 45, discountsThisMonth: 120, refundsThisMonth: 2,
  })));
  await page.route("**/api/v1/platform/refunds/failed", (r) => r.fulfill(json({ items: [], totalCount: 0 })));
  await page.route("**/api/v1/platform/audit-log/vocabulary", (r) => r.fulfill(json({ actions: ["SuspendStudio"], targetTypes: ["Studio"] })));
  await page.route("**/api/v1/platform/revenue-retention*", (r) => r.fulfill(json({ grossRevenueRetention: 0.97, netRevenueRetention: 1.02, startMrr: 4100, periodStart: "2026-10-01T00:00:00Z" })));
  await page.route(/\/api\/v1\/platform\/audit-log(\?.*)?$/, (r) => r.fulfill(json({ items: [], totalCount: 0, page: 1, pageSize: 25 })));
  await page.route("**/api/v1/reports/my-earnings", (r) => r.fulfill(json({
    monthlyTrend: [], periodTotal: 82000, clientPaidTotal: 164000, payments: [], currency: "ALL", excludedOtherCurrencyCount: 0,
    shareIsKnown: true, arrangement: "Commission", commissionRate: 50, flatFeePerSession: null,
  })));
  await page.route("**/api/v1/platform/traffic/live*", (r) => r.fulfill(json({ totalActive: 12, guestCount: 7, roleCounts: { client: 3, owner: 2 }, visitors: [] })));
  await page.route("**/api/v1/platform/traffic/history*", (r) => r.fulfill(json({ days: 7, dataPoints: [] })));
  await page.route("**/api/v1/platform/traffic/breakdown*", (r) => r.fulfill(json({ days: 7, topCountries: [], deviceBreakdown: [], browserBreakdown: [], topPages: [], topNetworks: [] })));
  await loginAs(page, token, "x@example.com", /^(?!.*\/login).+/);
}


// CLIENT-PAGE-320 (23 Dec 2026): a client's page was 68px wider than a 320px window: its own row ("Clients", "Send Reminder",
// "Edit Profile") couldn't wrap, and neither could a long email, a long name or the tabs. Long words on purpose.
const LONG = "maximilianoalessandro.bertolinifontana@example-long-domain.com";
const CLIENT = {
  id: CLIENT_ID, studioId: STUDIO_ID, firstName: "Maximilianoalessandro", lastName: "Bertolinifontana", email: LONG, phone: "+355691234567",
  createdAt: "2026-11-01T10:00:00Z", userId: "user-id-client", artistId: ARTIST_ID, artistName: "Rafaela Costa", erasureRequestedAt: null, archivedAt: null,
};
for (const [role, token] of [["owner", OWNER_TOKEN], ["artist", ARTIST_TOKEN]] as const) {
  test(`${role}: a client's page fits a phone, at 100% and 200% text, and its own row lets go of the top where it wraps`, async ({ page }) => {
    const artist = { id: ARTIST_ID, studioId: STUDIO_ID, firstName: "Rafaela", lastName: "Costa", email: "rafaela@tinta-alma.com", specializations: [], isActive: true };
    await as(page, token, 1280);
    await page.route("**/api/v1/artists", (r) => r.fulfill(json([artist])));
    await page.route(`**/api/v1/clients/${CLIENT_ID}`, (r) => r.fulfill(json(CLIENT)));
    await page.route(`**/api/v1/clients/${CLIENT_ID}/profile`, (r) => r.fulfill(json({
      id: "p1", clientId: CLIENT_ID, dateOfBirth: "1990-04-12", allergies: "Latex", medicalNotes: "Blood thinners, see the letter.", bodyMapLocations: ["left-forearm"],
    })));
    await page.route("**/api/v1/clients/user-id-client/portable-profile", (r) => r.fulfill(json({ tattooHistory: [] })));
    await page.route(new RegExp(`/clients/${CLIENT_ID}/notes`), (r) => r.fulfill(json([
      { id: "n1", authorName: "Rafaela Costa", body: "Prefers mornings. https://example-long-domain.com/an-address-that-has-no-break-in-it-at-all", createdAt: "2026-12-01T10:00:00Z", editedAt: null, canEdit: true, canDelete: true },
    ])));
    await page.goto(`/clients/${CLIENT_ID}`);
    const row = page.locator("header", { has: page.getByRole("button", { name: "Send Reminder" }) });
    await expect(page.getByText("Prefers mornings.")).toBeVisible();
    await expect(page.getByRole("tab", { name: "Cross-Studio" })).toBeVisible();
    expect(await row.evaluate((el) => getComputedStyle(el).position), "one row on a computer: pinned").toBe("sticky");

    const wrong: string[] = [];
    for (const width of [320, 360, 390]) {
      for (const size of ["100%", "200%"]) {
        await page.setViewportSize({ width, height: 800 });
        await page.evaluate((value) => { document.documentElement.style.fontSize = value; }, size);
        const past = await page.evaluate(() => {
          const vw = document.documentElement.clientWidth;
          const out = [...document.querySelectorAll("main *, header *")]
            .filter((el) => !el.closest(".sr-only") && el.getBoundingClientRect().width > 0 && el.getBoundingClientRect().right > vw + 0.5)
            .map((el) => `${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
          return document.documentElement.scrollWidth > vw ? [...out, "the page scrolls sideways"] : out;
        });
        if (past.length > 0) wrong.push(`${width}px at ${size}: ${past.slice(0, 4).join(", ")}`);
        const at = await row.evaluate((el) => `${getComputedStyle(el).position} ${getComputedStyle(el).top}`);
        if (at !== "relative 0px") wrong.push(`${width}px at ${size}: the row is ${at}`);
      }
    }
    expect(wrong).toEqual([]);
  });
}

test("AdminStudioDetail: Actions stack under the details below 1100, and sit beside them from 1100", async ({ page }) => {
  for (const [width, beside] of [[1099, false], [1100, true]] as const) {
    if (width === 1099) await as(page, ADMIN_TOKEN, width); else await page.setViewportSize({ width, height: 900 });
    await page.goto(`/platform/studios/${STUDIO_ID}`);
    const actions = page.getByRole("heading", { name: "Actions" });
    const overview = page.getByRole("heading", { name: "Studio Overview" });
    await expect(actions).toBeVisible();
    const a = (await actions.boundingBox())!;
    const o = (await overview.boundingBox())!;
    expect(a.x > o.x + o.width, `beside at ${width}`).toBe(beside);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0);
  }
});

// B9 (8 Dec 2026): the MRR card says what its figure holds now that plans are billed in euros and in lek. Its note
// is the longest text on the smallest card, so each state is checked where it has the least room: the note must show
// whole, inside its card, with no sideways scroll. With lek, each chart's currency switch must fit its header too.
test("Admin dashboard: the MRR card's currency note shows whole at phone and desktop widths, in every state", async ({ page }) => {
  const STATS = {
    totalStudios: 128, activeSubscriptions: 96, trialStudios: 14, gracePeriodStudios: 3, pastDueStudios: 5, cancelledStudios: 7,
    suspendedStudios: 3, mrr: 4321.5, mrrGrowthPercent: 4.2, trialConversionRate: 0.61, newStudiosThisMonth: 9, payingStudios: 96,
    atRiskMrr: 210, scheduledChurnMrr: 99, pausedMrr: 45, discountsThisMonth: 120, refundsThisMonth: 2,
  };
  const LEK = { mrr: 86000, mrrGrowthPercent: 7.5, payingStudios: 43, atRiskMrr: 4000, scheduledChurnMrr: 2000, pausedMrr: 6000 };
  const TOTAL = { mrr: 5194.86, mrrGrowthPercent: 4.8, payingStudios: 139, rate: 98.47, rateDate: "2026-12-07", rateSource: "BoA-Fix", rateIsStale: true };
  const STATES = [
    { name: "nothing in lek", stats: STATS, lekTrend: false,
      note: /^Counts subscriptions billed in euros and in lek\. None is billed in lek right now\.$/ },
    { name: "lek with a stored rate", stats: { ...STATS, lek: LEK, euroTotal: TOTAL }, lekTrend: true,
      note: /in euros \+ ALL\s86,000 in lek\. Lek converted at the Bank of Albania rate of 7 Dec 2026: 1 EUR = 98\.47 ALL\. That rate is more than 7 days old\.$/ },
    { name: "lek with no stored rate", stats: { ...STATS, lek: LEK, euroTotal: null }, lekTrend: true,
      note: /^No euro total: no Bank of Albania rate is stored\. Lek is shown as billed, not converted\.$/ },
  ];

  await as(page, ADMIN_TOKEN, 320);
  // The dashboard's own lists: the catch-all's bare `[]` has no `items`, which the refunds card reads.
  await page.route(/\/api\/v1\/platform\/refunds(\?.*)?$/, (r) => r.fulfill(json({ items: [], totalCount: 0 })));

  for (const state of STATES) {
    await page.route("**/api/v1/platform/stats", (r) => r.fulfill(json(state.stats)));
    await page.route("**/api/v1/platform/mrr-history*", (r) => r.fulfill(json(state.lekTrend
      ? [
          { month: "2026-10", mrr: 4100, isEstimated: false, mrrLek: 0 },
          { month: "2026-11", mrr: 4200, isEstimated: false, mrrLek: 80000 },
          { month: "2026-12", mrr: 4321.5, isEstimated: false, mrrLek: 86000 },
        ]
      : [])));
    await page.route("**/api/v1/platform/mrr-movements*", (r) => r.fulfill(json(state.lekTrend
      ? [
          { month: "2026-11", new: 59, expansion: 20, reactivation: 0, contraction: -10, churn: -49, net: 20, currencyChange: 0,
            lek: { new: 80000, expansion: 0, reactivation: 0, contraction: 0, churn: 0, net: 80000, currencyChange: 0 } },
          { month: "2026-12", new: 59, expansion: 0, reactivation: 0, contraction: 0, churn: 0, net: 10, currencyChange: -49,
            lek: { new: 4000, expansion: 0, reactivation: 0, contraction: 0, churn: -2000, net: 6000, currencyChange: 4000 } },
        ]
      : [])));

    // One page load per state, then resize (narrow to wide). A load per width was nine in one test, and from about the
    // seventh Chromium drops some of the dev server's module requests (net::ERR_ABORTED, roughly 640 routed requests
    // a load), which leaves a blank page: the failure then blames the note. Measured 11 Dec 2026 on main.
    await page.setViewportSize({ width: 320, height: 900 });
    await page.goto("/platform");

    for (const width of [320, 390, 1280]) {
      const where = `${state.name} at ${width}`;
      await page.setViewportSize({ width, height: 900 });
      // Two frames: the charts take their new size from a ResizeObserver, after the resize itself.
      await page.evaluate(() => new Promise<void>((done) => requestAnimationFrame(() => requestAnimationFrame(() => done()))));

      const note = page.getByText(state.note);
      await expect(note, `note, ${where}`).toBeVisible();
      const n = (await note.boundingBox())!;
      expect(n.x, `left edge, ${where}`).toBeGreaterThanOrEqual(0);
      expect(n.x + n.width, `right edge, ${where}`).toBeLessThanOrEqual(width);
      expect(await note.evaluate((el) => el.scrollWidth - el.clientWidth), `clipped, ${where}`).toBeLessThanOrEqual(0);

      if (state.lekTrend) {
        for (const chart of ["MRR trend", "MRR movements"]) {
          const currencySwitch = page.getByRole("group", { name: `Currency shown in the ${chart}` });
          await expect(currencySwitch, `${chart} switch, ${where}`).toBeVisible();
          const s = (await currencySwitch.boundingBox())!;
          expect(s.x, `${chart} switch left edge, ${where}`).toBeGreaterThanOrEqual(0);
          expect(s.x + s.width, `${chart} switch right edge, ${where}`).toBeLessThanOrEqual(width);
        }
      }
      if (state.stats === STATES[2].stats) {
        // No rate: the lek figure stands beside the euro one, inside the card.
        const lekFigure = page.getByText(/^\+ ALL\s86,000$/);
        await expect(lekFigure, `lek figure, ${where}`).toBeVisible();
        const f = (await lekFigure.boundingBox())!;
        expect(f.x + f.width, `lek figure right edge, ${where}`).toBeLessThanOrEqual(width);
      }
      expect(
        await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth),
        `sideways scroll, ${where}`,
      ).toBeLessThanOrEqual(0);
    }
  }
});

test("Messages: one pane at a time below 800, list and thread side by side from 800", async ({ page }) => {
  for (const [width, split] of [[799, false], [800, true]] as const) {
    if (width === 799) await as(page, OWNER_TOKEN, width); else await page.setViewportSize({ width, height: 900 });
    await page.goto("/messages");
    await expect(page.getByText("Anastasia Hoxhaj 0")).toBeVisible();
    const placeholder = page.getByText("Choose a conversation, or start a new one.");
    if (split) await expect(placeholder).toBeVisible(); else await expect(placeholder).toBeHidden();
  }
});
