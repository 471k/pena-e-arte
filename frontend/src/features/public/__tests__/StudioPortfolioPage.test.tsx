import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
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
let mockServices: { data?: PublicServiceResponse[]; isError?: boolean } = {};
let mockRule: { data?: { amountFixed: number | null; amountPercent: number | null } | null } = {};

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  return {
    ...actual,
    useGetPublicStudioQuery:       (...args: unknown[]) => mockUseGetPublicStudioQuery(...args),
    useGetStudioReviewsQuery:      (...args: unknown[]) => mockUseGetStudioReviewsQuery(...args),
    useGetPublicServicesQuery:     () => mockServices,
    useGetPublicDepositRuleQuery:  () => mockRule,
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
  mockUseGetPublicStudioQuery.mockReturnValue({ data: { ...STUDIO, ...studio }, isLoading: false, isError: false });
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
    mockServices = { data: [] };
    mockRule = { data: null };
    mockUseGetPublicStudioQuery.mockReturnValue({ data: STUDIO, isLoading: false, isError: false });
    mockUseGetStudioReviewsQuery.mockReturnValue({ data: { reviews: [], averageRating: null, reviewCount: 0 }, isLoading: false });
    mockNavigate.mockClear();
  });

  it("asks search engines not to list a studio its owner took off Discover; the page itself still renders", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({ data: { ...STUDIO, listedOnDiscover: false }, isLoading: false, isError: false });
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')?.getAttribute("content")).toBe("noindex");
    expect(screen.getByText("Ink Soul")).toBeInTheDocument();
  });

  it("carries no robots tag for a listed studio, or for a response without the field", () => {
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')).toBeNull();
    cleanup();
    mockUseGetPublicStudioQuery.mockReturnValue({ data: { ...STUDIO, listedOnDiscover: true }, isLoading: false, isError: false });
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')).toBeNull();
  });

  it("renders studio name and city when data loads", () => {
    renderPage();
    expect(screen.getByText("Ink Soul")).toBeInTheDocument();
    // City appears in main content and sidebar
    expect(screen.getAllByText("Porto").length).toBeGreaterThan(0);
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
    mockUseGetPublicStudioQuery.mockReturnValue({ data: undefined, isLoading: true, isError: false });
    renderPage();
    expect(screen.getByLabelText(/loading studio page/i)).toBeInTheDocument();
  });

  it("shows 'Studio not found' when isError is true", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({ data: undefined, isLoading: false, isError: true });
    renderPage();
    expect(screen.getByText("Studio not found.")).toBeInTheDocument();
  });

  // Two Book links: the sidebar's, and the quick-book bar's for screens below 1100 (jsdom has no media queries, so
  // both render here; which one shows at which width is e2e/public-page-breakpoints.spec.ts). They go to one place.
  it("renders 'Book an appointment' CTA when showBookingCta is true, in the sidebar and the quick-book bar", () => {
    renderPage();
    const links = screen.getAllByRole("link", { name: "Book an appointment" });
    expect(links).toHaveLength(2);
    expect(new Set(links.map((l) => l.getAttribute("href"))).size).toBe(1);
    expect(screen.getByLabelText("Quick book bar")).toContainElement(links[1]);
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
    mockUseGetPublicStudioQuery.mockReturnValue({
      data: { ...STUDIO, hours: STUDIO.hours.map((h) => ({ ...h, isOpen: false })) },
      isLoading: false,
      isError: false,
    });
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
    expect(within(panelHours()).getByText("Open now · closes 18:00")).toBeInTheDocument();
    // The folded hours' closed row is the status itself.
    expect(document.querySelector("summary")).toHaveTextContent("Open now · closes 18:00");
  });

  it("turns the status over when the time comes, and at once when a hidden tab comes back", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-22T17:59:30Z"));
    renderPage();
    expect(within(panelHours()).getByText("Open now · closes 18:00")).toBeInTheDocument();
    act(() => { vi.advanceTimersByTime(31_000); });
    expect(within(panelHours()).getByText("Closed now · opens Mon 09:00")).toBeInTheDocument();

    vi.setSystemTime(new Date("2026-12-28T10:00:00Z")); // no timer ran in between, as in a tab left in the background
    act(() => { document.dispatchEvent(new Event("visibilitychange")); });
    expect(within(panelHours()).getByText("Open now · closes 18:00")).toBeInTheDocument();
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
    expect(screen.queryByText(/open now|closed now|closed today/i)).not.toBeInTheDocument();
    expect(document.querySelector("summary")).toHaveTextContent("Hours");
  });

  it("shows no hours at all for a studio with no open day", () => {
    show({ hours: STUDIO.hours.map((h) => ({ ...h, isOpen: false })) });
    expect(screen.queryByRole("region", { name: "Hours" })).not.toBeInTheDocument();
    expect(document.querySelector("details")).toBeNull();
  });

  // ── New tests ────────────────────────────────────────────────────────────────

  it("renders studio rating when reviewCount > 0", () => {
    renderPage();
    expect(screen.getByRole("link", { name: /4\.7 · 12 reviews/ })).toHaveAttribute("href", "#reviews");
  });

  it("renders phone number link when phoneNumber is set", () => {
    renderPage();
    const phoneLink = screen.getByRole("link", { name: /call ink soul/i });
    expect(phoneLink).toHaveAttribute("href", "tel:+351 912 345 678");
  });

  it("renders Instagram link when instagramHandle is set", () => {
    renderPage();
    const igLink = screen.getByRole("link", { name: /instagram/i });
    expect(igLink).toHaveAttribute("href", "https://instagram.com/inksoultattoo");
  });

  it("names the platform in visible text and draws no brand logo (the icon alone no longer identifies it)", () => {
    renderPage();
    // Its name is what it shows, plus the new tab (WCAG 2.5.3): it used to be announced as "Ink Soul on Instagram".
    const igLink = screen.getByRole("link", { name: /^Instagram @inksoultattoo.*\(opens in a new tab\)$/ });
    expect(igLink).toHaveTextContent("Instagram");
    expect(igLink).toHaveTextContent("@inksoultattoo");
    // Decorative neutral icon only; platform logos are not used (logo-usage terms).
    const svg = igLink.querySelector("svg");
    expect(svg).toHaveAttribute("aria-hidden", "true");
    expect(svg?.getAttribute("class") ?? "").toContain("lucide-link");
  });

  it("renders 'Get directions' link to Google Maps when coordinates are set", () => {
    renderPage();
    const link = screen.getByRole("link", { name: "Get directions (opens Google Maps)" });
    expect(link).toHaveAttribute(
      "href",
      "https://www.google.com/maps/dir/?api=1&destination=41.1579%2C-8.6291",
    );
    expect(link).toHaveAttribute("target", "_blank");
    expect(link).toHaveAttribute("rel", "noopener noreferrer");
  });

  it("falls back to plain city text when the studio has no pinned location", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({
      data: { ...STUDIO, latitude: 0, longitude: 0 },
      isLoading: false,
      isError: false,
    });
    renderPage();
    expect(screen.queryByRole("link", { name: /directions/i })).not.toBeInTheDocument();
    // City appears in both the main content and the sidebar fallback text.
    expect(screen.getAllByText(STUDIO.city).length).toBeGreaterThan(0);
  });

  it("renders the full street address when addressLine1 is present, falling back to city otherwise", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({
      data: { ...STUDIO, addressLine1: "Rua das Flores 10", addressLine2: "2nd Floor" },
      isLoading: false,
      isError: false,
    });
    renderPage();
    // Under the name and once in the panel, not a third time inside the directions link.
    expect(screen.getAllByText("Rua das Flores 10, 2nd Floor, Porto")).toHaveLength(2);
  });

  it("shows the plain city text (no address) when addressLine1 is null", () => {
    renderPage();
    expect(screen.getAllByText(STUDIO.city).length).toBeGreaterThan(0);
    expect(screen.queryByText(/Rua das Flores/i)).not.toBeInTheDocument();
  });

  it("calls the panel's last part Location when there is no phone and no social link", () => {
    renderPage();
    expect(screen.getByRole("heading", { name: "Contact and location" })).toBeInTheDocument();
    cleanup();
    show({ phoneNumber: null, socialLinks: [] });
    expect(screen.getByRole("heading", { name: "Location" })).toBeInTheDocument();
  });

  it("renders gallery images when galleryImages is not empty", () => {
    renderPage();
    const galleryButtons = screen.getAllByRole("button", { name: /view portfolio image/i });
    expect(galleryButtons).toHaveLength(3);
  });

  it("gallery section is hidden when galleryImages is empty", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({
      data: { ...STUDIO, galleryImages: [] },
      isLoading: false,
      isError: false,
    });
    renderPage();
    expect(screen.queryByRole("button", { name: /view portfolio image/i })).not.toBeInTheDocument();
  });

  describe("artist cards", () => {
    it("have two links: booking with that artist chosen, and the profile", () => {
      renderPage();
      expect(screen.getByRole("link", { name: "Book with Maria" })).toHaveAttribute("href", "/book?studio=test-studio&artist=maria-silva");
      expect(screen.getByRole("link", { name: "View profile of Maria Silva" })).toHaveAttribute("href", "/artist/maria-silva");
    });

    it("have no booking link when the studio has booking turned off", () => {
      show({ showBookingCta: false });
      expect(screen.queryByRole("link", { name: /book/i })).not.toBeInTheDocument();
      expect(screen.getAllByRole("link", { name: /view profile/i })).toHaveLength(2);
    });

    it("name up to three styles, then how many more", () => {
      show({ artists: [{ ...STUDIO.artists[0], specializations: ["neo-traditional", "blackwork", "fineline", "realism", "japanese"] }] });
      const card = screen.getByRole("heading", { name: "Maria Silva" }).parentElement!;
      expect(card).toHaveTextContent("Neo-Traditional, Blackwork, Fineline +2 more styles");
    });

    it("show photos only when there is more than one artist: a lone artist's are already in Portfolio", () => {
      const previewImages = ["a", "b", "c", "d", "e"].map((n) => `https://cdn.example.com/${n}.jpg`);
      const artists = STUDIO.artists.map((a) => ({ ...a, previewImages: a.slug === "maria-silva" ? previewImages : [] }));
      show({ artists });
      expect(screen.getByRole("heading", { name: "Artists" })).toBeInTheDocument();
      expect(screen.getAllByRole("img", { name: "Tattoo by Maria Silva" })).toHaveLength(4);
      cleanup();
      show({ artists: [artists[0]] });
      expect(screen.getByRole("heading", { name: "Artist" })).toBeInTheDocument();
      expect(screen.queryByRole("img", { name: "Tattoo by Maria Silva" })).not.toBeInTheDocument();
    });
  });

  // The studio page is ours, on our domain: it keeps the line even when the studio has turned branding off.
  // Only the embed on the studio's own website follows that switch (Decisions Log, 14 Nov 2026).
  it("keeps 'Powered by TattooOS' even when the studio's branding switch is off", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({ data: { ...STUDIO, showPlatformBranding: false }, isLoading: false, isError: false });
    renderPage();
    expect(screen.getByRole("link", { name: "Powered by TattooOS" })).toBeInTheDocument();
  });

  it("ends in the site footer, the page's only <footer>, after 'Powered by TattooOS'", () => {
    renderPage();
    const footers = document.querySelectorAll("footer");
    expect(footers).toHaveLength(1);
    expect(within(footers[0]).getByRole("link", { name: "Privacy Policy" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Powered by TattooOS" }).compareDocumentPosition(footers[0]))
      .toBe(Node.DOCUMENT_POSITION_FOLLOWING);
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
    it("without a cover: a band with the studio's initials, no photo", () => {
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
        const box = screen.getByRole("heading", { level: 1 }).closest(".max-w-6xl");
        expect(box).toHaveClass("mx-auto", "w-full", "px-4");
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
      expect(screen.getAllByRole("link", { name: "Book an appointment" })).toHaveLength(2);
    });

    it("has no links when the studio has booking turned off", () => {
      mockServices = { data: [SERVICE] };
      show({ showBookingCta: false });
      expect(within(services()).queryByRole("link")).not.toBeInTheDocument();
      expect(services()).toHaveTextContent("Small tattoo");
    });
  });

  describe("how booking works", () => {
    const steps = () => within(screen.getByRole("region", { name: "How booking works" })).getAllByRole("listitem").map((li) => li.textContent);

    it("without services and without a deposit", () => {
      renderPage();
      expect(steps()).toEqual([
        "1Choose an artist and a time, and describe your idea.",
        "2Send your request. Nothing is charged when you send it.",
        "3The studio confirms by email.",
      ]);
    });

    it("with services, and with a deposit from either a service or the studio's rule", () => {
      mockServices = { data: [{ ...SERVICE, depositAmount: 20 }] };
      renderPage();
      expect(steps()[0]).toBe("1Choose a service, an artist and a time, and describe your idea.");
      expect(steps()[2]).toBe("3The studio confirms by email. If there’s a deposit, you pay it separately, after sending your request.");
      cleanup();
      mockServices = { data: [] };
      mockRule = { data: { amountFixed: null, amountPercent: 20 } };
      renderPage();
      expect(steps()[2]).toContain("If there’s a deposit");
    });

    // A deposit is a separate payment and doesn't reserve anything: the page must never suggest that it does.
    it("never says that a deposit holds or secures the time", () => {
      mockServices = { data: [{ ...SERVICE, depositAmount: 20 }] };
      renderPage();
      expect(document.body.textContent).not.toMatch(/secure|holds? (your|the) (time|slot|place)|reserve/i);
    });

    it("is left out when the studio has booking turned off", () => {
      show({ showBookingCta: false });
      expect(screen.queryByRole("region", { name: "How booking works" })).not.toBeInTheDocument();
    });
  });

  it("orders the sections: about, portfolio, services, how booking works, artists, reviews", () => {
    mockServices = { data: [SERVICE] };
    renderPage();
    const main = screen.getByRole("heading", { name: "About" }).closest(".space-y-10") as HTMLElement;
    expect(within(main).getAllByRole("heading", { level: 2 }).map((h) => h.textContent))
      .toEqual(["About", "Portfolio", "Services", "How booking works", "Artists", "Reviews"]);
  });

  // During a deploy the new page can still be answered by the old API, without the three new fields.
  it("still renders an answer without the logo, closures and card photos", () => {
    const old: Partial<PublicStudioResponse> = { ...STUDIO };
    delete old.logoUrl;
    delete old.upcomingClosures;
    mockUseGetPublicStudioQuery.mockReturnValue({ data: old, isLoading: false, isError: false });
    renderPage();
    expect(screen.getByRole("heading", { level: 1, name: "Ink Soul" })).toBeInTheDocument();
    expect(within(panelHours()).getByText("Open now · closes 18:00")).toBeInTheDocument();
  });

  it("cover image renders with alt text including studio name", () => {
    renderPage();
    const img = screen.getByRole("img", { name: /Ink Soul cover/i });
    expect(img).toHaveAttribute("src", STUDIO.coverImageUrl);
  });

  describe("PublicPageHeader on StudioPortfolioPage", () => {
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
      mockUseGetPublicStudioQuery.mockReturnValue({ data: undefined, isLoading: true, isError: false });
      renderPage();
      expect(screen.getByLabelText(/loading studio page/i)).toBeInTheDocument();
    });

    it("header is present in the not-found error state", () => {
      mockUseGetPublicStudioQuery.mockReturnValue({ data: undefined, isLoading: false, isError: true });
      renderPage(null);
      expect(screen.getByText("Studio not found.")).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Sign in" })).toBeInTheDocument();
    });
  });
});
