import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, act, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi, type RegisterStudioOwnerRequest } from "@/features/auth/authApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { TRIAL_DAYS } from "@/features/public/pricingCopy";
import { RegisterStudioPage } from "@/features/studios/components/RegisterStudioPage";
import { REGISTER_COPY } from "@/features/studios/components/register/registerCopy";
import { trackStudioSignUp } from "@/shared/ads/metaPixel";
import type { LocationPickerValue } from "@/shared/components/ui/location-picker";
import { registrationTimezoneId } from "@/shared/utils/timezones";
import { toast } from "sonner";
import type { PublicPlanResponse } from "@/features/public/publicApi";
import { offerLastDayShort } from "@/features/billing/utils/launchOffer";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));
vi.mock("@/shared/ads/metaPixel", () => ({ trackStudioSignUp: vi.fn() }));

// RUN8 REF2: the public plans list the referral notice reads for the launch offer's end (anonymous, already public).
let mockPublicPlans: PublicPlanResponse[] | undefined = undefined;

// ── Mock LocationPicker ────────────────────────────────────────────────────────
// LocationPicker uses Leaflet and real map tiles — not viable in jsdom.
// The mock renders a button that fires onChange with a preset location.

vi.mock("@/shared/components/ui/location-picker", () => ({
  LocationPicker: ({
    value,
    onChange,
    error,
    pinButtonId,
  }: {
    value?: LocationPickerValue;
    onChange: (val: LocationPickerValue & { streetAddress: string }) => void;
    error?: string;
    pinButtonId?: string;
  }) => (
    <div>
      <button type="button" id={pinButtonId}>Pin the centre</button>
      {value && <p data-testid="mock-pin">{`${value.lat},${value.lng}`}</p>}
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

// ── Mock OAuthButtons ──────────────────────────────────────────────────────────
// The real ones load Google's and Apple's scripts, and show nothing without a client id.

const { GOOGLE_TOKEN } = vi.hoisted(() => ({
  GOOGLE_TOKEN: `x.${btoa(JSON.stringify({ email: "google-owner@test.com" }))}.x`,
}));

vi.mock("@/shared/components/OAuthButtons", () => ({
  OAuthButtons: ({ onToken }: { onToken: (choice: { provider: "google" | "apple"; idToken: string }) => void }) => (
    <>
      <button type="button" onClick={() => onToken({ provider: "google", idToken: GOOGLE_TOKEN })}>
        Continue with Google
      </button>
      <button type="button" onClick={() => onToken({ provider: "apple", idToken: GOOGLE_TOKEN })}>
        Continue with Apple
      </button>
    </>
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
let lastGeocodeEnabled: boolean | undefined;

vi.mock("@/shared/hooks/useAddressGeocode", () => ({
  useAddressGeocode: (
    _address: string,
    onResolved: (v: { lat: number; lng: number; city: string; countryCode: string }) => void,
    options?: { enabled?: boolean },
  ) => {
    capturedOnResolved = onResolved;
    lastGeocodeEnabled = options?.enabled;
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

const STUDIO_OWNER_URL = "http://localhost/api/v1/auth/register/studio-owner";

// No handler for the old calls (POST /studios/register, /auth/register, /auth/oauth/register): using one is an error.
const server = setupServer(
  http.post(STUDIO_OWNER_URL, () => HttpResponse.json(STUDIO_RESPONSE, { status: 201 })),
  http.post("http://localhost/api/v1/auth/register/solo-artist", () =>
    new HttpResponse(null, { status: 204 }),
  ),
  http.post("http://localhost/api/v1/auth/login", () =>
    HttpResponse.json({ accessToken: makeFakeJwt("owner"), refreshToken: "fake-refresh-token", tokenType: "Bearer" }),
  ),
  http.post("http://localhost/api/v1/auth/oauth/login", () =>
    HttpResponse.json({ accessToken: makeFakeJwt("owner"), refreshToken: "fake-refresh-token", tokenType: "Bearer" }),
  ),
);

/** Every request of the current test, in order. */
let requests: string[] = [];
server.events.on("request:start", ({ request }) => {
  requests.push(`${request.method} ${new URL(request.url).pathname}`);
});

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  localStorage.clear();
  sessionStorage.clear(); // after cleanup(): leaving the page saves the draft
  requests = [];
  lastGeocodeEnabled = undefined;
  countryDefaultCurrencyResultCache.clear();
  mockGetCountryDefaultCurrency.mockClear();
  mockVisitorGeo = NO_VISITOR_GEO;
  capturedOnResolved = null;
  mockPublicPlans = undefined;
  vi.mocked(toast.success).mockClear();
  vi.mocked(trackStudioSignUp).mockReset();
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
          <Route path="/login"     element={<div data-testid="login" />} />
          <Route path="/book"      element={<div data-testid="client-home" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Step helpers ──────────────────────────────────────────────────────────────

type User = ReturnType<typeof userEvent.setup>;

// fill() clicks the field and pastes the value: one change event, the same end state as typing, and much faster in
// jsdom. Real typing stays where per-keystroke behaviour is what's tested (slug auto-generation).
async function fill(user: User, el: HTMLElement, text: string) {
  await user.click(el);
  await user.paste(text);
}

const PASSWORD = "ValidPass1!";
const emailField = () => screen.getByLabelText<HTMLInputElement>(/^email$/i);
const passwordField = () => screen.getByLabelText<HTMLInputElement>(/^password$/i);
const confirmField = () => screen.getByLabelText<HTMLInputElement>(/confirm password/i);
const nameField = () => screen.getByLabelText<HTMLInputElement>(/studio name/i);
const addressField = () => screen.getByLabelText<HTMLInputElement>(/street address/i);
const webAddressField = () => screen.getByLabelText<HTMLInputElement>("Your studio's web address");
const cityField = () => screen.getByLabelText<HTMLInputElement>(/^city$/i);
const niptField = () => screen.getByLabelText<HTMLInputElement>(/tax id \(nipt\)/i);
const country = () => screen.getByRole("combobox", { name: /^country$/i });
const currency = () => screen.getByRole("combobox", { name: /^currency$/i });

const next = (user: User) => user.click(screen.getByRole("button", { name: "Next: your studio" }));
const startTrial = (user: User) => user.click(screen.getByRole("button", { name: "Start your free trial" }));
const chooseSolo = (user: User) => user.click(screen.getByRole("radio", { name: "I'm an independent artist" }));
const createMyAccount = (user: User) => user.click(screen.getByRole("button", { name: /create my account/i }));

async function fillAccount(user: User) {
  await fill(user, emailField(), "owner@test.com");
  await fill(user, passwordField(), PASSWORD);
  await fill(user, confirmField(), PASSWORD);
}

async function goToStudioStep(user: User) {
  await fillAccount(user);
  await next(user);
  await screen.findByLabelText(/studio name/i);
}

async function fillStudio(user: User) {
  await fill(user, nameField(), "Ink & Soul Studio");
  await fill(user, addressField(), "Rua Central 5");
  await user.click(screen.getByTestId("mock-location-picker"));
}

async function fillSolo(user: User, confirm = PASSWORD) {
  await fill(user, screen.getByLabelText(/first name/i), "Jane");
  await fill(user, screen.getByLabelText(/last name/i), "Doe");
  await fill(user, emailField(), "jane@test.com");
  await fill(user, passwordField(), PASSWORD);
  await fill(user, confirmField(), confirm);
}

/** Answers the studio sign-up with `respond` and keeps what was sent. */
function captureSignUp(respond: () => Response = () => HttpResponse.json(STUDIO_RESPONSE, { status: 201 })) {
  const sent: RegisterStudioOwnerRequest[] = [];
  server.use(
    http.post(STUDIO_OWNER_URL, async ({ request }) => {
      sent.push((await request.json()) as RegisterStudioOwnerRequest);
      return respond();
    }),
  );
  return sent;
}

const refuseWith = (message: string, status = 422) => () => HttpResponse.json({ message }, { status });

/** The error summary's links, as "message -> field id". */
function summaryLinks(): string[] {
  return within(screen.getByRole("alert")).getAllByRole("link")
    .map((link) => `${link.textContent} -> ${link.getAttribute("href")}`);
}

const DRAFT_KEY = "tattooos.register.draft.v1";

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("RegisterStudioPage — the page", () => {
  it("has no logo but the header's, on every step and in both modes, and no tagline", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    const oneLogo = () => {
      const logos = document.querySelectorAll("img[src^='/brand/']");
      expect(logos.length).toBeGreaterThan(0); // the header holds a wide and a narrow version of its one logo
      logos.forEach((logo) => expect(screen.getByRole("banner")).toContainElement(logo as HTMLElement));
      expect(screen.queryByText("Tattoo Studio Management")).not.toBeInTheDocument();
    };

    oneLogo();
    expect(screen.getByRole("link", { name: "TattooOS — Home" })).toHaveAttribute("href", "/");
    await goToStudioStep(user);
    oneLogo();
    await user.click(screen.getByRole("button", { name: "Back" }));
    await chooseSolo(user);
    oneLogo();
  });

  it("A11Y3: has one h1, in studio and independent-artist mode", async () => {
    const user = userEvent.setup();
    renderPage();
    // The links here say "Start your free trial"; the heading names the form and stays (decided 19 Dec 2026).
    expect(screen.getAllByRole("heading", { level: 1 }).map((h) => h.textContent)).toEqual(["Register your studio"]);

    await chooseSolo(user);

    expect(screen.getAllByRole("heading", { level: 1 }).map((h) => h.textContent))
      .toEqual(["Register as an independent artist"]);
  });

  it("says what it costs under the heading: the trial for a studio, the Free plan for an artist", async () => {
    const user = userEvent.setup();
    renderPage();
    const promises = () => within(screen.getByRole("heading", { level: 1 }).parentElement!)
      .getAllByRole("listitem").map((item) => item.textContent);

    expect(promises()).toEqual([`${TRIAL_DAYS} days free`, "No card needed"]);
    await chooseSolo(user);
    expect(promises()).toEqual(["Free plan", "No card needed"]);
  });

  it("shows the legal links and the way to sign in", () => {
    renderPage();

    for (const name of ["Privacy Policy", "Studio Terms", "Client Terms", "Refund Policy", "Contact"]) {
      expect(within(screen.getByRole("contentinfo")).getByRole("link", { name })).toBeInTheDocument();
    }
    expect(screen.getByRole("link", { name: "Sign in" })).toHaveAttribute("href", "/login");
  });

  it("shows which of the two steps is current, and no steps for an independent artist", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    const current = () => within(screen.getByRole("navigation", { name: "Sign-up steps" })).getAllByRole("listitem")
      .filter((item) => item.getAttribute("aria-current") === "step").map((item) => item.textContent);

    expect(current()).toEqual(["Your account"]);
    expect(screen.getByText("Step 1 of 2")).toBeInTheDocument();
    await goToStudioStep(user);
    expect(current()).toEqual(["Your studio"]);
    expect(screen.getByText("Step 2 of 2")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Back" }));
    await chooseSolo(user);
    expect(screen.queryByRole("navigation", { name: "Sign-up steps" })).not.toBeInTheDocument();
  });

  it("dispatches the referral code from ?ref= query param", () => {
    const store = renderPage("/register?ref=PROMO50");
    expect(store.getState().auth.pendingReferralCode).toBe("PROMO50");
  });
});

describe("RegisterStudioPage — step 1, the account", () => {
  it("asks for the account only: none of the studio's fields show yet", () => {
    renderPage();

    expect(emailField()).toHaveAttribute("autocomplete", "email");
    expect(passwordField()).toHaveAttribute("autocomplete", "new-password");
    expect(confirmField()).toHaveAttribute("autocomplete", "new-password");
    expect(screen.getByRole("button", { name: "Continue with Google" })).toBeInTheDocument();
    expect(screen.queryByLabelText(/studio name/i)).not.toBeInTheDocument();
    expect(screen.queryByTestId("mock-location-picker")).not.toBeInTheDocument();
  });

  it("lists what is missing at the top, takes the focus there, and each link leads to its field", async () => {
    const user = userEvent.setup();
    renderPage();

    await next(user);

    const summary = await screen.findByRole("alert");
    expect(summary).toHaveFocus();
    expect(within(summary).getByRole("heading")).toHaveTextContent("Fix 2 things to continue");
    expect(summaryLinks()).toEqual([
      "Email is required -> #email", "Password must be at least 8 characters -> #password",
    ]);
    expect(emailField()).toBeInvalid();
    expect(emailField()).toHaveAccessibleDescription(/Email is required/);

    await user.click(within(summary).getByRole("link", { name: /password must be/i }));
    expect(passwordField()).toHaveFocus();
  });

  it("with one thing to fix, says so", async () => {
    const user = userEvent.setup();
    renderPage();
    await fill(user, passwordField(), PASSWORD);
    await fill(user, confirmField(), PASSWORD);

    await next(user);

    expect(await screen.findByRole("heading", { name: "Fix 1 thing to continue" })).toBeInTheDocument();
  });

  // The studio's fields are still empty here. One schema over both steps would hide "Passwords do not match".
  it.each([
    ["short", "short", "Password must be at least 8 characters"],
    [PASSWORD, "Different1!", "Passwords do not match"],
    ["alllowercase1", "alllowercase1", "Needs an uppercase letter"],
  ])("checks the password before the studio step: %s / %s", async (password, confirm, message) => {
    const user = userEvent.setup();
    renderPage();
    await fill(user, emailField(), "owner@test.com");
    await fill(user, passwordField(), password);
    await fill(user, confirmField(), confirm);

    await next(user);

    expect(await screen.findByRole("link", { name: message })).toBeInTheDocument();
    expect(screen.queryByLabelText(/studio name/i)).not.toBeInTheDocument();
  });

  it("Next opens the studio step with the focus on its first field; Back keeps the account", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();

    await goToStudioStep(user);
    expect(nameField()).toHaveFocus();

    await user.click(screen.getByRole("button", { name: "Back" }));
    expect(emailField()).toHaveValue("owner@test.com");
    expect(emailField()).toHaveFocus();
    expect(passwordField()).toHaveValue(PASSWORD);
  });

  it("with Google: the email comes from them and can't be edited, and no password is asked for", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();

    await user.click(screen.getByRole("button", { name: "Continue with Google" }));

    expect(emailField()).toHaveValue("google-owner@test.com");
    expect(emailField()).toHaveAttribute("readonly");
    expect(screen.getByText("Signing in with Google")).toBeInTheDocument();
    expect(screen.queryByLabelText(/password/i)).not.toBeInTheDocument();

    await next(user);
    expect(await screen.findByLabelText(/studio name/i)).toBeInTheDocument();
  });

  it("with Google, then Change: the email can be edited and the password is asked for again", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await user.click(screen.getByRole("button", { name: "Continue with Google" }));

    await user.click(screen.getByRole("button", { name: "Change" }));

    expect(emailField()).not.toHaveAttribute("readonly");
    await next(user);
    expect(await screen.findByRole("link", { name: /password must be at least 8/i })).toBeInTheDocument();
  });
});

describe("RegisterStudioPage — step 2, the studio", () => {
  it("asks in this order: name, web address, country, address, map, line 2, postal code, city, NIPT, currency", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    const inOrder = [
      nameField(), webAddressField(), country(), addressField(), screen.getByTestId("mock-location-picker"),
      screen.getByLabelText(/address line 2/i), screen.getByLabelText(/postal code/i), cityField(),
      screen.getByRole("heading", { name: "Business details" }), niptField(), currency(),
    ];
    for (let i = 1; i < inOrder.length; i++) {
      expect(inOrder[i - 1].compareDocumentPosition(inOrder[i]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    }
    expect([nameField(), addressField(), screen.getByLabelText(/address line 2/i), screen.getByLabelText(/postal code/i), cityField()]
      .map((field) => field.getAttribute("autocomplete")))
      .toEqual(["organization", "address-line1", "address-line2", "postal-code", "address-level2"]);
  });

  it("makes the web address from the name, until it is edited by hand", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    await user.type(nameField(), "Ink & Soul Studio");
    // & is stripped, spaces become hyphens, consecutive hyphens collapsed
    expect(webAddressField()).toHaveValue("ink-soul-studio");

    await user.clear(webAddressField());
    await user.type(webAddressField(), "ink-tirana");
    await user.type(nameField(), " 2");
    expect(webAddressField()).toHaveValue("ink-tirana");
  });

  it("shows the real link, and no made-up one while the web address is empty", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    expect(screen.queryByTestId("web-address-preview")).not.toBeInTheDocument();

    await fill(user, nameField(), "My Studio");

    expect(screen.getByTestId("web-address-preview")).toHaveTextContent(`Clients find you at ${window.location.host}/s/my-studio.`);
    expect(webAddressField()).toHaveAccessibleDescription(/\/s\/my-studio.*If it's taken, we add a number/);
  });

  it("lists every missing field in page order; the map's link leads to its pin button", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    await startTrial(user);

    const summary = await screen.findByRole("alert");
    expect(summary).toHaveFocus();
    expect(summaryLinks()).toEqual([
      "Studio name is required -> #name",
      "Web address is required -> #slug",
      "Street address is required -> #addressLine1",
      `${REGISTER_COPY.mapError} -> #pin-map-centre`,
      "City is required -> #city",
    ]);
    expect(screen.getByTestId("location-error")).toHaveTextContent(REGISTER_COPY.mapError);

    await user.click(within(summary).getByRole("link", { name: REGISTER_COPY.mapError }));
    expect(screen.getByRole("button", { name: "Pin the centre" })).toHaveFocus();
  });

  it("an error goes away once its field is filled, for the web address by way of the name", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await startTrial(user);
    await waitFor(() => expect(webAddressField()).toBeInvalid());

    await fill(user, nameField(), "My Studio");

    await waitFor(() => expect(webAddressField()).toBeValid());
    expect(nameField()).toBeValid();
  });

  it("dragging the pin fills the address and the city", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    await user.click(screen.getByTestId("mock-location-picker-drag"));

    expect(addressField()).toHaveValue("Rua Central 99");
    expect(cityField()).toHaveValue("Porto");
  });

  it("dragging the pin to a spot with no road name leaves a typed address untouched", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    await fill(user, addressField(), "Rua Central 5");
    await user.click(screen.getByTestId("mock-location-picker"));

    expect(addressField()).toHaveValue("Rua Central 5");
  });

  it("a typed city stays when the pin or the address finds another; emptied, it follows them again", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    await fill(user, cityField(), "Kamëz");
    await user.click(screen.getByTestId("mock-location-picker"));
    act(() => capturedOnResolved?.({ lat: 41.3, lng: 19.8, city: "Tirana", countryCode: "AL" }));
    expect(cityField()).toHaveValue("Kamëz");

    await user.clear(cityField());
    await user.click(screen.getByTestId("mock-location-picker"));
    expect(cityField()).toHaveValue("Lisbon");
  });

  it("does not look the address up again after Back and Next, which could move a pin placed by hand", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fill(user, addressField(), "Rua Central 5");
    expect(lastGeocodeEnabled).toBe(true);
    await user.click(screen.getByTestId("mock-location-picker")); // no road name: the typed address stays

    await user.click(screen.getByRole("button", { name: "Back" }));
    await next(user);
    await screen.findByLabelText(/studio name/i);
    expect(lastGeocodeEnabled).toBe(false);

    await user.type(addressField(), "1");
    expect(lastGeocodeEnabled).toBe(true);
    // Changed and typed back: the pin may stand at the other address by now.
    await user.type(addressField(), "{Backspace}");
    expect(addressField()).toHaveValue("Rua Central 5");
    expect(lastGeocodeEnabled).toBe(true);
  });

  it.each(["L0123456A", "L012345678A", "0101234567A", "L01234567", "0123456789"])("refuses the malformed NIPT %s", async (nipt) => {
    const sent = captureSignUp();
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);
    await fill(user, niptField(), nipt);

    await startTrial(user);

    expect(await screen.findByRole("link", { name: /^NIPT/ })).toHaveAttribute("href", "#nipt");
    expect(sent).toHaveLength(0);
  });
});

describe("RegisterStudioPage — creating the studio", () => {
  it("sends one request with the account and the studio, without a NIPT, then signs in", async () => {
    const sent = captureSignUp();
    const user = userEvent.setup({ delay: null });
    const store = renderPage();
    await goToStudioStep(user);
    await fillStudio(user);
    expect(requests).toEqual([]); // nothing is created before this button

    await startTrial(user);
    await screen.findByTestId("dashboard");

    expect(requests).toEqual(["POST /api/v1/auth/register/studio-owner", "POST /api/v1/auth/login"]);
    expect(sent).toEqual([{
      studio: {
        name: "Ink & Soul Studio", slug: "ink-soul-studio", city: "Lisbon", addressLine1: "Rua Central 5",
        latitude: 38.7169, longitude: -9.1395, ownerEmail: "owner@test.com", countryCode: "AL", currency: "ALL",
        timezone: registrationTimezoneId("AL", undefined, undefined),
      },
      password: PASSWORD,
    }]);
    expect(store.getState().auth.role).toBe("owner");
    expect(store.getState().auth.token).toBeTruthy();
    // A missing refresh token here silently breaks silent-refresh on access-token expiry.
    expect(store.getState().auth.refreshToken).toBe("fake-refresh-token");
  });

  it("sends a typed NIPT in capitals", async () => {
    const sent = captureSignUp();
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);
    await fill(user, niptField(), "l01234567a");

    await startTrial(user);
    await screen.findByTestId("dashboard");

    expect(sent[0].studio.nipt).toBe("L01234567A");
  });

  it("with Google: sends their token instead of a password, and signs in with it", async () => {
    const sent = captureSignUp();
    const user = userEvent.setup({ delay: null });
    renderPage();
    await user.click(screen.getByRole("button", { name: "Continue with Google" }));
    await next(user);
    await screen.findByLabelText(/studio name/i);
    await fillStudio(user);

    await startTrial(user);
    await screen.findByTestId("dashboard");

    expect(requests).toEqual(["POST /api/v1/auth/register/studio-owner", "POST /api/v1/auth/oauth/login"]);
    expect(sent[0]).toMatchObject({ oAuthProvider: "google", oAuthIdToken: GOOGLE_TOKEN });
    expect(sent[0]).not.toHaveProperty("password");
    expect(sent[0].studio.ownerEmail).toBe("google-owner@test.com");
  });

  it("includes the time zone of the visitor when it belongs to the chosen country", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    const sent = captureSignUp();
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await waitFor(() => expect(country()).toHaveTextContent("Portugal"));
    await fillStudio(user);

    await startTrial(user);
    await screen.findByTestId("dashboard");

    expect(sent[0].studio).toMatchObject({ countryCode: "PT", timezone: "Europe/Lisbon" });
  });

  it("an email that already has an account: says so, and its link goes back to the email", async () => {
    captureSignUp(refuseWith("Username 'owner@test.com' is already taken."));
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);
    await startTrial(user);

    await user.click(await screen.findByRole("link", { name: REGISTER_COPY.emailTaken }));

    expect(emailField()).toHaveFocus();
    expect(emailField()).toHaveValue("owner@test.com");
    await next(user);
    expect(await screen.findByLabelText(/studio name/i)).toHaveValue("Ink & Soul Studio");
  });

  it("a Google sign-in that has run out: its link goes back to choose again", async () => {
    captureSignUp(refuseWith("Your Google sign-in has expired or isn't valid. Go back and sign in with Google again."));
    const user = userEvent.setup({ delay: null });
    renderPage();
    await user.click(screen.getByRole("button", { name: "Continue with Google" }));
    await next(user);
    await screen.findByLabelText(/studio name/i);
    await fillStudio(user);
    await startTrial(user);

    await user.click(await screen.findByRole("link", { name: /sign in with Google again/ }));

    expect(screen.getByRole("button", { name: "Continue with Google" })).toBeInTheDocument();
    expect(emailField()).not.toHaveAttribute("readonly");
  });

  it.each([
    ["another refusal, as the server worded it", refuseWith("Referral code has expired."), "Referral code has expired."],
    ["no answer", () => HttpResponse.error(), "Unable to reach the server. Please try again."],
  ])("shows %s in the same box, without links, and keeps the form", async (_, respond, message) => {
    captureSignUp(respond);
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);

    await startTrial(user);

    const summary = await screen.findByRole("alert");
    expect(summary).toHaveTextContent(message);
    expect(summary).toHaveFocus();
    expect(within(summary).queryByRole("link")).not.toBeInTheDocument();
    expect(nameField()).toHaveValue("Ink & Soul Studio");
  });

  it("created, but signing in fails: says the studio is ready and opens sign-in, never a second try", async () => {
    const sent = captureSignUp();
    server.use(http.post("http://localhost/api/v1/auth/login", () => HttpResponse.error()));
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);

    await startTrial(user);

    await screen.findByTestId("login");
    expect(toast.success).toHaveBeenCalledWith(REGISTER_COPY.signInAfter);
    expect(sent).toHaveLength(1);
    expect(sessionStorage.getItem(DRAFT_KEY)).toBeNull();
  });
});

// META-PIXEL §5.4: the one place that counts a sign-up. What it does with it, and for whom, is metaPixel.test.ts.
describe("RegisterStudioPage — a studio sign-up is counted once", () => {
  it.each(["email", "Google", "Apple"])("with %s: after the studio exists and before the sign-in", async (way) => {
    vi.mocked(trackStudioSignUp).mockImplementation(() => { requests.push("counted"); });
    const user = userEvent.setup({ delay: null });
    renderPage();
    if (way === "email") await fillAccount(user);
    else await user.click(screen.getByRole("button", { name: `Continue with ${way}` }));
    await next(user);
    await screen.findByLabelText(/studio name/i);
    await fillStudio(user);
    expect(trackStudioSignUp).not.toHaveBeenCalled();

    await startTrial(user);
    await screen.findByTestId("dashboard");

    expect(requests).toEqual([
      "POST /api/v1/auth/register/studio-owner", "counted", way === "email" ? "POST /api/v1/auth/login" : "POST /api/v1/auth/oauth/login",
    ]);
  });

  it("not when the server refuses it", async () => {
    captureSignUp(refuseWith("Referral code has expired."));
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);
    await startTrial(user);
    await screen.findByRole("alert");
    expect(trackStudioSignUp).not.toHaveBeenCalled();
  });

  it("not for an independent artist", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await chooseSolo(user);
    await fillSolo(user);
    await createMyAccount(user);
    await screen.findByTestId("dashboard");
    expect(trackStudioSignUp).not.toHaveBeenCalled();
  });

  it("a broken Meta script can't stop it: the owner still arrives on the dashboard", async () => {
    const real = await vi.importActual<typeof import("@/shared/ads/metaPixel")>("@/shared/ads/metaPixel");
    vi.mocked(trackStudioSignUp).mockImplementation(real.trackStudioSignUp);
    const broken = vi.fn(() => { throw new Error("broken"); });
    window.fbq = Object.assign(broken, { callMethod: broken, queue: [], push: broken, loaded: true, version: "2.0" }) as unknown as typeof window.fbq;
    document.cookie = "tattooos_ad_cookies=allow; Path=/";
    window.history.pushState(null, "", "/register");
    try {
      const user = userEvent.setup({ delay: null });
      renderPage();
      await goToStudioStep(user);
      await fillStudio(user);
      await startTrial(user);
      await screen.findByTestId("dashboard");
      expect(broken).toHaveBeenCalledExactlyOnceWith("track", "CompleteRegistration");
    } finally {
      delete window.fbq;
      document.cookie = "tattooos_ad_cookies=; Path=/; Max-Age=0";
      window.history.pushState(null, "", "/");
    }
  });
});

describe("RegisterStudioPage — a referral code", () => {
  const DAY = 86_400_000;
  function plansWithOfferEnding(endsAtUtc: string): PublicPlanResponse[] {
    return [{
      name: "Solo", currency: "ALL", prices: [{ interval: "Monthly", price: 2000 }], yearlyMonthsFree: null,
      allowBrandingRemoval: false, allowMarketingCampaigns: false, allowApiAccess: false, maxArtists: 1,
      maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: null, maxLocations: null,
      offer: { percentOff: 80, endsAtUtc, prices: [{ interval: "Monthly", price: 400 }] },
    } as PublicPlanResponse];
  }

  it("in the link: says the code was added and, unchecked, what it gives if valid", () => {
    renderPage("/register?ref=PROMO50");

    const notice = screen.getByTestId("referral-signup-notice");
    expect(notice).toHaveTextContent("Referral code added. If it's valid, you get 44 days free instead of 14.");
    // Nothing checks the code before registering, so the page never claims it was applied.
    expect(notice).not.toHaveTextContent(/Referral code applied/);
    expect(screen.queryByTestId("referral-signup-offer-line")).not.toBeInTheDocument();
  });

  it("none in the link: no notice", () => {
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

  it("is sent with the studio, then forgotten, and the real trial length is said", async () => {
    const sent = captureSignUp(() =>
      HttpResponse.json({ ...STUDIO_RESPONSE, trialExpiresAt: new Date(Date.now() + 44 * DAY).toISOString() }, { status: 201 }));
    const user = userEvent.setup({ delay: null });
    const store = renderPage("/register?ref=PROMO50");
    await goToStudioStep(user);
    await fillStudio(user);

    await startTrial(user);
    await screen.findByTestId("dashboard");

    expect(sent[0].studio.referralCode).toBe("PROMO50");
    expect(toast.success).toHaveBeenCalledWith("Referral code applied: you get 44 days free.");
    expect(store.getState().auth.pendingReferralCode).toBeNull();
  });
});

describe("RegisterStudioPage — country and currency", () => {
  it("starts as Albania, with the lek named in words", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    expect(country()).toHaveTextContent("Albania");
    expect(currency()).toHaveTextContent(/^Albanian lek — ALL$/);
  });

  it("moves to the visitor's country when no address is typed", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    await waitFor(() => expect(country()).toHaveTextContent("Portugal"));
  });

  it("offers only Albanian Lek (ALL) then Euro (EUR)", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    await user.click(currency());

    expect((await screen.findAllByRole("option")).map((o) => o.textContent)).toEqual(["Albanian Lek (ALL)", "Euro (EUR)"]);
  });

  it("an address found in Italy preselects Italy and the euro", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);

    act(() => capturedOnResolved?.({ lat: 41.9028, lng: 12.4964, city: "Rome", countryCode: "IT" }));

    await waitFor(() => expect(country()).toHaveTextContent("Italy"));
    expect(currency()).toHaveTextContent("Euro — EUR");
  });

  it("a currency picked by hand survives a later country change", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await user.click(currency());
    await user.click(await screen.findByRole("option", { name: /Euro \(EUR\)/i }));

    // Poland's default would be ALL.
    act(() => capturedOnResolved?.({ lat: 52.2297, lng: 21.0122, city: "Warsaw", countryCode: "PL" }));

    await waitFor(() => expect(country()).toHaveTextContent("Poland"));
    expect(currency()).toHaveTextContent("EUR");
  });
});

describe("RegisterStudioPage — independent artist", () => {
  it("asks who is signing up with two radio buttons, the studio first", () => {
    renderPage();

    const group = screen.getByRole("group", { name: "Who's signing up?" });
    expect(within(group).getByRole("radio", { name: "I run a studio" })).toBeChecked();
    expect(within(group).getByRole("radio", { name: "I run a studio" }))
      .toHaveAccessibleDescription(`${TRIAL_DAYS} days to try every feature`);
    expect(within(group).getByRole("radio", { name: "I'm an independent artist" })).not.toBeChecked();
  });

  it("shows the short form, with nothing about a studio, ready for the browser to fill in", async () => {
    const user = userEvent.setup();
    renderPage();

    await chooseSolo(user);

    expect([screen.getByLabelText(/first name/i), screen.getByLabelText(/last name/i), emailField(), passwordField(), confirmField()]
      .map((field) => field.getAttribute("autocomplete")))
      .toEqual(["given-name", "family-name", "email", "new-password", "new-password"]);
    expect(screen.queryByLabelText(/studio name/i)).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/tax id/i)).not.toBeInTheDocument();
  });

  it("lists what is missing at the top, with links to the fields", async () => {
    const user = userEvent.setup();
    renderPage();
    await chooseSolo(user);

    await createMyAccount(user);

    expect(await screen.findByRole("alert")).toHaveFocus();
    expect(summaryLinks()).toEqual([
      "First name is required -> #solo-firstName", "Last name is required -> #solo-lastName",
      "Email is required -> #solo-email", "Password must be at least 8 characters -> #solo-password",
    ]);
  });

  it("refuses passwords that differ", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await chooseSolo(user);
    await fillSolo(user, "Different1!");

    await createMyAccount(user);

    expect(await screen.findByRole("link", { name: "Passwords do not match" })).toBeInTheDocument();
  });

  it("registers through its own endpoint, as before, and opens the dashboard", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    let body: Record<string, unknown> | null = null;
    server.use(http.post("http://localhost/api/v1/auth/register/solo-artist", async ({ request }) => {
      body = (await request.json()) as Record<string, unknown>;
      return new HttpResponse(null, { status: 204 });
    }));
    const user = userEvent.setup({ delay: null });
    const store = renderPage();
    await chooseSolo(user);
    await fillSolo(user);

    await createMyAccount(user);
    await screen.findByTestId("dashboard");

    expect(requests).toEqual(["POST /api/v1/auth/register/solo-artist", "POST /api/v1/auth/login"]);
    expect(body).toEqual({
      firstName: "Jane", lastName: "Doe", email: "jane@test.com", password: PASSWORD,
      countryCode: "PT", currency: "ALL", timezone: "Europe/Lisbon",
    });
    expect(store.getState().auth.role).toBe("owner");
    expect(store.getState().auth.refreshToken).toBe("fake-refresh-token");
    expect(sessionStorage.getItem(DRAFT_KEY)).toBeNull();
  });

  it("shows the server's refusal in the box at the top", async () => {
    server.use(http.post("http://localhost/api/v1/auth/register/solo-artist", refuseWith("Email already registered.", 409)));
    const user = userEvent.setup({ delay: null });
    renderPage();
    await chooseSolo(user);
    await fillSolo(user);

    await createMyAccount(user);

    expect(await screen.findByRole("alert")).toHaveTextContent("Email already registered.");
  });

  it("the country is where the visitor is, or a guess from the browser's language", async () => {
    mockVisitorGeo = { countryCode: "PT", timeZone: "Europe/Lisbon" };
    const user = userEvent.setup();
    renderPage();
    await chooseSolo(user);
    await user.click(screen.getByRole("button", { name: /change currency/i }));
    await waitFor(() => expect(country()).toHaveTextContent("Portugal"));

    cleanup();
    sessionStorage.clear();
    mockVisitorGeo = NO_VISITOR_GEO;
    renderPage();
    await chooseSolo(user);
    await user.click(screen.getByRole("button", { name: /change currency/i }));
    // jsdom's navigator.language is en-US, so the guess is the United States.
    expect(country()).toHaveTextContent("United States");
  });

  it("switching back and forth keeps what was typed in each form", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await fill(user, emailField(), "owner@test.com");
    await chooseSolo(user);
    expect(emailField()).toHaveValue("");
    await fill(user, screen.getByLabelText(/first name/i), "Jane");

    await user.click(screen.getByRole("radio", { name: "I run a studio" }));
    expect(emailField()).toHaveValue("owner@test.com");
    await chooseSolo(user);
    expect(screen.getByLabelText(/first name/i)).toHaveValue("Jane");
  });
});

describe("RegisterStudioPage — what was typed survives a refresh", () => {
  it("comes back on step 1 with the email and the studio, but never the password", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);
    await fill(user, niptField(), "L01234567A");
    await waitFor(() => expect(sessionStorage.getItem(DRAFT_KEY)).toContain("L01234567A"));
    expect(sessionStorage.getItem(DRAFT_KEY)).not.toContain(PASSWORD);
    expect(sessionStorage.getItem(DRAFT_KEY)).not.toMatch(/password|oauth|token/i);

    cleanup(); // a refresh: everything in memory is gone
    renderPage();

    expect(screen.getByText("Step 1 of 2")).toBeInTheDocument();
    expect(emailField()).toHaveValue("owner@test.com");
    expect(passwordField()).toHaveValue("");
    await fill(user, passwordField(), PASSWORD);
    await fill(user, confirmField(), PASSWORD);
    await next(user);
    expect(await screen.findByLabelText(/studio name/i)).toHaveValue("Ink & Soul Studio");
    expect(webAddressField()).toHaveValue("ink-soul-studio");
    expect(addressField()).toHaveValue("Rua Central 5");
    expect(cityField()).toHaveValue("Lisbon");
    expect(niptField()).toHaveValue("L01234567A");
    expect(screen.getByTestId("mock-pin")).toHaveTextContent("38.7169,-9.1395");
  });

  it("is saved at once when the page goes away, without waiting for a pause in typing", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await fill(user, emailField(), "owner@test.com");

    window.dispatchEvent(new Event("pagehide"));

    expect(sessionStorage.getItem(DRAFT_KEY)).toContain("owner@test.com");
  });

  it("keeps a web address, city, country and currency set by hand", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fill(user, nameField(), "My Studio");
    await user.clear(webAddressField());
    await user.type(webAddressField(), "ink-tirana");
    await fill(user, cityField(), "Kamëz");
    await user.click(currency());
    await user.click(await screen.findByRole("option", { name: /Euro \(EUR\)/i }));

    cleanup();
    renderPage();
    await fill(user, passwordField(), PASSWORD);
    await fill(user, confirmField(), PASSWORD);
    await next(user);
    await user.type(await screen.findByLabelText(/studio name/i), " 2");
    await user.click(screen.getByTestId("mock-location-picker"));

    expect(webAddressField()).toHaveValue("ink-tirana");
    expect(cityField()).toHaveValue("Kamëz");
    expect(currency()).toHaveTextContent("EUR");
  });

  it("comes back for an independent artist too, in their form", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await chooseSolo(user);
    await fillSolo(user);

    cleanup();
    renderPage();

    expect(screen.getByRole("radio", { name: "I'm an independent artist" })).toBeChecked();
    expect(screen.getByLabelText(/first name/i)).toHaveValue("Jane");
    expect(emailField()).toHaveValue("jane@test.com");
    expect(passwordField()).toHaveValue("");
  });

  it("is gone after signing up", async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();
    await goToStudioStep(user);
    await fillStudio(user);
    window.dispatchEvent(new Event("pagehide"));
    expect(sessionStorage.getItem(DRAFT_KEY)).not.toBeNull();

    await startTrial(user);
    await screen.findByTestId("dashboard");

    expect(sessionStorage.getItem(DRAFT_KEY)).toBeNull();
    window.dispatchEvent(new Event("pagehide"));
    expect(sessionStorage.getItem(DRAFT_KEY)).toBeNull();
  });

  it.each(["not json", '{"mode":"studio"}', '{"mode":"x","email":5}'])("ignores a stored value it can't read: %s", (stored) => {
    sessionStorage.setItem(DRAFT_KEY, stored);

    renderPage();

    expect(emailField()).toHaveValue("");
  });

  it("works without it when the browser blocks storage", async () => {
    const blocked = () => { throw new DOMException("blocked", "SecurityError"); };
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(blocked);
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(blocked);
    vi.spyOn(Storage.prototype, "removeItem").mockImplementation(blocked);
    try {
      const user = userEvent.setup({ delay: null });
      renderPage();
      await goToStudioStep(user);
      window.dispatchEvent(new Event("pagehide"));
      expect(nameField()).toBeInTheDocument();
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    } finally {
      vi.restoreAllMocks();
    }
  });
});
