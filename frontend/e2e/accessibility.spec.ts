import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import {
  mockHomeRows, mockOnlyFarAway, HOME_PHOTOS,
  STUDIO_ID, ARTIST_ID, CLIENT_ID, APPT_ID, PAYMENT_ID,
  CLIENT_TOKEN, OWNER_TOKEN,
  answerOutsideRequests, mockAuthLogin, mockApiFallback, mockStudioZone, mockPublicStudio, PUBLIC_STUDIO_FIXTURE, loginAs,
} from "./helpers";

// WCAG 2.1 AA automated coverage (CLAUDE.md non-negotiable rule 6 — matches current
// industry standard for a booking SaaS) on the highest-traffic, highest-risk pages:
// public booking, sign-in/sign-up, client + owner "home" screens, and the deposit
// payment page. See docs/claude/accessibility-audit-2026-09-05.md for what this
// found and fixed the first time it ran, and CI's "Frontend" job for where this is
// gated (a real regression here now fails the build, not just a manual audit).

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"];

// Names the failing nodes, not only how many: a count alone says a rule broke but not where.
function violationSummary(violations: { id: string; help: string; nodes: { target: unknown[] }[] }[]): string {
  if (violations.length === 0) return "";
  return violations
    .map((v) => `- [${v.id}] ${v.help} (${v.nodes.length} node${v.nodes.length === 1 ? "" : "s"}): ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`)
    .join("\n");
}

// A Sonner toast fades/slides in over ~150ms. axe blends a partly transparent element's
// text colour into the background, so a scan that lands mid-animation reads the toast
// (opacity ~0.4 at mount) as low-contrast grey and reports a false color-contrast
// violation — measured: opacity 0.41 at mount, 1.0 (rgb(23,23,23) on white) 150ms later.
// It only surfaced when a runner happened to be fast enough to scan inside that window,
// which is how it flaked on main CI and silently skipped the CD deploy (2026-09-24).
// Waiting for every toast to be fully opaque (or gone) makes the scan deterministic while
// still checking the toast's real, settled contrast. Resolves immediately when none exist.
async function waitForToastsToSettle(page: Page) {
  await page.waitForFunction(() =>
    Array.from(document.querySelectorAll("[data-sonner-toast]")).every(
      (el) => getComputedStyle(el).opacity === "1",
    ),
  );
}

async function assertNoViolations(builder: AxeBuilder, page: Page) {
  await waitForToastsToSettle(page);
  const results = await builder.withTags(WCAG_TAGS).analyze();
  expect(results.violations, violationSummary(results.violations)).toEqual([]);
}

test.describe("Accessibility (WCAG 2.1 AA) — critical surfaces", () => {

  test("sign-in page has no violations", async ({ page }) => {
    await page.goto("/login");
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("studio sign-up page has no violations", async ({ page }) => {
    await page.goto("/register");
    // Leaflet's own generated map markup is third-party and out of this project's
    // control — excluded so this gate only ever flags application code.
    await assertNoViolations(new AxeBuilder({ page }).exclude(".leaflet-container"), page);
  });

  // SIGNUP-FIXES (20 Dec 2026): the states the plain scan of /register doesn't reach.
  test("studio sign-up: both steps with their errors open, and the independent artist's form, have no violations", async ({ page }) => {
    const scan = () => assertNoViolations(new AxeBuilder({ page }).exclude(".leaflet-container"), page);
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await mockApiFallback(page);
    await page.route("**/api/v1/public/countries/*/default-currency", (route) =>
      route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ currency: "ALL" }) }));
    await page.goto("/register");

    await page.getByRole("button", { name: "Next: your studio" }).click();
    await expect(page.getByRole("heading", { name: "Fix 2 things to continue" })).toBeVisible();
    await scan();

    await page.getByLabel("Email").fill("owner@tinta-alma.com");
    await page.getByLabel("Password", { exact: true }).fill("Password123!");
    await page.getByLabel("Confirm password", { exact: true }).fill("Password123!");
    await page.getByRole("button", { name: "Next: your studio" }).click();
    await expect(page.getByLabel("Studio name")).toBeVisible();
    await expect(page.locator(".leaflet-container")).toBeVisible();
    await scan();
    await page.getByRole("button", { name: "Start your free trial" }).click();
    await expect(page.getByRole("heading", { name: "Fix 5 things to continue" })).toBeVisible();
    await scan();

    await page.getByRole("button", { name: "Back" }).click();
    await page.getByRole("radio", { name: "I'm an independent artist" }).check();
    await page.getByRole("button", { name: "Create my account" }).click();
    await expect(page.getByRole("heading", { name: "Fix 4 things to continue" })).toBeVisible();
    await scan();
  });

  test("public guest booking flow has no violations", async ({ page }) => {
    await page.route("**/api/v1/public/studios/*/booking/artists", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([
          { id: ARTIST_ID, firstName: "Rafaela", lastName: "Costa", specializations: ["fineline"], hourlyRate: 80, avatarUrl: null },
        ]),
      });
    });
    await page.route("**/api/v1/public/studios/*/booking/deposit-rule", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({ name: "Standard deposit", amountFixed: 50, amountPercent: null }),
      });
    });

    await page.goto("/book?studio=tinta-alma");
    await expect(page.getByRole("heading", { name: "Book an appointment" })).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("client home (My Studios) has no violations", async ({ page }) => {
    await mockApiFallback(page);
    await mockAuthLogin(page, CLIENT_TOKEN);
    await page.route("**/api/v1/auth/my-studios", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([
          { studioId: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Porto", coverImageUrl: null, isStudioActive: true },
        ]),
      });
    });

    // C01: a client lands on their bookings, /my-appointments.
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto("/my-studios");
    await expect(page.getByText("Tinta & Alma")).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("owner dashboard has no violations", async ({ page }) => {
    await mockApiFallback(page);
    await mockAuthLogin(page, OWNER_TOKEN);
    await page.route("**/api/v1/billing/subscription", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          status: "Trialing",
          trialExpiresAt: new Date(Date.now() + 5 * 86_400_000).toISOString(),
          currentPeriodEnd: new Date(Date.now() + 5 * 86_400_000).toISOString(),
          gracePeriodEnd: null,
        }),
      });
    });
    await page.route("**/api/v1/appointments*", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([
          {
            id: APPT_ID, artistId: ARTIST_ID, clientId: CLIENT_ID, status: "Confirmed",
            depositStatus: "Paid", date: new Date().toISOString(),
            endDate: new Date(Date.now() + 3_600_000).toISOString(), durationMinutes: 60,
          },
        ]),
      });
    });
    await page.route("**/api/v1/artists*", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([
          { id: ARTIST_ID, firstName: "Rafaela", lastName: "Costa", email: "rafaela@tinta-alma.com", specializations: [] },
        ]),
      });
    });
    // E05a: the cash card is now the "Cash to confirm" group of GET /dashboard/exceptions (the
    // dashboard no longer reads /payments), and the setup checklist reads its own endpoint. Both new
    // surfaces are populated here so axe checks them: a seeded-hours checklist and two groups, one
    // with more items than it shows (the disclosure button).
    const soon = new Date(Date.now() + 86_400_000).toISOString();
    const cashPayment = {
      id: PAYMENT_ID, appointmentId: APPT_ID, clientName: "Ana Silva", amount: 50, currency: "EUR",
      status: "CashPending", method: "Cash", paidAt: null, providerReferenceId: null, clientToken: null, cashNote: null,
    };
    const exceptionItem = (n: number) => ({
      appointmentId: `${APPT_ID}-${n}`, appointmentDate: soon, clientName: `Client ${n}`, artistName: null,
      appointmentStatus: "Pending", readiness: null, deposit: null,
    });
    await page.route("**/api/v1/dashboard/exceptions*", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          generatedAt: new Date().toISOString(), windowDays: 7, maxItemsPerGroup: 10,
          groups: [
            {
              kind: "CashToConfirm", total: 1,
              items: [{
                appointmentId: APPT_ID, appointmentDate: soon, clientName: "Ana Silva", artistName: "Rafaela Costa",
                appointmentStatus: "Confirmed", readiness: null,
                deposit: { amount: 50, currency: "EUR", payment: cashPayment },
              }],
            },
            { kind: "Unassigned", total: 5, items: [1, 2, 3, 4, 5].map(exceptionItem) },
          ],
        }),
      });
    });
    await page.route("**/api/v1/studios/me/setup-readiness*", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          areas: [
            { area: "Artists", state: "NotConfigured", reviewedAt: null },
            { area: "DepositRules", state: "NotConfigured", reviewedAt: null },
            { area: "Hours", state: "DefaultUnreviewed", reviewedAt: null },
          ],
        }),
      });
    });

    await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /\/dashboard/i);
    await expect(page.getByText("Cash to confirm")).toBeVisible();
    await expect(page.getByText("We've set opening hours for you. Clients see them once you keep or change them.")).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  // The page and its dialog, for an owner with a full list: e2e/messages-page.spec.ts. This is a client's, on a phone.
  test("Messages, as a client on a phone, has no violations in the list or in a conversation", async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await mockApiFallback(page);
    const at = (minutesAgo: number) => new Date(Date.now() - minutesAgo * 60_000).toISOString();
    await page.route("**/api/v1/conversations", (route) => route.fulfill({
      status: 200, contentType: "application/json",
      body: JSON.stringify([{
        id: "conv-1", otherUserId: "u-1", otherRole: "artist", otherDisplayName: "Rafaela Costa", otherAvatarUrl: null,
        lastMessageAt: at(5), lastMessagePreview: "See you on Thursday", lastMessageFromMe: false, unreadCount: 2, createdAt: at(9000),
      }]),
    }));
    await page.route("**/api/v1/conversations/conv-1/messages**", (route) => route.fulfill({
      status: 200, contentType: "application/json",
      body: JSON.stringify([
        { id: "m1", conversationId: "conv-1", senderUserId: "user-id-client", senderRole: "client", body: "Is https://example.com/fern close?", createdAt: at(9), readAt: at(6) },
        { id: "m2", conversationId: "conv-1", senderUserId: "u-1", senderRole: "artist", body: "See you on Thursday", createdAt: at(5), readAt: null },
      ]),
    }));
    await page.route("**/api/v1/conversations/conv-1/read", (route) => route.fulfill({ status: 204 }));

    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto("/messages");
    const row = page.getByRole("button", { name: /^Rafaela Costa/ });
    await expect(row).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);

    await row.click();
    await expect(page.getByRole("link", { name: /example\.com\/fern/ })).toBeVisible();
    await expect(page.getByText("Read", { exact: true })).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("deposit payment page (not-found state) has no violations", async ({ page }) => {
    await mockApiFallback(page);
    await mockAuthLogin(page, CLIENT_TOKEN);
    await page.route(`**/api/v1/payments/${PAYMENT_ID}/client-token`, async (route) => {
      await route.fulfill({ status: 404, contentType: "application/json", body: "{}" });
    });

    // C01: a client lands on their bookings, /my-appointments.
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto(`/pay/${PAYMENT_ID}`);
    await expect(page.getByText("Payment not found or you don't have access to it.")).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  // C-3 (a): gift cards and packages aren't sold online; both purchase pages stay reachable and explain themselves.
  test("the gift-card page, as a guest, says they aren't on sale and has no violations", async ({ page }) => {
    await mockApiFallback(page);
    await page.goto("/s/tinta-alma/gift-cards/buy");
    await expect(page.getByRole("heading", { level: 1, name: "Gift cards" })).toBeVisible();
    await expect(page.getByText("Gift cards can’t be bought online yet.")).toBeVisible();
    await expect(page.getByRole("link", { name: "Back to the studio" })).toHaveAttribute("href", "/s/tinta-alma");
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("the packages page, as a client, says they aren't on sale and has no violations", async ({ page }) => {
    await mockApiFallback(page);
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto("/packages/buy");
    await expect(page.getByText("Packages can’t be bought online yet.")).toBeVisible();
    await expect(page.getByRole("link", { name: "Back to my studios" })).toHaveAttribute("href", "/my-studios");
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("in-flow deposit payment method selector has no violations", async ({ page }) => {
    await mockApiFallback(page);
    await mockStudioZone(page);
    await mockAuthLogin(page, CLIENT_TOKEN);
    await page.route("**/api/v1/artists*", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([
          { id: ARTIST_ID, firstName: "Rafaela", lastName: "Costa", email: "rafaela@tinta-alma.com", specializations: [] },
        ]),
      });
    });
    await page.route("**/api/v1/clients/me", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({ id: CLIENT_ID, firstName: "Ana", lastName: "Silva", email: "ana@example.com" }),
      });
    });
    // Deliberately false, not true: this forces the Card tab into its "unavailable" text
    // state instead of trying to mount a real Stripe Elements iframe. This local dev
    // environment (unlike CI's e2e step) has a real VITE_STRIPE_PUBLISHABLE_KEY in
    // .env.local, so `cardPaymentsAvailable: true` here does NOT fall back to "no key
    // configured" — it tries to actually create a PaymentElement, which throws ("you must
    // pass a clientSecret or mode") against this test's unmocked/empty deposit-payment
    // response and crashes into an ErrorBoundary that then blocks every later click.
    // Forcing this false keeps the scan deterministic regardless of which environment
    // (with or without a real key) it runs in.
    await page.route("**/api/v1/payments/capabilities", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({ cardPaymentsAvailable: false }),
      });
    });
    // Non-zero depositAmount is what puts BookAppointmentForm into the
    // PaymentMethodSelector step instead of the plain confirmation screen.
    await page.route("**/api/v1/appointments", async (route) => {
      if (route.request().method() === "POST") {
        await route.fulfill({
          status: 201,
          contentType: "application/json",
          body: JSON.stringify({
            id: APPT_ID, studioId: STUDIO_ID, artistId: ARTIST_ID, clientId: CLIENT_ID,
            date: new Date(Date.now() + 7 * 86_400_000).toISOString(),
            endDate: new Date(Date.now() + 7 * 86_400_000 + 7_200_000).toISOString(),
            durationMinutes: 120, status: "Pending", depositStatus: "Pending",
            depositAmount: 50, notes: null, createdAt: new Date().toISOString(),
          }),
        });
      } else {
        await route.continue();
      }
    });

    // C01: a client lands on their bookings, /my-appointments.
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto("/book");

    await page.getByRole("combobox", { name: "Select artist" }).click();
    await page.getByRole("option", { name: "Rafaela Costa" }).waitFor({ state: "visible", timeout: 5_000 });
    await page.getByRole("option", { name: "Rafaela Costa" }).click();

    const future = new Date(Date.now() + 7 * 86_400_000);
    const pad = (n: number) => String(n).padStart(2, "0");
    const dateStr =
      `${future.getFullYear()}-${pad(future.getMonth() + 1)}-${pad(future.getDate())}` +
      `T${pad(future.getHours())}:${pad(future.getMinutes())}`;
    await page.getByLabel("Date & Time").fill(dateStr);

    await page.getByLabel("Session length").click();
    await page.getByRole("option", { name: "2 hours" }).waitFor({ state: "visible", timeout: 5_000 });
    await page.getByRole("option", { name: "2 hours" }).click();

    await page.getByLabel("What are you looking to get done?").fill("A small rose");
    await page.getByRole("button", { name: "Request Appointment" }).click();

    // Card tab renders its "unavailable" text (capabilities mocked false above) instead
    // of mounting a real Stripe Elements iframe, so this scans real rendered content
    // deterministically, regardless of whether a real Stripe key is configured locally.
    await expect(page.getByText(/Secure your slot with a deposit/)).toBeVisible({ timeout: 10_000 });
    await assertNoViolations(new AxeBuilder({ page }), page);

    // Cash tab is the other real, fully-renderable state of this same component.
    await page.getByRole("button", { name: "Cash" }).click();
    await expect(page.getByText("Pay at the studio")).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

});

// ── After Hours scoped palette (DEC01, slice 0) ───────────────────────────────────────
// The client/owner tests above already scan themed screens (each sits inside a role layout
// carrying data-theme="after-hours"), in both colour-scheme projects. These two tests make
// that coverage non-vacuous: they assert the scoped palette is what actually rendered —
// on the screen AND on overlays Radix portals to <body>, outside the layout — and scan with
// those overlays open; and that public pages still render the unscoped palette.

const AFTER_HOURS = {
  light: { canvas: "rgb(245, 241, 232)", surface: "rgb(255, 253, 247)" },
  dark:  { canvas: "rgb(25, 22, 29)",    surface: "rgb(33, 29, 38)" },
} as const;
// index.css's unscoped --color-background: hsl(0 0% 100%) / hsl(240 10% 3.9%).
const UNSCOPED_BACKGROUND = { light: "rgb(255, 255, 255)", dark: "rgb(9, 9, 11)" } as const;
// A toast paints --color-popover / --color-popover-foreground / --color-border (index.css).
// Unscoped: hsl(0 0% 100%) / hsl(240 10% 3.9%) / hsl(240 5.9% 58%) light,
//           hsl(240 10% 3.9%) / hsl(0 0% 98%) / hsl(240 5% 40%) dark.
const UNSCOPED_TOAST = {
  light: { bg: "rgb(255, 255, 255)", color: "rgb(9, 9, 11)",    border: "rgb(142, 142, 154)" },
  dark:  { bg: "rgb(9, 9, 11)",      color: "rgb(250, 250, 250)", border: "rgb(97, 97, 107)" },
} as const;
// After Hours: #FFFDF7 / #19161D / #80718D light, #211D26 / #F5F1E8 / #877A93 dark.
const AFTER_HOURS_TOAST = {
  light: { bg: AFTER_HOURS.light.surface, color: "rgb(25, 22, 29)",    border: "rgb(128, 113, 141)" },
  dark:  { bg: AFTER_HOURS.dark.surface,  color: "rgb(245, 241, 232)", border: "rgb(135, 122, 147)" },
} as const;

async function colourScheme(page: Page): Promise<"light" | "dark"> {
  return page.evaluate(() => (matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light"));
}

/** The background colour actually painted behind `selector`'s first match: its own, or the
 *  nearest ancestor's that isn't transparent. */
async function paintedBackground(page: Page, selector: string): Promise<string> {
  return page.evaluate((sel) => {
    let el = document.querySelector(sel);
    while (el) {
      const bg = getComputedStyle(el).backgroundColor;
      if (bg !== "rgba(0, 0, 0, 0)" && bg !== "transparent") return bg;
      el = el.parentElement;
    }
    return "none";
  }, selector);
}

test.describe("After Hours palette — scoped to authenticated layouts", () => {

  test("themed screen and its portalled overlays (select, help sheet) render the scoped palette and pass axe", async ({ page }) => {
    await mockApiFallback(page);
    await mockAuthLogin(page, CLIENT_TOKEN);
    await page.route("**/api/v1/artists*", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([
          { id: ARTIST_ID, firstName: "Rafaela", lastName: "Costa", email: "rafaela@tinta-alma.com", specializations: [] },
        ]),
      });
    });

    // C01: a client lands on their bookings, /my-appointments.
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto("/book");
    const mode = await colourScheme(page);
    const palette = AFTER_HOURS[mode];

    // The layout root carries the scope and paints the After Hours canvas…
    await expect(page.locator('[data-theme="after-hours"]')).toHaveCount(1);
    expect(await paintedBackground(page, '[data-theme="after-hours"]')).toBe(palette.canvas);
    // …while <html>/<body> themselves stay unscoped (no global theme, DEC01 / D4).
    expect(await page.evaluate(() => document.documentElement.hasAttribute("data-theme"))).toBe(false);
    expect(await page.evaluate(() => getComputedStyle(document.body).backgroundColor)).toBe(UNSCOPED_BACKGROUND[mode]);

    // Select: Radix portals the listbox to <body>, outside the layout div.
    await page.getByRole("combobox", { name: "Select artist" }).click();
    await page.getByRole("option", { name: "Rafaela Costa" }).waitFor({ state: "visible", timeout: 5_000 });
    // (Proves the premise: the listbox is NOT inside the themed subtree.)
    expect(await page.evaluate(() => Boolean(document.querySelector('[role="listbox"]')?.closest("[data-theme]")))).toBe(false);
    expect(await paintedBackground(page, '[role="listbox"]')).toBe(palette.surface);
    // Scanned on the overlay itself: with a Radix modal open, the rest of the page is
    // aria-hidden on purpose, which axe reports as aria-hidden-focus. aria-required-children
    // is off for this one scan only: the artist picker puts its search <input> inside
    // role="listbox". Both reproduce identically on origin/main (3 Nov 2026, measured against
    // its production build, both schemes) — pre-existing, logged as a follow-up, not caused
    // by the palette. Every other WCAG rule, colour contrast included, still runs.
    await assertNoViolations(
      new AxeBuilder({ page }).include('[role="listbox"]').disableRules(["aria-required-children"]),
      page,
    );
    await page.keyboard.press("Escape");
    await expect(page.getByRole("listbox")).toHaveCount(0);

    // Help sheet: a Radix Dialog, also portalled to <body>.
    await page.getByRole("button", { name: "Open help menu" }).click();
    const sheet = page.getByRole("dialog", { name: "Help" });
    await expect(sheet).toBeVisible();
    // Let the slide-in finish so axe reads settled colours, not a mid-animation frame.
    await expect.poll(() => sheet.evaluate((el) => el.getAnimations().length)).toBe(0);
    expect(await paintedBackground(page, '[role="dialog"]')).toBe(palette.canvas);
    await assertNoViolations(new AxeBuilder({ page }).include('[role="dialog"]'), page);
  });

  // Toasts (accessibility cleanup, 2026-11-04). Sonner's stylesheet is unlayered, so it beats
  // every Tailwind utility; index.css themes toasts through Sonner's own --normal-* variables
  // instead. Before that, a toast painted Sonner's stock #fff/#171717 (light) and #000/#fcfcfc
  // (dark) everywhere, ignoring both the app palette and the After Hours scope. These assert
  // the painted colours of a REAL toast — one out of scope (/contact) and one in scope
  // (/book) — in whichever colour scheme this project runs, and scan each with axe.
  test("toasts paint the app palette out of scope and the After Hours palette in scope, and pass axe", async ({ page }) => {
    const settledToast = async (text: RegExp) => {
      const toast = page.locator("[data-sonner-toast]").filter({ hasText: text }).first();
      await expect(toast).toBeVisible({ timeout: 10_000 });
      await waitForToastsToSettle(page);
      return toast.evaluate((el) => {
        const s = getComputedStyle(el);
        return { bg: s.backgroundColor, color: s.color, border: s.borderTopColor, themed: Boolean(el.closest("[data-theme]")) };
      });
    };

    // ── Out of scope: the public contact form (PublicContentLayout: the public ACCENT scope only, LP1
    // 2026-12-04, which leaves popover/foreground/border, i.e. everything a toast paints, unscoped). ──
    await mockApiFallback(page);
    await page.goto("/contact");
    const mode = await colourScheme(page);
    await page.getByLabel("Name").fill("Ana Silva");
    await page.getByLabel("Email").fill("ana@example.com");
    await page.getByLabel("Message").fill("Hello — testing the contact form.");
    await page.getByRole("button", { name: "Send message" }).click();
    const outside = await settledToast(/Message sent/);
    expect(await page.locator('[data-theme="after-hours"]').count()).toBe(0);
    expect(await page.locator('[data-theme="public"]').count()).toBe(1);
    expect(outside).toEqual({ ...UNSCOPED_TOAST[mode], themed: false });
    await assertNoViolations(new AxeBuilder({ page }).include("[data-sonner-toaster]"), page);

    // ── In scope: a booking the mocked API rejects fires a real toast.error on /book. ──
    await page.unrouteAll({ behavior: "ignoreErrors" });
    await mockApiFallback(page);
    await mockStudioZone(page);
    await mockAuthLogin(page, CLIENT_TOKEN);
    await page.route("**/api/v1/artists*", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([
          { id: ARTIST_ID, firstName: "Rafaela", lastName: "Costa", email: "rafaela@tinta-alma.com", specializations: [] },
        ]),
      });
    });
    await page.route("**/api/v1/appointments", async (route) => {
      if (route.request().method() === "POST") {
        await route.fulfill({
          status: 400,
          contentType: "application/json",
          body: JSON.stringify({ title: "Bad Request", detail: "That slot was just taken." }),
        });
      } else {
        await route.fallback();
      }
    });
    // C01: a client lands on their bookings, /my-appointments.
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto("/book");
    await page.getByRole("combobox", { name: "Select artist" }).click();
    await page.getByRole("option", { name: "Rafaela Costa" }).waitFor({ state: "visible", timeout: 5_000 });
    await page.getByRole("option", { name: "Rafaela Costa" }).click();
    const future = new Date(Date.now() + 7 * 86_400_000);
    const pad = (n: number) => String(n).padStart(2, "0");
    await page.getByLabel("Date & Time").fill(
      `${future.getFullYear()}-${pad(future.getMonth() + 1)}-${pad(future.getDate())}` +
      `T${pad(future.getHours())}:${pad(future.getMinutes())}`,
    );
    await page.getByLabel("Session length").click();
    await page.getByRole("option", { name: "2 hours" }).waitFor({ state: "visible", timeout: 5_000 });
    await page.getByRole("option", { name: "2 hours" }).click();
    await page.getByLabel("What are you looking to get done?").fill("A small rose");
    await page.getByRole("button", { name: "Request Appointment" }).click();
    const inside = await settledToast(/./);
    // The toaster mounts beside the router, NOT inside the themed layout — the scoped
    // colours reach it only through index.css's `body:has(...) [data-sonner-toaster]` hook.
    expect(inside).toEqual({ ...AFTER_HOURS_TOAST[mode], themed: false });
    await assertNoViolations(new AxeBuilder({ page }).include("[data-sonner-toaster]"), page);
  });

  // The marketing pages (PublicContentLayout) carry data-theme="public" since LP1 (2026-12-04): brand ACCENTS
  // only, so their canvas must still be the unscoped background. Every other public page has no scope at all.
  // The public marketing pages with the brand accent scope (LP1, 2026-12-04): the filled CTA, link and focus
  // colours changed, so each is scanned in whichever colour scheme this project runs.
  for (const path of ["/", "/features", "/pricing", "/faq", "/contact"]) {
    test(`public marketing page ${path} (brand accent scope) has no violations`, async ({ page }) => {
      await mockApiFallback(page);
      await page.goto(path);
      // / (18 Dec 2026) and the pages for studios (22 Dec 2026) are in the ink scope, /contact in "public".
      await expect(page.locator('[data-theme^="public"] main h1')).toBeVisible();
      await page.waitForLoadState("networkidle");
      await assertNoViolations(new AxeBuilder({ page }), page);
    });
  }

  // LP3 (2026-12-06): / with its data rows filled (studios near Tirana, latest work), in this project's scheme. The
  // loop above scans / with no studios (the studio line instead of the row).
  test("/ with studios near Tirana and latest work has no violations", async ({ page }) => {
    await mockApiFallback(page);
    await mockHomeRows(page);
    await page.goto("/");
    await expect(page.getByRole("heading", { level: 2, name: "Studios near Tirana" })).toBeVisible();
    await expect(page.getByRole("heading", { level: 2, name: "Latest work" })).toBeVisible();
    await page.waitForLoadState("networkidle");
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  // LP2 (2026-12-04): /pricing with a catalogue loaded, then with each of its pop-ups open. Radix portals the
  // dialog to <body>, outside the layout, so this also proves the public accent scope reaches it.
  test("/pricing with plans, and with each pop-up open, has no violations", async ({ page }) => {
    await mockApiFallback(page);
    const plan = (name: string, monthly: number, extra: Record<string, unknown> = {}) => ({
      name, currency: "ALL", prices: monthly === 0 ? [{ interval: "Monthly", price: 0 }] : [{ interval: "Monthly", price: monthly }, { interval: "Yearly", price: monthly * 10 }],
      yearlyMonthsFree: monthly === 0 ? null : 2, allowBrandingRemoval: monthly > 2000, allowMarketingCampaigns: monthly > 2000, allowApiAccess: monthly > 4500,
      maxArtists: 1, maxAppointmentsPerMonth: monthly === 0 ? 20 : null, maxNotificationsPerMonth: 150, maxStorageGb: 5, maxLocations: null, ...extra,
    });
    await page.route("**/api/v1/public/plans", (route) => route.fulfill({
      status: 200, contentType: "application/json",
      body: JSON.stringify([plan("Free", 0), plan("Solo", 2000), plan("Studio", 4500, { maxArtists: 5 }), plan("Studio Plus", 9000, { maxArtists: null })]),
    }));
    await page.goto("/pricing");
    await expect(page.getByRole("heading", { level: 2, name: "Studio Plus" })).toBeVisible();
    await page.waitForLoadState("networkidle");
    await assertNoViolations(new AxeBuilder({ page }), page);
    await page.locator("label", { hasText: "Annual" }).click();
    await assertNoViolations(new AxeBuilder({ page }), page);
    for (const name of ["What's in the trial", "What happens after the trial"]) {
      await page.getByRole("button", { name }).first().click();
      const dialog = page.getByRole("dialog", { name });
      await expect(dialog).toBeVisible();
      // The dialog's portal node carries the page's ink colours, the same in both schemes (STUDIO-PAGES, 22 Dec 2026).
      expect(await dialog.evaluate((el) => getComputedStyle(el).getPropertyValue("--color-ring").trim().toLowerCase())).toBe("#cbb6f3");
      await assertNoViolations(new AxeBuilder({ page }), page);
      await page.keyboard.press("Escape");
      await expect(dialog).toHaveCount(0);
    }
  });

  // D29 step 1 (8 Dec 2026): the cancel-and-export line under the plans, shown only while the API says so. Contrast in
  // both schemes, the link's name as a browser computes it, and the manual section the link opens.
  test("/pricing with the cancel-and-export line (fixture) has no violations, and its link's target exists", async ({ page }) => {
    await mockApiFallback(page);
    const plan = (name: string, monthly: number, show: boolean) => ({
      name, currency: "ALL", prices: monthly === 0 ? [{ interval: "Monthly", price: 0 }] : [{ interval: "Monthly", price: monthly }, { interval: "Yearly", price: monthly * 10 }],
      yearlyMonthsFree: monthly === 0 ? null : 2, allowBrandingRemoval: monthly > 2000, allowMarketingCampaigns: monthly > 2000, allowApiAccess: monthly > 4500,
      maxArtists: 1, maxAppointmentsPerMonth: monthly === 0 ? 20 : null, maxNotificationsPerMonth: 150, maxStorageGb: 5, maxLocations: null,
      trialEndsOnFree: true, showCancelExportLine: show,
    });
    let show = false;
    await page.route("**/api/v1/public/plans", (route) => route.fulfill({
      status: 200, contentType: "application/json",
      body: JSON.stringify([plan("Free", 0, show), plan("Solo", 2000, show), plan("Studio", 4500, show), plan("Studio Plus", 9000, show)]),
    }));

    // Setting off: no line.
    await page.goto("/pricing");
    await expect(page.getByRole("heading", { level: 2, name: "Studio Plus" })).toBeVisible();
    await expect(page.getByTestId("pricing-cancel-export-line")).toHaveCount(0);

    // Setting on.
    show = true;
    await page.goto("/pricing");
    await expect(page.getByRole("heading", { level: 2, name: "Studio Plus" })).toBeVisible();
    const line = page.getByTestId("pricing-cancel-export-line");
    await expect(line).toBeVisible();
    await expect(line).toContainText("Cancel in the app any time. Export your clients, appointments and payments");
    await expect(line).not.toContainText("No contract");
    const link = line.getByRole("link", { name: "Export your clients, appointments and payments (opens in a new tab)", exact: true });
    await expect(link).toBeVisible();
    await expect(link).toHaveAttribute("target", "_blank");
    await page.waitForLoadState("networkidle");
    await assertNoViolations(new AxeBuilder({ page }), page);

    // The link's target: the served manual, with the section the hash names.
    const href = await link.getAttribute("href");
    expect(href).toBe("/user-manual/index.html#owner-data-export");
    const manual = await page.request.get(href!.split("#")[0]);
    expect(manual.ok()).toBe(true);
    expect(await manual.text()).toContain(`<section id="${href!.split("#")[1]}"`);
    // Following it opens the manual at that section, in a new tab.
    const [opened] = await Promise.all([page.context().waitForEvent("page"), link.click()]);
    await opened.waitForLoadState("domcontentloaded");
    expect(new URL(opened.url()).pathname + new URL(opened.url()).hash).toBe(href);
    await expect(opened.locator("#owner-data-export h2")).toContainText("Take your data with you");
    await opened.close();
  });

  // LP2 phase 3: the dormant launch offer, switched on by a fixture (the real API sends no offer). The struck price,
  // the "-N%" badge and the strip must pass contrast in both schemes before any offer is ever turned on.
  test("/pricing with a live launch offer (fixture) has no violations", async ({ page }) => {
    await mockApiFallback(page);
    const ends = new Date(Date.now() + 30 * 86_400_000).toISOString();
    const paid = (name: string, monthly: number) => ({
      name, currency: "ALL", prices: [{ interval: "Monthly", price: monthly }, { interval: "Yearly", price: monthly * 10 }],
      yearlyMonthsFree: 2, allowBrandingRemoval: true, allowMarketingCampaigns: true, allowApiAccess: false,
      maxArtists: 3, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 300, maxStorageGb: 10, maxLocations: null,
      offer: { percentOff: 80, endsAtUtc: ends, prices: [{ interval: "Monthly", price: monthly / 5 }, { interval: "Yearly", price: monthly * 2 }] },
    });
    await page.route("**/api/v1/public/plans", (route) => route.fulfill({
      status: 200, contentType: "application/json", body: JSON.stringify([paid("Solo", 2000), paid("Studio", 4500), paid("Studio Plus", 9000)]),
    }));
    await page.goto("/pricing");
    await expect(page.getByText(/Launch offer: 80% off, last day/)).toBeVisible();
    await expect(page.locator("main s").first()).toBeVisible();
    await page.waitForLoadState("networkidle");
    await assertNoViolations(new AxeBuilder({ page }), page);
    await page.locator("label", { hasText: "Annual" }).click();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  // FU8 (6 Dec 2026): /s/<slug> now carries the public accent scope too (PublicThemeScope), like the marketing pages.
  // 7 Dec 2026: so do /payment-result and the guest booking page, whose raw violet classes became tokens (outside a
  // scope the tokens are near-black, so their brand buttons would have turned black). The account pages were with them
  // until ACCOUNT-PAGES (23 Dec 2026) made them ink.
  // The embed (it renders inside other sites) stays unscoped. The page palette is the unscoped one on all.
  test("public pages outside the four layouts keep the unscoped palette", async ({ page, context }) => {
    await mockApiFallback(page);
    // LP3: the embed gets a real studio, so the checks below run on the real page, not on React Router's
    // error page (which the fallback's `[]` produced).
    await mockPublicStudio(page);
    const mode = await (async () => { await page.goto("/contact"); return colourScheme(page); })();
    // /payment-result and guest booking are checked in "Public pages inside PublicThemeScope" below: more pages here ran
    // this test past its 30 s (seen 7 Dec, light scheme).
    // REDESIGN-INK D1 (18 Dec 2026): Home left this list for the ink scope; "Ink pages" below checks that its body
    // still keeps the unscoped palette (one more page here ran this loop past its 30 s budget).
    // STUDIO-PAGES S1 (22 Dec 2026): so did /features, /pricing and /faq; on 23 Dec 2026 /login (ACCOUNT-PAGES) and a
    // studio's and an artist's page (STUDIO-ARTIST-BOOK).
    const accentScoped = ["/contact"];
    const studioPages = ["/embed/tinta-alma"];
    for (const path of [...accentScoped, ...studioPages]) {
      // LP3: /embed/tinta-alma gets a fresh page (a new page in the same context keeps the colour scheme). The loop's
      // flake: on that navigation the Vite dev server sometimes leaves the app unmounted. Seen 2 in 8 runs on
      // 5 Dec, with or without a fresh page: one navigation, dozens of route-module requests ERR_ABORTED, the load
      // event, and an empty #root with no page error; passing runs reload once by themselves and boot. A dev-server
      // boot problem, not the page, so a studio page that hasn't rendered after 10 s gets one reload.
      const p = path.startsWith("/embed/") ? await context.newPage() : page;
      if (p !== page) { await mockApiFallback(p); await mockPublicStudio(p); }
      await p.goto(path);
      await p.waitForLoadState("networkidle");
      if (studioPages.includes(path)) {
        const heading = p.locator("h1", { hasText: PUBLIC_STUDIO_FIXTURE.name });
        if (!(await heading.isVisible()) && !(await heading.waitFor({ timeout: 10_000 }).then(() => true, () => false))) {
          await p.reload();
          await p.waitForLoadState("networkidle");
        }
        await expect(heading, `${path} renders the real page`).toBeVisible();
      }
      await expect(p.locator('[data-theme="after-hours"]'), path).toHaveCount(0);
      await expect(p.locator('[data-theme="public"]'), path).toHaveCount(accentScoped.includes(path) ? 1 : 0);
      await expect(p.locator('[data-theme="public-ink"]'), path).toHaveCount(0);
      expect(await p.evaluate(() => getComputedStyle(document.body).backgroundColor), path).toBe(UNSCOPED_BACKGROUND[mode]);
      expect(
        await p.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue("--color-background").trim()),
        path,
      ).not.toBe(mode === "light" ? "#f5f1e8" : "#19161d");
      if (p !== page) await p.close();
    }
  });

});

// LP3 (2026-12-05): the signed-in avatar button in the public headers now uses tokens (bg-primary/20,
// border-primary/40, text-link) instead of raw violets. No scan saw it before: it only shows when signed in. This
// scans the header on /features (the studio header; "/" sends a signed-in user to their home) and on /discover, both in
// the ink scope since 22 and 18 Dec 2026, in both colour-scheme projects.
test.describe("Signed-in public header (avatar tokens)", () => {
  for (const path of ["/features", "/discover"]) {
    test(`header on ${path}, signed in, has no violations`, async ({ page }) => {
      await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
      await mockApiFallback(page);
      await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
      await page.goto(path);
      await expect(page.getByRole("button", { name: "Account menu" })).toBeVisible();
      await page.waitForLoadState("networkidle");
      await assertNoViolations(new AxeBuilder({ page }).include("header"), page);
    });
  }
});

// FU3 + FU8 (6 Dec 2026): Discover, the studio and artist portfolio pages and the signed-out 404 render outside
// PublicContentLayout. Their raw violet classes became tokens and they now sit inside the same data-theme="public"
// scope (PublicThemeScope), so their accents are the brand violet measured for the marketing pages. No scan covered
// these pages before. Colour contrast only, on purpose: that is what this change can affect, in both schemes.
// DISCOVER-LEFTOVERS (20 Dec 2026): the ring of a focused invalid field used the destructive FILL, too dark to see on a
// dark canvas. It is the destructive text colour now; both Chromium projects run this, so both schemes are covered.
// ACCOUNT-PAGES (23 Dec 2026): /login is ink, dark in both, so a page that follows the device is checked beside it.
for (const [path, field, button] of [["/login", "#password", "Sign in"], ["/account/change-password", "#currentPassword", "Change password"]] as const) {
  test(`${path}: an invalid field's focus ring can be seen, in both schemes`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await mockApiFallback(page);
    if (path !== "/login") await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto(path);
    const submit = page.getByRole("button", { name: button, exact: true });
    await submit.click();
    const password = page.locator(field);
    await expect(password).toHaveAttribute("aria-invalid", "true");
    // Back to the field the way a keyboard visitor goes. A "show password" button may sit between the two.
    await submit.focus();
    for (let i = 0; i < 8 && !(await password.evaluate((el) => el === document.activeElement)); i++) await page.keyboard.press("Shift+Tab");
    await expect(password).toBeFocused();

    const ring = await password.evaluate((el) => {
      const probe = document.createElement("span");
      el.parentElement!.append(probe);
      const resolve = (token: string): string => {
        probe.style.color = `var(${token})`;
        return getComputedStyle(probe).color;
      };
      const colours = { text: resolve("--color-destructive-text"), fill: resolve("--color-destructive"), canvas: resolve("--color-background") };
      probe.remove();
      const luminance = (rgb: string): number => {
        const [r, g, b] = rgb.match(/[\d.]+/g)!.slice(0, 3).map((v) => Number(v) / 255)
          .map((v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
      };
      const [light, dark] = [luminance(colours.text), luminance(colours.canvas)].sort((a, b) => b - a);
      return { shadow: getComputedStyle(el).boxShadow, ...colours, contrast: (light + 0.05) / (dark + 0.05) };
    });
    expect(ring.shadow).toContain(ring.text);
    expect(ring.shadow).not.toContain(ring.fill);
    expect(ring.contrast).toBeGreaterThanOrEqual(3);
    await assertNoViolations(new AxeBuilder({ page }), page);
  });
}

test.describe("Public pages inside PublicThemeScope (tokens, brand accents)", () => {
  const ARTIST_FIXTURE = {
    artistId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb", name: "Rafaela Costa", slug: "rafaela-costa", bio: "Fine line and botanicals.",
    profileImageUrl: null, portfolioImages: [], specializations: ["Fine line"], hourlyRate: 80, averageRating: 4.9, reviewCount: 1,
    studioName: PUBLIC_STUDIO_FIXTURE.name, studioSlug: "tinta-alma", studioCity: "Tirana", studioTimezone: "Europe/Tirane",
    showBookingCta: true, isOwnProfile: false, socialLinks: [], currency: "EUR", countryCode: "AL",
  };
  const REVIEWS_FIXTURE = {
    averageRating: 4.8, reviewCount: 1,
    reviews: [{ id: "r1", authorName: "Ana K.", rating: 5, body: "Wonderful.", createdAt: "2026-11-01T10:00:00Z",
      isVerifiedBooking: true, ownerResponse: null, ownerResponseAt: null }],
  };
  const body = (value: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(value) });

  // 7 Dec 2026: sign-in and client sign-up (ink since 23 Dec), the payment return page and guest booking joined the scope when their raw
  // violet classes became tokens (outside a scope the tokens are near-black: their brand buttons would have turned black).
  const SCOPED_PAGES = [
    "/discover", "/s/tinta-alma", "/artist/rafaela-costa", "/no-such-page",
    "/login", "/client-register", "/payment-result", "/book?studio=tinta-alma",
  ];
  for (const path of SCOPED_PAGES) {
    test(`${path} is inside the public accent scope and has no contrast violations`, async ({ page }) => {
      await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
      await answerOutsideRequests(page);
      await mockApiFallback(page);
      await mockHomeRows(page, 3);
      await mockPublicStudio(page);
      await page.route("**/api/v1/public/studios/tinta-alma/reviews", (route) => route.fulfill(body(REVIEWS_FIXTURE)));
      await page.route("**/api/v1/public/artists/rafaela-costa", (route) => route.fulfill(body(ARTIST_FIXTURE)));
      await page.route("**/api/v1/public/artists/rafaela-costa/reviews", (route) => route.fulfill(body(REVIEWS_FIXTURE)));
      await page.route("**/api/v1/public/studios/*/booking/artists", (route) => route.fulfill(body([
        { id: ARTIST_FIXTURE.artistId, firstName: "Rafaela", lastName: "Costa", specializations: ["fineline"], hourlyRate: 80, avatarUrl: null },
      ])));
      await page.goto(path);
      // Sign-in and client sign-up have an h1 since 8 Dec 2026 (A11Y2); the form stays in the list as a fallback.
      await expect(page.locator("h1, [role='tablist'], form").first()).toBeVisible();
      await page.waitForLoadState("networkidle");
      // The ink variant of the scope: /discover (REDESIGN-INK D1), the account pages (ACCOUNT-PAGES) and a studio's and an
      // artist's page (STUDIO-ARTIST-BOOK). The rest stay "public".
      const ink = ["/discover", "/login", "/client-register", "/s/tinta-alma", "/artist/rafaela-costa"];
      const theme: string = ink.includes(path) ? "public-ink" : "public";
      await expect(page.locator(`[data-theme="${theme}"]`)).toHaveCount(1);
      await expect(page.locator('[data-theme="after-hours"]')).toHaveCount(0);
      await waitForToastsToSettle(page);
      const results = await new AxeBuilder({ page }).withRules(["color-contrast"]).analyze();
      expect(results.violations, violationSummary(results.violations)).toEqual([]);
    });
  }

  // STUDIO-PAGE (22 Dec 2026): the whole page, every WCAG rule, wide and on a phone with its hours opened. The contrast
  // test above runs one rule, and axe can't judge text over a photo: studio-page.spec.ts measures that part.
  for (const width of [1440, 390]) {
    test(`/s/tinta-alma at ${width}px has no violations, hours open and all`, async ({ page }) => {
      await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
      await page.setViewportSize({ width, height: 900 });
      await mockApiFallback(page);
      await mockPublicStudio(page);
      await page.route("**/api/v1/public/studios/tinta-alma/reviews", (route) => route.fulfill(body(REVIEWS_FIXTURE)));
      await page.goto("/s/tinta-alma");
      await expect(page.getByRole("heading", { name: "Services" })).toBeVisible();
      if (width === 390) await page.locator("details summary").click();
      await expect(page.getByText("Closed 24–26 Dec").locator("visible=true")).toHaveCount(1);
      await waitForToastsToSettle(page);
      await assertNoViolations(new AxeBuilder({ page }), page);
    });
  }

  // Discover once had no h1 when a location was known (every visitor after the first second, and every signed-in
  // one); since DISCOVER-FIXES (19 Dec 2026) it has one visible heading in every state. axe's "page-has-heading-one" is a best-practice rule outside the WCAG tags the other scans use, so it
  // is asked for by name here, with the count asserted directly as well.
  test("/discover has exactly one h1 once the location is known", async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await mockApiFallback(page);
    await mockHomeRows(page, 3);
    await page.goto("/discover");
    await expect(page.locator("[role='tablist']").first()).toBeVisible();
    await page.waitForLoadState("networkidle");

    await expect(page.locator("h1")).toHaveCount(1);
    await expect(page.getByRole("heading", { level: 1 })).toHaveText("Find tattoo work");
    await waitForToastsToSettle(page);
    const results = await new AxeBuilder({ page }).withRules(["page-has-heading-one"]).analyze();
    expect(results.violations, violationSummary(results.violations)).toEqual([]);
  });

  // A11Y2 (8 Dec 2026): sign-in and client sign-up had no h1 at all (their card title was an h3). One test per
  // page, not a loop inside one test: a loop shares one 30 s budget. The h1 is waited for before axe runs.
  // A11Y3 (9 Dec 2026): the other auth pages joined. The two email-link pages open without a link here, so their
  // h1 is the failure title, and so is the reset page's without a token.
  const ONE_H1_PAGES = [
    ["/login", "Sign in"],
    ["/client-register", "Create your client account"],
    ["/register", "Register your studio"],
    ["/forgot-password", "Reset your password"],
    ["/reset-password", "This link no longer works"],
    ["/verify-email", "We couldn't confirm your email"],
    ["/confirm-change-email", "We couldn't change your email"],
  ] as const;
  for (const [path, title] of ONE_H1_PAGES) {
    test(`${path} has exactly one h1, its page title`, async ({ page }) => {
      await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
      await answerOutsideRequests(page);
      await mockApiFallback(page);
      await page.goto(path);
      await expect(page.getByRole("heading", { level: 1 })).toHaveText(title);
      await page.waitForLoadState("networkidle");

      await expect(page.locator("h1")).toHaveCount(1);
      await waitForToastsToSettle(page);
      const results = await new AxeBuilder({ page }).withRules(["page-has-heading-one"]).analyze();
      expect(results.violations, violationSummary(results.violations)).toEqual([]);
    });
  }
});

// REDESIGN-INK P1 (18 Dec 2026), studio sign-up since 20 Dec 2026 and the six pages for studios since 22 Dec 2026: they are the ink palette in BOTH colour schemes (D2), so in each project
// (light and dark) the page ground is #120F15, the header logo is the on-dark file, the cookie banner (rendered beside
// the router, outside the page's wrapper) takes the ink colours, and the whole page passes axe, banner included.
test.describe("Ink pages (Home, Discover, the account pages, the pages for studios): dark in both schemes", () => {
  const INK_GROUND = "rgb(18, 15, 21)";
  for (const path of ["/", "/discover", "/register", "/login", "/client-register", "/forgot-password", "/reset-password", "/verify-email", "/confirm-change-email", "/features", "/pricing", "/faq", "/use/booking", "/use/deposits", "/use/consent-forms"]) {
    test(`${path}: ink ground, on-dark logo, ink cookie banner, no violations`, async ({ page }) => {
      await mockApiFallback(page);
      await mockHomeRows(page, 3);
      await page.goto(path);
      const scope = page.locator('[data-theme="public-ink"]');
      await expect(scope).toHaveCount(1);
      await expect(page.locator("h1")).toHaveCount(1);
      await page.waitForLoadState("networkidle");
      // Home's scope draws the page; Discover's is display: contents, so its page root (the first child) does.
      const ground: string = await page.evaluate(() => {
        const s = document.querySelector('[data-theme="public-ink"]') as HTMLElement;
        const box = getComputedStyle(s).display === "contents" ? (s.firstElementChild as HTMLElement) : s;
        return getComputedStyle(box).backgroundColor;
      });
      expect(ground).toBe(INK_GROUND);
      // Only the page and <html>'s canvas are ink: no token lands on <body> or <html> themselves.
      const mode = await colourScheme(page);
      expect(await page.evaluate(() => getComputedStyle(document.body).backgroundColor)).toBe(UNSCOPED_BACKGROUND[mode]);
      await expect(page.locator('[data-theme="public"]')).toHaveCount(0);
      expect(await page.evaluate(() => getComputedStyle(document.documentElement).backgroundColor)).toBe(INK_GROUND);
      const logos: string[] = await page.locator('header img[src*="/brand/after-hours/"]').evaluateAll((imgs) =>
        imgs.map((i) => i.getAttribute("src") ?? ""));
      expect(logos.length).toBeGreaterThan(0);
      for (const src of logos) expect(src).toMatch(/-on-dark\.svg$/);
      const banner = page.locator("[data-cookie-banner]");
      await expect(banner).toBeVisible();
      expect(await banner.evaluate((el) => getComputedStyle(el).getPropertyValue("--color-background").trim().toLowerCase())).toBe("#120f15");
      expect(await banner.evaluate((el) => getComputedStyle(el).color)).toBe("rgb(245, 241, 232)");
      await assertNoViolations(new AxeBuilder({ page }).exclude(".leaflet-container"), page);
    });
  }
});

// INK-FOLLOWUPS F2 (19 Dec 2026): a photo whose studio has reviews shows a star badge. Its rating was an aria-label on a
// div with no role (axe aria-prohibited-attr, serious), which no fixture caught because every shared photo had
// reviewCount 0. The badge now holds the rating as visually hidden text. Light and dark come from the two projects.
test("Discover: a rated photo's badge reads its rating and has no violations", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await mockHomeRows(page, 3);
  const rated = HOME_PHOTOS.map((p, i) => (i === 0 ? { ...p, averageRating: 4.5, reviewCount: 3 } : p));
  await page.route("**/api/v1/public/portfolio/feed*", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(rated) }));
  await page.goto("/discover");
  await expect(page.getByText("Rating: 4.5 out of 5", { exact: true })).toBeAttached();
  await page.waitForLoadState("networkidle");
  await assertNoViolations(new AxeBuilder({ page }).exclude(".leaflet-container"), page);
});

// DISCOVER-FIXES Step 5 (19 Dec 2026): the states the plain scan of /discover doesn't reach. Light and dark come from
// the two projects (both render ink).
test.describe("Discover: its states have no violations", () => {
  async function open(page: Page, path: string, farOnly: boolean): Promise<void> {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await mockApiFallback(page);
    if (farOnly) await mockOnlyFarAway(page);
    else await mockHomeRows(page, 3);
    await page.goto(path);
    await page.waitForLoadState("networkidle");
  }

  for (const width of [1280, 390] as const) {
    test(`the open location picker at ${width}px`, async ({ page }) => {
      await page.setViewportSize({ width, height: 844 });
      await open(page, "/discover", false);
      await page.getByTestId("location-button").click();
      const dialog = page.getByRole("dialog", { name: "Where should we look?" });
      await expect(dialog).toBeVisible();
      await dialog.evaluate((el) => Promise.all(el.getAnimations().map((a) => a.finished)));
      await assertNoViolations(new AxeBuilder({ page }), page);
      await page.keyboard.press("Escape");
      await expect(page.getByTestId("location-button")).toBeFocused();
    });
  }

  test("the widened notice, on both tabs", async ({ page }) => {
    await open(page, "/discover", true);
    await expect(page.getByTestId("widened-notice")).toContainText("you're seeing work from everywhere");
    await assertNoViolations(new AxeBuilder({ page }), page);
    await page.getByRole("tab", { name: "Studios" }).click();
    await expect(page.getByTestId("widened-notice")).toContainText("you're seeing studios from everywhere");
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("studios from everywhere while the browser's location question is unanswered", async ({ page }) => {
    await page.addInitScript(() => {
      Object.defineProperty(navigator, "geolocation", { configurable: true, value: { getCurrentPosition: () => undefined } });
    });
    await mockApiFallback(page);
    await mockHomeRows(page, 3);
    await page.goto("/discover?tab=studios");
    await expect(page.getByTestId("location-button")).toHaveText("Finding your location…");
    await expect(page.getByText("Black Lotus Tattoo Collective 0")).toBeVisible();
    await expect(page.getByTestId("studios-pending-line")).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });

  test("the empty state", async ({ page }) => {
    await open(page, "/discover?style=watercolor", true);
    await expect(page.getByRole("button", { name: "Watercolor anywhere" })).toBeVisible();
    await assertNoViolations(new AxeBuilder({ page }), page);
  });
});

// ── Theme choice: Device / Light / Dark (OWNER-DASHBOARD 3.5) ──────────────────────────────────────────────────
// The device scheme is set here with emulateMedia, so these run once (chromium-light) and cover all four
// combinations themselves: device light + Device, device dark + Device (switched live), device dark + Light,
// device light + Dark (each a reload with the choice stored, so it also proves the choice survives a reload and is
// applied before the page paints). Each state is axe-checked. References are the page's own Device renders, so the
// test pins "the choice picks the same set the device would", with no colour values copied in.
test.describe("Theme choice: every combination of device scheme and choice", () => {
  test.beforeEach(({ browserName }, testInfo) => {
    test.skip(browserName !== "chromium" || testInfo.project.name !== "chromium-light", "sets the device scheme itself; one project is enough");
  });

  const KEY = "tattooos.colorScheme";
  type Paint = { body: string; behind: string; text: string };

  async function paint(page: Page, selector: string): Promise<Paint> {
    const behind = await paintedBackground(page, selector);
    return page.evaluate(([sel, b]) => ({
      body: getComputedStyle(document.body).backgroundColor,
      behind: b,
      text: getComputedStyle(document.querySelector(sel)!).color,
    }), [selector, behind] as const);
  }

  /** <html>'s computed color-scheme. COLOR-SCHEME-NATIVE (22 Dec): "dark" wherever the dark set applies, so scroll
   *  bars and the browser's own controls follow the choice; "normal" (drawn light) otherwise; always "dark" on the
   *  ink pages, from the ink rule. */
  const htmlScheme = (page: Page) => page.evaluate(() => getComputedStyle(document.documentElement).colorScheme);

  /** A live switch (device setting, or a pick in the menu) starts the pages' colour transitions (`transition-colors`, about
   *  40 of them on /login); paint and axe must read the end state, not a frame mid-way (main CI 50812262004 measured a
   *  link at the light grey on the dark ground). Transitions only: a looping animation (a spinner) never finishes. */
  async function transitionsDone(page: Page) {
    await page.evaluate(() => Promise.all(document.getAnimations()
      .filter((a) => a instanceof CSSTransition)
      .map((a) => a.finished.catch(() => undefined))));
  }

  async function storeChoice(page: Page, choice: "light" | "dark" | null) {
    await page.evaluate(([k, c]) => (c ? localStorage.setItem(k, c) : localStorage.removeItem(k)), [KEY, choice] as const);
  }

  /** Runs the four combinations on the page that is open, reading `selector`. */
  async function fourCombinations(page: Page, selector: string, ready: () => Promise<void>) {
    await page.emulateMedia({ colorScheme: "light" });
    await storeChoice(page, null);
    await page.reload();
    await ready();
    expect(await page.evaluate(() => document.documentElement.hasAttribute("data-color-scheme"))).toBe(false);
    expect(await htmlScheme(page)).toBe("normal");
    const light = await paint(page, selector);
    await assertNoViolations(new AxeBuilder({ page }), page);

    // Device follows the device, live: no reload.
    await page.emulateMedia({ colorScheme: "dark" });
    await expect.poll(() => paint(page, selector)).not.toEqual(light);
    await transitionsDone(page);
    expect(await htmlScheme(page)).toBe("dark");
    const dark = await paint(page, selector);
    expect(dark.behind).not.toBe(light.behind);
    await assertNoViolations(new AxeBuilder({ page }), page);

    // Device dark, Light chosen: the light set.
    await storeChoice(page, "light");
    await page.reload();
    await ready();
    expect(await page.evaluate(() => document.documentElement.dataset.colorScheme)).toBe("light");
    expect(await htmlScheme(page)).toBe("normal");
    expect(await paint(page, selector)).toEqual(light);
    await assertNoViolations(new AxeBuilder({ page }), page);

    // Device light, Dark chosen: the dark set.
    await page.emulateMedia({ colorScheme: "light" });
    await storeChoice(page, "dark");
    await page.reload();
    await ready();
    expect(await htmlScheme(page)).toBe("dark");
    expect(await paint(page, selector)).toEqual(dark);
    await assertNoViolations(new AxeBuilder({ page }), page);
    return { light, dark };
  }

  test("/contact (public, default scope)", async ({ page }) => {
    await page.goto("/contact");
    await fourCombinations(page, "h1", () => expect(page.getByRole("heading", { level: 1 })).toBeVisible());
  });

  test("a client page (/my-studios)", async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await mockApiFallback(page);
    await page.route("**/api/v1/auth/my-studios", (route) => route.fulfill({
      status: 200, contentType: "application/json",
      body: JSON.stringify([{ studioId: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Porto", coverImageUrl: null, isStudioActive: true }]),
    }));
    await loginAs(page, CLIENT_TOKEN, "ana@example.com", /\/my-appointments/i);
    await page.goto("/my-studios");
    await fourCombinations(page, "main", () => expect(page.getByText("Tinta & Alma")).toBeVisible());
  });

  test("the owner's home, and picking Dark from the account menu is applied at once and kept after a reload", async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await mockApiFallback(page);
    const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
    await page.route("**/api/v1/studios/me", (route) =>
      route.fulfill(json({ id: STUDIO_ID, slug: "tinta-alma", name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL" })));
    await page.route("**/api/v1/reports/revenue-summary?*", (route) => route.fulfill(json({
      monthlyTrend: [], perArtist: [], currency: "EUR", excludedOtherCurrencyCount: 0, periodTotal: 205, periodPaymentCount: 3,
    })));
    await page.route("**/api/v1/dashboard/exceptions", (route) => route.fulfill(json({
      generatedAt: new Date().toISOString(), windowDays: 7, maxItemsPerGroup: 10, groups: [],
    })));
    await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /\/dashboard/i);
    const ready = () => expect(page.getByTestId("tile-revenue")).toHaveAttribute("data-state", "ready");
    const { light, dark } = await fourCombinations(page, "h1", ready);

    // Back to Device on a light device, then choose Dark in the menu: applied at once, and kept after a reload.
    await storeChoice(page, null);
    await page.reload();
    await ready();
    expect(await paint(page, "h1")).toEqual(light);
    await page.getByRole("button", { name: /user menu$/i }).click();
    await page.getByRole("menuitemradio", { name: "Dark" }).click();
    await expect(page.getByRole("menuitemradio", { name: "Dark" })).toHaveAttribute("aria-checked", "true");
    await page.keyboard.press("Escape");
    await transitionsDone(page);
    expect(await paint(page, "h1")).toEqual(dark);
    expect(await page.evaluate((k) => localStorage.getItem(k), KEY)).toBe("dark");
    await page.reload();
    await ready();
    expect(await paint(page, "h1")).toEqual(dark);
  });

  test("public-ink pages look the same under every choice", async ({ page }) => {
    await mockApiFallback(page);
    await page.goto("/register");
    const h1 = page.locator("h1").first();
    const seen: Paint[] = [];
    const combos = [["light", null], ["dark", null], ["light", "dark"], ["dark", "light"]] as const;
    for (const [i, [device, choice]] of combos.entries()) {
      await page.emulateMedia({ colorScheme: device });
      await storeChoice(page, choice);
      if (i > 0) await page.reload();
      await expect(h1).toBeVisible();
      expect(await htmlScheme(page), `${device} device, choice ${choice ?? "Device"}`).toBe("dark");
      seen.push(await paint(page, "h1"));
    }
    // What the page paints (the ink ground behind the heading, and its ivory text) is the same every time. <body>
    // itself, under the ink wrapper and never visible here, follows the scheme as it did before on a dark device.
    for (const p of seen.slice(1)) expect({ behind: p.behind, text: p.text }).toEqual({ behind: seen[0].behind, text: seen[0].text });
  });
});
