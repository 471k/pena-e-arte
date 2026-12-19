import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, act, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { RegisterStudioPage } from "@/features/studios/components/RegisterStudioPage";
import type { LocationPickerValue } from "@/shared/components/ui/location-picker";
import { registrationTimezoneId } from "@/shared/utils/timezones";
import { toast } from "sonner";
import type { PublicPlanResponse } from "@/features/public/publicApi";
import { offerLastDayShort } from "@/features/billing/utils/launchOffer";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

// RUN8 REF2: the public plans list the referral notice reads for the launch offer's end (anonymous, already public).
let mockPublicPlans: PublicPlanResponse[] | undefined = undefined;

// ── Mock LocationPicker ────────────────────────────────────────────────────────
// LocationPicker uses Leaflet and real map tiles — not viable in jsdom.
// The mock renders a button that fires onChange with a preset location.

vi.mock("@/shared/components/ui/location-picker", () => ({
  LocationPicker: ({
    onChange,
    error,
  }: {
    onChange: (val: LocationPickerValue & { streetAddress: string }) => void;
    error?: string;
  }) => (
    <div>
      <button
        type="button"
        data-testid="mock-location-picker"
        onClick={() => onChange({ lat: 38.7169, lng: -9.1395, city: "Lisbon", streetAddress: "" })}
      >
        Pick location
      </button>
      <button
        type="button"
        data-testid="mock-location-picker-drag"
        onClick={() =>
          onChange({ lat: 40.1, lng: -8.6, city: "Porto", streetAddress: "Rua Central 99" })
        }
      >
        Drag pin
      </button>
      {error && <p data-testid="location-error">{error}</p>}
    </div>
  ),
}));

// ── Mock useAddressGeocode ──────────────────────────────────────────────────────
// Real Nominatim calls aren't viable in a unit test — same reasoning as mocking
// LocationPicker above. Tests exercise the plain form-field wiring, not geocoding.
// The onResolved callback is captured so country/currency tests can fire it by hand —
// there's only ever one mounted caller (the studio-mode form's street-address field).

let capturedOnResolved:
  | ((v: { lat: number; lng: number; city: string; countryCode: string }) => void)
  | null = null;

vi.mock("@/shared/hooks/useAddressGeocode", () => ({
  useAddressGeocode: (
    _address: string,
    onResolved: (v: { lat: number; lng: number; city: string; countryCode: string }) => void,
  ) => {
    capturedOnResolved = onResolved;
    return { status: "idle" as const };
  },
}));

// ── Mock GetCountryDefaultCurrencyQuery ──────────────────────────────────────────
// Real network call — stubbed so country/currency tests control exactly which
// default currency each country code resolves to, independent of Nominatim/geocode mocks.
// A real RTK Query hook returns a stable object reference for an unchanged result; a naive
// mock that builds a fresh `{ data, isFetching }` object on every call does not, and
// RegisterStudioPage's effect depends on that reference — a fresh one every render becomes
// an infinite render loop (mount → effect fires → setValue → re-render → new object → repeat).
// This cache keeps one reference per code so the effect only fires when the value truly changes.

// Mirrors the server's StudioCurrencies.DefaultFor (2026-10-26): the country's own currency when
// it is ALL or EUR (AL -> ALL; IT -> EUR), otherwise ALL. Never null for a real code.
const mockGetCountryDefaultCurrency = vi.fn((code: string) => ({
  data: { currency: code === "IT" ? "EUR" : code ? "ALL" : null }, isFetching: false,
}));

const countryDefaultCurrencyResultCache = new Map<string, { data: { currency: string | null }; isFetching: boolean }>();

function stableGetCountryDefaultCurrencyResult(code: string) {
  const fresh = mockGetCountryDefaultCurrency(code);
  const cached = countryDefaultCurrencyResultCache.get(code);
  if (cached && cached.data.currency === fresh.data.currency && cached.isFetching === fresh.isFetching) {
    return cached;
  }
  countryDefaultCurrencyResultCache.set(code, fresh);
  return fresh;
}

// What the visitor's IP resolves to. Like the real query it answers after the first render (never
// synchronously on mount), because Radix Select does not display a value that changes during its
// own first render, and in the app the lookup always arrives over the network.
type MockVisitorGeo = { countryCode: string | null; timeZone: string | null };
const NO_VISITOR_GEO: MockVisitorGeo | undefined = undefined;
let mockVisitorGeo: MockVisitorGeo | undefined = NO_VISITOR_GEO;

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  const React = await import("react");
  return {
    ...actual,
    useGetCountryDefaultCurrencyQuery: (code: string) => stableGetCountryDefaultCurrencyResult(code),
    useGetPublicPlansQuery: () => ({ data: mockPublicPlans }),
    useGetVisitorGeoQuery: () => {
      const [data, setData] = React.useState<MockVisitorGeo | undefined>(undefined);
      React.useEffect(() => {
        const timer = setTimeout(() => setData(mockVisitorGeo), 0);
        return () => clearTimeout(timer);
      }, []);
      return React.useMemo(() => ({ data, isLoading: false }), [data]);
    },
  };
});

// ── Fake JWT ───────────────────────────────────────────────────────────────────

const ROLE_CLAIM = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";

function toBase64Url(s: string) {
  return btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function makeFakeJwt(role: string, email = "owner@test.com") {
  const header  = toBase64Url(JSON.stringify({ alg: "HS256", typ: "JWT" }));
  const payload = toBase64Url(JSON.stringify({
    sub:          "u-reg-test",
    email,
    [ROLE_CLAIM]:  role,
    tenant_id:    "t-reg",
    exp:           9_999_999_999,
  }));
  return `${header}.${payload}.fake-sig`;
}

// ── MSW server ─────────────────────────────────────────────────────────────────

const STUDIO_RESPONSE = {
  id:                   "stud-001",
  name:                 "Ink & Soul Studio",
  slug:                 "ink-soul-studio",
  city:                 "Lisbon",
  latitude:             38.7169,
  longitude:            -9.1395,
  showPlatformBranding: true,
  allowBrandingRemoval: false,
  trialExpiresAt:       "2099-01-01T00:00:00Z",
  createdAt:            "2025-01-01T00:00:00Z",
  isActive:             true,
  nipt:                 "L01234567A",
};

const server = setupServer(
  http.post("http://localhost/api/v1/studios", () =>
    HttpResponse.json(STUDIO_RESPONSE, { status: 201 }),
  ),
  http.post("http://localhost/api/v1/auth/register", () =>
    new HttpResponse(null, { status: 204 }),
  ),
  http.post("http://localhost/api/v1/auth/register/solo-artist", () =>
    new HttpResponse(null, { status: 204 }),
  ),
  http.post("http://localhost/api/v1/auth/login", () =>
    HttpResponse.json({ accessToken: makeFakeJwt("owner"), refreshToken: "fake-refresh-token", tokenType: "Bearer" }),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers();
  localStorage.clear();
  cleanup();
  countryDefaultCurrencyResultCache.clear();
  mockGetCountryDefaultCurrency.mockClear();
  mockVisitorGeo = NO_VISITOR_GEO;
  capturedOnResolved = null;
  mockPublicPlans = undefined;
  vi.mocked(toast.success).mockClear();
});
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                    authReducer,
      [authApi.reducerPath]:   authApi.reducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(authApi.middleware, studiosApi.middleware),
  });
}

function renderPage(initialPath = "/register") {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route path="/register"  element={<RegisterStudioPage />} />
          <Route path="/dashboard" element={<div data-testid="dashboard" />} />
          <Route path="/book"      element={<div data-testid="client-home" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Step helpers ──────────────────────────────────────────────────────────────

// Typing character by character re-renders the whole RegisterStudioPage (watch() on 7 fields) on every
// keystroke — ~6 s for a 17-character studio name in jsdom, and the file's step-2 tests kept timing out.
// fill() clicks the field and pastes the value: one change event, the same end state. Real typing stays
// where per-keystroke behaviour is what's tested (slug auto-generation).
async function fill(user: ReturnType<typeof userEvent.setup>, el: HTMLElement, text: string) {
  await user.click(el);
  await user.paste(text);
}

async function fillStep1(user: ReturnType<typeof userEvent.setup>, studioName = "Ink & Soul Studio") {
  await fill(user, screen.getByLabelText(/studio name/i), studioName);
  await fill(user, screen.getByLabelText(/business tax id/i), "L01234567A");
  await fill(user, screen.getByLabelText(/street address/i), "Rua Central 5");
  await user.click(screen.getByTestId("mock-location-picker"));
}

async function advanceToStep2(user: ReturnType<typeof userEvent.setup>, studioName = "Ink & Soul Studio") {
  await fillStep1(user, studioName);
  await user.click(screen.getByRole("button", { name: /next/i }));
  await screen.findByLabelText(/^email$/i);
}

// ── Tests ──────────────────────────────────────────────────────────────────────

// Brand master 1.0.0 on /register (follow-up to #475; the studios exclusion is lifted for this page only).
describe("RegisterStudioPage — brand", () => {
  function hero(): HTMLElement {
    return screen.getByText("Tattoo Studio Management").parentElement!;
  }

  it("shows the header lockup once above the card, named TattooOS, with no old pen or wordmark text", () => {
    renderPage();
    const brand = within(hero()).getAllByRole("img", { name: "TattooOS" });
    expect(brand).toHaveLength(1);
    expect(brand[0].getAttribute("src")).toBe("/brand/after-hours/1.0.0/lockups/header-on-light.svg");
    expect(within(hero()).queryByText("TattooOS")).not.toBeInTheDocument();
    expect(document.querySelector("svg.lucide-pen-line")).toBeNull();
    expect(document.querySelector(".font-wordmark")).toBeNull();
  });

  it("narrow and wide: the same single lockup at every width (no width-dependent visibility)", () => {
    renderPage();
    const picture = within(hero()).getByRole("img", { name: "TattooOS" }).closest("picture")!;
    expect(picture.className).not.toMatch(/hidden|max-\[|min-\[|sm:|md:|lg:/);
    expect(picture.getAttribute("style")).toContain("width: 189px");
  });

  it("the hero brand is not a link and adds no tab stop; the guest header's brand link goes home", () => {
    renderPage();
    expect(hero().querySelectorAll("a, button, input, [tabindex]")).toHaveLength(0);
    const link = screen.getByRole("link", { name: "TattooOS — Home" });
    expect(link.getAttribute("href")).toBe("/");
  });
});

describe("RegisterStudioPage — step 1", () => {
  it("A11Y3: the card title is the page's one h1, in studio and independent-artist mode", async () => {
    const user = userEvent.setup();
    renderPage();
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    // The links here say "Start your free trial"; the heading names the form and stays (decided 19 Dec 2026).
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent(/^Register your studio$/);

    await user.click(screen.getByRole("button", { name: /independent artist/i }));
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Register as an independent artist");
  });

  it("renders step 1 form fields", () => {
    renderPage();
    expect(screen.getByRole("heading", { name: /register your studio/i })).toBeInTheDocument();
    expect(screen.getByText(/step 1 of 2/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/studio name/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/url slug/i)).toBeInTheDocument();
    expect(screen.getByTestId("mock-location-picker")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /next/i })).toBeInTheDocument();
  });

  it("auto-generates a slug from the studio name", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/studio name/i), "Ink & Soul Studio");

    const slugInput = screen.getByLabelText<HTMLInputElement>(/url slug/i);
    // & is stripped, spaces become hyphens, consecutive hyphens collapsed
    expect(slugInput.value).toBe("ink-soul-studio");
  });

  it("slug shown in URL preview below the field", async () => {
    const user = userEvent.setup();
    renderPage();

    await fill(user, screen.getByLabelText(/studio name/i), "My Studio");

    expect(screen.getByText(/tattooos\.co\//i)).toBeInTheDocument();
  });

  it("shows validation errors when Next is clicked with no data", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /next/i }));

    expect(await screen.findByText(/studio name is required/i)).toBeInTheDocument();
  });

  it("shows location error when Next is clicked without picking a location", async () => {
    const user = userEvent.setup();
    renderPage();

    await fill(user, screen.getByLabelText(/studio name/i), "My Studio");
    // Do NOT pick a location
    await user.click(screen.getByRole("button", { name: /next/i }));

    // Latitude or city will be required
    expect(await screen.findByTestId("location-error")).toBeInTheDocument();
  });

  it("shows validation error when NIPT is left empty", async () => {
    const user = userEvent.setup();
    renderPage();

    await fill(user, screen.getByLabelText(/studio name/i), "My Studio");
    await user.click(screen.getByTestId("mock-location-picker"));
    await user.click(screen.getByRole("button", { name: /next/i }));

    expect(await screen.findByText(/nipt must be exactly 10 characters/i)).toBeInTheDocument();
  });

  it.each(["L0123456A", "L012345678A", "0101234567A", "L01234567"])(
    "rejects malformed NIPT %s",
    async (badNipt) => {
      const user = userEvent.setup();
      renderPage();

      await fill(user, screen.getByLabelText(/studio name/i), "My Studio");
      await fill(user, screen.getByLabelText(/business tax id/i), badNipt);
      await user.click(screen.getByTestId("mock-location-picker"));
      await user.click(screen.getByRole("button", { name: /next/i }));

      expect(screen.queryByText(/step 2 of 2/i)).not.toBeInTheDocument();
    },
  );

  it("shows validation error when Street address is left empty", async () => {
    const user = userEvent.setup();
    renderPage();

    await fill(user, screen.getByLabelText(/studio name/i), "My Studio");
    await fill(user, screen.getByLabelText(/business tax id/i), "L01234567A");
    await user.click(screen.getByTestId("mock-location-picker"));
    await user.click(screen.getByRole("button", { name: /next/i }));

    expect(await screen.findByText(/street address is required/i)).toBeInTheDocument();
    expect(screen.queryByText(/step 2 of 2/i)).not.toBeInTheDocument();
  });

  it("dragging the pin fills the Street address field from the reverse-geocoded address", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByTestId("mock-location-picker-drag"));

    expect(screen.getByLabelText<HTMLInputElement>(/street address/i).value).toBe(
      "Rua Central 99",
    );
  });

  it("dragging the pin to a spot with no resolvable road leaves a typed address untouched", async () => {
    const user = userEvent.setup();
    renderPage();

    await fill(user, screen.getByLabelText(/street address/i), "Rua Central 5");
    // "Pick location" mock fires streetAddress: "" — simulates a rural pin drop.
    await user.click(screen.getByTestId("mock-location-picker"));

    expect(screen.getByLabelText<HTMLInputElement>(/street address/i).value).toBe(
      "Rua Central 5",
    );
  });

  it("advances to step 2 when all step-1 fields are valid", async () => {
    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);

    expect(screen.getByText(/step 2 of 2/i)).toBeInTheDocument();
    expect(screen.getByText(/owner account/i)).toBeInTheDocument();
  });

  it("dispatches the referral code from ?ref= query param", () => {
    const store = renderPage("/register?ref=PROMO50");
    // Effect fires on mount
    expect(store.getState().auth.pendingReferralCode).toBe("PROMO50");
  });
});

describe("RegisterStudioPage — step 2", () => {
  it("renders step 2 form fields", async () => {
    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);

    expect(screen.getByLabelText(/^email$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/^password$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/confirm password/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /register/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /back/i })).toBeInTheDocument();
  });

  it("Back button returns to step 1", async () => {
    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);
    await user.click(screen.getByRole("button", { name: /back/i }));

    expect(screen.getByText(/step 1 of 2/i)).toBeInTheDocument();
  });

  it("shows email-required error on empty submit", async () => {
    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);
    await user.click(screen.getByRole("button", { name: /register/i }));

    expect(await screen.findByText(/email is required/i)).toBeInTheDocument();
  });

  it("shows password-min-length error when password is too short", async () => {
    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "short");
    await fill(user, screen.getByLabelText(/confirm password/i), "short");
    await user.click(screen.getByRole("button", { name: /register/i }));

    expect(await screen.findByText(/password must be at least 8 characters/i)).toBeInTheDocument();
  });

  it("shows password-mismatch error when passwords differ", async () => {
    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "Different1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    expect(await screen.findByText(/passwords do not match/i)).toBeInTheDocument();
  });

  it("successful registration navigates to /dashboard", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    await screen.findByTestId("dashboard");
  });

  it("dispatches credentials after successful registration", async () => {
    const user  = userEvent.setup({ delay: null });
    const store = renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    await screen.findByTestId("dashboard");

    expect(store.getState().auth.role).toBe("owner");
    expect(store.getState().auth.token).toBeTruthy();
    // A missing refresh token here silently breaks silent-refresh on access-token expiry.
    expect(store.getState().auth.refreshToken).toBe("fake-refresh-token");
  });

  // ── RUN8 REF2: the referral notice on the sign-up page ──

  const DAY = 86_400_000;
  function plansWithOfferEnding(endsAtUtc: string): PublicPlanResponse[] {
    return [{
      name: "Solo", currency: "ALL", prices: [{ interval: "Monthly", price: 2000 }], yearlyMonthsFree: null,
      allowBrandingRemoval: false, allowMarketingCampaigns: false, allowApiAccess: false, maxArtists: 1,
      maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: null, maxLocations: null,
      offer: { percentOff: 80, endsAtUtc, prices: [{ interval: "Monthly", price: 400 }] },
    } as PublicPlanResponse];
  }

  it("with a referral code in the link: says the code was added and, unchecked, what it gives if valid", () => {
    renderPage("/register?ref=PROMO50");

    const notice = screen.getByTestId("referral-signup-notice");
    expect(notice).toHaveTextContent("Referral code added. If it's valid, you get 44 days free instead of 14.");
    // Nothing checks the code before registering, so the page never claims it was applied.
    expect(notice).not.toHaveTextContent(/Referral code applied/);
    expect(screen.queryByTestId("referral-signup-offer-line")).not.toBeInTheDocument();
  });

  it("without a referral code: no notice", () => {
    renderPage("/register");

    expect(screen.queryByTestId("referral-signup-notice")).not.toBeInTheDocument();
  });

  it("while the launch offer runs: the offer line, with the offer's last day from the server", () => {
    const endsAtUtc = new Date(Date.now() + 10 * DAY).toISOString();
    mockPublicPlans = plansWithOfferEnding(endsAtUtc);
    renderPage("/register?ref=PROMO50");

    expect(screen.getByTestId("referral-signup-offer-line")).toHaveTextContent(
      `The launch offer ends on ${offerLastDayShort(endsAtUtc)}, before your trial does. To get the launch price, choose a plan by then. Choosing a plan ends your trial.`,
    );
  });

  it("after the launch offer has ended: no offer line", () => {
    mockPublicPlans = plansWithOfferEnding(new Date(Date.now() - 60_000).toISOString());
    renderPage("/register?ref=PROMO50");

    expect(screen.getByTestId("referral-signup-notice")).toBeInTheDocument();
    expect(screen.queryByTestId("referral-signup-offer-line")).not.toBeInTheDocument();
  });

  it("after registering with a code: states the real trial length from the response", async () => {
    server.use(http.post("http://localhost/api/v1/studios", () =>
      HttpResponse.json({ ...STUDIO_RESPONSE, trialExpiresAt: new Date(Date.now() + 44 * DAY).toISOString() }, { status: 201 })));
    const user = userEvent.setup({ delay: null });
    renderPage("/register?ref=PROMO50");

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    await screen.findByTestId("dashboard");
    expect(toast.success).toHaveBeenCalledWith("Referral code applied: you get 44 days free.");
  });

  it("clears the pending referral code after successful registration", async () => {
    const user  = userEvent.setup({ delay: null });
    const store = renderPage("/register?ref=PROMO50");

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    await screen.findByTestId("dashboard");

    expect(store.getState().auth.pendingReferralCode).toBeNull();
  });

  it("includes the NIPT in the registerStudio mutation payload", async () => {
    let capturedBody: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/studios", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(STUDIO_RESPONSE, { status: 201 });
      }),
    );

    const user = userEvent.setup({ delay: null });
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    await screen.findByTestId("dashboard");

    expect(capturedBody).toMatchObject({ nipt: "L01234567A" });
  });

  it("includes a timezone for the submitted country in the registerStudio payload", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    let capturedBody: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/studios", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(STUDIO_RESPONSE, { status: 201 });
      }),
    );

    const user = userEvent.setup({ delay: null });
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    await screen.findByTestId("dashboard");

    const body = capturedBody as unknown as { countryCode: string; timezone?: string };
    expect(body.timezone).toBe(registrationTimezoneId(body.countryCode, "PT", "Europe/Lisbon"));
  });

  it("includes the street address in the registerStudio mutation payload", async () => {
    let capturedBody: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/studios", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(STUDIO_RESPONSE, { status: 201 });
      }),
    );

    const user = userEvent.setup({ delay: null });
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    await screen.findByTestId("dashboard");

    expect(capturedBody).toMatchObject({ addressLine1: "Rua Central 5" });
  });

  it("shows server error when studio registration fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/studios", () =>
        HttpResponse.json({ message: "Slug already taken." }, { status: 409 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    expect(await screen.findByText("Slug already taken.")).toBeInTheDocument();
  });

  it("shows network-error message when fetch fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/studios", () => HttpResponse.error()),
    );

    const user = userEvent.setup();
    renderPage();

    await advanceToStep2(user);
    await fill(user, screen.getByLabelText(/^email$/i), "owner@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /register/i }));

    expect(await screen.findByText(/unable to reach the server/i)).toBeInTheDocument();
  });
});

describe("RegisterStudioPage — country default from the visitor's location", () => {
  async function switchToSoloMode(user: ReturnType<typeof userEvent.setup>) {
    await user.click(screen.getByRole("button", { name: /i'm an independent artist/i }));
  }

  it("solo form: defaults the country to where the visitor's IP is", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    const user = userEvent.setup();
    renderPage();
    await switchToSoloMode(user);
    await user.click(screen.getByRole("button", { name: /change currency/i }));

    await waitFor(() =>
      expect(screen.getByRole("combobox", { name: /country/i })).toHaveTextContent("Portugal"),
    );
  });

  it("solo form: falls back to the browser-language guess when the IP lookup has nothing", async () => {
    const user = userEvent.setup();
    renderPage();
    await switchToSoloMode(user);
    await user.click(screen.getByRole("button", { name: /change currency/i }));

    // jsdom's navigator.language is en-US, so the guess is the United States.
    expect(screen.getByRole("combobox", { name: /country/i })).toHaveTextContent("United States");
  });

  it("studio form: starts as Albania and moves to the visitor's country when no address is typed", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    renderPage();

    await waitFor(() =>
      expect(screen.getByRole("combobox", { name: /^country$/i })).toHaveTextContent("Portugal"),
    );
  });

  it("studio form: stays Albania when the IP gives no country", () => {
    renderPage();

    expect(screen.getByRole("combobox", { name: /^country$/i })).toHaveTextContent("Albania");
  });
});

describe("RegisterStudioPage — solo artist mode", () => {
  async function switchToSoloMode(user: ReturnType<typeof userEvent.setup>) {
    await user.click(screen.getByRole("button", { name: /i'm an independent artist/i }));
  }

  it("shows a registration-type toggle at step 1", () => {
    renderPage();
    expect(screen.getByRole("button", { name: /i run a studio/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /i'm an independent artist/i })).toBeInTheDocument();
  });

  it("switches to the minimal solo-artist form", async () => {
    const user = userEvent.setup();
    renderPage();

    await switchToSoloMode(user);

    expect(screen.getByRole("heading", { name: /register as an independent artist/i })).toBeInTheDocument();
    expect(screen.getByLabelText(/first name/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/last name/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/^email$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/^password$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/confirm password/i)).toBeInTheDocument();
    // No studio-specific fields in solo mode
    expect(screen.queryByLabelText(/studio name/i)).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/business tax id/i)).not.toBeInTheDocument();
  });

  it("shows validation errors on empty submit", async () => {
    const user = userEvent.setup();
    renderPage();

    await switchToSoloMode(user);
    await user.click(screen.getByRole("button", { name: /create my account/i }));

    expect(await screen.findByText(/first name is required/i)).toBeInTheDocument();
  });

  it("shows password-mismatch error when passwords differ", async () => {
    const user = userEvent.setup();
    renderPage();

    await switchToSoloMode(user);
    await fill(user, screen.getByLabelText(/first name/i), "Jane");
    await fill(user, screen.getByLabelText(/last name/i), "Doe");
    await fill(user, screen.getByLabelText(/^email$/i), "jane@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "Different1!");
    await user.click(screen.getByRole("button", { name: /create my account/i }));

    expect(await screen.findByText(/passwords do not match/i)).toBeInTheDocument();
  });

  it("successful solo registration navigates to /dashboard and dispatches credentials", async () => {
    const user  = userEvent.setup({ delay: null });
    const store = renderPage();

    await switchToSoloMode(user);
    await fill(user, screen.getByLabelText(/first name/i), "Jane");
    await fill(user, screen.getByLabelText(/last name/i), "Doe");
    await fill(user, screen.getByLabelText(/^email$/i), "jane@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /create my account/i }));

    await screen.findByTestId("dashboard");

    expect(store.getState().auth.role).toBe("owner");
    expect(store.getState().auth.token).toBeTruthy();
    expect(store.getState().auth.refreshToken).toBe("fake-refresh-token");
  });

  it("sends the visitor's timezone with a solo registration, matching the country on the form", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    let capturedBody: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/auth/register/solo-artist", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return new HttpResponse(null, { status: 204 });
      }),
    );

    const user = userEvent.setup({ delay: null });
    renderPage();

    await switchToSoloMode(user);
    await fill(user, screen.getByLabelText(/first name/i), "Jane");
    await fill(user, screen.getByLabelText(/last name/i), "Doe");
    await fill(user, screen.getByLabelText(/^email$/i), "jane@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /create my account/i }));

    await screen.findByTestId("dashboard");

    expect(capturedBody).toMatchObject({ countryCode: "PT", timezone: "Europe/Lisbon" });
  });

  it("shows server error when solo registration fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/register/solo-artist", () =>
        HttpResponse.json({ message: "Email already registered." }, { status: 409 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await switchToSoloMode(user);
    await fill(user, screen.getByLabelText(/first name/i), "Jane");
    await fill(user, screen.getByLabelText(/last name/i), "Doe");
    await fill(user, screen.getByLabelText(/^email$/i), "jane@test.com");
    await fill(user, screen.getByLabelText(/^password$/i), "ValidPass1!");
    await fill(user, screen.getByLabelText(/confirm password/i), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: /create my account/i }));

    expect(await screen.findByText("Email already registered.")).toBeInTheDocument();
  });

  it("switching back to studio mode restores the multi-step studio form", async () => {
    const user = userEvent.setup();
    renderPage();

    await switchToSoloMode(user);
    await user.click(screen.getByRole("button", { name: /i run a studio/i }));

    expect(screen.getByRole("heading", { name: /register your studio/i })).toBeInTheDocument();
    expect(screen.getByLabelText(/studio name/i)).toBeInTheDocument();
  });
});

describe("RegisterStudioPage — country and currency", () => {
  it("defaults Country to Albania and preselects its default currency", async () => {
    renderPage();

    expect(await screen.findByRole("combobox", { name: /^country$/i })).toHaveTextContent(/albania/i);
    expect(await screen.findByRole("combobox", { name: /^currency$/i })).toHaveTextContent(/ALL/);
  });

  it("offers only Albanian Lek (ALL) then Euro (EUR)", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("combobox", { name: /^currency$/i }));
    const options = await screen.findAllByRole("option");
    expect(options.map((o) => o.textContent)).toEqual(["Albanian Lek (ALL)", "Euro (EUR)"]);
  });

  it("a geocode result with country_code 'it' preselects Italy and EUR", async () => {
    renderPage();

    act(() => {
      capturedOnResolved?.({ lat: 41.9028, lng: 12.4964, city: "Rome", countryCode: "IT" });
    });

    expect(await screen.findByRole("combobox", { name: /^country$/i })).toHaveTextContent(/italy/i);
    expect(await screen.findByRole("combobox", { name: /^currency$/i })).toHaveTextContent(/EUR/);
  });

  it("a manually picked currency survives a later country change", async () => {
    const user = userEvent.setup();
    renderPage();

    // Manually pick EUR over Albania's default (ALL).
    await user.click(await screen.findByRole("combobox", { name: /^currency$/i }));
    await user.click(await screen.findByRole("option", { name: /Euro \(EUR\)/i }));
    expect(screen.getByRole("combobox", { name: /^currency$/i })).toHaveTextContent(/EUR/);

    // A later country change (via geocode; Poland's default would be ALL) must not overwrite it.
    act(() => {
      capturedOnResolved?.({ lat: 52.2297, lng: 21.0122, city: "Warsaw", countryCode: "PL" });
    });

    expect(await screen.findByRole("combobox", { name: /^country$/i })).toHaveTextContent(/poland/i);
    expect(screen.getByRole("combobox", { name: /^currency$/i })).toHaveTextContent(/EUR/);
  });
});
