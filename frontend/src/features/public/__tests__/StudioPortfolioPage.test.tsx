import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { CONTAINER } from "@/features/public/publicLayout";
import { render, screen, cleanup, within, act } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, MemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import { StudioPortfolioPage } from "@/features/public/components/StudioPortfolioPage";
import type { PublicStudioResponse } from "@/features/public/publicApi";
import type { PublicServiceResponse } from "@/features/services/service.types";

// ── Mocks ──────────────────────────────────────────────────────────────────────

const mockNavigate = vi.fn();

vi.mock("react-router-dom", async (importOriginal) => {
  const actual = await importOriginal<typeof import("react-router-dom")>();
  return { ...actual, useParams: () => ({ slug: "test-studio" }), useNavigate: () => mockNavigate };
});

const mockUseGetPublicStudioQuery  = vi.fn();
const mockUseGetStudioReviewsQuery = vi.fn();
let mockServices: { data?: PublicServiceResponse[]; isError?: boolean; isLoading?: boolean } = {};
let mockRule: { data?: { amountFixed: number | null; amountPercent: number | null } | null; isLoading?: boolean } = {};
const mockUseSlots = vi.fn();
const mockInstagram = vi.fn();

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  return {
    ...actual,
    useGetPublicStudioQuery:       (...args: unknown[]) => mockUseGetPublicStudioQuery(...args),
    useGetStudioReviewsQuery:      (...args: unknown[]) => mockUseGetStudioReviewsQuery(...args),
    useGetPublicServicesQuery:     () => mockServices,
    useGetPublicDepositRuleQuery:  () => mockRule,
    useGetPublicAvailableSlotsQuery: (...args: unknown[]) => mockUseSlots(...args),
    useGetArtistInstagramPostsQuery: (...args: unknown[]) => { mockInstagram(...args); return { data: [], isLoading: false }; },
    // An Albanian EUR studio shows lek beside its euro prices (Money).
    useGetEurAllRateQuery:         () => ({ data: { rate: 93.4, rateDate: "2026-12-21", source: "BoA", isStale: false } }),
    useCreateStudioReviewMutation:         () => [vi.fn(), { isLoading: false }],
    useCreateArtistReviewMutation:         () => [vi.fn(), { isLoading: false }],
    useCreatePortfolioImageReviewMutation: () => [vi.fn(), { isLoading: false }],
    useGetPortfolioImageReviewsQuery:      () => ({ data: { reviews: [], averageRating: null, reviewCount: 0 }, isLoading: false }),
    useGetReviewableArtistAppointmentsQuery: () => ({ data: [], isLoading: false }),
    useGetReviewableStudioAppointmentsQuery: () => ({ data: [], isLoading: false }),
  };
});

// ── Seed data ──────────────────────────────────────────────────────────────────

const STUDIO: PublicStudioResponse = {
  studioId:        "studio-001",
  name:            "Ink Soul",
  slug:            "test-studio",
  city:            "Porto",
  latitude:        41.1579,
  longitude:       -8.6291,
  description:     "Premier tattoo studio in Porto.",
  coverImageUrl:   "https://cdn.example.com/cover.jpg",
  phoneNumber:     "+351 912 345 678",
  averageRating:   4.7,
  reviewCount:     12,
  galleryImages:   [
    "https://cdn.example.com/art1.jpg",
    "https://cdn.example.com/art2.jpg",
    "https://cdn.example.com/art3.jpg",
  ],
  artists: [
    {
      artistId:        "artist-001",
      name:            "Maria Silva",
      slug:            "maria-silva",
      bio:             "Specialises in neo-trad.",
      profileImageUrl: null,
      specializations: ["neo-traditional"],
      averageRating:   4.9,
      reviewCount:     8,
    },
    {
      artistId:        "artist-002",
      name:            "João Costa",
      slug:            "joao-costa",
      bio:             null,
      profileImageUrl: null,
      specializations: [],
      averageRating:   null,
      reviewCount:     0,
    },
  ],
  showBookingCta: true,
  socialLinks: [
    { platform: "Instagram", handle: "inksoultattoo", isVerified: true, profileUrl: "https://instagram.com/inksoultattoo" },
  ],
  hours: [
    { dayOfWeek: 1, startTime: "09:00:00", endTime: "18:00:00", isOpen: true },
    { dayOfWeek: 2, startTime: "09:00:00", endTime: "18:00:00", isOpen: true },
    { dayOfWeek: 0, startTime: "00:00:00", endTime: "00:00:00", isOpen: false },
  ],
  timezone: "Europe/Lisbon",
  showPlatformBranding: true,
  addressLine1: null,
  addressLine2: null,
  postalCode:   null,
  currency: "EUR",
  countryCode: "AL",
};

// ── Helpers ────────────────────────────────────────────────────────────────────

const refetch = vi.fn();
const answer = (studio: Partial<PublicStudioResponse>) => ({ currentData: studio, error: undefined, isFetching: false, refetch });
const LOADING = { currentData: undefined, error: undefined, isFetching: true, refetch };
/** What RTK Query keeps of a refused request: the server's status, or its own name for a request that never got there. */
const failed = (status: number | "FETCH_ERROR", isFetching = false) =>
  ({ currentData: undefined, error: status === "FETCH_ERROR" ? { status, error: "Failed to fetch" } : { status, data: {} }, isFetching, refetch });
const slots = (nextAvailable: string | null) => ({ currentData: { slots: [], nextAvailable }, isError: false });

function makeStore(token: string | null = null) {
  return configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token, tenantId: null, role: null } as any,
    },
  });
}

function renderPage(token: string | null = null, history: string[] = ["/s/test-studio"]) {
  render(
    <Provider store={makeStore(token)}>
      <MemoryRouter initialEntries={history}>
        <StudioPortfolioPage />
      </MemoryRouter>
    </Provider>,
  );
}

function show(studio: Partial<PublicStudioResponse>, token: string | null = null) {
  mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, ...studio }));
  renderPage(token);
}

const SERVICE: PublicServiceResponse = {
  id: "svc-1", name: "Small tattoo", description: "Up to 5 cm.", durationMinutes: 90, price: 80, depositAmount: null,
};

// ── Tests ──────────────────────────────────────────────────────────────────────

// The page shows a status, weekdays and closure dates, so the clock is pinned: Tuesday 22 December 2026, noon in Lisbon.
const NOON_TUESDAY = new Date("2026-12-22T12:00:00Z");

describe("StudioPortfolioPage", () => {
  afterEach(() => vi.useRealTimers());

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(NOON_TUESDAY);
    mockServices = { data: [], isLoading: false };
    mockRule = { data: null, isLoading: false };
    mockUseGetPublicStudioQuery.mockReturnValue(answer(STUDIO));
    mockUseSlots.mockReset().mockReturnValue(slots("2026-12-24T09:00:00Z"));
    refetch.mockClear();
    mockUseGetStudioReviewsQuery.mockReturnValue({ data: { reviews: [], averageRating: null, reviewCount: 0 }, isLoading: false });
    mockNavigate.mockClear();
  });

  it("asks search engines not to list a studio its owner took off Discover; the page itself still renders", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, listedOnDiscover: false }));
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')?.getAttribute("content")).toBe("noindex");
    expect(screen.getByText("Ink Soul")).toBeInTheDocument();
  });

  it("carries no robots tag for a listed studio, or for a response without the field", () => {
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')).toBeNull();
    cleanup();
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, listedOnDiscover: true }));
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')).toBeNull();
  });

  it("renders studio name and city when data loads", () => {
    renderPage();
    expect(screen.getByText("Ink Soul")).toBeInTheDocument();
    expect(screen.getByText("Porto")).toBeInTheDocument();
  });

  it("renders cover image when coverImageUrl is present", () => {
    renderPage();
    const img = screen.getByRole("img", { name: /Ink Soul cover/i });
    expect(img).toHaveAttribute("src", STUDIO.coverImageUrl);
  });

  it("renders artist cards for each artist in the list", () => {
    renderPage();
    expect(screen.getByText("Maria Silva")).toBeInTheDocument();
    expect(screen.getByText("João Costa")).toBeInTheDocument();
  });

  it("shows loading skeleton while fetching", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(LOADING);
    renderPage();
    expect(screen.getByLabelText(/loading studio page/i)).toBeInTheDocument();
  });

  describe("a page that can't be shown", () => {
    const heading = () => screen.getByRole("heading", { level: 1 }).textContent;

    it("404: the studio isn't there, said on a page with its own title, out of search engines", () => {
      mockUseGetPublicStudioQuery.mockReturnValue(failed(404));
      renderPage();
      expect(within(screen.getByRole("alert")).getByRole("heading", { level: 1 })).toHaveTextContent("We can’t find this studio");
      expect(screen.getByText("The link may have a typing mistake, or the studio has closed its page.")).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Find a studio" })).toHaveAttribute("href", "/discover?tab=studios");
      expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
      expect(document.title).toContain("We can’t find this studio");
      expect(document.head.querySelector('meta[name="robots"]')?.getAttribute("content")).toBe("noindex");
    });

    // Every failure used to read "Studio not found.", so a visitor on a train was told that the studio is gone.
    it.each([429, 500, 503, "FETCH_ERROR"] as const)("%s: it didn't load, and can be tried again", async (status) => {
      mockUseGetPublicStudioQuery.mockReturnValue(failed(status));
      renderPage();
      expect(heading()).toBe("This page didn’t load");
      expect(screen.queryByText(/can’t find/)).not.toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Go to Discover" })).toHaveAttribute("href", "/discover");
      expect(document.head.querySelector('meta[name="robots"]')).toBeNull();
      await userEvent.setup().click(screen.getByRole("button", { name: "Try again" }));
      expect(refetch).toHaveBeenCalledTimes(1);
    });

    it("while it tries again the button says so, stays where it is and can keep the focus", () => {
      mockUseGetPublicStudioQuery.mockReturnValue(failed(500, true));
      renderPage();
      const button = screen.getByRole("button", { name: "Trying again…" });
      button.focus();
      expect(button).toHaveFocus();
      expect(screen.queryByLabelText(/loading studio page/i)).not.toBeInTheDocument();
    });
  });

  // Three Book links: the side card's, the quick-book bar's for screens below 1100, and the phone box's for large text,
  // where the bar isn't pinned. jsdom has no media or container queries, so all three render here; that exactly one
  // shows at any width and text size is e2e/public-page-breakpoints.spec.ts. They go to one place.
  it("renders 'Book an appointment' when showBookingCta is true: side card, phone box and quick-book bar", () => {
    renderPage();
    const links = screen.getAllByRole("link", { name: "Book an appointment" });
    expect(links).toHaveLength(3);
    expect(new Set(links.map((l) => l.getAttribute("href"))).size).toBe(1);
    expect(screen.getByRole("region", { name: "Quick book bar" })).toContainElement(links[2]);
  });

  describe("the next open time", () => {
    const shown = () => screen.getAllByText("Next open time").map((el) => el.nextElementSibling?.textContent);

    it("names the first one, on the studio's clock, in the card and in the phone box", () => {
      renderPage();
      expect(shown()).toEqual(["Thu 24 Dec, 09:00", "Thu 24 Dec, 09:00"]);
    });

    it("asks for today in the studio's zone, one day, an hour long, with anyone there", () => {
      show({ timezone: "Pacific/Auckland" }); // already the 23rd
      expect(mockUseSlots).toHaveBeenLastCalledWith(
        { slug: "test-studio", from: "2026-12-23", to: "2026-12-23", durationMinutes: 60, cardDepositExpected: false }, { skip: false },
      );
    });

    it("asks for the shortest service, and with the deposit limit when a deposit can apply", () => {
      mockServices = { data: [SERVICE, { ...SERVICE, id: "2", durationMinutes: 45, depositAmount: 20 }], isLoading: false };
      renderPage();
      expect(mockUseSlots).toHaveBeenLastCalledWith(expect.objectContaining({ durationMinutes: 45, cardDepositExpected: true }), { skip: false });
    });

    it("isn't asked for before the services are there, or where nobody can be booked", () => {
      mockServices = { isLoading: true };
      renderPage();
      expect(mockUseSlots).toHaveBeenLastCalledWith(expect.anything(), { skip: true });
      cleanup();
      mockServices = { data: [] };
      show({ showBookingCta: false, artists: [] });
      expect(mockUseSlots).toHaveBeenLastCalledWith(expect.anything(), { skip: true });
      expect(screen.queryByText("Next open time")).not.toBeInTheDocument();
    });

    it("keeps its place while it loads, says when there is none, and goes when it can't be told", () => {
      mockUseSlots.mockReturnValue({ currentData: undefined, isError: false });
      renderPage();
      expect(screen.getAllByTestId("next-open-time-loading")).toHaveLength(2);
      cleanup();
      mockUseSlots.mockReturnValue(slots(null));
      renderPage();
      expect(shown()).toEqual(["None in the next 60 days", "None in the next 60 days"]);
      cleanup();
      mockUseSlots.mockReturnValue({ currentData: undefined, isError: true });
      renderPage();
      expect(screen.queryByText("Next open time")).not.toBeInTheDocument();
      expect(screen.getAllByRole("link", { name: "Book an appointment" })).toHaveLength(3);
    });

    it("shows even while the owner hasn't confirmed the hours: it's what the form will offer", () => {
      show({ hours: [] });
      expect(shown()).toHaveLength(2);
      expect(screen.queryByRole("region", { name: "Hours" })).not.toBeInTheDocument();
    });

    it("says whose clock it is, once per card, only to a visitor on another one", () => {
      vi.setSystemTime(NOON_TUESDAY);
      const here = Intl.DateTimeFormat().resolvedOptions().timeZone;
      show({ timezone: here });
      expect(screen.queryByText("Times are the studio’s local time.")).not.toBeInTheDocument();
      cleanup();
      show({ timezone: "Pacific/Auckland" });
      expect(screen.getAllByText("Times are the studio’s local time.")).toHaveLength(2); // the card and the phone box
    });

    it("says so from the start, also where only the next open time shows, so nothing moves when it arrives", () => {
      vi.setSystemTime(NOON_TUESDAY);
      mockUseSlots.mockReturnValue({ currentData: undefined, isError: false });
      show({ timezone: "Pacific/Auckland", hours: [] });
      expect(screen.getAllByText("Times are the studio’s local time.")).toHaveLength(2);
      cleanup();
      mockUseSlots.mockReturnValue(slots(null));
      show({ timezone: "Pacific/Auckland", hours: [] });
      expect(screen.queryByText("Times are the studio’s local time.")).not.toBeInTheDocument();
    });
  });

  describe("where nobody can be booked", () => {
    it("has no Book button anywhere and says whom to ask, with the phone and the accounts as buttons", () => {
      show({ showBookingCta: false, artists: [] });
      expect(screen.queryByRole("link", { name: /^book/i })).not.toBeInTheDocument();
      expect(screen.queryByRole("region", { name: "Quick book bar" })).not.toBeInTheDocument();
      expect(screen.getAllByRole("heading", { level: 2, name: "No online booking yet" })).toHaveLength(2); // the card and the phone box
      expect(screen.getAllByText("This studio doesn’t take bookings on TattooOS yet. Ask them directly.")).toHaveLength(2);
      expect(screen.getAllByRole("link", { name: "Call +351 912 345 678" })).toHaveLength(2);
      expect(screen.getAllByRole("link", { name: "See other studios" })[0]).toHaveAttribute("href", "/discover?tab=studios");
      expect(screen.queryByRole("region", { name: "Questions?" })).not.toBeInTheDocument();
      expect(screen.queryByRole("heading", { name: /^artists?$/i })).not.toBeInTheDocument();
    });

    it("doesn't send anyone to ask a studio without a phone or an account", () => {
      show({ showBookingCta: false, artists: [], phoneNumber: null, socialLinks: [] });
      expect(screen.getAllByText("This studio doesn’t take bookings on TattooOS yet.")).toHaveLength(2);
      expect(screen.queryByText(/Ask them directly/)).not.toBeInTheDocument();
    });
  });

  it("Book an appointment links directly to /book when unauthenticated (guest checkout)", () => {
    renderPage(null);
    for (const link of screen.getAllByRole("link", { name: "Book an appointment" })) {
      expect(link.getAttribute("href")).toMatch(/^\/book\?studio=/);
      expect(link.getAttribute("href")).not.toMatch(/\/login/);
    }
  });

  it("Book an appointment links directly to /book when authenticated", () => {
    renderPage("fake-token");
    for (const link of screen.getAllByRole("link", { name: "Book an appointment" })) {
      expect(link.getAttribute("href")).toMatch(/\/book/);
      expect(link.getAttribute("href")).not.toMatch(/\/login/);
    }
  });

  it("sets og:title meta tag with studio name", () => {
    renderPage();
    const ogTitle = document.head.querySelector('meta[property="og:title"]');
    expect(ogTitle?.getAttribute("content")).toContain("Ink Soul");
  });

  it("sets canonical link tag with correct slug URL", () => {
    renderPage();
    const canonical = document.head.querySelector('link[rel="canonical"]');
    expect(canonical?.getAttribute("href")).toContain("test-studio");
  });

  it("injects JSON-LD structured data with TattooParlor schema and aggregateRating", () => {
    renderPage();
    const script = document.head.querySelector('script[type="application/ld+json"]');
    expect(script).not.toBeNull();
    const json = JSON.parse(script!.textContent ?? "{}");
    expect(json["@type"]).toBe("TattooParlor");
    expect(json.name).toBe("Ink Soul");
    expect(json.aggregateRating).toEqual({ "@type": "AggregateRating", ratingValue: 4.7, reviewCount: 12 });
  });

  it("includes openingHoursSpecification in JSON-LD for open days only", () => {
    renderPage();
    const script = document.head.querySelector('script[type="application/ld+json"]');
    const json = JSON.parse(script!.textContent ?? "{}");
    expect(json.openingHoursSpecification).toEqual([
      { "@type": "OpeningHoursSpecification", dayOfWeek: "Monday", opens: "09:00", closes: "18:00" },
      { "@type": "OpeningHoursSpecification", dayOfWeek: "Tuesday", opens: "09:00", closes: "18:00" },
    ]);
  });

  it("omits openingHoursSpecification entirely when every day is closed", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, hours: STUDIO.hours.map((h) => ({ ...h, isOpen: false })) }));
    renderPage();
    const script = document.head.querySelector('script[type="application/ld+json"]');
    const json = JSON.parse(script!.textContent ?? "{}");
    expect(json.openingHoursSpecification).toBeUndefined();
  });

  // The panel (page-lg up) and the folded hours (below it) both render in jsdom, which has no media queries.
  const panelHours = () => screen.getByRole("region", { name: "Hours" });

  it("shows all seven days, Monday first; a day marked closed and a day with no row both read Closed", () => {
    renderPage();
    expect(within(panelHours()).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "Monday09:00–18:00", "Tuesday09:00–18:00", "WednesdayClosed", "ThursdayClosed", "FridayClosed", "SaturdayClosed", "SundayClosed",
    ]);
  });

  it("marks today on the studio's calendar, and says whether it is open", () => {
    renderPage();
    expect(within(panelHours()).getByText("Tuesday").closest("li")).toHaveAttribute("aria-current", "date");
    expect(within(panelHours()).getByText("Open until 18:00")).toBeInTheDocument();
    // The folded hours' closed row is the status itself.
    expect(document.querySelector("summary")).toHaveTextContent("Open until 18:00");
  });

  it("turns the status over when the time comes, and at once when a hidden tab comes back", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-22T17:59:30Z"));
    renderPage();
    expect(within(panelHours()).getByText("Open until 18:00")).toBeInTheDocument();
    act(() => { vi.advanceTimersByTime(31_000); });
    expect(within(panelHours()).getByText("Closed now · opens Mon 09:00")).toBeInTheDocument();

    vi.setSystemTime(new Date("2026-12-28T10:00:00Z")); // no timer ran in between, as in a tab left in the background
    act(() => { document.dispatchEvent(new Event("visibilitychange")); });
    expect(within(panelHours()).getByText("Open until 18:00")).toBeInTheDocument();
  });

  it("names a closure's dates, and doesn't call the studio open on one", () => {
    show({ upcomingClosures: [{ startDate: "2026-12-22", endDate: "2026-12-26" }, { startDate: "2027-03-01", endDate: "2027-03-02" }] });
    expect(within(panelHours()).getByText("Closed today · opens Mon 09:00")).toBeInTheDocument();
    expect(within(panelHours()).getByText("Closed 22–26 Dec")).toBeInTheDocument();
    expect(screen.queryByText(/^Closed 1/)).not.toBeInTheDocument(); // more than 30 days ahead
  });

  it("without a usable time zone the hours stay and no status is claimed", () => {
    show({ timezone: "" });
    expect(within(panelHours()).getAllByRole("listitem")).toHaveLength(7);
    expect(screen.queryByText(/open until|closed now|closed today/i)).not.toBeInTheDocument();
    expect(document.querySelector("summary")).toHaveTextContent("Hours");
  });

  // An empty list is what the server sends until the owner has kept or saved the hours.
  it.each([["no open day", STUDIO.hours.map((h) => ({ ...h, isOpen: false }))], ["hours nobody confirmed", []]])(
    "shows no hours at all for a studio with %s", (_label, hours) => {
      show({ hours });
      expect(screen.queryByRole("region", { name: "Hours" })).not.toBeInTheDocument();
      expect(document.querySelector("details")).toBeNull();
    });

  it("still says that it is closed on some days ahead when there are no hours to show", () => {
    show({ hours: [], upcomingClosures: [{ startDate: "2026-12-24", endDate: "2026-12-26" }] });
    // In the card and in the phone box, there without anything to fold.
    const regions = screen.getAllByRole("region", { name: "Hours" });
    expect(regions.map((region) => region.textContent)).toEqual(["HoursClosed 24–26 Dec", "HoursClosed 24–26 Dec"]);
    expect(document.querySelector("details")).toBeNull();
    expect(screen.queryByText(/open until|closed now|closed today/i)).not.toBeInTheDocument();
  });

  // ── New tests ────────────────────────────────────────────────────────────────

  it("renders studio rating when reviewCount > 0", () => {
    renderPage();
    expect(screen.getByRole("link", { name: /4\.7 · 12 reviews/ })).toHaveAttribute("href", "#reviews");
  });

  describe("Questions?", () => {
    // Twice in the page: in the card, and below page-lg as the content's last section.
    const parts = () => screen.getAllByRole("region", { name: "Questions?" });

    it("has the phone and the accounts, named by what they show, without brand logos", () => {
      renderPage();
      expect(parts()).toHaveLength(2);
      for (const part of parts()) {
        expect(within(part).getByRole("link", { name: "Call +351 912 345 678" })).toHaveAttribute("href", "tel:+351 912 345 678");
        // Its name is what it shows, plus the new tab (WCAG 2.5.3).
        const instagram = within(part).getByRole("link", { name: "Instagram @inksoultattoo (opens in a new tab)" });
        expect(instagram).toHaveAttribute("href", "https://instagram.com/inksoultattoo");
        expect(instagram.querySelector("svg, img")).toBeNull();
        expect(within(part).getByText("Verified")).toBeInTheDocument();
      }
    });

    it("is left out when there is no phone and no social link", () => {
      show({ phoneNumber: null, socialLinks: [] });
      expect(screen.queryByRole("region", { name: "Questions?" })).not.toBeInTheDocument();
      expect(screen.queryByRole("link", { name: "Call" })).not.toBeInTheDocument();
    });
  });

  it("leads to Google Maps from the address, and from a button on a phone, when coordinates are set", () => {
    renderPage();
    for (const name of ["Get directions (opens Google Maps)", "Directions (opens Google Maps)"]) {
      const link = screen.getByRole("link", { name });
      expect(link).toHaveAttribute("href", "https://www.google.com/maps/dir/?api=1&destination=41.1579%2C-8.6291");
      expect(link).toHaveAttribute("target", "_blank");
      expect(link).toHaveAttribute("rel", "noopener noreferrer");
    }
  });

  it("falls back to plain city text when the studio has no pinned location", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, latitude: 0, longitude: 0 }));
    renderPage();
    expect(screen.queryByRole("link", { name: /directions/i })).not.toBeInTheDocument();
    expect(screen.getByText(STUDIO.city)).toBeInTheDocument();
  });

  it("renders the full street address when addressLine1 is present, falling back to city otherwise", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, addressLine1: "Rua das Flores 10", addressLine2: "2nd Floor" }));
    renderPage();
    // Once on the whole page: under the name.
    expect(screen.getAllByText("Rua das Flores 10, 2nd Floor, Porto")).toHaveLength(1);
  });

  it("shows the plain city text (no address) when addressLine1 is null", () => {
    renderPage();
    expect(screen.getAllByText(STUDIO.city).length).toBeGreaterThan(0);
    expect(screen.queryByText(/Rua das Flores/i)).not.toBeInTheDocument();
  });

  it("renders gallery images when galleryImages is not empty", () => {
    renderPage();
    const galleryButtons = screen.getAllByRole("button", { name: /view portfolio image/i });
    expect(galleryButtons).toHaveLength(3);
  });

  it("gallery section is hidden when galleryImages is empty", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, galleryImages: [] }));
    renderPage();
    expect(screen.queryByRole("button", { name: /view portfolio image/i })).not.toBeInTheDocument();
  });

  describe("artist cards", () => {
    it("have two links: booking with that artist chosen, and the profile", () => {
      renderPage();
      expect(screen.getByRole("link", { name: "Book with Maria" })).toHaveAttribute("href", "/book?studio=test-studio&artist=maria-silva");
      expect(screen.getByRole("link", { name: "View profile of Maria Silva" })).toHaveAttribute("href", "/artist/maria-silva");
    });

    it("have no booking link when nobody can be booked", () => {
      show({ showBookingCta: false });
      expect(screen.queryByRole("link", { name: /book/i })).not.toBeInTheDocument();
      expect(screen.getAllByRole("link", { name: /view profile/i })).toHaveLength(2);
    });

    it("name up to three styles, then how many more", () => {
      show({ artists: [{ ...STUDIO.artists[0], specializations: ["neo-traditional", "blackwork", "fineline", "realism", "japanese"] }] });
      const card = screen.getByRole("heading", { name: "Maria Silva" }).parentElement!;
      expect(card).toHaveTextContent("Neo-Traditional, Blackwork, Fineline +2 more styles");
    });

    it("the only artist heads a section of their own: styles and profile, no card, second Book button or photo", () => {
      show({ artists: [{ ...STUDIO.artists[0], previewImages: ["https://cdn.example.com/a.jpg"] }] });
      const section = screen.getByRole("region", { name: "Maria Silva" });
      expect(within(section).getByRole("heading", { level: 2 })).toHaveTextContent("Maria Silva");
      expect(section).toHaveTextContent("Neo-Traditional");
      expect(within(section).getAllByRole("link").map((l) => [l.textContent, l.getAttribute("href")]))
        .toEqual([["View Maria’s profile", "/artist/maria-silva"]]);
      expect(section.querySelector("img")).toBeNull();
      expect(screen.queryByRole("heading", { name: /^artists?$/i })).not.toBeInTheDocument();
    });

    // Waits for Legal: the Privacy Policy says that an artist's Instagram photos show on the artist's own page only.
    it("never ask for an artist's Instagram photos, nor link to their accounts", () => {
      renderPage();
      expect(mockInstagram).not.toHaveBeenCalled();
      const accounts = screen.getAllByRole<HTMLAnchorElement>("link")
        .filter((l) => /(^|\.)instagram\.com$/.test(l.hostname))
        .map((l) => l.getAttribute("href"));
      expect(new Set(accounts)).toEqual(new Set(["https://instagram.com/inksoultattoo"])); // the studio's own
    });

    it("show photos only when there is more than one artist: a lone artist's are already in Portfolio", () => {
      const previewImages = ["a", "b", "c", "d", "e"].map((n) => `https://cdn.example.com/${n}.jpg`);
      const artists = STUDIO.artists.map((a) => ({ ...a, previewImages: a.slug === "maria-silva" ? previewImages : [] }));
      show({ artists });
      expect(screen.getByRole("heading", { name: "Artists" })).toBeInTheDocument();
      expect(screen.getAllByRole("img", { name: "Tattoo by Maria Silva" })).toHaveLength(4);
      cleanup();
      show({ artists: [artists[0]] });
      expect(screen.queryByRole("img", { name: "Tattoo by Maria Silva" })).not.toBeInTheDocument();
    });
  });

  // The page's header and footer already say whose site it is (S3, 23 Dec 2026; replaces part 2 of the decision of
  // 14 Nov). The embed on the studio's own website still follows the studio's switch.
  it.each([true, false])("has no 'Powered by TattooOS', with the studio's branding switch %s", (showPlatformBranding) => {
    show({ showPlatformBranding });
    expect(screen.queryByText(/powered by/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /powered by/i })).not.toBeInTheDocument();
    expect(document.querySelector('img[src*="powered-by"]')).toBeNull();
  });

  it("ends in the site footer, the page's only <footer>, with one <main> before it", () => {
    renderPage();
    const footers = document.querySelectorAll("footer");
    expect(footers).toHaveLength(1);
    expect(within(footers[0]).getByRole("link", { name: "Privacy Policy" })).toBeInTheDocument();
    const mains = screen.getAllByRole("main");
    expect(mains).toHaveLength(1);
    expect(mains[0]).toHaveAttribute("id", "main-content");
    expect(mains[0].compareDocumentPosition(footers[0])).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
  });

  // Shown and announced alike (WCAG 2.5.3): the label used to say "Back to studio discovery" over "Browse studios".
  it("'All studios' leads to the studio list for a visitor who opened the link directly", () => {
    renderPage();
    expect(screen.getByRole("link", { name: "All studios" })).toHaveAttribute("href", "/discover?tab=studios");
    expect(screen.queryByRole("button", { name: "Back" })).not.toBeInTheDocument();
  });

  it("'Back' returns to the page before when there is one in the app", async () => {
    const router = createMemoryRouter([{ path: "*", element: <StudioPortfolioPage /> }], { initialEntries: ["/discover"] });
    await router.navigate("/s/test-studio");
    render(<Provider store={makeStore()}><RouterProvider router={router} /></Provider>);
    await userEvent.setup().click(screen.getByRole("button", { name: "Back" }));
    expect(mockNavigate).toHaveBeenCalledWith(-1);
    expect(screen.queryByRole("link", { name: "All studios" })).not.toBeInTheDocument();
  });

  describe("the top", () => {
    it("without a cover: the studio's initials, no photo", () => {
      show({ coverImageUrl: null });
      expect(screen.queryByRole("img", { name: /cover/i })).not.toBeInTheDocument();
      expect(screen.getByText("IS")).toHaveAttribute("aria-hidden", "true");
    });

    it("shows the logo in place of the initials, on white, with no name of its own", () => {
      show({ coverImageUrl: null, logoUrl: "https://cdn.example.com/logo.png" });
      const logo = document.querySelector('img[src="https://cdn.example.com/logo.png"]');
      expect(logo).toHaveAttribute("alt", "");
      expect(logo).toHaveClass("bg-white", "object-contain");
      expect(screen.queryByText("IS")).not.toBeInTheDocument();
    });

    it("puts the name in the same width and padding as the content below, with and without a cover", () => {
      for (const coverImageUrl of [null, STUDIO.coverImageUrl]) {
        show({ coverImageUrl });
        const box = screen.getByRole("heading", { level: 1 }).closest(".mx-auto");
        expect(box).toHaveClass(...CONTAINER.split(" "));
        cleanup();
      }
    });

    it("shows a rating link only when there are reviews; it goes to the reviews and leaves the history alone", async () => {
      Element.prototype.scrollIntoView = vi.fn();
      renderPage();
      const before = window.history.length;
      await userEvent.setup().click(screen.getByRole("link", { name: /12 reviews/ }));
      expect(document.getElementById("reviews")).toHaveFocus();
      expect(window.history.length).toBe(before);
      expect(window.location.hash).toBe("");
      cleanup();
      show({ reviewCount: 0, averageRating: null });
      expect(document.querySelector('a[href="#reviews"]')).toBeNull();
    });
  });

  describe("Share", () => {
    const url = "https://tattooos.co/s/test-studio";
    const writeText = vi.fn(() => Promise.resolve());
    const click = () => userEvent.setup({ writeToClipboard: false }).click(screen.getAllByRole("button", { name: "Share" })[0]);
    function withBrowser(share: unknown) {
      Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
      Object.defineProperty(navigator, "share", { value: share, configurable: true });
    }
    beforeEach(() => writeText.mockClear());
    afterEach(() => { Reflect.deleteProperty(navigator, "share"); });

    it("copies the address and says so in a browser without a share sheet", async () => {
      renderPage();
      const clicked = userEvent.setup({ writeToClipboard: false });
      withBrowser(undefined);
      await clicked.click(screen.getAllByRole("button", { name: "Share" })[0]);
      expect(writeText).toHaveBeenCalledWith(url);
      expect(await screen.findByRole("button", { name: "Link copied" })).toBeInTheDocument();
      expect(screen.getAllByRole("status").map((s) => s.textContent)).toContain("Link copied");
    });

    it("opens the share sheet where there is one; closing it is not an error and copies nothing", async () => {
      const share = vi.fn(() => Promise.reject(new DOMException("dismissed", "AbortError")));
      withBrowser(share);
      renderPage();
      await click();
      expect(share).toHaveBeenCalledWith({ title: "Ink Soul", url });
      expect(writeText).not.toHaveBeenCalled();
      expect(screen.queryByText("Link copied")).not.toBeInTheDocument();
    });
  });

  describe("services", () => {
    const row = (name: string | RegExp) => screen.getByRole("link", { name });
    const services = () => screen.getByRole("region", { name: "Services" });

    it("each row opens the booking form with that service chosen; its name is its own text", () => {
      mockServices = { data: [SERVICE] };
      renderPage();
      const link = within(services()).getByRole("link");
      expect(link).toHaveAttribute("href", "/book?studio=test-studio&service=svc-1");
      expect(link).not.toHaveAttribute("aria-label");
      expect(link).toHaveTextContent(/Small tattoo.*Up to 5 cm\..*1 hour 30 min.*From €80 \(≈ ALL 7,472\).*Book/);
    });

    it("words the price: From, Free, Price on request", () => {
      mockServices = { data: [SERVICE, { ...SERVICE, id: "2", name: "Consultation", price: 0 }, { ...SERVICE, id: "3", name: "Cover-up", price: null }] };
      renderPage();
      expect(row(/small tattoo/i)).toHaveTextContent("From €80");
      expect(row(/consultation/i)).toHaveTextContent("Free");
      expect(row(/cover-up/i)).toHaveTextContent("Price on request");
      expect(within(services()).getByText(/The studio confirms the final price\./)).toBeInTheDocument();
    });

    it("leaves out the note about From prices when no price says From", () => {
      mockServices = { data: [{ ...SERVICE, price: 0 }, { ...SERVICE, id: "3", price: null }] };
      renderPage();
      expect(screen.queryByText(/confirms the final price/)).not.toBeInTheDocument();
    });

    it("words the deposit: the service's own, the studio's rule, a share of the artist's rate, none", () => {
      const deposit = () => within(services()).getByRole("link").textContent;
      mockServices = { data: [{ ...SERVICE, depositAmount: 20 }] };
      mockRule = { data: { amountFixed: 50, amountPercent: null } };
      renderPage();
      expect(deposit()).toContain("Deposit €20");
      cleanup();
      mockServices = { data: [SERVICE] };
      renderPage();
      expect(deposit()).toContain("Deposit €50");
      cleanup();
      mockRule = { data: { amountFixed: null, amountPercent: 20 } };
      renderPage();
      expect(deposit()).toContain("Deposit depends on the artist");
      cleanup();
      mockServices = { data: [{ ...SERVICE, depositAmount: 0 }] };
      renderPage();
      expect(deposit()).not.toContain("Deposit");
    });

    it("shows eight, then the rest on request, with focus on the first new one", async () => {
      mockServices = { data: Array.from({ length: 10 }, (_, i) => ({ ...SERVICE, id: `s-${i}`, name: `Service ${i + 1}` })) };
      renderPage();
      expect(within(services()).getAllByRole("listitem")).toHaveLength(8);
      await userEvent.setup().click(screen.getByRole("button", { name: "Show all 10 services" }));
      const rows = within(services()).getAllByRole("listitem");
      expect(rows).toHaveLength(10);
      expect(rows[8]).toHaveFocus();
      expect(screen.queryByRole("button", { name: /show all/i })).not.toBeInTheDocument();
    });

    it("is left out when the studio has none, and when they can't be loaded", () => {
      renderPage();
      expect(screen.queryByRole("region", { name: "Services" })).not.toBeInTheDocument();
      cleanup();
      mockServices = { data: undefined, isError: true };
      renderPage();
      expect(screen.queryByRole("region", { name: "Services" })).not.toBeInTheDocument();
      expect(screen.getAllByRole("link", { name: "Book an appointment" })).toHaveLength(3);
    });

    it("has no links when nobody can be booked, and keeps the prices", () => {
      mockServices = { data: [SERVICE] };
      show({ showBookingCta: false });
      expect(within(services()).queryByRole("link")).not.toBeInTheDocument();
      expect(services()).toHaveTextContent(/Small tattoo.*From €80/);
    });
  });

  describe("how booking works", () => {
    const steps = () => within(screen.getByRole("region", { name: "How booking works" })).getAllByRole("listitem").map((li) => li.textContent);
    const READY = "Have a photo of the area and a reference image ready.";

    it("one artist and no services: only a time to choose", () => {
      show({ artists: [STUDIO.artists[0]] });
      expect(steps()).toEqual([
        `1Choose a timeDescribe your idea. ${READY}`,
        "2Send your requestYou pay nothing when you send it.",
        "3The studio replies within 24 hoursYou get the answer by email.",
      ]);
    });

    it("more artists, services, both", () => {
      renderPage();
      expect(steps()[0]).toBe(`1Choose an artist and a timePick an artist, or let the studio choose. ${READY}`);
      cleanup();
      mockServices = { data: [SERVICE] };
      renderPage();
      expect(steps()[0]).toBe(`1Choose a service and a timePick an artist, or let the studio choose. ${READY}`);
      cleanup();
      show({ artists: [STUDIO.artists[0]] });
      expect(steps()[0]).toBe(`1Choose a service and a time${READY}`);
    });

    it("names the deposit when a service or the studio's rule can ask for one", () => {
      const withDeposit = "3The studio replies within 24 hoursBy email. If there’s a deposit, you pay it separately.";
      mockServices = { data: [{ ...SERVICE, depositAmount: 20 }] };
      renderPage();
      expect(steps()[2]).toBe(withDeposit);
      cleanup();
      mockServices = { data: [] };
      mockRule = { data: { amountFixed: null, amountPercent: 20 } };
      renderPage();
      expect(steps()[2]).toBe(withDeposit);
    });

    // The answer can also be a no (Marketing's rule R1, 19 Dec 2026).
    it("says that the studio replies, never that it confirms", () => {
      renderPage();
      expect(screen.getByRole("region", { name: "How booking works" }).textContent).not.toMatch(/confirm/i);
    });

    // A deposit is a separate payment and doesn't reserve anything: the page must never suggest that it does.
    it("never says that a deposit holds or secures the time", () => {
      mockServices = { data: [{ ...SERVICE, depositAmount: 20 }] };
      renderPage();
      expect(document.body.textContent).not.toMatch(/secure|holds? (your|the) (time|slot|place)|reserve/i);
    });

    it("is left out when nobody can be booked", () => {
      show({ showBookingCta: false });
      expect(screen.queryByRole("region", { name: "How booking works" })).not.toBeInTheDocument();
    });
  });

  it("orders the sections: about, portfolio, services, artists, how booking works, reviews, and on a phone the questions", () => {
    mockServices = { data: [SERVICE] };
    renderPage();
    const main = screen.getByRole("heading", { name: "About" }).closest("section")!.parentElement!;
    expect(within(main).getAllByRole("heading", { level: 2 }).map((h) => h.textContent))
      .toEqual(["About", "Portfolio", "Services", "Artists", "How booking works", "Reviews", "Questions?"]);
  });

  // During a deploy the new page can still be answered by the old API, without the three new fields.
  it("still renders an answer without the logo, closures and card photos", () => {
    const old: Partial<PublicStudioResponse> = { ...STUDIO };
    delete old.logoUrl;
    delete old.upcomingClosures;
    mockUseGetPublicStudioQuery.mockReturnValue(answer(old));
    renderPage();
    expect(screen.getByRole("heading", { level: 1, name: "Ink Soul" })).toBeInTheDocument();
    expect(within(panelHours()).getByText("Open until 18:00")).toBeInTheDocument();
  });

  it("cover image renders with alt text including studio name", () => {
    renderPage();
    const img = screen.getByRole("img", { name: /Ink Soul cover/i });
    expect(img).toHaveAttribute("src", STUDIO.coverImageUrl);
  });

  describe("ClientPageHeader on StudioPortfolioPage", () => {
    it("renders 'Sign in' and 'Sign up' links when unauthenticated", () => {
      renderPage(null);
      expect(screen.getByRole("link", { name: "Sign in" })).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Sign up" })).toBeInTheDocument();
    });

    it("renders 'For studios' link when unauthenticated (LP1: replaced 'Register studio')", () => {
      renderPage(null);
      const link = screen.getByRole("link", { name: "For studios" });
      expect(link).toHaveAttribute("href", "/features");
      // A plain outline, as on Discover: the violet on this page belongs to Book an appointment.
      expect(link.className).not.toMatch(/primary/);
    });

    it("renders initials avatar when authenticated", () => {
      renderPage("fake-token");
      expect(screen.getByRole("button", { name: /account menu/i })).toBeInTheDocument();
    });

    it("renders the brand mark link home (REDESIGN-INK-RELAND R7)", () => {
      renderPage();
      expect(screen.getByRole("link", { name: "TattooOS — Home" })).toHaveAttribute("href", "/");
    });

    it("header is present in the loading skeleton", () => {
      mockUseGetPublicStudioQuery.mockReturnValue(LOADING);
      renderPage();
      expect(screen.getByLabelText(/loading studio page/i)).toBeInTheDocument();
    });

    it("header is present in the not-found error state", () => {
      mockUseGetPublicStudioQuery.mockReturnValue(failed(404));
      renderPage(null);
      expect(screen.getByRole("heading", { level: 1, name: "We can’t find this studio" })).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Sign in" })).toBeInTheDocument();
    });
  });
});
