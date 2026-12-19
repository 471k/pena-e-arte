import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Routes, Route, useNavigationType, useSearchParams } from "react-router-dom";
import { Provider }     from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer    from "@/features/auth/authSlice";
import { publicApi }  from "@/features/public/publicApi";
import { savedImagesApi } from "@/features/public/savedImagesApi";
import { DiscoverPage } from "@/features/public/components/DiscoverPage";

// ── Helpers ────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth: authReducer,
      [publicApi.reducerPath]:      publicApi.reducer,
      [savedImagesApi.reducerPath]: savedImagesApi.reducer,
    },
    middleware: (gd) => gd().concat(publicApi.middleware, savedImagesApi.middleware),
  });
}

function renderPage() {
  render(
    <Provider store={makeStore()}>
      <MemoryRouter>
        <DiscoverPage />
      </MemoryRouter>
    </Provider>,
  );
}

function makeAuthStore() {
  return configureStore({
    reducer: {
      auth: authReducer,
      [publicApi.reducerPath]:      publicApi.reducer,
      [savedImagesApi.reducerPath]: savedImagesApi.reducer,
    },
    middleware: (gd) => gd().concat(publicApi.middleware, savedImagesApi.middleware),
    preloadedState: {
      auth: {
        user:                { id: "u-1", email: "phi@test.com", name: "Phi" },
        token:               "fake-jwt-token",
        refreshToken:        null,
        tenantId:            "t-1",
        role:                "owner" as const,
        pendingReferralCode: null, impersonation: null,
      },
    },
  });
}

function CurrentSearch({ onRender }: { onRender: (s: string, navigationType: string) => void }) {
  const [params] = useSearchParams();
  const navigationType = useNavigationType();
  onRender(params.toString(), navigationType);
  return null;
}

function renderPageAt(initialPath: string, onSearchChange: (s: string, navigationType: string) => void) {
  render(
    <Provider store={makeStore()}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route
            path="/discover"
            element={<><DiscoverPage /><CurrentSearch onRender={onSearchChange} /></>}
          />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

function renderLoggedInPage() {
  render(
    <Provider store={makeAuthStore()}>
      <MemoryRouter>
        <DiscoverPage />
      </MemoryRouter>
    </Provider>,
  );
}

// Stub navigator.geolocation — simulate denied permission by default
Object.defineProperty(navigator, "geolocation", {
  value: {
    getCurrentPosition: vi.fn().mockImplementation((_success: unknown, error: ((e: unknown) => void) | undefined) => {
      if (error) error({ code: 1, message: "User denied geolocation" });
    }),
  },
  configurable: true,
});

// ── MSW ───────────────────────────────────────────────────────────────────

const STUDIOS = [
  {
    studioId:      "studio-1",
    name:          "Ink & Soul",
    slug:          "ink-soul",
    city:          "Lisbon",
    coverImageUrl: null,
    distanceKm:    2.4,
    artistCount:   3,
    averageRating: 4.5,
    reviewCount:   12,
  },
];

const server = setupServer(
  http.get("http://localhost/api/v1/public/studios/nearby", () =>
    HttpResponse.json(STUDIOS),
  ),
  // Portfolio feed returns empty by default in DiscoverPage tests
  http.get("http://localhost/api/v1/public/portfolio/feed", () =>
    HttpResponse.json([]),
  ),
  // PortfolioFeed calls saved-images/ids when the user is logged in.
  // In these tests auth.token is null, so skip=true, but handler avoids unhandled warnings.
  http.get("http://localhost/api/v1/saved-images/ids", () =>
    HttpResponse.json([]),
  ),
  // The search field's artist suggestions (REDESIGN-INK P2).
  http.get("http://localhost/api/v1/public/search/suggestions", () =>
    HttpResponse.json({ artists: [] }),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "warn" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helper: switch to Studios tab ─────────────────────────────────────────

async function switchToStudiosTab() {
  const user = userEvent.setup();
  const studiosTab = screen.getByRole("tab", { name: /studios/i });
  await user.click(studiosTab);
  return user;
}

// ── Tests ──────────────────────────────────────────────────────────────────

describe("DiscoverPage", () => {
  it("renders the portfolio and studios tabs", () => {
    renderPage();
    expect(screen.getByRole("tab", { name: /portfolio/i })).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: /studios/i })).toBeInTheDocument();
  });

  it("renders 'Map' nav link when unauthenticated", () => {
    renderPage();
    const header = document.querySelector("header")!;
    const navLinks = Array.from(header.querySelectorAll("a"));
    expect(navLinks.some((a) => /^map$/i.test(a.textContent?.trim() ?? ""))).toBe(true);
  });

  it("renders 'Sign in' nav link when unauthenticated", () => {
    renderPage();
    expect(screen.getByRole("link", { name: /^sign in$/i })).toBeInTheDocument();
  });

  // LP1 (2026-12-04): the header's bordered "Register studio" became "For studios" -> /features, styled by
  // tokens; the sign-up link stays in the footer (asserted below). The absence checks go by href, not by label, so a
  // change of wording can't empty them.
  it("'For studios' nav link points to /features with the bordered token style, and the header has no link to /register", () => {
    renderPage();
    const header = document.querySelector("header")!;
    const navLinks = Array.from(header.querySelectorAll("a")).filter((a) =>
      /^for studios$/i.test(a.textContent?.trim() ?? ""),
    );
    expect(navLinks).toHaveLength(1);
    const link = navLinks[0];
    expect(link).toHaveAttribute("href", "/features");
    expect(link.className).not.toMatch(/bg-foreground/);
    expect(link.className).not.toMatch(/bg-white/);
    expect(link.className).not.toMatch(/violet-/);
    expect(link.className).toMatch(/border-2/);
    expect(link.className).toMatch(/border-primary/);
    expect(header.querySelectorAll('a[href="/register"]')).toHaveLength(0);
  });

  it("does NOT render a PenLine icon inside the image placeholder area", () => {
    renderPage();
    const penLineElements = document.querySelectorAll("[data-lucide='pen-line']");
    expect(penLineElements).toHaveLength(0);
  });

  it("has one search field (REDESIGN-INK P2.4): a labelled combobox with its placeholder", () => {
    renderPage();
    const field = searchField();
    expect(field).toHaveAttribute("placeholder", "Fineline in Tirana");
    expect(within(screen.getByRole("search", { name: "Search studios" })).getAllByRole("combobox")).toHaveLength(1);
  });

  it("portfolio tab is active by default (aria-selected=true)", () => {
    renderPage();
    const portfolioTab = screen.getByRole("tab", { name: /portfolio/i });
    expect(portfolioTab).toHaveAttribute("aria-selected", "true");
    expect(portfolioTab.className).toMatch(/border-primary/);
    expect(portfolioTab.className).not.toMatch(/violet-/);
  });

  it("switching to studios tab makes it aria-selected and deselects portfolio", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole("tab", { name: /studios/i }));
    expect(screen.getByRole("tab", { name: /studios/i })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tab", { name: /portfolio/i })).toHaveAttribute("aria-selected", "false");
  });

  it("opens on the Studios tab when the URL has ?tab=studios", () => {
    renderPageAt("/discover?tab=studios", () => {});
    expect(screen.getByRole("tab", { name: /studios/i })).toHaveAttribute("aria-selected", "true");
  });

  it("switching to Studios tab updates the URL to ?tab=studios", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await user.click(screen.getByRole("tab", { name: /studios/i }));
    expect(search).toBe("tab=studios");
  });

  it("switching back to Portfolio tab removes the tab param from the URL", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?tab=studios", (s) => { search = s; });
    await user.click(screen.getByRole("tab", { name: /portfolio/i }));
    expect(search).toBe("");
  });

  it("renders the value-prop strip for logged-out users when location is Tirana (default fallback)", async () => {
    // Geolocation is denied in this suite → falls back to Tirana (LP3 D7) → locationName is non-empty
    // Hero only shows when !token && !locationName. Since geo is denied and locationName becomes
    // Tirana via fallback, the hero won't show after that. Test what IS shown instead.
    renderPage();
    // The value-prop strip (above tabs) should be present since token is null
    const strip = screen.getByText(/discover tattoo artists and studios near you/i);
    expect(strip).toBeInTheDocument();
  });

  it("footer renders copyright notice", () => {
    renderPage();
    expect(screen.getByText(/© \d{4} TattooOS/i)).toBeInTheDocument();
  });

  it("footer renders Map link for unauthenticated users", () => {
    renderPage();
    const footer = document.querySelector("footer")!;
    const links  = Array.from(footer.querySelectorAll("a")).map((a) => a.textContent?.trim());
    expect(links).toContain("Map");
    expect(links).not.toContain("Discover");
  });

  it("footer renders 'Start free trial' for unauthenticated users", () => {
    renderPage();
    const footer = document.querySelector("footer")!;
    const links  = Array.from(footer.querySelectorAll("a")).map((a) => a.textContent?.trim());
    expect(links).toContain("Start free trial");
    const register = Array.from(footer.querySelectorAll("a")).find((a) => a.textContent?.trim() === "Start free trial");
    expect(register).toHaveAttribute("href", "/register");
  });

  it("the intro's main button reads 'Start your free trial' and goes to /register", () => {
    // The intro shows only while the location request is unanswered: a secure context and a visitor who hasn't decided.
    vi.mocked(navigator.geolocation.getCurrentPosition).mockImplementationOnce(() => {});
    Object.defineProperty(window, "isSecureContext", { value: true, configurable: true });
    try {
      renderPage();
      const intro = screen.getByRole("region", { name: "Discover tattoo artists near you" });
      const button = within(intro).getByRole("link", { name: "Start your free trial" });
      expect(button).toHaveAttribute("href", "/register");
      expect(button.className).toContain("bg-primary");
    } finally {
      Object.defineProperty(window, "isSecureContext", { value: false, configurable: true });
    }
  });

  it("renders the studio name in the card after switching to Studios tab", async () => {
    renderPage();
    await switchToStudiosTab();
    expect(await screen.findByText("Ink & Soul")).toBeInTheDocument();
  });

  it("renders star rating when reviewCount > 0 (Studios tab)", async () => {
    renderPage();
    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    expect(screen.getByRole("img", { name: /rating/i })).toBeInTheDocument();
    expect(screen.getByText("(12)")).toBeInTheDocument();
  });

  it("renders 'No reviews yet' when reviewCount is 0 (Studios tab)", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/studios/nearby", () =>
        HttpResponse.json([{ ...STUDIOS[0], reviewCount: 0, averageRating: null }]),
      ),
    );
    renderPage();
    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    expect(screen.getByText(/no reviews yet/i)).toBeInTheDocument();
  });

  it("result count has aria-live=polite (Studios tab)", async () => {
    renderPage();
    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    const count = screen.getByText(/\d+ studio.*near/i);
    expect(count).toHaveAttribute("aria-live", "polite");
  });

  it("result count includes the location reference (Studios tab)", async () => {
    renderPage();
    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    expect(screen.getByText(/1 studio near/i)).toBeInTheDocument();
  });

  it("empty state renders when API returns no studios (Studios tab)", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/studios/nearby", () =>
        HttpResponse.json([]),
      ),
    );
    renderPage();
    await switchToStudiosTab();
    expect(await screen.findByText(/no studios found nearby/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Start your free trial →" })).toHaveAttribute("href", "/register");
  });

  it("portfolio skeleton renders while portfolio feed is loading", () => {
    renderPage();
    // Default tab is Portfolio; feed starts loading immediately
    expect(screen.getByLabelText("Loading portfolio")).toBeInTheDocument();
  });

  it("search button is accessible", () => {
    renderPage();
    expect(screen.getByRole("button", { name: "Search" })).toBeInTheDocument();
  });

  it("search error shows when Nominatim returns no results", async () => {
    server.use(
      http.get("https://nominatim.openstreetmap.org/search", () =>
        HttpResponse.json([]),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(searchField(), "tattoo in Ksamil");
    await user.click(screen.getByRole("button", { name: "Search" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/location not found/i);
  });

  // ── The words of a search (P2: the old "What" field's keyword) ─────────────

  it("keeps the one field on the Studios tab too", async () => {
    renderPage();
    await switchToStudiosTab();
    expect(searchField()).toBeInTheDocument();
  });

  it("sends the search's words as the feed's search param when the search runs, not per keystroke", async () => {
    const feedUrls: string[] = [];
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        feedUrls.push(request.url);
        return HttpResponse.json([]);
      }),
    );
    const user = userEvent.setup();
    renderPage();

    await user.type(searchField(), "dragon");
    await new Promise((r) => setTimeout(r, 500));
    expect(feedUrls.some((u) => new URL(u).searchParams.has("search"))).toBe(false);
    await user.keyboard("{Enter}");
    await waitFor(() => expect(feedUrls.some((u) => new URL(u).searchParams.get("search") === "dragon")).toBe(true));
  }, 10000);

  // ── Tab switching ───────────────────────────────────────────────────────

  it("defaults to Portfolio tab", () => {
    renderPage();
    const portfolioTab = screen.getByRole("tab", { name: /portfolio/i });
    expect(portfolioTab).toHaveAttribute("aria-selected", "true");
  });

  it("switches to Studios tab on click", async () => {
    const user = userEvent.setup();
    renderPage();
    const studiosTab = screen.getByRole("tab", { name: /studios/i });
    await user.click(studiosTab);
    expect(studiosTab).toHaveAttribute("aria-selected", "true");
  });
});

// ── LP3 PR-1: Tirana default and the search kept in the URL ────────────────────────────────────

function searchField(): HTMLElement {
  return screen.getByRole("combobox", { name: "Search styles, artists or cities" });
}

function styleChip(label: string): HTMLElement {
  return within(screen.getByRole("group", { name: /filter by tattoo style/i })).getByRole("radio", { name: label });
}

function nominatimSearch(onCall: (q: string) => void, results: unknown[] = [
  { lat: "41.3275", lon: "19.8187", display_name: "Durrës, Durrës County, Albania" },
]) {
  return http.get("https://nominatim.openstreetmap.org/search", ({ request }) => {
    onCall(new URL(request.url).searchParams.get("q") ?? "");
    return HttpResponse.json(results);
  });
}

describe("DiscoverPage — exactly one h1 in every state", () => {
  it("a signed-out visitor whose location is known gets one h1 (visually hidden: the design has no visible heading)", async () => {
    renderPage();
    // Geolocation is denied in this suite, so the page falls back to Tirana and the hero goes away.
    const heading = await screen.findByRole("heading", { level: 1, name: "Discover tattoo artists and studios" });

    expect(heading).toHaveClass("sr-only");
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.queryByRole("heading", { level: 1, name: "Discover tattoo artists near you" })).not.toBeInTheDocument();
  });

  it("a signed-in visitor gets one h1 from the first render, before any location is known", () => {
    renderLoggedInPage();

    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Discover tattoo artists and studios");
  });

  it("never renders two h1s: the hero's and the hidden one are either-or", async () => {
    renderPage();
    // First paint (hero or not), then after the location settles: one h1 each time.
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    await screen.findByRole("heading", { level: 1, name: "Discover tattoo artists and studios" });
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
  });

  it("on the Studios tab too", async () => {
    renderPageAt("/discover?tab=studios", () => {});

    await screen.findByRole("heading", { level: 1, name: "Discover tattoo artists and studios" });
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
  });
});

describe("DiscoverPage — Tirana default (LP3 D7)", () => {
  it("falls back to Tirana, Albania when geolocation fails, and asks for studios around it", async () => {
    let nearbyUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/studios/nearby", ({ request }) => {
        nearbyUrl = request.url;
        return HttpResponse.json(STUDIOS);
      }),
    );
    renderPage();
    expect(await screen.findByLabelText("Current location: Tirana, Albania")).toBeInTheDocument();
    expect(screen.queryByText(/lisbon/i)).not.toBeInTheDocument();

    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    const params = new URL(nearbyUrl).searchParams;
    expect(params.get("lat")).toBe("41.3275");
    expect(params.get("lng")).toBe("19.8187");
    expect(screen.getByText(/1 studio near/i)).toHaveTextContent("Tirana, Albania");
  });
});

describe("DiscoverPage — search in the URL (LP3 D11)", () => {
  it("?q= fills the field and the first feed request already carries it", async () => {
    const feedUrls: string[] = [];
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        feedUrls.push(request.url);
        return HttpResponse.json([]);
      }),
    );
    renderPageAt("/discover?q=dragon", () => {});

    expect(searchField()).toHaveValue("dragon");
    await waitFor(() => expect(feedUrls.length).toBeGreaterThan(0));
    expect(new URL(feedUrls[0]).searchParams.get("search")).toBe("dragon");
  });

  it("?where= geocodes that text once on load, uses the result, and doesn't ask the browser for a location", async () => {
    const geocoded: string[] = [];
    server.use(nominatimSearch((q) => geocoded.push(q)));
    const geoSpy = vi.mocked(navigator.geolocation.getCurrentPosition);
    geoSpy.mockClear();
    // jsdom isn't a secure context, so Discover would never ask for a location anyway; make it one, so this
    // checks that ?where= is what stops the request.
    Object.defineProperty(window, "isSecureContext", { value: true, configurable: true });
    try {
      renderPageAt("/discover?where=Durr%C3%ABs", () => {});

      expect(await screen.findByLabelText("Current location: Durrës, Durrës County")).toBeInTheDocument();
      expect(geocoded).toEqual(["Durrës"]);
      expect(geoSpy).not.toHaveBeenCalled();
    } finally {
      Object.defineProperty(window, "isSecureContext", { value: false, configurable: true });
    }
  });

  it("without ?where= in a secure context, Discover still asks the browser for a location", async () => {
    const geoSpy = vi.mocked(navigator.geolocation.getCurrentPosition);
    geoSpy.mockClear();
    Object.defineProperty(window, "isSecureContext", { value: true, configurable: true });
    try {
      renderPageAt("/discover", () => {});
      expect(geoSpy).toHaveBeenCalledTimes(1);
      expect(await screen.findByLabelText("Current location: Tirana, Albania")).toBeInTheDocument();
    } finally {
      Object.defineProperty(window, "isSecureContext", { value: false, configurable: true });
    }
  });

  it("?where= that can't be found shows the error and falls back to Tirana", async () => {
    server.use(nominatimSearch(() => {}, []));
    renderPageAt("/discover?where=Nowhere", () => {});

    expect(await screen.findByRole("alert")).toHaveTextContent(/location not found/i);
    expect(await screen.findByLabelText("Current location: Tirana, Albania")).toBeInTheDocument();
  });

  it("?style= with a known style turns its chip on and filters the feed", async () => {
    let feedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        feedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderPageAt("/discover?style=fineline", () => {});

    expect(styleChip("Fineline")).toHaveAttribute("aria-checked", "true");
    expect(searchField()).toHaveValue("Fineline");
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Fineline");
    await waitFor(() => expect(new URL(feedUrl).searchParams.get("style")).toBe("fineline"));
    // P2.6: a search with a style that finds nothing shows the no-results block.
    expect(await screen.findByRole("heading", { level: 2, name: "No studios do Fineline yet" })).toBeInTheDocument();
  });

  it("?style= with an unknown value is ignored", async () => {
    renderPageAt("/discover?style=%3Cscript%3E", () => {});
    expect(styleChip("All")).toHaveAttribute("aria-checked", "true");
    expect(await screen.findByText("No portfolio work yet")).toBeInTheDocument();
  });

  it("?tab=studios still opens the Studios tab alongside the search params", () => {
    renderPageAt("/discover?tab=studios&q=dragon", () => {});
    expect(screen.getByRole("tab", { name: /studios/i })).toHaveAttribute("aria-selected", "true");
  });

  it("a search writes ?q= with replace, and the words chip's ✕ drops q but keeps tab and style", async () => {
    const user = userEvent.setup();
    let search = "";
    let navigationType = "";
    renderPageAt("/discover?style=realism&tab=studios", (s, n) => { search = s; navigationType = n; });

    const field = searchField();
    expect(field).toHaveValue("Realism");
    await user.type(field, " koi fish{Enter}");
    expect(new URLSearchParams(search).get("q")).toBe("koi fish");
    expect(new URLSearchParams(search).get("style")).toBe("realism");
    expect(navigationType).toBe("REPLACE");

    await user.click(screen.getByRole("button", { name: "Remove words: koi fish" }));
    expect(new URLSearchParams(search).has("q")).toBe(false);
    expect(new URLSearchParams(search).get("style")).toBe("realism");
    expect(new URLSearchParams(search).get("tab")).toBe("studios");
    expect(field).toHaveValue("Realism");
  });

  it("a style chip click writes ?style=, and 'All' removes it", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });

    await user.click(styleChip("Japanese"));
    expect(search).toBe("style=japanese");
    await user.click(styleChip("All"));
    expect(search).toBe("");
  });

  it("'Browse all studios' on a style-filtered empty feed clears ?style= (P2.6)", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?style=watercolor", (s) => { search = s; });

    const link = await screen.findByRole("link", { name: "Browse all studios" });
    expect(link).toHaveAttribute("href", "/discover");
    await user.click(link);
    expect(search).toBe("");
    expect(styleChip("All")).toHaveAttribute("aria-checked", "true");
    expect(searchField()).toHaveValue("");
  });

  it("a city search writes ?where= with replace", async () => {
    server.use(nominatimSearch(() => {}));
    const user = userEvent.setup();
    let search = "";
    let navigationType = "";
    renderPageAt("/discover?tab=studios", (s, n) => { search = s; navigationType = n; });

    await user.type(searchField(), "Durres");
    await user.click(screen.getByRole("button", { name: "Search" }));
    await waitFor(() => expect(new URLSearchParams(search).get("where")).toBe("Durrës"));
    expect(new URLSearchParams(search).get("tab")).toBe("studios");
    expect(navigationType).toBe("REPLACE");
  });

  it("an old link's ?q=fineline&where=Tirana reads as a style and a city: field, chips, h1 and feed", async () => {
    server.use(nominatimSearch(() => {}, [{ lat: "41.3275", lon: "19.8187", display_name: "Tirana, Tirana County, Albania" }]));
    const feedUrls: string[] = [];
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        feedUrls.push(request.url);
        return HttpResponse.json([]);
      }),
    );
    renderPageAt("/discover?q=fineline&where=Tirana", () => {});

    expect(searchField()).toHaveValue("Fineline in Tirana");
    const chips = screen.getByRole("list", { name: "Understood as" });
    expect(within(chips).getAllByRole("button").map((b) => b.getAttribute("aria-label")))
      .toEqual(["Remove style: Fineline", "Remove city: Tirana"]);
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Fineline in Tirana");
    expect(styleChip("Fineline")).toHaveAttribute("aria-checked", "true");
    await waitFor(() => expect(feedUrls.length).toBeGreaterThan(0));
    for (const url of feedUrls) expect(new URL(url).searchParams.has("search")).toBe(false);
  });

  it.each([
    ["style=blackwork&where=Durr%C3%ABs", "Blackwork in Durrës"],
    ["style=japanese", "Japanese"],
    ["where=Elbasan", "Studios in Elbasan"],
  ])("the h1 reads the search: ?%s is %s", (query, title) => {
    server.use(nominatimSearch(() => {}));
    renderPageAt(`/discover?${query}`, () => {});
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent(title);
  });

  it("a style chip in the feed changes the field's text too", async () => {
    const user = userEvent.setup();
    renderPageAt("/discover?q=koi", () => {});
    await user.click(styleChip("Japanese"));
    expect(searchField()).toHaveValue("Japanese koi");
  });

  // Marketing R3 (19 Dec 2026): says what to do. One search has one style, so "the style", never "Styles".
  it.each([
    ["style=blackwork&q=koi", "the style and your words"],
    ["style=blackwork", "the style"],
    ["q=koi", "your words"],
  ])("the Studios tab says to filter by what it left out on the Portfolio tab (%s)", async (query, what) => {
    server.use(nominatimSearch(() => {}));
    renderPageAt(`/discover?tab=studios&${query}&where=Durr%C3%ABs`, () => {});
    expect(await screen.findByTestId("studios-scope-line"))
      .toHaveTextContent(`Showing every studio in Durrës. To filter by ${what}, open the Portfolio tab.`);
  });

  it("no results for a style and a city: the heading and three ways out (P2.6)", async () => {
    server.use(
      nominatimSearch(() => {}, [{ lat: "41.11", lon: "20.08", display_name: "Elbasan, Elbasan County, Albania" }]),
      http.get("http://localhost/api/v1/public/studios/nearby", () => HttpResponse.json([])),
    );
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?tab=studios&style=japanese&where=Elbasan", (s) => { search = s; });

    const block = await screen.findByTestId("no-search-results");
    expect(within(block).getByRole("heading", { level: 2 })).toHaveTextContent("No studios in Elbasan do Japanese yet");
    expect(within(block).getByText("TattooOS is new, so studios are still joining. Try one of these instead.")).toBeInTheDocument();
    const links = within(block).getAllByRole("link");
    expect(links.map((l) => [l.textContent, l.getAttribute("href")])).toEqual([
      ["Japanese in every city", "/discover?style=japanese"],
      ["Every studio in Elbasan", "/discover?where=Elbasan"],
      ["Browse all studios", "/discover"],
    ]);
    // The drawing is decorative: alt="" takes it out of the accessibility tree.
    expect(block.querySelector('img[src$="japanese-480.webp"]')).toHaveAttribute("alt", "");
    expect(within(block).queryByRole("img")).not.toBeInTheDocument();

    await user.click(within(block).getByRole("link", { name: "Every studio in Elbasan" }));
    expect(new URLSearchParams(search).has("style")).toBe(false);
    expect(new URLSearchParams(search).get("where")).toBe("Elbasan");
  });

  it("no results for a city alone: its own heading, and only Browse all studios", async () => {
    server.use(
      nominatimSearch(() => {}, [{ lat: "41.11", lon: "20.08", display_name: "Elbasan, Elbasan County, Albania" }]),
      http.get("http://localhost/api/v1/public/studios/nearby", () => HttpResponse.json([])),
    );
    renderPageAt("/discover?tab=studios&where=Elbasan", () => {});
    const block = await screen.findByTestId("no-search-results");
    expect(within(block).getByRole("heading", { level: 2 })).toHaveTextContent("No studios in Elbasan yet");
    expect(within(block).getAllByRole("link").map((l) => l.textContent)).toEqual(["Browse all studios"]);
  });

  it("a style kept in the URL survives a tab switch and back", async () => {
    const user = userEvent.setup();
    renderPageAt("/discover?style=geometric", () => {});

    await user.click(screen.getByRole("tab", { name: /studios/i }));
    await user.click(screen.getByRole("tab", { name: /portfolio/i }));
    expect(styleChip("Geometric")).toHaveAttribute("aria-checked", "true");
  });
});

describe("DiscoverPage — authenticated nav", () => {
  it("shows avatar button and hides 'Sign in' when authenticated", () => {
    renderLoggedInPage();
    expect(screen.getByRole("button", { name: /account menu/i })).toBeInTheDocument();
    const header = document.querySelector("header")!;
    const navSignIn = Array.from(header.querySelectorAll("a")).find((a) =>
      /^sign in$/i.test(a.textContent?.trim() ?? "")
    );
    expect(navSignIn).toBeUndefined();
  });

  it("shows avatar initials derived from user name", () => {
    renderLoggedInPage();
    const avatarBtn = screen.getByRole("button", { name: /account menu/i });
    expect(avatarBtn.textContent).toBe("P");
  });

  it("hides the 'For studios' nav link and has no link to /register when authenticated", () => {
    renderLoggedInPage();
    const header = document.querySelector("header")!;
    const ownerLinks = Array.from(header.querySelectorAll("a")).filter((a) =>
      /for studios/i.test(a.textContent ?? "") || a.getAttribute("href") === "/register"
    );
    expect(ownerLinks).toHaveLength(0);
  });

  it("opens account dropdown when avatar button is clicked", async () => {
    const user = userEvent.setup();
    renderLoggedInPage();
    await user.click(screen.getByRole("button", { name: /account menu/i }));
    expect(screen.getByRole("menu", { name: /account options/i })).toBeInTheDocument();
    expect(screen.getByRole("menuitem", { name: /dashboard/i })).toBeInTheDocument();
    expect(screen.getByRole("menuitem", { name: /sign out/i })).toBeInTheDocument();
  });

  it("has no sign-up link to /register when authenticated, in the footer or the intro", () => {
    renderLoggedInPage();
    expect(document.querySelector("footer")).not.toBeNull();
    expect(document.querySelectorAll('a[href="/register"]')).toHaveLength(0);
  });

  it("footer does not contain a circular 'Discover' link (unauthenticated)", () => {
    renderPage();
    const footer = document.querySelector("footer")!;
    const links  = Array.from(footer.querySelectorAll("a")).map((a) => a.textContent?.trim());
    expect(links).not.toContain("Discover");
  });

  it("avatar button has aria-expanded=false when dropdown is closed", () => {
    renderLoggedInPage();
    const btn = screen.getByRole("button", { name: /account menu/i });
    expect(btn).toHaveAttribute("aria-expanded", "false");
  });

  it("avatar button has aria-expanded=true when dropdown is open", async () => {
    const user = userEvent.setup();
    renderLoggedInPage();
    await user.click(screen.getByRole("button", { name: /account menu/i }));
    expect(screen.getByRole("button", { name: /account menu/i }))
      .toHaveAttribute("aria-expanded", "true");
  });
});
