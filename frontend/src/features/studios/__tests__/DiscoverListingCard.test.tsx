import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { studiosApi, type StudioResponse } from "@/features/studios/studiosApi";
import { DiscoverListingCard } from "@/features/studios/components/DiscoverListingCard";

// "Listed on Discover" (7 Dec 2026): the owner's switch in Studio Settings, under Online booking.

let supportSession = false;
vi.mock("@/shared/hooks/useSupportView", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/shared/hooks/useSupportView")>()),
  useSupportView: () => supportSession,
}));

const LISTED: StudioResponse = {
  id:                   "studio-001",
  name:                 "Ink & Soul Studio",
  slug:                 "ink-soul-studio",
  city:                 "Tirana",
  latitude:             41.3275,
  longitude:            19.8187,
  showPlatformBranding: true,
  allowBrandingRemoval: false,
  allowApiAccess:       false,
  trialExpiresAt:       "2099-01-01T00:00:00Z",
  createdAt:            "2025-01-01T00:00:00Z",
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
  countryCode:          "AL",
  currency:             "EUR",
  currencyLocked:       false,
  listedOnDiscover:     true,
};

const UNLISTED: StudioResponse = { ...LISTED, listedOnDiscover: false };

/** What the server holds; the PUT changes it and the refetch that follows reads it back. */
let current: StudioResponse = LISTED;
let putBodies: unknown[] = [];

const server = setupServer(
  http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json(current)),
  http.put("http://localhost/api/v1/studios/me/discover-listing", async ({ request }) => {
    const body = (await request.json()) as { listedOnDiscover: boolean };
    putBodies.push(body);
    current = { ...current, listedOnDiscover: body.listedOnDiscover };
    return HttpResponse.json(current);
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); current = LISTED; putBodies = []; supportSession = false; });
afterAll(() => server.close());

function renderCard() {
  const store = configureStore({
    reducer: { auth: authReducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(studiosApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter>
        <DiscoverListingCard />
      </MemoryRouter>
    </Provider>,
  );
}

describe("DiscoverListingCard", () => {
  it("names the switch and says what on and off do", async () => {
    renderCard();

    expect(await screen.findByRole("heading", { name: "Discover listing" })).toBeInTheDocument();
    const sw = screen.getByRole("switch", { name: "List my studio on Discover" });
    expect(sw).toHaveAttribute("aria-describedby", "discover-listing-description");
    const description = document.getElementById("discover-listing-description");
    expect(description).toHaveTextContent(/Discover, on the Studio Map and in search engines/);
    expect(description).toHaveTextContent(/every link you share keep working/);
  });

  it("is on for a listed studio, and for a response that carries no field at all", async () => {
    renderCard();
    expect(await screen.findByRole("switch")).toHaveAttribute("aria-checked", "true");
    cleanup();

    const { listedOnDiscover: _dropped, ...withoutField } = LISTED;
    void _dropped;
    current = withoutField;
    renderCard();
    expect(await screen.findByRole("switch")).toHaveAttribute("aria-checked", "true");
    expect(screen.queryByText(/Not listed:/)).not.toBeInTheDocument();
  });

  it("is off for an unlisted studio and says only people with the link find it", async () => {
    current = UNLISTED;
    renderCard();

    expect(await screen.findByRole("switch")).toHaveAttribute("aria-checked", "false");
    expect(screen.getByText(/Not listed: only people who have your link find your pages/)).toBeInTheDocument();
  });

  it("turning it off sends false and the switch follows the server", async () => {
    renderCard();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("switch"));

    await waitFor(() => expect(putBodies).toEqual([{ listedOnDiscover: false }]));
    await waitFor(() => expect(screen.getByRole("switch")).toHaveAttribute("aria-checked", "false"));
    expect(screen.getByText(/Not listed:/)).toBeInTheDocument();
  });

  it("turning it back on sends true", async () => {
    current = UNLISTED;
    renderCard();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("switch"));

    await waitFor(() => expect(putBodies).toEqual([{ listedOnDiscover: true }]));
    await waitFor(() => expect(screen.getByRole("switch")).toHaveAttribute("aria-checked", "true"));
    expect(screen.queryByText(/Not listed:/)).not.toBeInTheDocument();
  });

  it("a failed save leaves the switch where it was", async () => {
    server.use(
      http.put("http://localhost/api/v1/studios/me/discover-listing", () =>
        HttpResponse.json({ message: "nope" }, { status: 500 })),
    );
    renderCard();
    const user = userEvent.setup();

    await user.click(await screen.findByRole("switch"));

    await waitFor(() => expect(screen.getByRole("switch")).not.toBeDisabled());
    expect(screen.getByRole("switch")).toHaveAttribute("aria-checked", "true");
  });

  it("tells a listed studio without a published page why it isn't on the Map yet", async () => {
    current = { ...LISTED, isSolo: true, isPublished: false };
    renderCard();

    expect(await screen.findByText(/isn't on the Map or the Studios tab yet/)).toBeInTheDocument();
  });

  it("is read-only in a support session, and says why", async () => {
    supportSession = true;
    renderCard();

    const sw = await screen.findByRole("switch");
    expect(sw).toBeDisabled();
    expect(sw).toHaveAttribute("aria-describedby", "discover-listing-support-reason");
    expect(document.getElementById("discover-listing-support-reason")).toHaveTextContent(/read-only support session/);
  });

  it("does not show that hint once the studio is off Discover anyway", async () => {
    current = { ...UNLISTED, isSolo: true, isPublished: false };
    renderCard();

    await screen.findByRole("switch");
    expect(screen.queryByText(/isn't on the Map or the Studios tab yet/)).not.toBeInTheDocument();
  });
});
