import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { billingApi } from "@/features/billing/billingApi";
import { campaignsApi } from "@/features/campaigns/campaignsApi";
import { CampaignsPage } from "@/features/campaigns/components/CampaignsPage";
import type { CampaignEmailUsageResponse, CampaignResponse } from "@/features/campaigns/campaigns.types";

// CMP1: the per-plan monthly campaign-email allowance on the Campaigns page: the usage line, the refusal where
// the owner sends, and the reason on a campaign the job refused.

const API = "http://localhost/api/v1";

const PLAN = {
  id: "plan-studio", name: "Studio", yearlyDiscountPercent: 17, currency: "EUR",
  yearlySavingAmount: null, yearlyMonthsFree: null, allowBrandingRemoval: true,
  maxArtists: 5, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: 50, maxLocations: null,
  allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: true, maxCampaignEmailsPerMonth: 1000,
  prices: [{ id: "price-m", interval: "Monthly", price: 49, isActive: true, isPurchasable: true }],
};

const SUBSCRIPTION = {
  id: "sub-1", studioId: "studio-1", planId: "plan-studio", billingInterval: "Monthly",
  pendingPlanId: null, pendingBillingInterval: null, status: "Active", trialExpiresAt: null,
  currentPeriodEnd: "2027-01-01T00:00:00Z", gracePeriodEnd: "2027-01-08T00:00:00Z",
  cancelAtPeriodEnd: false, billingProvider: "Pok",
  pokCurrency: null, pokSubscriptionState: null, pastDueSince: null, pokBilled: false,
};

function campaign(overrides: Partial<CampaignResponse>): CampaignResponse {
  return {
    id: "c-1", subject: "Spring flash day", bodyHtml: "<p>Hi</p>", audience: "AllClients", status: "Draft",
    noRecentVisitDays: null, customClientIds: [], sentAt: null, recipientCount: 0, deliveredCount: 0,
    createdAt: "2026-12-08T10:00:00Z", ...overrides,
  };
}

const server = setupServer();

function useHandlers(options: {
  plan?: typeof PLAN;
  usage?: CampaignEmailUsageResponse;
  campaigns?: CampaignResponse[];
}) {
  server.use(
    http.get(`${API}/billing/subscription`, () => HttpResponse.json(SUBSCRIPTION)),
    http.get(`${API}/billing/plans`, () => HttpResponse.json([options.plan ?? PLAN])),
    http.get(`${API}/campaigns`, () => HttpResponse.json(options.campaigns ?? [])),
    http.get(`${API}/campaigns/usage`, () =>
      HttpResponse.json(options.usage ?? { limit: 1000, used: 240, remaining: 760 })),
  );
}

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function renderPage() {
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [billingApi.reducerPath]: billingApi.reducer,
      [campaignsApi.reducerPath]: campaignsApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, campaignsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "owner@studio.test" }, token: "fake", tenantId: "studio-1", role: "owner", pendingReferralCode: null, impersonation: null } as any,
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter>
        <CampaignsPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe("CampaignsPage: monthly campaign-email allowance", () => {
  it("shows 'N of M campaign emails used this month' when the plan has a monthly limit", async () => {
    useHandlers({ usage: { limit: 1000, used: 240, remaining: 760 } });
    renderPage();

    const line = await screen.findByTestId("campaign-email-usage");
    expect(line).toHaveTextContent("240 of 1,000 campaign emails used this month");
    expect(line).toHaveTextContent("The count starts again on the 1st of each month (UTC).");
  });

  it("CMP3: a plan with an allowance of 0 says '0 of 0', never 'no monthly limit'", async () => {
    useHandlers({ usage: { limit: 0, used: 0, remaining: 0 } });
    renderPage();

    const line = await screen.findByTestId("campaign-email-usage");
    expect(line).toHaveTextContent("0 of 0 campaign emails used this month");
    expect(line).not.toHaveTextContent(/no monthly limit/i);
  });

  it("does not ask for usage, and shows no usage line, on a plan without campaigns", async () => {
    const usageSpy = vi.fn();
    useHandlers({ plan: { ...PLAN, allowMarketingCampaigns: false, maxCampaignEmailsPerMonth: 0 } });
    server.use(http.get(`${API}/campaigns/usage`, () => {
      usageSpy();
      return HttpResponse.json({ limit: 0, used: 0, remaining: 0 });
    }));
    renderPage();

    expect(await screen.findByText("Not included on your plan")).toBeInTheDocument();
    expect(screen.queryByTestId("campaign-email-usage")).not.toBeInTheDocument();
    expect(usageSpy).not.toHaveBeenCalled();
  });

  it("shows the server's refusal next to the list when a campaign is larger than what is left", async () => {
    const message = "This campaign would send 900 emails; your plan has 760 left this month.";
    useHandlers({ campaigns: [campaign({})] });
    server.use(http.post(`${API}/campaigns/c-1/send`, () => HttpResponse.json({ message }, { status: 422 })));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /send/i }));

    const alert = await screen.findByRole("alert");
    expect(within(alert).getByText("Campaign not sent")).toBeInTheDocument();
    expect(within(alert).getByText(message)).toBeInTheDocument();
    // Refused whole: the campaign is still a draft that can be sent later.
    expect(screen.getByRole("button", { name: /send/i })).toBeInTheDocument();
  });

  it("clears the refusal and refreshes the usage line after a send that goes through", async () => {
    let sent = false;
    useHandlers({});
    server.use(
      http.get(`${API}/campaigns`, () =>
        HttpResponse.json([sent ? campaign({ status: "Sending", recipientCount: 300 }) : campaign({})])),
      http.get(`${API}/campaigns/usage`, () =>
        HttpResponse.json(sent ? { limit: 1000, used: 540, remaining: 460 } : { limit: 1000, used: 240, remaining: 760 })),
      http.post(`${API}/campaigns/c-1/send`, () => {
        sent = true;
        return HttpResponse.json(campaign({ status: "Sending", recipientCount: 300 }));
      }),
    );
    const user = userEvent.setup();
    renderPage();
    expect(await screen.findByTestId("campaign-email-usage")).toHaveTextContent("240 of 1,000");

    await user.click(await screen.findByRole("button", { name: /send/i }));

    await waitFor(() =>
      expect(screen.getByTestId("campaign-email-usage")).toHaveTextContent("540 of 1,000 campaign emails used this month"));
    expect(screen.queryByText("Campaign not sent")).not.toBeInTheDocument();
  });

  it("shows why a campaign failed when the job refused it for the allowance", async () => {
    const reason = "This campaign would send 3 emails; your plan has 2 left this month.";
    useHandlers({ campaigns: [campaign({ status: "Failed", recipientCount: 3, failureReason: reason })] });
    renderPage();

    expect(await screen.findByText("Failed")).toBeInTheDocument();
    expect(screen.getByText(reason)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /send/i })).not.toBeInTheDocument();
  });
});

describe("CampaignsPage: CMP3, a sent campaign is duplicated, never sent again", () => {
  it("a Sent campaign has Duplicate and no Send; Duplicate makes a new draft", async () => {
    let duplicated = 0;
    useHandlers({ campaigns: [campaign({ status: "Sent", recipientCount: 5, deliveredCount: 5 })] });
    server.use(http.post(`${API}/campaigns/c-1/duplicate`, () => {
      duplicated++;
      return HttpResponse.json(campaign({ id: "c-2" }));
    }));
    const user = userEvent.setup();
    renderPage();

    const duplicate = await screen.findByRole("button", { name: "Duplicate Spring flash day" });
    expect(screen.queryByRole("button", { name: /^send$/i })).not.toBeInTheDocument();
    await user.click(duplicate);

    await waitFor(() => expect(duplicated).toBe(1));
  });

  it("a Draft has Send and no Duplicate", async () => {
    useHandlers({ campaigns: [campaign({})] });
    renderPage();

    expect(await screen.findByRole("button", { name: /^send$/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /duplicate/i })).not.toBeInTheDocument();
  });

  it("shows the server's 409 when a sent campaign is sent from an old tab", async () => {
    const message = "This campaign has already been sent. Duplicate it to send again.";
    useHandlers({ campaigns: [campaign({})] });
    server.use(http.post(`${API}/campaigns/c-1/send`, () => HttpResponse.json({ message }, { status: 409 })));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /^send$/i }));

    expect(within(await screen.findByRole("alert")).getByText(message)).toBeInTheDocument();
  });

  it("shows how many emails have an unknown outcome", async () => {
    useHandlers({ campaigns: [campaign({ status: "Sent", recipientCount: 5, deliveredCount: 4, unknownCount: 1 })] });
    renderPage();

    expect(await screen.findByText(/^4\/5/)).toBeInTheDocument();
    expect(screen.getByText("1 unknown (not sent again)")).toBeInTheDocument();
  });
});
