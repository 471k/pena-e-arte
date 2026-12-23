import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { billingApi } from "@/features/billing/billingApi";
import { AdminStudioListPage } from "@/features/platform/components/AdminStudioListPage";
import type { StudioResponse } from "@/features/studios/studiosApi";
import type { AdminStudioListItem, AdminStudioListResponse, PlatformSubscriptionResponse } from "@/features/platform/platform.types";
import type { PlanResponse } from "@/features/billing/billing.types";
import { toast } from "sonner";
import { handOverSearch, resetSearchHandoff, type SearchHandoffState } from "@/features/search/quickSearchHandoff";

// ── Seed data ──────────────────────────────────────────────────────────────────

const STUDIO_ACTIVE: StudioResponse = {
  id:                   "s1",
  name:                 "Ink Soul",
  slug:                 "ink-soul",
  city:                 "Porto",
  latitude:             41.1,
  longitude:            -8.6,
  showPlatformBranding: true,
  allowBrandingRemoval: false, allowApiAccess: false,
  trialExpiresAt:       new Date(Date.now() + 14 * 86_400_000).toISOString(),
  createdAt:            "2024-01-01T00:00:00Z",
  isActive:             true,
  slugLockedAt:         null,
  phoneNumber:          null,
  instagramHandle:      null,
  nipt:                 null,
  isSolo:               false,
  isPublished:          true,
  timezone:             "Europe/Tirane",
  addressLine1:         null,
  addressLine2:         null,
  postalCode:           null,
  countryCode: "AL",
  currency: "EUR",
  currencyLocked: false,
};

const STUDIO_SUSPENDED: StudioResponse = {
  ...STUDIO_ACTIVE,
  id:      "s2",
  name:    "Suspended Studio",
  slug:    "suspended-studio",
  isActive: false,
};

// Active studio with Trialing subscription — used to verify "In Trial" badge
const STUDIO_TRIALING: StudioResponse = {
  ...STUDIO_ACTIVE,
  id:   "s3",
  name: "Trialing Studio",
  slug: "trialing-studio",
};

const SUB_ACTIVE: PlatformSubscriptionResponse = {
  studioId:        "s1",
  studioName:      "Ink Soul",
  studioSlug:      "ink-soul",
  subscriptionId:  "sub-1",
  status:          "Active",
  planName:        "Pro",
  trialExpiresAt:  new Date(Date.now() + 30 * 86_400_000).toISOString(),
  currentPeriodEnd: new Date(Date.now() + 30 * 86_400_000).toISOString(),
  isSuspended:     false,
  cancelAtPeriodEnd: false,
};

const SUB_TRIALING: PlatformSubscriptionResponse = {
  ...SUB_ACTIVE,
  studioId:        "s3",
  studioName:      "Trialing Studio",
  studioSlug:      "trialing-studio",
  subscriptionId:  "sub-2",
  status:          "Trialing",
  planName:        null,
};

const PLANS: PlanResponse[] = [
  {
    id:                    "plan-1",
    name:                  "Starter",
    yearlyDiscountPercent: 17,
    currency:              "EUR",
    yearlySavingAmount:    null,
    yearlyMonthsFree:      null,
    allowBrandingRemoval:  false,
    subscriberCount:       0,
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

function makeManyStudios(count: number): {
  studios: StudioResponse[];
  subs:    PlatformSubscriptionResponse[];
} {
  const studios: StudioResponse[] = [];
  const subs:    PlatformSubscriptionResponse[] = [];
  for (let i = 1; i <= count; i++) {
    const id   = `m${i}`;
    const name = `Studio ${String(i).padStart(2, "0")}`;
    const slug = `studio-${String(i).padStart(2, "0")}`;
    studios.push({ ...STUDIO_ACTIVE, id, name, slug });
    subs.push({
      ...SUB_ACTIVE,
      studioId:       id,
      studioName:     name,
      studioSlug:     slug,
      subscriptionId: `sub-${id}`,
    });
  }
  return { studios, subs };
}

// ── Fake list endpoint ─────────────────────────────────────────────────────────
// Since D08 went server-paged the page reads POST /api/v1/platform/studios/search only (parameters in the body). This stands in for the server
// with the same rules (GetAdminStudioListHandler, proven against MySQL in PlatformStudioEndpointTests): merge,
// effective status, search on name/slug, status and plan filters, the at-risk-first order, focus, paging, clamp.
// The fixtures stay in the shapes the two old endpoints returned, so each test still reads as it did.

const DEFAULT_STUDIOS = [STUDIO_ACTIVE, STUDIO_SUSPENDED, STUDIO_TRIALING];
const DEFAULT_SUBS = [SUB_ACTIVE, SUB_TRIALING];
const RANK: Record<string, number> = {
  Suspended: 0, PastDue: 1, GracePeriod: 2, Trialing: 3, Active: 4, NoSubscription: 5, Cancelled: 6,
};

function toRow(st: StudioResponse, sub: PlatformSubscriptionResponse | undefined): AdminStudioListItem {
  return {
    id: st.id, name: st.name, slug: st.slug, city: st.city, createdAt: st.createdAt,
    trialExpiresAt: st.trialExpiresAt, isActive: st.isActive,
    subscriptionStatus:         sub?.status ?? "NoSubscription",
    planName:                   sub?.planName ?? null,
    subscriptionTrialExpiresAt: sub?.trialExpiresAt ?? null,
    currentPeriodEnd:           sub ? sub.currentPeriodEnd : null,
    cancelAtPeriodEnd:          sub?.cancelAtPeriodEnd ?? false,
    billedBy:                   sub?.billedBy ?? null,
    planId:                     sub?.planId ?? null,
  };
}

/**
 * Every request the fake list endpoint received, newest last (reset per test). The JSON body's fields are copied
 * onto the URL's searchParams so a test can read them; the real request's URL carries none of them.
 */
let listRequests: URL[] = [];
afterEach(() => { listRequests = []; });

function fakeList(studios: StudioResponse[], subs: PlatformSubscriptionResponse[]) {
  return http.post("http://localhost/api/v1/platform/studios/search", fakeListResolver(studios, subs));
}

function fakeListResolver(studios: StudioResponse[], subs: PlatformSubscriptionResponse[]) {
  return async ({ request }: { request: Request }) => {
    const url = new URL(request.url);
    // The search text must never be in the URL: the page sends it in the body.
    expect(url.search).toBe("");
    const sent = (await request.json()) as Record<string, string | number>;
    for (const [k, v] of Object.entries(sent)) url.searchParams.set(k, String(v));
    listRequests.push(url);
    const q = url.searchParams;
    const rows = studios.map((st) => toRow(st, subs.find((x) => x.studioId === st.id)));
    const eff = (r: AdminStudioListItem) => (!r.isActive ? "Suspended" : r.subscriptionStatus);
    const search = (q.get("search") ?? "").toLowerCase();
    const status = q.get("status");
    const plan = q.get("plan");
    const filtered = rows
      .filter((r) => !search || r.name.toLowerCase().includes(search) || r.slug.toLowerCase().includes(search))
      .filter((r) => !status || eff(r) === status)
      .filter((r) => !plan || (plan === "none" ? r.planName == null : r.planName === plan))
      .sort((a, b) => ((RANK[eff(a)] ?? 9) - (RANK[eff(b)] ?? 9)) || a.name.localeCompare(b.name));
    const pageSize = Number(q.get("pageSize") ?? "10");
    const lastPage = Math.max(1, Math.ceil(filtered.length / pageSize));
    const focusIndex = filtered.findIndex((r) => r.id === q.get("focus"));
    const requested = q.has("page") ? Number(q.get("page")) : focusIndex >= 0 ? Math.floor(focusIndex / pageSize) + 1 : 1;
    const page = Math.min(requested, lastPage);
    const body: AdminStudioListResponse = {
      items: filtered.slice((page - 1) * pageSize, page * pageSize),
      totalCount: filtered.length, unfilteredCount: rows.length, page, pageSize,
    };
    return HttpResponse.json(body);
  };
}

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  // RUN17: the studio's saved business details for the tax invoice, shown for a paid cash activation.
  http.get("http://localhost/api/v1/platform/studios/:studioId/billing-details", () => HttpResponse.json({ isComplete: true, billingName: "Ink Test", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: null, prefill: null })),
  fakeList(DEFAULT_STUDIOS, DEFAULT_SUBS),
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
      [studiosApi.reducerPath]:     studiosApi.reducer,
      [billingApi.reducerPath]:     billingApi.reducer,
    },
    middleware: (gd) =>
      gd().concat(platformApi.middleware, studiosApi.middleware, billingApi.middleware),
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

function DetailProbe() {
  const location = useLocation();
  const listSearch = (location.state as { listSearch?: string } | null)?.listSearch ?? "";
  return <output data-testid="detail">{`${location.pathname}|${listSearch}`}</output>;
}

function renderPage(search = "", state: SearchHandoffState | null = null) {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[{ pathname: "/platform/studios", search, state }]}>
        <Routes>
          <Route path="/platform/studios" element={<><AdminStudioListPage /><LocationProbe /></>} />
          <Route path="/platform/studios/:studioId" element={<DetailProbe />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("AdminStudioListPage", () => {

  it("shows skeleton cards while loading, not a spinner", () => {
    renderPage();
    expect(document.querySelectorAll(".animate-pulse").length).toBeGreaterThan(0);
    expect(screen.queryByText("Loading…")).not.toBeInTheDocument();
  });

  it("renders the Studios header", async () => {
    renderPage();
    expect(await screen.findByText("Studios")).toBeInTheDocument();
  });

  it("renders all studio names", async () => {
    renderPage();
    expect(await screen.findByText("Ink Soul")).toBeInTheDocument();
    expect(screen.getByText("Suspended Studio")).toBeInTheDocument();
    expect(screen.getByText("Trialing Studio")).toBeInTheDocument();
  });

  it("shows studio count in the header", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    expect(screen.getByText("3 studios")).toBeInTheDocument();
  });

  it("shows Active status badge", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    // "Active" also appears as a <option> in the status filter dropdown, and as a
    // group divider pill (Fix #4) in addition to the row badge — at least one <span> shows it.
    expect(screen.getAllByText("Active", { selector: "span" }).length).toBeGreaterThan(0);
  });

  it("shows Suspended status badge for suspended studio", async () => {
    renderPage();
    await screen.findByText("Suspended Studio");
    // "Suspended" also appears as a <option> in the status filter dropdown, and as a
    // group divider pill (Fix #4) in addition to the row badge — at least one <span> shows it.
    expect(screen.getAllByText("Suspended", { selector: "span" }).length).toBeGreaterThan(0);
  });

  it("renders search input", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    expect(screen.getByPlaceholderText(/search by name or slug/i)).toBeInTheDocument();
  });

  it("filters studios by search term", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    await user.type(screen.getByPlaceholderText(/search by name or slug/i), "ink");

    // Server-side search (D08): the result arrives after the debounce and the request.
    await waitFor(() => expect(screen.queryByText("Suspended Studio")).not.toBeInTheDocument());
    expect(screen.getByText("Ink Soul")).toBeInTheDocument();
  });

  it("shows 'No studios match your filters' when search has no results", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    await user.type(screen.getByPlaceholderText(/search by name or slug/i), "zzznomatch");

    expect(await screen.findByText(/no studios match your filters/i)).toBeInTheDocument();
  });

  it("shows Suspend button for active studios", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    // Multiple active studios (s1 and s3) both have a Suspend button
    const suspendBtns = screen.getAllByRole("button", { name: /^suspend$/i });
    expect(suspendBtns.length).toBeGreaterThan(0);
  });

  it("shows Reactivate button for suspended studios", async () => {
    renderPage();
    await screen.findByText("Suspended Studio");
    expect(screen.getByRole("button", { name: /reactivate/i })).toBeInTheDocument();
  });

  it("clicking Suspend shows a confirmation prompt", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    // Multiple active studios have Suspend buttons — click the first one
    const suspendBtns = screen.getAllByRole("button", { name: /^suspend$/i });
    await user.click(suspendBtns[0]);

    expect(screen.getByText(/suspend\?/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /yes/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /no/i })).toBeInTheDocument();
  });

  it("cancelling Suspend hides the confirmation", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    const suspendBtns = screen.getAllByRole("button", { name: /^suspend$/i });
    await user.click(suspendBtns[0]);
    await user.click(screen.getByRole("button", { name: /no/i }));

    expect(screen.queryByText(/suspend\?/i)).not.toBeInTheDocument();
  });

  it("confirming Suspend calls PATCH studios/:id/suspend", async () => {
    const suspendSpy = vi.fn();
    // After sort (Suspended→Trialing→Active), s3 (Trialing) is the first row with a Suspend button.
    server.use(
      http.patch("http://localhost/api/v1/studios/s3/suspend", () => {
        suspendSpy();
        return new HttpResponse(null, { status: 204 });
      }),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    // After sort: s2 (Suspended → Reactivate), s3 (Trialing → Suspend), s1 (Active → Suspend)
    const suspendBtns = screen.getAllByRole("button", { name: /^suspend$/i });
    await user.click(suspendBtns[0]);
    await user.click(screen.getByRole("button", { name: /yes/i }));

    await waitFor(() => expect(suspendSpy).toHaveBeenCalledOnce());
  });

  it("confirming Reactivate calls PATCH studios/:id/unsuspend", async () => {
    const unsuspendSpy = vi.fn();
    server.use(
      http.patch("http://localhost/api/v1/studios/s2/unsuspend", () => {
        unsuspendSpy();
        return new HttpResponse(null, { status: 204 });
      }),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Suspended Studio");

    await user.click(screen.getByRole("button", { name: /reactivate/i }));
    await user.click(screen.getByRole("button", { name: /yes/i }));

    await waitFor(() => expect(unsuspendSpy).toHaveBeenCalledOnce());
  });

  it("shows Extend trial button for non-active studios", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    // Only the Trialing studio: Suspended Studio has no subscription row, and NoSubscription is refused (24 Nov)
    const extendBtns = screen.getAllByRole("button", { name: /extend trial|grant extension/i });
    expect(extendBtns.length).toBeGreaterThan(0);
  });

  it("shows extend trial form when clicking Extend trial", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    const extendBtns = screen.getAllByRole("button", { name: /extend trial|grant extension/i });
    await user.click(extendBtns[0]);

    // D03: the shared consequence review, with what happens and what can't be undone.
    const review = screen.getByRole("region", { name: /extend trial|grant trial extension/i });
    expect(within(review).getByText(/what happens/i)).toBeInTheDocument();
    expect(within(review).getByText(/can't be undone/i)).toBeInTheDocument();
    expect(within(review).getByText(/a trial can't be shortened from here/i)).toBeInTheDocument();
  });

  it("calls PATCH subscriptions/:id/trial when confirming trial extension", async () => {
    const extendSpy = vi.fn();
    server.use(
      // s3 (Trialing). Until 24 Nov this targeted s2, which has no subscription row: the test exercised an
      // extension that reported success and granted nothing, which ExtendTrialHandler now refuses.
      http.patch("http://localhost/api/v1/platform/subscriptions/s3/trial", async ({ request }) => {
        const body = await request.json();
        extendSpy(body);
        return new HttpResponse(null, { status: 204 });
      }),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Trialing Studio");

    // The only studio still offered Extend trial is the Trialing one.
    await user.click(screen.getByRole("button", { name: /extend trial|grant extension/i }));

    const review = screen.getByRole("region", { name: /extend trial|grant trial extension/i });
    await user.click(within(review).getByRole("button", { name: /^extend trial$/i }));

    await waitFor(() => expect(extendSpy).toHaveBeenCalledWith({ additionalDays: 7 }));
  });

  it("shows error state when the list fails, and Retry loads it", async () => {
    let calls = 0;
    const ok = fakeListResolver(DEFAULT_STUDIOS, DEFAULT_SUBS);
    server.use(
      http.post("http://localhost/api/v1/platform/studios/search", (info) => {
        calls += 1;
        return calls === 1 ? HttpResponse.json({ message: "Server error" }, { status: 500 }) : ok(info);
      }),
    );
    const user = userEvent.setup();
    renderPage();
    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(/failed to load studios/i);
    expect(screen.queryByText("Ink Soul")).not.toBeInTheDocument();
    await user.click(within(alert).getByRole("button", { name: /retry/i }));
    expect(await screen.findByText("Ink Soul")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("shows 'In Trial' badge instead of 'Trialing'", async () => {
    renderPage();
    await screen.findByText("Trialing Studio");
    // STUDIO_TRIALING is active + Trialing subscription → badge shows "In Trial"
    const badges = screen.getAllByText("In Trial", { selector: "span" });
    expect(badges.length).toBeGreaterThan(0);
  });

  it("does not render 'No plan' in studio meta lines for studios in trial", async () => {
    renderPage();
    await screen.findByText("Trialing Studio");
    // The meta line (p element) should show "In Trial" not "No plan"
    // The plan filter dropdown option "No plan" is excluded by the p selector
    expect(screen.queryByText(/no plan/i, { selector: "p" })).not.toBeInTheDocument();
  });

  it("View button links to studio detail page", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    // After sort: s2 (Suspended) is first row; its View link points to /platform/studios/s2
    const viewLinks = screen.getAllByRole("link", { name: /view/i });
    expect(viewLinks[0]).toHaveAttribute("href", `/platform/studios/s2`);
  });

  it("Cancel Subscription button appears last in the button group for Active studios", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    const cancelBtns = screen.getAllByRole("button", { name: /cancel subscription/i });
    expect(cancelBtns.length).toBeGreaterThan(0);
    // Verify Suspend appears in the DOM before Cancel (button ordering)
    const allButtons = screen.getAllByRole("button");
    const suspendIdx = allButtons.findIndex((b) => /^suspend$/i.test(b.textContent?.trim() ?? ""));
    const cancelIdx  = allButtons.findIndex((b) => /cancel subscription/i.test(b.textContent ?? ""));
    expect(suspendIdx).toBeLessThan(cancelIdx);
  });

  it("clicking Cancel Subscription shows the consequence, and confirming sends back what was shown", async () => {
    let cancelledStudioId: string | null = null;
    let body: unknown = null;
    server.use(
      http.get("http://localhost/api/v1/platform/studios/:studioId/subscription/cancel-quote", () =>
        HttpResponse.json({
          status: "Active", planName: "Pro", billingInterval: "Monthly", billedThroughStripe: false,
          refundApplies: false, currency: "eur", formulaRefund: 0, fullRefund: 0, monthsUsed: null,
          amountPaid: null, invoiceId: null,
        }),
      ),
      http.patch("http://localhost/api/v1/platform/subscriptions/:studioId/cancel", async ({ params, request }) => {
        cancelledStudioId = params.studioId as string;
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");
    // Rows are sorted by risk priority, not array order — scope to Ink Soul's own row
    // (s1) via its stable data-studio-id attribute rather than assuming array/render order.
    const row = document.querySelector<HTMLElement>('[data-studio-id="s1"]')!;

    await user.click(within(row).getByRole("button", { name: /cancel subscription/i }));
    const review = within(row).getByRole("region", { name: /^cancel subscription$/i });
    expect(await within(review).findByText(/cancelled immediately, not at the end of the period/i)).toBeInTheDocument();
    expect(within(review).getByText(/no refund: only a card plan paid through pok has one/i)).toBeInTheDocument();
    // The list row offers the same review as the detail page; with nothing to refund, no refund rule is offered.
    expect(within(review).queryByRole("radio")).not.toBeInTheDocument();

    await user.click(within(review).getByRole("button", { name: /^cancel subscription$/i }));
    await waitFor(() => expect(cancelledStudioId).toBe("s1"));
    expect(body).toEqual({
      override: null, reason: null, confirmedStatus: "Active", confirmedInvoiceId: null, confirmedRefundAmount: 0,
    });
  });

  it("shows 'No studios registered yet' when there are genuinely zero studios (not just filtered out)", async () => {
    server.use(
      fakeList([], []),
    );
    renderPage();
    expect(await screen.findByText(/no studios registered yet/i)).toBeInTheDocument();
  });

  it("extend trial form: entering an out-of-range day count does not call the mutation", async () => {
    let extendCalled = false;
    server.use(
      http.patch("http://localhost/api/v1/platform/subscriptions/:studioId/trial", () => {
        extendCalled = true;
        return HttpResponse.json({});
      }),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    const extendBtns = screen.getAllByRole("button", { name: /extend trial|grant extension/i });
    await user.click(extendBtns[0]);
    const dayInput = screen.getByRole("spinbutton");
    await user.clear(dayInput);
    await user.type(dayInput, "0");
    const review = screen.getByRole("region", { name: /extend trial|grant trial extension/i });
    expect(within(review).getByRole("button", { name: /^extend trial$/i })).toBeDisabled();
    expect(within(review).getByText(/enter between 1 and 90 days/i)).toBeInTheDocument();

    expect(extendCalled).toBe(false);
  });

  it("activate form: Activate button is disabled until a plan is selected", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Suspended Studio");

    const activateBtns = screen.getAllByRole("button", { name: /activate subscription for/i });
    await user.click(activateBtns[0]);

    const confirmActivateBtn = screen.getByRole("button", { name: /^activate subscription$/i });
    expect(confirmActivateBtn).toBeDisabled();

    const planSelect = screen.getByLabelText(/^plan$/i);
    await user.selectOptions(planSelect, "plan-1");
    expect(confirmActivateBtn).not.toBeDisabled();
  });

  it("a plan paid in cash says until when it's paid and offers Record payment; one paid by card does neither (CASH-PLANS)", async () => {
    server.use(
      fakeList(
        [{ ...STUDIO_ACTIVE, id: "c1", name: "Cash Studio", slug: "cash-studio" }, { ...STUDIO_ACTIVE, id: "k1", name: "Card Studio", slug: "card-studio" }],
        [
          { ...SUB_ACTIVE, studioId: "c1", billedBy: "Cash", planName: "Starter", planId: "plan-1", currentPeriodEnd: "2031-03-12T09:30:00Z" },
          { ...SUB_ACTIVE, studioId: "k1", billedBy: "Pok", currentPeriodEnd: "2031-03-14T09:30:00Z" },
        ],
      ),
    );
    const user = userEvent.setup();
    renderPage();
    expect(await screen.findByText(/Paid until: 12 Mar 2031/)).toBeInTheDocument();
    expect(screen.getByText(/Renews: 14 Mar 2031/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /(activate subscription|record payment) for card studio/i })).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Record payment for Cash Studio" }));
    const review = screen.getByRole("region", { name: "Record payment (cash or bank transfer)" });
    expect(within(review).getByLabelText("Plan")).toHaveValue("plan-1");
    expect(within(review).getByText(/one month after 12 Mar 2031/)).toBeInTheDocument();
  });

  it("plan filter shows available plans in dropdown", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    const planSelect = screen.getByDisplayValue("All plans");
    expect(planSelect).toBeInTheDocument();
    // Plans are from MSW seed: "Starter"
    expect(screen.getByRole("option", { name: "Starter" })).toBeInTheDocument();
  });

  // ── Fix #1: z-index / header ──────────────────────────────────────────────────

  it("page header has z-10 class, below the global nav's z-20, to prevent it painting over the nav on scroll", () => {
    renderPage();
    const header = document.querySelector("header");
    expect(header?.className).toMatch(/z-10/);
  });

  // ── Fix #2: Plan display ──────────────────────────────────────────────────────

  it("shows 'No plan assigned' for Active studio with null planName", async () => {
    const STUDIO_NO_PLAN: StudioResponse = {
      ...STUDIO_ACTIVE,
      id:   "s-noplan",
      name: "No Plan Studio",
      slug: "no-plan-studio",
    };
    const SUB_NO_PLAN: PlatformSubscriptionResponse = {
      studioId:         "s-noplan",
      studioName:       "No Plan Studio",
      studioSlug:       "no-plan-studio",
      subscriptionId:   "sub-np",
      status:           "Active",
      planName:         null,
      trialExpiresAt:   "",
      currentPeriodEnd: new Date(Date.now() + 30 * 86_400_000).toISOString(),
      isSuspended:      false,
      cancelAtPeriodEnd: false,
    };
    server.use(
      fakeList([STUDIO_NO_PLAN], [SUB_NO_PLAN]),
    );
    renderPage();
    expect(await screen.findByText("No Plan Studio")).toBeInTheDocument();
    expect(screen.getByText(/no plan assigned/i)).toBeInTheDocument();
  });

  it("shows AlertTriangle icon for Active studio with null planName", async () => {
    const STUDIO_NO_PLAN: StudioResponse = {
      ...STUDIO_ACTIVE,
      id:   "s-noplan2",
      name: "No Plan Studio 2",
      slug: "no-plan-studio-2",
    };
    server.use(
      fakeList([STUDIO_NO_PLAN], [{
          studioId: "s-noplan2", studioName: "No Plan Studio 2",
          studioSlug: "no-plan-studio-2", subscriptionId: "sub-np2",
          status: "Active", planName: null, trialExpiresAt: "",
          currentPeriodEnd: new Date(Date.now() + 30 * 86_400_000).toISOString(),
          isSuspended: false,
          cancelAtPeriodEnd: false,
        }]),
    );
    renderPage();
    await screen.findByText("No Plan Studio 2");
    const warnEl = document.querySelector('[title*="no linked plan"]');
    expect(warnEl).not.toBeNull();
  });

  // ── Fix #3: aria-labels ───────────────────────────────────────────────────────

  it("status filter select has aria-label", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    expect(screen.getByRole("combobox", { name: /filter by status/i })).toBeInTheDocument();
  });

  it("plan filter select has aria-label", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    expect(screen.getByRole("combobox", { name: /filter by plan/i })).toBeInTheDocument();
  });

  // ── Fix #4: Group dividers ────────────────────────────────────────────────────

  it("shows status group divider headers when multiple status groups are present", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    // Seed has Suspended, Trialing, Active studios → 3 groups of 1 → each divider shows "1 studio"
    expect(screen.getAllByText("1 studio", { selector: "span" }).length).toBe(3);
  });

  it("does NOT show group divider when filtered to a single status", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");

    const statusSelect = screen.getByRole("combobox", { name: /filter by status/i });
    await user.selectOptions(statusSelect, "Suspended");

    expect(screen.queryByText(/1 studio/, { selector: "span.rounded-full" })).not.toBeInTheDocument();
  });

  // ── Fix #5: Copy slug ─────────────────────────────────────────────────────────

  it("slug is wrapped in a button with accessible copy label", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    expect(screen.getByRole("button", { name: /copy slug ink-soul/i })).toBeInTheDocument();
  });

  // ── Fix #6: Button hierarchy ──────────────────────────────────────────────────

  it("Activate button for a Cancelled studio is an outline button, not filled", async () => {
    server.use(
      fakeList([STUDIO_ACTIVE], [{
          ...SUB_ACTIVE,
          status: "Cancelled",
          isSuspended: false,
        }]),
    );
    renderPage();
    await screen.findByText("Ink Soul");
    const activateBtn = screen.getByRole("button", { name: /activate/i });
    expect(activateBtn.className).toMatch(/border/);
    expect(activateBtn.className).not.toMatch(/bg-primary/);
  });

  it("a studio with no subscription row is not offered Extend trial, and keeps Activate (24 Nov)", async () => {
    server.use(
      fakeList([STUDIO_ACTIVE], []),
    );
    renderPage();
    await screen.findByText("Ink Soul");
    // ExtendTrialHandler refuses NoSubscription: access reads only the subscription row, and cash activation creates it.
    expect(screen.queryByRole("button", { name: /extend trial|grant extension/i })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /activate/i })).toBeInTheDocument();
  });

  it("Reactivate button for a Suspended studio is a filled (default) button", async () => {
    renderPage();
    await screen.findByText("Suspended Studio");
    const reactivateBtn = screen.getByRole("button", { name: /reactivate/i });
    expect(reactivateBtn.className).toMatch(/bg-primary/);
  });

  // ── Fix #8: Grant Extension label ─────────────────────────────────────────────

  it("expired trial shows 'Grant Extension (+7 days)' label", async () => {
    server.use(
      fakeList([{
          ...STUDIO_ACTIVE,
          id:             "s-expired",
          name:           "Expired Trial Studio",
          slug:           "expired-trial",
          trialExpiresAt: new Date(Date.now() - 5 * 86_400_000).toISOString(),
        }], [{
          ...SUB_ACTIVE,
          studioId:       "s-expired",
          studioName:     "Expired Trial Studio",
          studioSlug:     "expired-trial",
          status:         "Trialing",
          trialExpiresAt: new Date(Date.now() - 5 * 86_400_000).toISOString(),
          isSuspended:    false,
        }]),
    );
    renderPage();
    await screen.findByText("Expired Trial Studio");
    expect(
      screen.getByRole("button", { name: /grant extension \(\+7 days\)/i })
    ).toBeInTheDocument();
  });

  // ── Pagination ─────────────────────────────────────────────────────────────────

  it("does not show pagination controls when results fit on one page", async () => {
    renderPage();
    await screen.findByText("Ink Soul");
    expect(screen.queryByText(/page \d+ of \d+/i)).not.toBeInTheDocument();
  });

  it("shows pagination controls and correct page count when results exceed page size", async () => {
    const { studios, subs } = makeManyStudios(15);
    server.use(
      fakeList(studios, subs),
    );
    renderPage();
    await screen.findByText("Studio 01");
    expect(screen.getByText("Page 1 of 2")).toBeInTheDocument();
    // Page size is 10 — item 11 should not be on the first page
    expect(screen.queryByText("Studio 11")).not.toBeInTheDocument();
  });

  it("Previous button is disabled on the first page", async () => {
    const { studios, subs } = makeManyStudios(15);
    server.use(
      fakeList(studios, subs),
    );
    renderPage();
    await screen.findByText("Studio 01");
    expect(screen.getByRole("button", { name: /previous/i })).toBeDisabled();
  });

  it("clicking Next advances to the next page and Next becomes disabled on the last page", async () => {
    const user = userEvent.setup();
    const { studios, subs } = makeManyStudios(15);
    server.use(
      fakeList(studios, subs),
    );
    renderPage();
    await screen.findByText("Studio 01");

    await user.click(screen.getByRole("button", { name: /^next$/i }));

    expect(await screen.findByText("Studio 11")).toBeInTheDocument();
    expect(screen.queryByText("Studio 01")).not.toBeInTheDocument();
    expect(screen.getByText("Page 2 of 2")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^next$/i })).toBeDisabled();
    expect(screen.getByRole("button", { name: /previous/i })).not.toBeDisabled();
  });

  it("changing the search term resets pagination back to page 1", async () => {
    const user = userEvent.setup();
    const { studios, subs } = makeManyStudios(15);
    server.use(
      fakeList(studios, subs),
    );
    renderPage();
    await screen.findByText("Studio 01");

    await user.click(screen.getByRole("button", { name: /^next$/i }));
    expect(await screen.findByText("Studio 11")).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/search by name or slug/i), "Studio 0");

    expect(await screen.findByText("Studio 01")).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByText(/page \d+ of \d+/i)).not.toBeInTheDocument());
    expect(screen.getByText("Studio 09")).toBeInTheDocument();
  });

  // ── D08: shareable list state ──────────────────────────────────────────────

  describe("URL-held state (D08)", () => {
    function useManyStudios(count: number) {
      const { studios, subs } = makeManyStudios(count);
      server.use(
        fakeList(studios, subs),
      );
    }

    it("restores the status filter from a shared URL", async () => {
      renderPage("?status=Suspended");
      expect(await screen.findByText("Suspended Studio")).toBeInTheDocument();
      expect(screen.queryByText("Ink Soul")).not.toBeInTheDocument();
      expect(screen.getByLabelText("Filter by status")).toHaveValue("Suspended");
    });

    it("restores the page from a shared URL", async () => {
      useManyStudios(15);
      renderPage("?page=2");
      expect(await screen.findByText("Page 2 of 2")).toBeInTheDocument();
      expect(screen.getByText("Studio 11")).toBeInTheDocument();
    });

    it("a focused studio opens on its page, highlighted", async () => {
      useManyStudios(15);
      renderPage("?focus=m12");
      expect(await screen.findByText("Page 2 of 2")).toBeInTheDocument();
      const row = document.querySelector<HTMLElement>('[data-studio-id="m12"]');
      expect(row).not.toBeNull();
      expect(row!.className).toContain("ring-2");
    });

    it("changing the status writes it to the URL and returns to page 1", async () => {
      useManyStudios(15);
      const user = userEvent.setup();
      renderPage("?page=2");
      await screen.findByText("Page 2 of 2");
      await user.selectOptions(screen.getByLabelText("Filter by status"), "Active");
      await waitFor(() => expect(screen.getByTestId("location")).toHaveTextContent("status=Active"));
      expect(screen.getByTestId("location")).not.toHaveTextContent("page=");
    });

    it("never writes the search text to the URL", async () => {
      const user = userEvent.setup();
      renderPage("?status=Active");
      await screen.findByText("Ink Soul");
      await user.type(screen.getByLabelText("Search studios by name or slug"), "Jane Doe");
      expect(screen.getByTestId("location")).toHaveTextContent("status=Active");
      expect(screen.getByTestId("location")).not.toHaveTextContent(/Jane|Doe/);
    });

    it("opening a studio keeps the list query, so its Back link returns to the same view", async () => {
      const user = userEvent.setup();
      renderPage("?status=Active");
      const row = (await screen.findByText("Ink Soul")).closest("[data-studio-id]") as HTMLElement;
      await user.click(within(row).getByRole("link", { name: /view/i }));
      expect(await screen.findByTestId("detail")).toHaveTextContent("/platform/studios/s1|?status=Active&focus=s1");
    });

    it("offers the at-risk and suspended views as shareable links", async () => {
      renderPage();
      await screen.findByText("Ink Soul");
      const views = screen.getByRole("navigation", { name: "Quick views" });
      expect(within(views).getByRole("link", { name: "Past due" })).toHaveAttribute("href", "/platform/studios?status=PastDue");
      expect(within(views).getByRole("link", { name: "Suspended" })).toHaveAttribute("href", "/platform/studios?status=Suspended");
    });
  });

  describe("subscriptions known or failed (D02, after D08)", () => {
    it("never shows a half-loaded list: studios and subscriptions are one request, and 'Subscription unknown' is gone", async () => {
      server.use(http.post("http://localhost/api/v1/platform/studios/search", () =>
        HttpResponse.json({ message: "boom" }, { status: 500 })));
      renderPage();
      expect(await screen.findByRole("alert")).toHaveTextContent(/failed to load studios/i);
      expect(screen.queryByText("Ink Soul")).not.toBeInTheDocument();
      expect(screen.queryByText(/subscription unknown/i)).not.toBeInTheDocument();
      expect(screen.queryAllByText(/^no subscription$/i).filter((el) => el.tagName !== "OPTION")).toHaveLength(0);
      expect(screen.queryByRole("button", { name: /^activate$/i })).not.toBeInTheDocument();
    });
  });

  describe("server paging (D08)", () => {
    it("asks the server for the filters, the page size and the URL's page, never the search in the page URL", async () => {
      const user = userEvent.setup();
      renderPage("?status=Active&plan=Pro&page=2");
      await waitFor(() => expect(listRequests.length).toBeGreaterThan(0));
      const first = listRequests[0].searchParams;
      expect(first.get("status")).toBe("Active");
      expect(first.get("plan")).toBe("Pro");
      expect(first.get("page")).toBe("2");
      expect(first.get("pageSize")).toBe("10");
      expect(first.has("focus")).toBe(false);

      await user.type(screen.getByLabelText("Search studios by name or slug"), "ink");
      await waitFor(() => expect(listRequests.at(-1)!.searchParams.get("search")).toBe("ink"));
      // The search goes to the API, but the page's own URL never carries it (C08), and it returned to page 1.
      expect(screen.getByTestId("location")).not.toHaveTextContent(/ink|page=/);
      expect(listRequests.at(-1)!.searchParams.has("page")).toBe(false);
    });

    it("opened from the quick search's See all row: starts on the handed-over text, which is never in the page URL", async () => {
      renderPage("", handOverSearch("/platform/studios", "trialing"));

      expect(screen.getByLabelText("Search studios by name or slug")).toHaveValue("trialing");
      await waitFor(() => expect(listRequests.at(-1)!.searchParams.get("search")).toBe("trialing"));
      await waitFor(() => expect(screen.queryByText("Ink Soul")).not.toBeInTheDocument());
      expect(screen.getByText("Trialing Studio")).toBeInTheDocument();
      // The count shows it is a filtered view of the whole list.
      expect(screen.getByText(`1 of ${DEFAULT_STUDIOS.length}`)).toBeInTheDocument();
      expect(screen.getByTestId("location").textContent).toBe("");
      resetSearchHandoff();
    });

    it("a handover meant for another list, or none, leaves the search box empty", async () => {
      renderPage("", handOverSearch("/clients", "ink"));

      expect(screen.getByLabelText("Search studios by name or slug")).toHaveValue("");
      expect(await screen.findByText("Trialing Studio")).toBeInTheDocument();
      expect(screen.getByText("Ink Soul")).toBeInTheDocument();
      resetSearchHandoff();
    });

    it("debounces the search: typing a word is one search request, not one per keystroke", async () => {
      const user = userEvent.setup();
      renderPage();
      await screen.findByText("Ink Soul");
      await user.type(screen.getByLabelText("Search studios by name or slug"), "trialing");
      await waitFor(() => expect(listRequests.at(-1)!.searchParams.get("search")).toBe("trialing"));
      const searched = listRequests.filter((u) => u.searchParams.has("search")).map((u) => u.searchParams.get("search"));
      expect(searched).toEqual(["trialing"]);
      // Wait for the searched list itself: "Trialing Studio" is already in the unfiltered list, so finding it proves
      // nothing, and checking "Ink Soul" at once raced the response (red in the nightly clock sweep since 30 Nov).
      await waitFor(() => expect(screen.queryByText("Ink Soul")).not.toBeInTheDocument());
      expect(screen.getByText("Trialing Studio")).toBeInTheDocument();
    });

    it("Back from a studio lands on the page the server says holds it, highlighted (focus, no page)", async () => {
      const { studios, subs } = makeManyStudios(25);
      server.use(fakeList(studios, subs));
      renderPage("?status=Active&focus=m17");
      expect(await screen.findByText("Page 2 of 3")).toBeInTheDocument();
      const sent = listRequests[0].searchParams;
      expect(sent.get("focus")).toBe("m17");
      expect(sent.has("page")).toBe(false);
      const row = document.querySelector<HTMLElement>('[data-studio-id="m17"]');
      expect(row).not.toBeNull();
      expect(row!.className).toContain("ring-2");
    });

    it("a quick view link asks the server for that status and shows only its studios", async () => {
      const user = userEvent.setup();
      renderPage();
      await screen.findByText("Ink Soul");
      await user.click(within(screen.getByRole("navigation", { name: "Quick views" })).getByRole("link", { name: "Suspended" }));
      expect(await screen.findByText("Suspended Studio")).toBeInTheDocument();
      await waitFor(() => expect(screen.queryByText("Ink Soul")).not.toBeInTheDocument());
      expect(listRequests.at(-1)!.searchParams.get("status")).toBe("Suspended");
      expect(screen.getByTestId("location")).toHaveTextContent("status=Suspended");
    });

    it("the header counts the matches against every studio, from the server's totals", async () => {
      renderPage("?status=Suspended");
      expect(await screen.findByText("1 of 3")).toBeInTheDocument();
    });

    it("suspend flips the row at once (optimistic), then refetches the list for its new place", async () => {
      let release: () => void = () => {};
      const gate = new Promise<void>((resolve) => { release = resolve; });
      server.use(http.patch("http://localhost/api/v1/studios/s1/suspend", async () => {
        await gate;
        return new HttpResponse(null, { status: 204 });
      }));
      const user = userEvent.setup();
      renderPage();
      await screen.findByText("Ink Soul");
      // The patched row moves to the Suspended group, so React mounts it afresh: always re-query it.
      const row = () => document.querySelector<HTMLElement>('[data-studio-id="s1"]')!;
      const before = listRequests.length;
      await user.click(within(row()).getByRole("button", { name: /^suspend$/i }));
      await user.click(within(row()).getByRole("button", { name: /yes/i }));
      // Before the server answers, the row already reads Suspended, in the Suspended group.
      await waitFor(() => expect(within(row()).getByText("Suspended")).toBeInTheDocument());
      expect(listRequests.length).toBe(before);
      release();
      await waitFor(() => expect(listRequests.length).toBeGreaterThan(before));
    });

    it("a failed suspend puts the row back as it was (undo)", async () => {
      let release: () => void = () => {};
      const gate = new Promise<void>((resolve) => { release = resolve; });
      server.use(http.patch("http://localhost/api/v1/studios/s1/suspend", async () => {
        await gate;
        return HttpResponse.json({ message: "No." }, { status: 422 });
      }));
      const user = userEvent.setup();
      renderPage();
      await screen.findByText("Ink Soul");
      const row = () => document.querySelector<HTMLElement>('[data-studio-id="s1"]')!;
      await user.click(within(row()).getByRole("button", { name: /^suspend$/i }));
      await user.click(within(row()).getByRole("button", { name: /yes/i }));
      await waitFor(() => expect(within(row()).getByText("Suspended")).toBeInTheDocument());
      release();
      await waitFor(() => expect(within(row()).getByText("Active")).toBeInTheDocument());
      expect(within(row()).queryByText("Suspended")).not.toBeInTheDocument();
    });
  });
});

describe("D04: receipts and the server's reason", () => {
  it("suspending from a row leaves a page-level receipt linking the audit log", async () => {
    server.use(http.patch("http://localhost/api/v1/studios/s3/suspend", () => new HttpResponse(null, { status: 204 })));
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");
    await user.click(screen.getAllByRole("button", { name: /^suspend$/i })[0]);
    await user.click(screen.getByRole("button", { name: /yes/i }));
    const receipt = (await screen.findByText("Trialing Studio is suspended.")).closest("[role='status']") as HTMLElement;
    expect(within(receipt).getByRole("link", { name: /view in the audit log/i }))
      .toHaveAttribute("href", "/platform/audit-log?studioId=s3&action=Studio.Suspended");
  });

  it("a failed suspend shows the server's reason", async () => {
    const error = vi.spyOn(toast, "error");
    server.use(http.patch("http://localhost/api/v1/studios/s3/suspend", () =>
      HttpResponse.json({ message: "This studio is already suspended." }, { status: 422 })));
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ink Soul");
    await user.click(screen.getAllByRole("button", { name: /^suspend$/i })[0]);
    await user.click(screen.getByRole("button", { name: /yes/i }));
    await waitFor(() => expect(error).toHaveBeenCalledWith("This studio is already suspended."));
    error.mockRestore();
  });
});
