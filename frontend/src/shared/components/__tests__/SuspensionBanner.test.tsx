import { afterEach, describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";

import { SuspensionBanner } from "@/shared/components/SuspensionBanner";
import type { StudioResponse } from "@/features/studios/studiosApi";
import { closeAssistant, useAssistantWindow } from "@/features/support/assistantWindow";
import uiReducer from "@/features/ui/uiSlice";
import authReducer from "@/features/auth/authSlice";

// ── Fixtures ───────────────────────────────────────────────────────────────────

const SUSPENDED_STUDIO: StudioResponse = {
  id:                   "s1",
  name:                 "Ink Soul",
  slug:                 "ink-soul",
  city:                 "Porto",
  latitude:             41.15,
  longitude:            -8.61,
  showPlatformBranding: true,
  allowBrandingRemoval: false, allowApiAccess: false,
  trialExpiresAt:       "2099-01-01T00:00:00Z",
  createdAt:            "2024-01-01T00:00:00Z",
  isActive:             false,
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

const ACTIVE_STUDIO: StudioResponse = { ...SUSPENDED_STUDIO, isActive: true };

const PAST_DUE_STUDIO: StudioResponse = {
  ...SUSPENDED_STUDIO,
  subscriptionStatus: "PastDue",
  pastDueSince:       new Date(Date.now() - 3 * 24 * 60 * 60 * 1000).toISOString(),
};

// ── Store helper ───────────────────────────────────────────────────────────────

function makeStoreWithSuspension(suspended: boolean, impersonating = false) {
  return configureStore({
    reducer: { auth: authReducer, ui: uiReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: impersonating ? {} : null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: suspended, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

// ── Render helpers ─────────────────────────────────────────────────────────────

/** Says what the help window would show. */
function HelpWindow() {
  const { open, view } = useAssistantWindow();
  return <output data-testid="help-window">{open ? view : "closed"}</output>;
}

function renderBanner(props: Parameters<typeof SuspensionBanner>[0] = {}, suspended = false, impersonating = false) {
  const store = makeStoreWithSuspension(suspended, impersonating);
  render(
    <Provider store={store}>
      <MemoryRouter>
        <SuspensionBanner {...props} />
        <HelpWindow />
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("SuspensionBanner", () => {
  // ── studio-prop path (owner layout) ─────────────────────────────────────────

  it("renders without crashing when studio is suspended", () => {
    renderBanner({ studio: SUSPENDED_STUDIO });
    expect(screen.getByText(/suspended/i)).toBeInTheDocument();
  });

  it("does not render when studio is active", () => {
    renderBanner({ studio: ACTIVE_STUDIO });
    expect(screen.queryByText(/suspended/i)).not.toBeInTheDocument();
  });

  it("does not render when studio is undefined and Redux flag is false", () => {
    const { container } = (() => {
      const store = makeStoreWithSuspension(false);
      return render(
        <Provider store={store}>
          <MemoryRouter>
            <SuspensionBanner />
          </MemoryRouter>
        </Provider>,
      );
    })();
    expect(container.firstChild).toBeNull();
  });

  it("contains text about platform administrator", () => {
    renderBanner({ studio: SUSPENDED_STUDIO });
    expect(screen.getByText(/platform administrator/i)).toBeInTheDocument();
  });

  it("contains a link to /subscribe for owner role", () => {
    renderBanner({ studio: SUSPENDED_STUDIO });
    const link = screen.getByRole("link", { name: /reactivate your subscription/i });
    expect(link.getAttribute("href")).toContain("/subscribe");
  });

  // ── Redux-driven path (artist / client layouts) ──────────────────────────────

  it("renders when studioSuspended is true in Redux state (no studio prop)", () => {
    renderBanner({}, true);
    expect(screen.getByRole("alert")).toBeInTheDocument();
  });

  it("does not render when studioSuspended is false and no studio prop", () => {
    renderBanner({}, false);
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("renders artist-role copy when role='artist'", () => {
    renderBanner({ role: "artist" }, true);
    expect(screen.getByText(/contact your studio owner/i)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /reactivate your subscription/i })).not.toBeInTheDocument();
  });

  it("renders client-role copy when role='client'", () => {
    renderBanner({ role: "client" }, true);
    expect(screen.getByText(/contact the studio/i)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /reactivate your subscription/i })).not.toBeInTheDocument();
  });

  it("renders owner reactivation link when role='owner' (default) with studio prop", () => {
    renderBanner({ studio: SUSPENDED_STUDIO });
    expect(screen.getByRole("link", { name: /reactivate your subscription/i })).toBeInTheDocument();
  });

  // ── Support (SUPPORT-SUSPENDED-STUDIO) ───────────────────────────────────────

  afterEach(closeAssistant);

  it.each([
    ["the owner", { studio: SUSPENDED_STUDIO }],
    ["the owner of an unpaid studio", { studio: PAST_DUE_STUDIO }],
    ["an artist", { role: "artist" as const }],
  ])("'Contact support' opens the request form in the help window, for %s", async (_who, props) => {
    renderBanner(props, true);
    expect(screen.queryByRole("link", { name: /support/i })).not.toBeInTheDocument();

    await userEvent.setup().click(screen.getByRole("button", { name: "Contact support" }));

    expect(screen.getByTestId("help-window")).toHaveTextContent("new-request");
  });

  it("sends a client to the studio, not to support", () => {
    renderBanner({ role: "client" }, true);
    expect(screen.getByRole("alert")).toHaveTextContent("Contact the studio for assistance.");
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  it.each(["owner", "artist"] as const)("offers an admin who looks at the studio as its %s nothing that isn't there", (role) => {
    renderBanner({ studio: SUSPENDED_STUDIO, role }, false, true);
    expect(screen.getByRole("alert")).toHaveTextContent(/suspended/);
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
  });

  // ── PastDue-specific copy (owner only) ────────────────────────────────────────

  it("shows the days-overdue count for a PastDue owner studio", () => {
    renderBanner({ studio: PAST_DUE_STUDIO });
    expect(screen.getByText(/3 days overdue/i)).toBeInTheDocument();
    expect(screen.queryByText(/platform administrator/i)).not.toBeInTheDocument();
  });

  it("still shows the reactivation link for a PastDue owner studio", () => {
    renderBanner({ studio: PAST_DUE_STUDIO });
    expect(screen.getByRole("link", { name: /reactivate your subscription/i })).toBeInTheDocument();
  });

  it("does not use PastDue copy for the artist role even if subscriptionStatus is PastDue", () => {
    renderBanner({ studio: PAST_DUE_STUDIO, role: "artist" });
    expect(screen.getByText(/contact your studio owner/i)).toBeInTheDocument();
    expect(screen.queryByText(/days overdue/i)).not.toBeInTheDocument();
  });

  it("does not use PastDue copy for the client role even if subscriptionStatus is PastDue", () => {
    renderBanner({ studio: PAST_DUE_STUDIO, role: "client" });
    expect(screen.getByText(/contact the studio/i)).toBeInTheDocument();
    expect(screen.queryByText(/days overdue/i)).not.toBeInTheDocument();
  });

  it("falls back to the generic suspended message when subscriptionStatus is not PastDue", () => {
    renderBanner({ studio: SUSPENDED_STUDIO });
    expect(screen.getByText(/platform administrator/i)).toBeInTheDocument();
    expect(screen.queryByText(/days overdue/i)).not.toBeInTheDocument();
  });
  // ── W1 S3: past due on a card plan through POK: the studio keeps working ────────────────────────────────────────

  it("warns the owner of a POK-billed studio that POK is retrying and the studio keeps working", () => {
    renderBanner({ studio: { ...PAST_DUE_STUDIO, isActive: true, pastDueKeepsAccess: true } });

    const banner = screen.getByTestId("pok-past-due-banner");
    expect(banner).toHaveTextContent(/your studio keeps working meanwhile/i);
    expect(screen.getByRole("link", { name: /update your card or retry the payment/i })).toHaveAttribute("href", "/billing");
    expect(screen.queryByText(/suspended|overdue/i)).not.toBeInTheDocument();
  });

  it("shows artists and clients nothing for a POK retry: nothing changed for them", () => {
    renderBanner({ studio: { ...PAST_DUE_STUDIO, isActive: true, pastDueKeepsAccess: true }, role: "artist" });
    expect(screen.queryByTestId("pok-past-due-banner")).not.toBeInTheDocument();
  });

  it("a past-due studio not billed through POK, which the API blocks, still gets the suspension banner, not the POK warning", () => {
    renderBanner({ studio: { ...PAST_DUE_STUDIO, isActive: true, pastDueKeepsAccess: false } }, true);
    expect(screen.queryByTestId("pok-past-due-banner")).not.toBeInTheDocument();
    expect(screen.getByText(/overdue/i)).toBeInTheDocument();
  });
});
