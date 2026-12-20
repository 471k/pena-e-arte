import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { act, render, screen, cleanup, waitFor, within } from "@testing-library/react";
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

function renderAt(initialPath: string) {
  return render(
    <Provider store={makeStore()}>
      <MemoryRouter initialEntries={[initialPath]}>
        <DiscoverPage />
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
  const studiosTab = screen.getByRole("tab", { name: "Studios" });
  await user.click(studiosTab);
  return user;
}

// ── Tests ──────────────────────────────────────────────────────────────────

describe("DiscoverPage", () => {
  it("renders the Tattoo work and Studios tabs", () => {
    renderPage();
    expect(screen.getByRole("tab", { name: "Tattoo work" })).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: "Studios" })).toBeInTheDocument();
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
  it("'For studios' nav link points to /features as a plain outline, and the header has no link to /register", () => {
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
    // DISCOVER-FIXES 5.2: the one filled violet on the page is the Search button.
    expect(link.className).toMatch(/border-border/);
    expect(link.className).not.toMatch(/primary/);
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
    expect(field).toHaveAttribute("placeholder", "e.g. fineline in Tirana");
    expect(within(screen.getByRole("search", { name: "Search studios" })).getAllByRole("combobox")).toHaveLength(1);
  });

  it("portfolio tab is active by default (aria-selected=true)", () => {
    renderPage();
    const portfolioTab = screen.getByRole("tab", { name: "Tattoo work" });
    expect(portfolioTab).toHaveAttribute("aria-selected", "true");
    expect(portfolioTab.className).toMatch(/border-primary/);
    expect(portfolioTab.className).not.toMatch(/violet-/);
  });

  it("switching to studios tab makes it aria-selected and deselects portfolio", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(screen.getByRole("tab", { name: "Studios" }));
    expect(screen.getByRole("tab", { name: "Studios" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tab", { name: "Tattoo work" })).toHaveAttribute("aria-selected", "false");
  });

  it("opens on the Studios tab when the URL has ?tab=studios", () => {
    renderPageAt("/discover?tab=studios", () => {});
    expect(screen.getByRole("tab", { name: "Studios" })).toHaveAttribute("aria-selected", "true");
  });

  it("switching to Studios tab updates the URL to ?tab=studios", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await user.click(screen.getByRole("tab", { name: "Studios" }));
    expect(search).toBe("tab=studios");
  });

  it("switching back to the Tattoo work tab removes the tab param from the URL", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?tab=studios", (s) => { search = s; });
    await user.click(screen.getByRole("tab", { name: "Tattoo work" }));
    expect(search).toBe("");
  });

  it("has no value-prop strip or intro: the heading says what the page is for", () => {
    renderPage();
    expect(screen.queryByText(/discover tattoo artists/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/browse portfolios/i)).not.toBeInTheDocument();
  });

  it("footer renders copyright notice", () => {
    renderPage();
    expect(screen.getByText(/© \d{4} TattooOS/i)).toBeInTheDocument();
  });

  // D8: the shared footer, with the policy links Discover's own one never had.
  it("uses the site's shared footer", () => {
    renderPage();
    expect(document.querySelectorAll("footer")).toHaveLength(1);
    const footer = screen.getByRole("contentinfo", { name: "Site footer" });
    expect(within(footer).getByRole("link", { name: "Privacy Policy" })).toHaveAttribute("href", "/privacy");
    expect(within(footer).getByRole("link", { name: "Contact" })).toHaveAttribute("href", "/contact");
  });

  // D11: the studios' way in is one line after the results, on both tabs; never in the empty state.
  it.each(["/discover", "/discover?tab=studios"])("signed out, %s ends with the studio line, its one link to /register", async (path) => {
    renderPageAt(path, () => {});
    const links = Array.from(document.querySelectorAll('a[href="/register"]'));
    expect(links).toHaveLength(1);
    expect(links[0]).toHaveTextContent("Start your free trial");
    expect(links[0].parentElement).toHaveTextContent("Run a tattoo studio? Start your free trial");
    expect(links[0].closest("main")).not.toBeNull();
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

  it("the studio count is announced, names the place and drops the old distance sentence", async () => {
    renderPage();
    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    const count = screen.getByText("1 studio in Tirana");
    expect(count).toHaveAttribute("aria-live", "polite");
    expect(screen.queryByText(/within/i)).not.toBeInTheDocument();
    // D4: the distance is in the location picker; the tab has no menu of its own.
    expect(screen.queryByRole("combobox", { name: /radius/i })).not.toBeInTheDocument();
  });

  it("a full list of 40 studios is '40+': the API stops there", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/studios/nearby", () =>
        HttpResponse.json(Array.from({ length: 40 }, (_, i) => ({ ...STUDIOS[0], studioId: `s-${i}` })))),
    );
    renderPageAt("/discover?tab=studios", () => {});
    expect(await screen.findByText("40+ studios in Tirana")).toBeInTheDocument();
  });

  it("no studios anywhere: the empty state names the city and offers the tattoo work", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/studios/nearby", () =>
        HttpResponse.json([]),
      ),
    );
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?tab=studios", (s) => { search = s; });
    const empty = await screen.findByTestId("discover-empty");
    expect(within(empty).getByRole("heading", { level: 2, name: "No studios in Tirana yet" })).toBeInTheDocument();
    // Everywhere was just asked and is empty too, so "Studios anywhere" would lead nowhere.
    expect(within(empty).getAllByRole("button").map((b) => b.textContent)).toEqual(["See tattoo work"]);
    expect(empty.querySelector('a[href="/register"]')).toBeNull();

    await user.click(within(empty).getByRole("button", { name: "See tattoo work" }));
    expect(search).toBe("");
    expect(screen.getByRole("tab", { name: "Tattoo work" })).toHaveFocus();
  });

  it("studios that can't be loaded say so, and 'Try again' asks again", async () => {
    let fail = true;
    server.use(
      http.get("http://localhost/api/v1/public/studios/nearby", () =>
        fail ? new HttpResponse(null, { status: 500 }) : HttpResponse.json(STUDIOS)),
    );
    const user = userEvent.setup();
    renderPageAt("/discover?tab=studios", () => {});
    expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't load studios. Check your connection and try again.");
    expect(screen.queryByTestId("discover-empty")).not.toBeInTheDocument();
    fail = false;
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("Ink & Soul")).toBeInTheDocument();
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

  it("defaults to the Tattoo work tab", () => {
    renderPage();
    const portfolioTab = screen.getByRole("tab", { name: "Tattoo work" });
    expect(portfolioTab).toHaveAttribute("aria-selected", "true");
  });

  it("switches to Studios tab on click", async () => {
    const user = userEvent.setup();
    renderPage();
    const studiosTab = screen.getByRole("tab", { name: "Studios" });
    await user.click(studiosTab);
    expect(studiosTab).toHaveAttribute("aria-selected", "true");
  });
});

// ── LP3 PR-1: Tirana default and the search kept in the URL ────────────────────────────────────

function searchField(): HTMLElement {
  return screen.getByRole("combobox", { name: "Search styles, artists or cities" });
}

function styleChip(label: string): HTMLElement {
  return within(screen.getByRole("group", { name: "Style" })).getByRole("button", { name: label });
}

function locationButton(): HTMLElement {
  return screen.getByTestId("location-button");
}

function nominatimSearch(onCall: (q: string) => void, results: unknown[] = [
  { lat: "41.3275", lon: "19.8187", display_name: "Durrës, Durrës County, Albania" },
]) {
  return http.get("https://nominatim.openstreetmap.org/search", ({ request }) => {
    onCall(new URL(request.url).searchParams.get("q") ?? "");
    return HttpResponse.json(results);
  });
}

describe("DiscoverPage — one visible h1 in every state (DISCOVER-FIXES 5.3)", () => {
  it.each([
    ["/discover", "Find tattoo work"],
    ["/discover?tab=studios", "Find a studio"],
    ["/discover?style=blackwork", "Blackwork"],
  ])("%s has the h1 %s", (path, name) => {
    renderPageAt(path, () => {});
    const headings = screen.getAllByRole("heading", { level: 1 });
    expect(headings).toHaveLength(1);
    expect(headings[0]).toHaveTextContent(name);
    expect(headings[0]).not.toHaveClass("sr-only");
  });

  it("is the same signed in, and while the browser is still being asked for a location", () => {
    vi.mocked(navigator.geolocation.getCurrentPosition).mockImplementationOnce(() => {});
    Object.defineProperty(window, "isSecureContext", { value: true, configurable: true });
    try {
      renderLoggedInPage();
      expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
      expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Find tattoo work");
      expect(locationButton()).toHaveTextContent("Finding your location…");
    } finally {
      Object.defineProperty(window, "isSecureContext", { value: false, configurable: true });
    }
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
    expect(locationButton()).toHaveTextContent("Near Tirana · 50 km");
    expect(screen.queryByText(/lisbon/i)).not.toBeInTheDocument();

    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    const params = new URL(nearbyUrl).searchParams;
    expect(params.get("lat")).toBe("41.3275");
    expect(params.get("lng")).toBe("19.8187");
    expect(params.get("radiusKm")).toBe("50");
    expect(screen.getByText("1 studio in Tirana")).toBeInTheDocument();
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

      expect(locationButton()).toHaveTextContent("Near Durrës · 50 km");
      await waitFor(() => expect(geocoded).toEqual(["Durrës"]));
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
      await waitFor(() => expect(locationButton()).toHaveTextContent("Near Tirana · 50 km"));
      // Refused without the visitor having asked: no message, just the fallback city.
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    } finally {
      Object.defineProperty(window, "isSecureContext", { value: false, configurable: true });
    }
  });

  it("?where= that can't be found shows the error and falls back to Tirana", async () => {
    server.use(nominatimSearch(() => {}, []));
    renderPageAt("/discover?where=Nowhere", () => {});

    expect(await screen.findByRole("alert")).toHaveTextContent(/location not found/i);
    expect(locationButton()).toHaveTextContent("Near Tirana · 50 km");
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

    expect(styleChip("Fineline")).toHaveAttribute("aria-pressed", "true");
    expect(searchField()).toHaveValue("Fineline");
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Fineline");
    await waitFor(() => expect(new URL(feedUrl).searchParams.get("style")).toBe("fineline"));
    expect(await screen.findByRole("heading", { level: 2, name: "No Fineline work in Tirana yet" })).toBeInTheDocument();
  });

  it("?style= with an unknown value is ignored", async () => {
    renderPageAt("/discover?style=%3Cscript%3E", () => {});
    expect(styleChip("All styles")).toHaveAttribute("aria-pressed", "true");
    expect(await screen.findByText("No work in Tirana yet")).toBeInTheDocument();
  });

  it("?tab=studios still opens the Studios tab alongside the search params", () => {
    renderPageAt("/discover?tab=studios&q=dragon", () => {});
    expect(screen.getByRole("tab", { name: "Studios" })).toHaveAttribute("aria-selected", "true");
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

  it("a style chip click writes ?style=, and 'All styles' removes it", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });

    await user.click(styleChip("Japanese"));
    expect(search).toBe("style=japanese");
    await user.click(styleChip("All styles"));
    expect(search).toBe("");
  });

  it("with a style and no city, the empty state offers the style anywhere, every style here, and the studios", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?style=watercolor", (s) => { search = s; });

    const empty = await screen.findByTestId("discover-empty");
    expect(within(empty).getByText("TattooOS is new, so studios are still joining. Try one of these:")).toBeInTheDocument();
    expect(within(empty).getAllByRole("button").map((b) => b.textContent))
      .toEqual(["Watercolor anywhere", "Every style in Tirana", "Browse studios"]);
    expect(empty.querySelector('a[href="/register"]')).toBeNull();

    await user.click(within(empty).getByRole("button", { name: "Watercolor anywhere" }));
    expect(new URLSearchParams(search).get("km")).toBe("anywhere");
    expect(locationButton()).toHaveTextContent("Tirana · Anywhere");
    expect(await screen.findByRole("heading", { level: 2, name: "No Watercolor work yet" })).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Every style" }));
    expect(new URLSearchParams(search).has("style")).toBe(false);
    expect(searchField()).toHaveValue("");
    await user.click(await screen.findByRole("button", { name: "Browse studios" }));
    expect(screen.getByRole("tab", { name: "Studios" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("tab", { name: "Studios" })).toHaveFocus();
  });

  it("words that match nothing are named, and can be dropped", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?q=dragon", (s) => { search = s; });
    expect(await screen.findByRole("heading", { level: 2, name: "No work matching “dragon” yet" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Browse all work" }));
    expect(search).toBe("");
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
    expect(styleChip("Fineline")).toHaveAttribute("aria-pressed", "true");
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
  ])("the Studios tab says to filter by what it left out on the Tattoo work tab (%s)", async (query, what) => {
    server.use(nominatimSearch(() => {}));
    renderPageAt(`/discover?tab=studios&${query}&where=Durr%C3%ABs`, () => {});
    expect(await screen.findByTestId("studios-scope-line"))
      .toHaveTextContent(`Showing every studio in Durrës. To filter by ${what}, open the Tattoo work tab.`);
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
      ["Japanese in every city", "/discover?style=japanese&km=anywhere"],
      ["Every studio in Elbasan", "/discover?where=Elbasan"],
      ["Browse all studios", "/discover?km=anywhere"],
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

    await user.click(screen.getByRole("tab", { name: "Studios" }));
    await user.click(screen.getByRole("tab", { name: "Tattoo work" }));
    expect(styleChip("Geometric")).toHaveAttribute("aria-pressed", "true");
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

  it("has no sign-up link to /register when authenticated, anywhere on the page", () => {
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

// ── DISCOVER-FIXES Step 5 (19 Dec 2026) ─────────────────────────────────────────────────────────────────────────

const FEED = "http://localhost/api/v1/public/portfolio/feed";
const NEARBY = "http://localhost/api/v1/public/studios/nearby";

function work(id: string) {
  return {
    imageId: id, imageUrl: `https://example.com/${id}.jpg`, style: "blackwork", category: "fresh",
    artistName: "Ana Lima", artistSlug: "ana-lima", studioName: "Black Ink", studioSlug: "black-ink",
    averageRating: null, reviewCount: 0, imageAverageRating: null, imageReviewCount: 0, distanceKm: 210.4, viewCount: 1,
  };
}

/** The feed answers from the request, and every request is kept. */
function feedAnswers(answer: (params: URLSearchParams) => { items: unknown[]; total?: number }): URLSearchParams[] {
  const asked: URLSearchParams[] = [];
  server.use(http.get(FEED, ({ request }) => {
    const params = new URL(request.url).searchParams;
    asked.push(params);
    const { items, total } = answer(params);
    return HttpResponse.json(items, { headers: total === undefined ? {} : { "X-Total-Count": String(total) } });
  }));
  return asked;
}

/** Two works, both far away: nothing within 50 km, something everywhere. */
function onlyFarWork(): URLSearchParams[] {
  return feedAnswers((params) => (params.get("radiusKm") === "20000"
    ? { items: [work("far-1"), work("far-2")], total: 2 }
    : { items: [], total: 0 }));
}

async function inSecureContext(run: () => Promise<void>): Promise<void> {
  Object.defineProperty(window, "isSecureContext", { value: true, configurable: true });
  try {
    await run();
  } finally {
    Object.defineProperty(window, "isSecureContext", { value: false, configurable: true });
  }
}

describe("DiscoverPage — the location button and its picker (D4, D5)", () => {
  it("picking 25 km writes ?km=25, asks the feed for 25 km, and the focus comes back to the button", async () => {
    const asked = feedAnswers(() => ({ items: [work("a")], total: 1 }));
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    expect(asked[0].get("radiusKm")).toBe("50");

    await user.click(locationButton());
    const dialog = screen.getByRole("dialog", { name: "Where should we look?" });
    expect(within(dialog).getByLabelText("City or town")).toHaveValue("Tirana");
    const far = within(dialog).getByRole("radiogroup", { name: "How far" });
    expect(within(far).getAllByRole("radio").map((r) => r.parentElement?.textContent))
      .toEqual(["10 km", "25 km", "50 km", "100 km", "Anywhere"]);
    expect(within(far).getByRole("radio", { name: "50 km" })).toBeChecked();
    await user.click(within(far).getByRole("radio", { name: "25 km" }));
    await user.click(within(dialog).getByRole("button", { name: "Show results" }));

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(search).toBe("km=25");
    expect(locationButton()).toHaveTextContent("Near Tirana · 25 km");
    expect(locationButton()).toHaveFocus();
    await waitFor(() => expect(asked.at(-1)?.get("radiusKm")).toBe("25"));
  });

  it("a link with ?km= opens on that distance, on both tabs", async () => {
    const asked = feedAnswers(() => ({ items: [work("a")], total: 1 }));
    let nearbyUrl = "";
    server.use(http.get(NEARBY, ({ request }) => { nearbyUrl = request.url; return HttpResponse.json(STUDIOS); }));
    renderPageAt("/discover?km=100", () => {});
    expect(locationButton()).toHaveTextContent("Near Tirana · 100 km");
    await waitFor(() => expect(asked.at(-1)?.get("radiusKm")).toBe("100"));
    await switchToStudiosTab();
    await screen.findByText("Ink & Soul");
    expect(new URL(nearbyUrl).searchParams.get("radiusKm")).toBe("100");
  });

  it("a distance the picker doesn't offer is ignored", () => {
    renderPageAt("/discover?km=7", () => {});
    expect(locationButton()).toHaveTextContent("Near Tirana · 50 km");
  });

  it("Anywhere asks for 20,000 km around the same point, and the count says everywhere", async () => {
    const asked = feedAnswers(() => ({ items: [work("a")], total: 1 }));
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await user.click(locationButton());
    await user.click(screen.getByRole("radio", { name: "Anywhere" }));
    await user.click(screen.getByRole("button", { name: "Show results" }));
    expect(search).toBe("km=anywhere");
    await waitFor(() => expect(asked.at(-1)?.get("radiusKm")).toBe("20000"));
    expect(asked.at(-1)?.get("lat")).toBe("41.3275");
    expect(locationButton()).toHaveTextContent("Tirana · Anywhere");
    expect(await screen.findByText("1 work everywhere")).toBeInTheDocument();
  });

  it("Escape closes it, changes nothing and gives the focus back", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await user.click(locationButton());
    await user.click(screen.getByRole("radio", { name: "10 km" }));
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(search).toBe("");
    expect(locationButton()).toHaveFocus();
  });

  it("a city picked there is the search's city: address, field, heading and button, with its accents", async () => {
    const geocoded: string[] = [];
    server.use(nominatimSearch((q) => geocoded.push(q)));
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?style=fineline&tab=studios", (s) => { search = s; });
    await user.click(locationButton());
    const input = screen.getByLabelText("City or town");
    await user.clear(input);
    await user.type(input, "durres");
    await user.click(screen.getByRole("button", { name: "Show results" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(geocoded).toEqual(["Durrës"]);
    await waitFor(() => expect(Object.fromEntries(new URLSearchParams(search)))
      .toEqual({ style: "fineline", tab: "studios", where: "Durrës", km: "50" }));
    expect(searchField()).toHaveValue("Fineline in Durrës");
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Fineline in Durrës");
    expect(locationButton()).toHaveTextContent("Near Durrës · 50 km");
  });

  it("a city that isn't found keeps the picker open with the reason on the field", async () => {
    server.use(nominatimSearch(() => {}, []));
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await user.click(locationButton());
    const input = screen.getByLabelText("City or town");
    await user.clear(input);
    await user.type(input, "Nowhere{Enter}");
    expect(await screen.findByRole("alert")).toHaveTextContent("Location not found. Try a different city name.");
    expect(input).toHaveAccessibleDescription("Location not found. Try a different city name.");
    expect(input).toHaveFocus();
    expect(search).toBe("");
  });

  it("an empty city needs one, unless the distance is Anywhere", async () => {
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await user.click(locationButton());
    await user.clear(screen.getByLabelText("City or town"));
    await user.click(screen.getByRole("button", { name: "Show results" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Type a city or town, or choose Anywhere.");
    await user.click(screen.getByRole("radio", { name: "Anywhere" }));
    await user.click(screen.getByRole("button", { name: "Show results" }));
    expect(search).toBe("km=anywhere");
  });

  it("a city answer that comes after Cancel moves nothing", async () => {
    let answer: () => void = () => undefined;
    const mayAnswer = new Promise<void>((resolve) => { answer = resolve; });
    server.use(http.get("https://nominatim.openstreetmap.org/search", async () => {
      await mayAnswer;
      return HttpResponse.json([{ lat: "41.11", lon: "20.08", display_name: "Elbasan, Albania" }]);
    }));
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    await user.click(locationButton());
    const input = screen.getByLabelText("City or town");
    await user.clear(input);
    await user.type(input, "Elbasan{Enter}");
    await user.click(screen.getByRole("button", { name: "Cancel" }));
    answer();
    await new Promise((resolve) => setTimeout(resolve, 100));
    expect(search).toBe("");
    expect(locationButton()).toHaveTextContent("Near Tirana · 50 km");
  });

  it("'Use my location' is there only when the browser can be asked", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(locationButton());
    expect(screen.queryByRole("button", { name: "Use my location" })).not.toBeInTheDocument();
  });

  it("'Use my location' drops the city and uses the browser's point; unknown town is 'you', never Tirana", async () => {
    server.use(
      nominatimSearch(() => {}),
      http.get("https://nominatim.openstreetmap.org/reverse", () => new HttpResponse(null, { status: 503 })),
    );
    const asked = feedAnswers(() => ({ items: [work("a")], total: 1 }));
    vi.mocked(navigator.geolocation.getCurrentPosition).mockImplementationOnce((success) => {
      success({ coords: { latitude: 40.47, longitude: 19.49 } } as GeolocationPosition);
    });
    await inSecureContext(async () => {
      const user = userEvent.setup();
      let search = "";
      renderPageAt("/discover?where=Durr%C3%ABs", (s) => { search = s; });
      await user.click(locationButton());
      await user.click(screen.getByRole("button", { name: "Use my location" }));
      await waitFor(() => expect(locationButton()).toHaveTextContent("Near you · 50 km"));
      expect(new URLSearchParams(search).has("where")).toBe(false);
      await waitFor(() => expect(asked.at(-1)?.get("lat")).toBe("40.47"));
      expect(await screen.findByText("1 work near you")).toBeInTheDocument();
    });
  });

  it("a refusal after 'Use my location' is said, with the city shown instead", async () => {
    await inSecureContext(async () => {
      const user = userEvent.setup();
      renderPageAt("/discover", () => {});
      await user.click(locationButton());
      await user.click(screen.getByRole("button", { name: "Use my location" }));
      expect(await screen.findByRole("alert")).toHaveTextContent("We couldn't find your location, so you're seeing Tirana.");
    });
  });

  it("a city searched while the browser is still being asked wins over its late answer", async () => {
    server.use(nominatimSearch(() => {}));
    let late: PositionCallback = () => undefined;
    vi.mocked(navigator.geolocation.getCurrentPosition).mockImplementationOnce((success) => { late = success; });
    await inSecureContext(async () => {
      const user = userEvent.setup();
      renderPageAt("/discover", () => {});
      expect(locationButton()).toHaveTextContent("Finding your location…");
      await user.type(searchField(), "Durres{Enter}");
      await waitFor(() => expect(locationButton()).toHaveTextContent("Near Durrës · 50 km"));
      late({ coords: { latitude: 1, longitude: 2 } } as GeolocationPosition);
      await new Promise((resolve) => setTimeout(resolve, 50));
      expect(locationButton()).toHaveTextContent("Near Durrës · 50 km");
    });
  });

  it("words with no city search everywhere and the button says so; a chosen distance is kept", async () => {
    const asked = feedAnswers(() => ({ items: [], total: 0 }));
    const { unmount } = renderAt("/discover?q=dragon");
    expect(locationButton()).toHaveTextContent("Tirana · Anywhere");
    await waitFor(() => expect(asked.at(-1)?.get("radiusKm")).toBe("20000"));
    unmount();
    renderAt("/discover?q=dragon&km=50");
    expect(locationButton()).toHaveTextContent("Near Tirana · 50 km");
    await waitFor(() => expect(asked.at(-1)?.get("radiusKm")).toBe("50"));
  });

  it("taking the city out of the search means every city; a new city starts from 50 km again", async () => {
    server.use(nominatimSearch(() => {}));
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover?style=japanese&where=Durr%C3%ABs", (s) => { search = s; });
    await user.click(screen.getByRole("button", { name: "Remove city: Durrës" }));
    expect(search).toBe("style=japanese&km=anywhere");
    await user.type(searchField(), " Vlore{Enter}");
    expect(new URLSearchParams(search).get("where")).toBe("Vlorë");
    expect(new URLSearchParams(search).has("km")).toBe(false);
  });
});

describe("DiscoverPage — nothing near: widen by itself, and say so (D3)", () => {
  it("asks once more for everywhere, shows it with the notice, and the button keeps the place", async () => {
    const asked = onlyFarWork();
    renderPage();
    const notice = await screen.findByTestId("widened-notice");
    expect(notice).toHaveTextContent("Nothing near Tirana yet, so you're seeing work from everywhere.");
    expect(notice.closest('[role="status"]')).not.toBeNull();
    expect(asked.map((p) => p.get("radiusKm"))).toEqual(["50", "20000"]);
    expect(screen.getAllByLabelText(/View tattoo by/i)).toHaveLength(2);
    expect(screen.getByText("2 works everywhere")).toBeInTheDocument();
    expect(locationButton()).toHaveTextContent("Near Tirana · 50 km");
  });

  it("'Only near Tirana' goes back, keeps the focus, and nothing widens again on this visit", async () => {
    onlyFarWork();
    let nearbyAsked = 0;
    server.use(http.get(NEARBY, () => { nearbyAsked += 1; return HttpResponse.json([]); }));
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole("button", { name: "Only near Tirana" }));
    expect(await screen.findByRole("heading", { level: 2, name: "No work in Tirana yet" })).toBeInTheDocument();
    expect(screen.queryByTestId("widened-notice")).not.toBeInTheDocument();
    expect(document.activeElement).not.toBe(document.body);
    expect(screen.getByRole("tabpanel", { name: "Tattoo work" })).toContainElement(document.activeElement as HTMLElement);

    await user.click(screen.getByRole("button", { name: "Browse studios" }));
    expect(await screen.findByRole("heading", { level: 2, name: "No studios in Tirana yet" })).toBeInTheDocument();
    expect(nearbyAsked).toBe(1);
  });

  it.each([
    ["a style", "style=fineline", "Fineline anywhere"],
    ["a distance the visitor chose and a style", "style=fineline&km=25", "Fineline anywhere"],
  ])("not with %s: the empty state offers it as a button", async (_what, query, button) => {
    const asked = onlyFarWork();
    renderPageAt(`/discover?${query}`, () => {});
    expect(await screen.findByRole("button", { name: button })).toBeInTheDocument();
    expect(screen.queryByTestId("widened-notice")).not.toBeInTheDocument();
    expect(asked.some((p) => p.get("radiusKm") === "20000")).toBe(false);
  });

  it("not with a category either", async () => {
    const asked = feedAnswers((params) => (params.get("category") ? { items: [], total: 0 } : { items: [work("a")], total: 1 }));
    const user = userEvent.setup();
    renderPage();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    await user.click(screen.getByRole("button", { name: "Healed" }));
    expect(await screen.findByRole("heading", { level: 2, name: "No healed work in Tirana yet" })).toBeInTheDocument();
    expect(asked.some((p) => p.get("radiusKm") === "20000")).toBe(false);
  });

  it("not for a city the visitor named", async () => {
    server.use(nominatimSearch(() => {}));
    const asked = onlyFarWork();
    renderPageAt("/discover?where=Durr%C3%ABs", () => {});
    expect(await screen.findByTestId("no-search-results")).toBeInTheDocument();
    await waitFor(() => expect(asked.at(-1)?.get("lat")).toBe("41.3275"));
    expect(asked.some((p) => p.get("radiusKm") === "20000")).toBe(false);
    expect(screen.queryByTestId("widened-notice")).not.toBeInTheDocument();
  });

  it("everywhere is empty too: the plain empty state, without offering everywhere again", async () => {
    feedAnswers(() => ({ items: [], total: 0 }));
    renderPage();
    const empty = await screen.findByTestId("discover-empty");
    expect(within(empty).getByRole("heading", { level: 2 })).toHaveTextContent("No work in Tirana yet");
    expect(within(empty).getAllByRole("button").map((b) => b.textContent)).toEqual(["Browse studios"]);
    // One button: no "Try one of these".
    expect(within(empty).getByText("TattooOS is new, so studios are still joining.")).toBeInTheDocument();
    expect(screen.queryByTestId("widened-notice")).not.toBeInTheDocument();
  });

  it("the Studios tab widens the same way", async () => {
    const radii: (string | null)[] = [];
    server.use(http.get(NEARBY, ({ request }) => {
      const km = new URL(request.url).searchParams.get("radiusKm");
      radii.push(km);
      return HttpResponse.json(km === "20000" ? STUDIOS : []);
    }));
    const user = userEvent.setup();
    renderPageAt("/discover?tab=studios", () => {});
    expect(await screen.findByTestId("widened-notice"))
      .toHaveTextContent("Nothing near Tirana yet, so you're seeing studios from everywhere.");
    expect(screen.getByText("1 studio everywhere")).toBeInTheDocument();
    expect(radii).toEqual(["50", "20000"]);
    await user.click(screen.getByRole("button", { name: "Only near Tirana" }));
    expect(await screen.findByRole("button", { name: "Studios anywhere" })).toBeInTheDocument();
  });

  it("the Studios tab doesn't widen a search with a style, which it can't apply", async () => {
    const radii: (string | null)[] = [];
    server.use(http.get(NEARBY, ({ request }) => {
      radii.push(new URL(request.url).searchParams.get("radiusKm"));
      return HttpResponse.json([]);
    }));
    renderPageAt("/discover?tab=studios&style=fineline", () => {});
    expect(await screen.findByRole("button", { name: "Studios anywhere" })).toBeInTheDocument();
    expect(radii).toEqual(["50"]);
  });
});

describe("DiscoverPage — the Studios tab before the location is known (DISCOVER-LEFTOVERS)", () => {
  /** Answers with the studio and keeps every request's query. */
  function nearbyAnswers(answer: (params: URLSearchParams) => unknown[] = () => STUDIOS): URLSearchParams[] {
    const asked: URLSearchParams[] = [];
    server.use(http.get(NEARBY, ({ request }) => {
      const params = new URL(request.url).searchParams;
      asked.push(params);
      return HttpResponse.json(answer(params));
    }));
    return asked;
  }

  it("lists studios from everywhere, says so, and goes to the near ones when the browser answers", async () => {
    const asked = nearbyAnswers();
    server.use(http.get("https://nominatim.openstreetmap.org/reverse", () => HttpResponse.json({ address: { city: "Durrës" } })));
    let answer: PositionCallback = () => {};
    vi.mocked(navigator.geolocation.getCurrentPosition).mockImplementationOnce((success) => { answer = success; });
    await inSecureContext(async () => {
      renderPageAt("/discover?tab=studios", () => {});
      expect(await screen.findByText("Ink & Soul")).toBeInTheDocument();
      const line = screen.getByTestId("studios-pending-line");
      expect(line).toHaveTextContent(
        "Finding your location… Meanwhile, here are studios from everywhere. Distances are from Tirana.");
      expect(line.closest('[role="status"]')).not.toBeNull();
      expect(screen.queryByLabelText("Loading studios")).not.toBeInTheDocument();
      expect(screen.getByText("1 studio everywhere")).toBeInTheDocument();
      expect(asked.map((p) => [p.get("lat"), p.get("lng"), p.get("radiusKm")])).toEqual([["41.3275", "19.8187", "20000"]]);

      act(() => answer({ coords: { latitude: 41.31, longitude: 19.45 } } as GeolocationPosition));
      expect(await screen.findByText("1 studio in Durrës")).toBeInTheDocument();
      expect(screen.queryByTestId("studios-pending-line")).not.toBeInTheDocument();
      expect(asked.slice(1).map((p) => [p.get("lat"), p.get("lng"), p.get("radiusKm")])).toEqual([["41.31", "19.45", "50"]]);
    });
  });

  it("with no studio anywhere it says that, without the line and without offering everywhere", async () => {
    const asked = nearbyAnswers(() => []);
    vi.mocked(navigator.geolocation.getCurrentPosition).mockImplementationOnce(() => {});
    await inSecureContext(async () => {
      renderPageAt("/discover?tab=studios", () => {});
      const empty = await screen.findByTestId("discover-empty");
      expect(within(empty).getByRole("heading", { level: 2 })).toHaveTextContent("No studios yet");
      expect(within(empty).getAllByRole("button").map((b) => b.textContent)).toEqual(["See tattoo work"]);
      expect(screen.queryByTestId("studios-pending-line")).not.toBeInTheDocument();
      expect(screen.queryByTestId("widened-notice")).not.toBeInTheDocument();
      expect(asked).toHaveLength(1);
    });
  });

  it("names the city a link asks for while that city is looked up", async () => {
    nearbyAnswers();
    server.use(http.get("https://nominatim.openstreetmap.org/search", () => new Promise<never>(() => {})));
    renderPageAt("/discover?tab=studios&where=Durr%C3%ABs", () => {});
    expect(await screen.findByTestId("studios-pending-line")).toHaveTextContent(/^Finding Durrës… Meanwhile/);
  });
});

describe("DiscoverPage — count and sort (D6)", () => {
  it("the count is the API's total, not the number of photos loaded", async () => {
    feedAnswers(() => ({ items: [work("a"), work("b")], total: 37 }));
    renderPage();
    const count = await screen.findByText("37 works in Tirana");
    expect(count).toHaveAttribute("aria-live", "polite");
  });

  it("without the header it says no number", async () => {
    feedAnswers(() => ({ items: [work("a"), work("b")] }));
    renderPage();
    await screen.findAllByLabelText(/View tattoo by/i);
    expect(screen.getByTestId("result-count")).toHaveTextContent(/^Tattoo work in Tirana$/);
  });

  it("'Nearest' goes to the address and the request, keeps the focus, and 'Newest' leaves both", async () => {
    const asked = feedAnswers(() => ({ items: [work("a")], total: 1 }));
    const user = userEvent.setup();
    let search = "";
    renderPageAt("/discover", (s) => { search = s; });
    const sort = screen.getByRole("combobox", { name: "Sort" });
    expect(sort).toHaveValue("newest");
    expect(asked.every((p) => !p.has("sort"))).toBe(true);
    await user.selectOptions(sort, "Nearest");
    expect(search).toBe("sort=nearest");
    await waitFor(() => expect(asked.at(-1)?.get("sort")).toBe("nearest"));
    expect(screen.getByRole("combobox", { name: "Sort" })).toBe(sort);
    await user.selectOptions(sort, "Newest");
    expect(search).toBe("");
  });

  it("?sort=nearest isn't sent while there is no point to measure from (the API refuses it)", async () => {
    const asked = feedAnswers(() => ({ items: [work("a")], total: 1 }));
    vi.mocked(navigator.geolocation.getCurrentPosition).mockImplementationOnce(() => {});
    await inSecureContext(async () => {
      renderPageAt("/discover?sort=nearest", () => {});
      expect(await screen.findByText("1 work everywhere")).toBeInTheDocument();
      expect(asked).toHaveLength(1);
      expect(asked[0].has("sort")).toBe(false);
      expect(asked[0].has("lat")).toBe(false);
    });
  });
});

describe("DiscoverPage — the tabs with the keyboard", () => {
  it("is one tab stop; the arrows, Home and End move and select", async () => {
    const user = userEvent.setup();
    renderPage();
    const workTab = screen.getByRole("tab", { name: "Tattoo work" });
    const studiosTab = screen.getByRole("tab", { name: "Studios" });
    expect([workTab.tabIndex, studiosTab.tabIndex]).toEqual([0, -1]);
    workTab.focus();
    await user.keyboard("{ArrowRight}");
    expect(studiosTab).toHaveFocus();
    expect(studiosTab).toHaveAttribute("aria-selected", "true");
    expect([workTab.tabIndex, studiosTab.tabIndex]).toEqual([-1, 0]);
    await user.keyboard("{ArrowRight}");
    expect(workTab).toHaveFocus();
    await user.keyboard("{ArrowLeft}");
    expect(studiosTab).toHaveFocus();
    await user.keyboard("{Home}");
    expect(workTab).toHaveFocus();
    await user.keyboard("{End}");
    expect(studiosTab).toHaveFocus();
  });
});
