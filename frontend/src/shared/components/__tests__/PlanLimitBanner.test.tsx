import { describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import uiReducer from "@/features/ui/uiSlice";
import authReducer from "@/features/auth/authSlice";
import { PlanLimitBanner } from "@/shared/components/PlanLimitBanner";

function makeStore(planLimitError: string | null, role: "owner" | "artist" | "client" | null = "owner") {
  return configureStore({
    reducer: { auth: authReducer, ui: uiReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token: null, tenantId: null, role } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

const DEFAULT_MESSAGE = "This studio's plan allows up to 6 artists. Upgrade the plan to continue.";

function renderBanner(
  message: string | null = DEFAULT_MESSAGE,
  role: "owner" | "artist" | "client" | null = "owner",
) {
  render(
    <Provider store={makeStore(message, role)}>
      <MemoryRouter>
        <PlanLimitBanner />
      </MemoryRouter>
    </Provider>,
  );
}

describe("PlanLimitBanner", () => {
  it("does not render when planLimitError is null", () => {
    renderBanner(null);
    expect(screen.queryByRole("button", { name: /dismiss/i })).not.toBeInTheDocument();
  });

  it("renders the message when planLimitError is set", () => {
    renderBanner("This studio's plan allows up to 6 artists. Upgrade the plan to continue.");
    expect(screen.getByText(/allows up to 6 artists/i)).toBeInTheDocument();
  });

  it("shows an upgrade link to /billing for role owner", () => {
    renderBanner(DEFAULT_MESSAGE, "owner");
    const link = screen.getByRole("link", { name: /manage subscription/i });
    expect(link.getAttribute("href")).toContain("/billing");
  });

  it("does not show an upgrade link for role artist", () => {
    renderBanner(DEFAULT_MESSAGE, "artist");
    expect(screen.queryByRole("link", { name: /manage subscription/i })).not.toBeInTheDocument();
    expect(screen.getByText(/ask the studio owner to upgrade the plan/i)).toBeInTheDocument();
  });

  it("does not show an upgrade link for role client", () => {
    renderBanner(DEFAULT_MESSAGE, "client");
    expect(screen.queryByRole("link", { name: /manage subscription/i })).not.toBeInTheDocument();
    expect(screen.getByText(/ask the studio owner to upgrade the plan/i)).toBeInTheDocument();
  });

  it("dismiss button clears the state", async () => {
    const user = userEvent.setup();
    renderBanner("Plan limit reached.");
    await user.click(screen.getByRole("button", { name: /dismiss/i }));
    expect(screen.queryByText(/plan limit reached/i)).not.toBeInTheDocument();
  });
});

// E9 gap 1 (9 Dec 2026): the owner's standing storage-limit line.
describe("PlanLimitBanner: over the storage limit", () => {
  function renderStorage(storageOverCap: boolean, role: "owner" | "artist" | "client" = "owner", message: string | null = null) {
    render(
      <Provider store={makeStore(message, role)}>
        <MemoryRouter>
          <PlanLimitBanner storageOverCap={storageOverCap} />
        </MemoryRouter>
      </Provider>,
    );
  }

  it("shows the owner that clients can still book with photos and staff can't upload", () => {
    renderStorage(true);
    const line = screen.getByTestId("storage-over-cap-banner");
    expect(line).toHaveTextContent(
      "You're over your storage limit. Clients can still book with photos, but you can't upload new files until you free space or upgrade.",
    );
    expect(screen.getByRole("link", { name: /manage subscription/i }).getAttribute("href")).toContain("/billing");
  });

  it("is hidden when the studio is under its storage limit", () => {
    renderStorage(false);
    expect(screen.queryByTestId("storage-over-cap-banner")).not.toBeInTheDocument();
  });

  it("is never shown to an artist or a client", () => {
    renderStorage(true, "artist");
    expect(screen.queryByTestId("storage-over-cap-banner")).not.toBeInTheDocument();
  });

  it("shows beside a refusal message, and each line dismisses on its own", async () => {
    const user = userEvent.setup();
    renderStorage(true, "owner", DEFAULT_MESSAGE);
    expect(screen.getByText(/allows up to 6 artists/i)).toBeInTheDocument();
    expect(screen.getByTestId("storage-over-cap-banner")).toBeInTheDocument();

    const dismissButtons = screen.getAllByRole("button", { name: /dismiss/i });
    await user.click(dismissButtons[1]);
    expect(screen.queryByTestId("storage-over-cap-banner")).not.toBeInTheDocument();
    expect(screen.getByText(/allows up to 6 artists/i)).toBeInTheDocument();
  });
});
