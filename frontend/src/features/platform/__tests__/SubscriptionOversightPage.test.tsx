import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { billingApi } from "@/features/billing/billingApi";
import { SubscriptionOversightPage } from "@/features/platform/components/SubscriptionOversightPage";
import type { PlatformSubscriptionResponse } from "@/features/platform/platform.types";
import type { PlanResponse } from "@/features/billing/billing.types";

// ── Seed data ──────────────────────────────────────────────────────────────────

const SUBS: PlatformSubscriptionResponse[] = [
  {
    studioId:        "s1",
    studioName:      "Active Studio",
    studioSlug:      "active-studio",
    subscriptionId:  "sub-1",
    status:          "Active",
    planName:        "Pro",
    trialExpiresAt:  new Date(Date.now() + 30 * 86_400_000).toISOString(),
    currentPeriodEnd: new Date(Date.now() + 30 * 86_400_000).toISOString(),
    isSuspended:     false,
    cancelAtPeriodEnd: false,
  },
  {
    studioId:        "s2",
    studioName:      "Trialing Studio",
    studioSlug:      "trialing-studio",
    subscriptionId:  "sub-2",
    status:          "Trialing",
    planName:        "Starter",
    trialExpiresAt:  new Date(Date.now() + 7 * 86_400_000).toISOString(),
    currentPeriodEnd: new Date(Date.now() + 7 * 86_400_000).toISOString(),
    isSuspended:     false,
    cancelAtPeriodEnd: false,
  },
  {
    studioId:        "s3",
    studioName:      "Cancelled Studio",
    studioSlug:      "cancelled-studio",
    subscriptionId:  "sub-3",
    status:          "Cancelled",
    planName:        null,
    trialExpiresAt:  new Date(Date.now() - 30 * 86_400_000).toISOString(),
    currentPeriodEnd: new Date(Date.now() - 30 * 86_400_000).toISOString(),
    isSuspended:     false,
    cancelAtPeriodEnd: false,
  },
];

const PLANS: PlanResponse[] = [
  {
    id:                    "plan-1",
    name:                  "Starter",
    yearlyDiscountPercent: 17,
    currency:              "EUR",
    yearlySavingAmount:    null,
    yearlyMonthsFree:      null,
    allowBrandingRemoval:  false,
    subscriberCount:       2,
    maxArtists:               null,
    maxAppointmentsPerMonth:  null,
    maxNotificationsPerMonth: null,
    maxStorageGb:             null,
    maxLocations:             null,
    allowApiAccess:           false,
    prioritySupport:          false,
    allowMarketingCampaigns: false,
    prices: [
      { id: "price-1-m", interval: "Monthly", price: 29, isActive: true },
    ],
  },
];

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  // RUN17: the studio's saved business details for the tax invoice, shown for a paid cash activation.
  http.get("http://localhost/api/v1/platform/studios/:studioId/billing-details", () => HttpResponse.json({ isComplete: true, billingName: "Ink Test", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: null, prefill: null })),
  http.get("http://localhost/api/v1/platform/subscriptions", () =>
    HttpResponse.json(SUBS),
  ),
  http.get("http://localhost/api/v1/platform/plans", () =>
    HttpResponse.json(PLANS),
  ),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                         authReducer,
      [platformApi.reducerPath]:    platformApi.reducer,
      [billingApi.reducerPath]:     billingApi.reducer,
    },
    middleware: (gd) =>
      gd().concat(platformApi.middleware, billingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u4", email: "admin@platform.test" }, token: "fake", tenantId: null, role: "admin", pendingReferralCode: null, impersonation: null } as any,
    },
  });
}

function LocationProbe() {
  const location = useLocation();
  return <output data-testid="location">{location.search}</output>;
}

function renderPage(initialEntries: string[] = ["/platform/subscriptions"]) {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={initialEntries}>
        <SubscriptionOversightPage />
        <LocationProbe />
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("SubscriptionOversightPage", () => {

  it("shows skeleton cards while loading, not a spinner", () => {
    renderPage();
    expect(document.querySelectorAll(".animate-pulse").length).toBeGreaterThan(0);
    expect(screen.queryByText("Loading…")).not.toBeInTheDocument();
  });

  it("renders the Subscriptions header", async () => {
    renderPage();
    expect(await screen.findByText("Subscriptions")).toBeInTheDocument();
  });

  it("renders all studio names", async () => {
    renderPage();
    expect(await screen.findByText("Active Studio")).toBeInTheDocument();
    expect(screen.getByText("Trialing Studio")).toBeInTheDocument();
    expect(screen.getByText("Cancelled Studio")).toBeInTheDocument();
  });

  it("shows subscription count in the header", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    expect(screen.getByText("(3)")).toBeInTheDocument();
  });

  it("shows the Active status badge", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    expect(screen.getByText("Active")).toBeInTheDocument();
  });

  it("shows the 'In Trial' status badge for trialing subscriptions", async () => {
    renderPage();
    await screen.findByText("Trialing Studio");
    // STATUS_LABELS["Trialing"] = "In Trial"
    const badges = screen.getAllByText("In Trial", { selector: "span" });
    expect(badges.length).toBeGreaterThan(0);
    // The raw string "Trialing" must not appear as a badge
    expect(screen.queryByText("Trialing", { selector: "span" })).not.toBeInTheDocument();
  });

  it("shows the Cancelled status badge", async () => {
    renderPage();
    await screen.findByText("Cancelled Studio");
    expect(screen.getByText("Cancelled")).toBeInTheDocument();
  });

  it("shows Cancel subscription button for cancellable subscriptions", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    const cancelBtns = screen.getAllByRole("button", { name: /cancel subscription/i });
    expect(cancelBtns.length).toBeGreaterThan(0);
  });

  it("does NOT show Cancel subscription for already-cancelled subscriptions", async () => {
    renderPage();
    await screen.findByText("Cancelled Studio");
    // Only Active and Trialing should have cancel button
    const cancelBtns = screen.getAllByRole("button", { name: /cancel subscription/i });
    expect(cancelBtns).toHaveLength(2); // Active + Trialing
  });

  it("shows Extend trial button for non-Active subscriptions", async () => {
    renderPage();
    await screen.findByText("Trialing Studio");
    const extendBtns = screen.getAllByRole("button", { name: /extend trial/i });
    expect(extendBtns.length).toBeGreaterThan(0);
  });

  it("clicking Extend trial shows the days input", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Trialing Studio");

    const extendBtns = screen.getAllByRole("button", { name: /extend trial/i });
    await user.click(extendBtns[0]);

    const review = screen.getByRole("region", { name: /extend trial|grant trial extension/i });
    expect(within(review).getByRole("spinbutton")).toBeInTheDocument();
    expect(within(review).getByRole("button", { name: /^extend trial$/i })).toBeInTheDocument();
  });

  it("calls PATCH subscriptions/:id/trial with additionalDays", async () => {
    const extendSpy = vi.fn();
    server.use(
      http.patch("http://localhost/api/v1/platform/subscriptions/s2/trial", async ({ request }) => {
        const body = await request.json();
        extendSpy(body);
        return new HttpResponse(null, { status: 204 });
      }),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Trialing Studio");

    const extendBtns = screen.getAllByRole("button", { name: /extend trial/i });
    await user.click(extendBtns[0]);
    const review = screen.getByRole("region", { name: /extend trial|grant trial extension/i });
    await user.click(within(review).getByRole("button", { name: /^extend trial$/i }));

    await waitFor(() => expect(extendSpy).toHaveBeenCalledWith({ additionalDays: 7 }));
  });

  it("shows the cancel consequence review when clicking Cancel subscription", async () => {
    server.use(quoteFor({ status: "Active", billingInterval: "Monthly" }));
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Active Studio");

    await user.click(
      screen.getByRole("button", { name: /cancel subscription for active studio/i })
    );

    // D03: the same review as the studio list and detail pages: to whom, what happens, what can't be undone.
    const review = screen.getByRole("region", { name: /^cancel subscription$/i });
    expect(within(review).getByText(/for active studio/i)).toBeInTheDocument();
    expect(await within(review).findByText(/loses access straight away/i)).toBeInTheDocument();
    expect(within(review).queryByText(/stripe/i)).not.toBeInTheDocument();
    expect(within(review).getByText(/the cancellation can't be reversed/i)).toBeInTheDocument();
    expect(within(review).getByRole("button", { name: /^back$/i })).toBeInTheDocument();
  });

  it("calls PATCH subscriptions/:id/cancel on confirm", async () => {
    const cancelSpy = vi.fn();
    server.use(
      quoteFor({ status: "Active" }),
      http.patch("http://localhost/api/v1/platform/subscriptions/s1/cancel", () => {
        cancelSpy();
        return new HttpResponse(null, { status: 204 });
      }),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Active Studio");

    await user.click(
      screen.getByRole("button", { name: /cancel subscription for active studio/i })
    );
    const review = screen.getByRole("region", { name: /^cancel subscription$/i });
    await within(review).findByText(/cancelled immediately/i);
    await user.click(within(review).getByRole("button", { name: /^cancel subscription$/i }));

    await waitFor(() => expect(cancelSpy).toHaveBeenCalledOnce());
  });

  it("shows empty state when no subscriptions exist", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([]),
      ),
    );
    renderPage();
    expect(await screen.findByText(/no subscriptions yet/i)).toBeInTheDocument();
  });

  it("shows error state when subscriptions fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 }),
      ),
    );
    renderPage();
    expect(await screen.findByText(/failed to load subscriptions/i)).toBeInTheDocument();
  });

  it("shows aria-label with studio name on Cancel Subscription button", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    expect(
      screen.getByRole("button", { name: /cancel subscription for active studio/i })
    ).toBeInTheDocument();
  });

  it("a past-due studio is not offered Extend trial, and keeps Activate and Exclude From Dunning", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{ ...SUBS[1], studioId: "pd1", studioName: "Overdue Studio", status: "PastDue" }]),
      ),
    );
    renderPage();
    await screen.findByText("Overdue Studio");
    // ExtendTrialHandler refuses PastDue (Phi, 19 Nov): a trial date can't restore a past-due studio's access.
    expect(screen.queryByRole("button", { name: /extend trial|grant extension/i })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /activate subscription for overdue studio/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /exclude from dunning: overdue studio/i })).toBeInTheDocument();
  });

  it("a cancelled studio is not offered Extend trial either, and keeps Activate (Phi, 20 Nov)", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{ ...SUBS[1], studioId: "c1", studioName: "Closed Studio", status: "Cancelled" }]),
      ),
    );
    renderPage();
    await screen.findByText("Closed Studio");
    expect(screen.queryByRole("button", { name: /extend trial|grant extension/i })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /activate subscription for closed studio/i })).toBeInTheDocument();
  });

  it("a studio with no subscription row is not offered Extend trial, and keeps Activate (24 Nov)", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{ ...SUBS[1], studioId: "n1", studioName: "Rowless Studio", subscriptionId: null, status: "NoSubscription", planName: null }]),
      ),
    );
    renderPage();
    await screen.findByText("Rowless Studio");
    expect(screen.queryByRole("button", { name: /extend trial|grant extension/i })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /activate subscription for rowless studio/i })).toBeInTheDocument();
  });

  it("shows aria-label with studio name on Extend Trial button", async () => {
    renderPage();
    await screen.findByText("Trialing Studio");
    expect(
      screen.getByRole("button", { name: /extend trial for trialing studio/i })
    ).toBeInTheDocument();
  });

  it("search input filters by studio name", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Active Studio");

    await user.type(
      screen.getByPlaceholderText(/search by studio name or slug/i),
      "active"
    );

    expect(screen.getByText("Active Studio")).toBeInTheDocument();
    expect(screen.queryByText("Trialing Studio")).not.toBeInTheDocument();
    expect(screen.queryByText("Cancelled Studio")).not.toBeInTheDocument();
  });

  it("shows 'No subscriptions matching' when search has no results", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Active Studio");

    await user.type(
      screen.getByPlaceholderText(/search by studio name or slug/i),
      "zzznomatch"
    );

    expect(screen.getByText(/no subscriptions matching/i)).toBeInTheDocument();
  });

  it("shows 'Clear filters' button when search yields no results", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Active Studio");

    await user.type(
      screen.getByPlaceholderText(/search by studio name or slug/i),
      "zzznomatch"
    );

    const clearBtn = screen.getByRole("button", { name: /clear filters/i });
    expect(clearBtn).toBeInTheDocument();

    await user.click(clearBtn);

    expect(screen.getByText("Active Studio")).toBeInTheDocument();
  });

  it("sort dropdown is present and defaults to trial end (soonest first)", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    const sortSelect = screen.getByDisplayValue(/trial end/i);
    expect(sortSelect).toBeInTheDocument();
  });

  it("filter pills show human-readable labels, not raw enum values", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    // "In Trial" pill, not "Trialing" pill
    const trialPill = screen.getByRole("button", { name: /in trial/i });
    expect(trialPill).toBeInTheDocument();
    // "GracePeriod" pill must not appear
    expect(screen.queryByRole("button", { name: /^GracePeriod/i })).not.toBeInTheDocument();
  });

  it("shows 'Grace Period' label in status badge, not 'GracePeriod'", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([
          {
            studioId:        "sg1",
            studioName:      "Grace Studio",
            studioSlug:      "grace-studio",
            subscriptionId:  "sub-g1",
            status:          "GracePeriod",
            planName:        "Pro",
            trialExpiresAt:  new Date(Date.now() - 14 * 86_400_000).toISOString(),
            currentPeriodEnd: new Date(Date.now() + 3 * 86_400_000).toISOString(),
            isSuspended:     false,
            cancelAtPeriodEnd: false,
          },
        ]),
      ),
    );
    renderPage();
    await screen.findByText("Grace Studio");
    expect(screen.getByText("Grace Period", { selector: "span" })).toBeInTheDocument();
    expect(screen.queryByText("GracePeriod", { selector: "span" })).not.toBeInTheDocument();
  });

  it("extend trial review shows the 'Extend by' days label", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Trialing Studio");

    const extendBtns = screen.getAllByRole("button", { name: /extend trial/i });
    await user.click(extendBtns[0]);

    expect(screen.getByLabelText(/^(extend by|grant)$/i)).toHaveAttribute("type", "number");
  });

  it("the activation review has the same title here as everywhere else", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([
          {
            studioId:        "sg1",
            studioName:      "Grace Studio",
            studioSlug:      "grace-studio",
            subscriptionId:  "sub-g1",
            status:          "GracePeriod",
            planName:        "Pro",
            trialExpiresAt:  new Date(Date.now() - 14 * 86_400_000).toISOString(),
            currentPeriodEnd: new Date(Date.now() + 3 * 86_400_000).toISOString(),
            isSuspended:     false,
            cancelAtPeriodEnd: false,
          },
        ]),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Grace Studio");

    await user.click(screen.getByRole("button", { name: /activate subscription for grace studio/i }));

    expect(screen.getByRole("region", { name: /activate \(cash or bank transfer\)/i })).toBeInTheDocument();
  });

  it("shows Suspended (amber pill) for a studio with isSuspended: true", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{ ...SUBS[0], status: "Active", isSuspended: true }]),
      ),
    );
    renderPage();
    const badge = await screen.findByText("Suspended");
    expect(badge).toBeInTheDocument();
    expect(badge.className).toMatch(/amber/);
  });

  it("does NOT show Active badge for a suspended studio", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{ ...SUBS[0], status: "Active", isSuspended: true }]),
      ),
    );
    renderPage();
    await screen.findByText("Suspended");
    // "Active" pill should not be present
    expect(screen.queryByText("Active")).not.toBeInTheDocument();
  });

  it("does NOT show trial expiry text for an Active (paid) studio", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{
          ...SUBS[0],
          status: "Active",
          isSuspended: false,
          trialExpiresAt: new Date(Date.now() - 60 * 86_400_000).toISOString(),
        }]),
      ),
    );
    renderPage();
    await screen.findByText(SUBS[0].studioName);
    expect(screen.queryByText(/trial expired/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/trial ends/i)).not.toBeInTheDocument();
  });

  // ── Header / layout parity with AdminStudioListPage ───────────────────────────

  it("page header has z-10 class, below the global nav's z-20, to prevent it painting over the nav on scroll", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    const header = document.querySelector("header");
    expect(header?.className).toMatch(/z-10/);
  });

  // ── Copy slug button ─────────────────────────────────────────────────────────

  it("slug is wrapped in a button with accessible copy label", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    expect(screen.getByRole("button", { name: /copy slug active-studio/i })).toBeInTheDocument();
  });

  // ── No-plan fallback + warning ───────────────────────────────────────────────

  it("shows 'No plan assigned' and a warning icon for an Active subscription with null planName", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{ ...SUBS[0], planName: null }]),
      ),
    );
    renderPage();
    await screen.findByText("Active Studio");
    expect(screen.getByText(/no plan assigned/i)).toBeInTheDocument();
    expect(document.querySelector('[title*="no linked plan"]')).not.toBeNull();
  });

  // ── Grant Extension label ────────────────────────────────────────────────────

  it("expired trial shows 'Grant Extension (+7 days)' label", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([{
          ...SUBS[1],
          trialExpiresAt: new Date(Date.now() - 5 * 86_400_000).toISOString(),
        }]),
      ),
    );
    renderPage();
    await screen.findByText("Trialing Studio");
    // aria-label ("Grant extension for Trialing Studio") overrides accessible name,
    // so assert on the visible button text directly.
    expect(screen.getByText("Grant Extension (+7 days)")).toBeInTheDocument();
  });

  it("a plan paid in cash says until when it's paid and offers Record payment; one paid by card does neither (CASH-PLANS)", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () =>
        HttpResponse.json([
          { ...SUBS[0], studioId: "c1", studioName: "Cash Studio", billedBy: "Cash", currentPeriodEnd: "2031-03-12T09:30:00Z" },
          { ...SUBS[0], studioId: "k1", studioName: "Card Studio", billedBy: "Pok", currentPeriodEnd: "2031-03-14T09:30:00Z" },
          { ...SUBS[0], studioId: "f1", studioName: "Free Studio", billedBy: null, planName: "Free" },
        ]),
      ),
    );
    renderPage();
    expect(await screen.findByText(/Paid until: 12 Mar 2031/)).toBeInTheDocument();
    expect(screen.getByText(/Renews: 14 Mar 2031/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Record payment for Cash Studio" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Activate subscription for Free Studio" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /(activate subscription|record payment) for card studio/i })).not.toBeInTheDocument();
  });

  // ── Activate button hierarchy ────────────────────────────────────────────────

  it("Activate button for a Cancelled subscription is an outline button, not filled", async () => {
    renderPage();
    await screen.findByText("Cancelled Studio");
    const activateBtn = screen.getByRole("button", { name: /activate subscription for cancelled studio/i });
    expect(activateBtn.className).toMatch(/border/);
    expect(activateBtn.className).not.toMatch(/bg-primary/);
  });

  // ── Pagination ───────────────────────────────────────────────────────────────

  it("does not show pagination controls when results fit on one page", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    expect(screen.queryByText(/page \d+ of \d+/i)).not.toBeInTheDocument();
  });

  it("shows pagination controls when results exceed page size, and Next advances the page", async () => {
    const user = userEvent.setup();
    const many: PlatformSubscriptionResponse[] = Array.from({ length: 15 }, (_, i) => ({
      ...SUBS[0],
      studioId:   `m${i + 1}`,
      studioName: `Sub Studio ${String(i + 1).padStart(2, "0")}`,
      studioSlug: `sub-studio-${String(i + 1).padStart(2, "0")}`,
      subscriptionId: `sub-m${i + 1}`,
    }));
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json(many)),
    );
    renderPage();
    await screen.findByText("Sub Studio 01");
    expect(screen.getByText("Page 1 of 2")).toBeInTheDocument();
    expect(screen.queryByText("Sub Studio 11")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /previous/i })).toBeDisabled();

    await user.click(screen.getByRole("button", { name: /^next$/i }));

    expect(await screen.findByText("Sub Studio 11")).toBeInTheDocument();
    expect(screen.queryByText("Sub Studio 01")).not.toBeInTheDocument();
    expect(screen.getByText("Page 2 of 2")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^next$/i })).toBeDisabled();
  });

  it("reads ?status=Active from the URL and pre-filters to only Active subscriptions on load", async () => {
    renderPage(["/platform/subscriptions?status=Active"]);
    await screen.findByText("Active Studio");
    expect(screen.queryByText("Trialing Studio")).not.toBeInTheDocument();
    expect(screen.queryByText("Cancelled Studio")).not.toBeInTheDocument();
  });

  it("reads ?status=Trialing from the URL and pre-filters to only Trialing subscriptions on load", async () => {
    renderPage(["/platform/subscriptions?status=Trialing"]);
    await screen.findByText("Trialing Studio");
    expect(screen.queryByText("Active Studio")).not.toBeInTheDocument();
    expect(screen.queryByText("Cancelled Studio")).not.toBeInTheDocument();
  });

  it("each row's View link points to that studio's detail page", async () => {
    renderPage();
    await screen.findByText("Active Studio");
    const viewButton = screen.getByRole("button", { name: /view active studio studio details/i });
    expect(viewButton.closest("a")).toHaveAttribute("href", "/platform/studios/s1");
  });

  describe("URL-held state (D08)", () => {
    const many: PlatformSubscriptionResponse[] = Array.from({ length: 15 }, (_, i) => ({
      ...SUBS[0],
      studioId:   `m${i + 1}`,
      studioName: `Sub Studio ${String(i + 1).padStart(2, "0")}`,
      studioSlug: `sub-studio-${String(i + 1).padStart(2, "0")}`,
      subscriptionId: `sub-m${i + 1}`,
    }));

    it("restores sort and page from a shared URL", async () => {
      server.use(http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json(many)));
      renderPage(["/platform/subscriptions?sort=name&page=2"]);
      expect(await screen.findByText("Page 2 of 2")).toBeInTheDocument();
      expect(screen.getByText("Sub Studio 11")).toBeInTheDocument();
      expect(screen.getByLabelText("Sort subscriptions")).toHaveValue("name");
    });

    it("writes sort to the URL and returns to page 1, but never the search text", async () => {
      server.use(http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json(many)));
      const user = userEvent.setup();
      renderPage(["/platform/subscriptions?page=2"]);
      await screen.findByText("Page 2 of 2");

      await user.selectOptions(screen.getByLabelText("Sort subscriptions"), "name");
      await waitFor(() => expect(screen.getByTestId("location")).toHaveTextContent("sort=name"));
      expect(screen.getByTestId("location")).not.toHaveTextContent("page=");

      await user.type(screen.getByPlaceholderText(/search by studio name or slug/i), "Jane Doe");
      expect(screen.getByTestId("location")).not.toHaveTextContent(/Jane|Doe/);
    });
  });
});

/** D03: the admin cancellation quote the review reads before it lets anyone confirm. */
function quoteFor(fields: Record<string, unknown>) {
  return http.get("http://localhost/api/v1/platform/studios/:studioId/subscription/cancel-quote", () =>
    HttpResponse.json({
      status: "Active", planName: "Pro", billingInterval: "Monthly", billedThroughStripe: false,
      refundApplies: false, currency: "eur", formulaRefund: 0, fullRefund: 0, monthsUsed: null,
      amountPaid: null, invoiceId: null, ...fields,
    }),
  );
}

describe("D04: dunning exclusion's receipt and reason", () => {
  const OVERDUE = { ...SUBS[1], studioId: "pd1", studioName: "Overdue Studio", status: "PastDue", dunningExcludedManually: false };

  it("excluding a studio from dunning leaves a receipt that says access is unchanged", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json([OVERDUE])),
      http.post("http://localhost/api/v1/platform/studios/pd1/subscription/dunning-exclusion", () => new HttpResponse(null, { status: 204 })),
    );
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole("button", { name: /exclude from dunning: overdue studio/i }));
    const receipt = (await screen.findByText(/overdue studio is excluded from dunning reminders\. its access is unchanged\./i)).closest("[role='status']") as HTMLElement;
    expect(within(receipt).getByRole("link", { name: /view in the audit log/i }))
      .toHaveAttribute("href", "/platform/audit-log?studioId=pd1&action=Subscription.DunningExclusionChanged");
  });

  it("a failed exclusion shows the server's reason", async () => {
    const { toast } = await import("sonner");
    const error = vi.spyOn(toast, "error");
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json([OVERDUE])),
      http.post("http://localhost/api/v1/platform/studios/pd1/subscription/dunning-exclusion", () =>
        HttpResponse.json({ message: "Only a past-due studio can be excluded." }, { status: 422 })),
    );
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole("button", { name: /exclude from dunning: overdue studio/i }));
    await waitFor(() => expect(error).toHaveBeenCalledWith("Only a past-due studio can be excluded."));
    error.mockRestore();
  });
  // ── W1 S3: POK-billed studios ──────────────────────────────────────────────────────────────────────────────────

  const POK_ROW: PlatformSubscriptionResponse = {
    ...SUBS[0], studioId: "pok1", studioName: "Card Studio", status: "PastDue",
    billedBy: "Pok", pokSubscriptionPrefix: "poksub-l…", pokState: "past_due",
  };

  it("shows who bills the plan, the POK id prefix and state, and a link to cancellations from POK", async () => {
    server.use(http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json([POK_ROW])));
    renderPage();

    const line = await screen.findByTestId("billed-by");
    expect(line).toHaveTextContent("Billed by: POK (card) · POK poksub-l… · payment failed, POK retrying");
    expect(screen.getByRole("link", { name: /cancellations from POK/i })).toHaveAttribute(
      "href", "/platform/audit-log?action=Subscription.CancellationScheduledOnPok&studioId=pok1");
  });

  it("a POK-billed studio is not offered Cancel Subscription: it's cancelled in POK's dashboard", async () => {
    server.use(http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json([POK_ROW])));
    renderPage();

    await screen.findByText("Card Studio");
    expect(screen.queryByRole("button", { name: /cancel subscription for card studio/i })).not.toBeInTheDocument();
    expect(screen.getByText(/to cancel, use POK's dashboard/i)).toBeInTheDocument();
  });

  it("Re-sync with POK calls the endpoint and reports what changed", async () => {
    let called = false;
    server.use(
      http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json([POK_ROW])),
      http.post("http://localhost/api/v1/platform/subscriptions/pok1/pok-sync", () => {
        called = true;
        return HttpResponse.json({ outcome: "Recovered", pokStatus: "active", pokSubscriptionPrefix: "poksub-l…", subscriptionStatus: "Active" });
      }),
    );
    renderPage();

    await userEvent.click(await screen.findByRole("button", { name: /re-sync card studio with POK/i }));

    expect(await screen.findByText(/re-synced card studio with POK: the payment was recovered; active again/i)).toBeInTheDocument();
    expect(called).toBe(true);
  });

  it("a studio paid in cash shows its billing line and no POK actions", async () => {
    server.use(http.get("http://localhost/api/v1/platform/subscriptions", () =>
      HttpResponse.json([{ ...SUBS[0], billedBy: "Cash", pokSubscriptionPrefix: null, pokState: null }])));
    renderPage();

    expect(await screen.findByTestId("billed-by")).toHaveTextContent("Billed by: Cash");
    expect(screen.queryByRole("button", { name: /re-sync/i })).not.toBeInTheDocument();
  });
});

describe("CASH-PLANS: a cash or bank transfer plan with no payment for the next month", () => {
  const DAY = 86_400_000;
  const CASH: PlatformSubscriptionResponse = {
    ...SUBS[0], studioId: "cash1", studioName: "Ink Lab", studioSlug: "ink-lab", planName: "Solo", planId: "plan-1", billedBy: "Cash",
    trialExpiresAt: null, currentPeriodEnd: "2027-01-19T12:00:00Z",
    cashUnpaidSince: "2027-01-19T12:00:00Z", cashMovesToFreeOn: "2027-01-27T12:00:00Z",
  };
  const EXCLUDED: PlatformSubscriptionResponse = {
    ...CASH, studioId: "cash2", studioName: "Black Rose", studioSlug: "black-rose", dunningExcludedManually: true, cashMovesToFreeOn: null,
  };
  const show = (...rows: PlatformSubscriptionResponse[]) =>
    server.use(http.get("http://localhost/api/v1/platform/subscriptions", () => HttpResponse.json(rows)));

  it("says since when and until when, with Record payment beside it, in place of 'Paid until'", async () => {
    show(CASH);
    renderPage();
    expect(await screen.findByTestId("unpaid-cash")).toHaveTextContent("Unpaid since 19 Jan 2027 · Free on 27 Jan 2027");
    expect(screen.queryByText(/paid until/i)).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Record payment for Ink Lab" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Exclude From Dunning: Ink Lab" }))
      .toHaveAccessibleDescription("Exclude From Dunning: no emails, and it stays on Solo.");
  });

  it("an excluded one says so, and what turning the reminders on again does", async () => {
    show(EXCLUDED);
    renderPage();
    expect(await screen.findByTestId("unpaid-cash")).toHaveTextContent("Unpaid since 19 Jan 2027 · excluded");
    expect(screen.getByRole("button", { name: "Re-enable Reminders: Black Rose" }))
      .toHaveAccessibleDescription("Re-enable Reminders: a new email, and seven days to pay.");
  });

  it("the Unpaid chip shows only those, and only while there are any", async () => {
    show(...SUBS, CASH, EXCLUDED);
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole("button", { name: "Unpaid (2)" }));
    expect(screen.getAllByTestId("unpaid-cash")).toHaveLength(2);
    expect(screen.queryByText("Active Studio")).not.toBeInTheDocument();
    // Their status is still Active: nothing is blocked while the month is unpaid.
    expect(screen.getByRole("button", { name: "Active (3)" })).toBeInTheDocument();
    cleanup();
    show(...SUBS);
    renderPage();
    await screen.findByText("Active Studio");
    expect(screen.queryByRole("button", { name: /^Unpaid/ })).not.toBeInTheDocument();
  });

  it("'Days overdue' puts the longest unpaid first", async () => {
    show(
      { ...CASH, studioId: "u3", studioName: "Three days", cashUnpaidSince: new Date(Date.now() - 3 * DAY - 3_600_000).toISOString() },
      { ...SUBS[0], studioId: "ok", studioName: "Paid" },
      { ...CASH, studioId: "u6", studioName: "Six days", cashUnpaidSince: new Date(Date.now() - 6 * DAY - 3_600_000).toISOString() },
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Three days");
    await user.selectOptions(screen.getByLabelText("Sort subscriptions"), "daysOverdue");
    expect(screen.getAllByText(/^(Three days|Six days|Paid)$/).map((el) => el.textContent)).toEqual(["Six days", "Three days", "Paid"]);
  });

  it("the receipts say what the exclusion does to such a plan", async () => {
    server.use(http.post("http://localhost/api/v1/platform/studios/:studioId/subscription/dunning-exclusion", () => new HttpResponse(null, { status: 204 })));
    show(CASH);
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole("button", { name: "Exclude From Dunning: Ink Lab" }));
    expect(await screen.findByText("Ink Lab is excluded: no emails, and it stays on Solo.")).toBeInTheDocument();
    cleanup();
    show(EXCLUDED);
    renderPage();
    await user.click(await screen.findByRole("button", { name: "Re-enable Reminders: Black Rose" }));
    expect(await screen.findByText("Reminders are on again for Black Rose. It gets a new email and seven days to pay.")).toBeInTheDocument();
  });
});
