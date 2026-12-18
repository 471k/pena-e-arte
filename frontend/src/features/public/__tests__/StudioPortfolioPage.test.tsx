import { describe, it, expect, vi, beforeEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import { StudioPortfolioPage } from "@/features/public/components/StudioPortfolioPage";
import type { PublicStudioResponse } from "@/features/public/publicApi";

// ── Mocks ──────────────────────────────────────────────────────────────────────

const mockNavigate = vi.fn();

vi.mock("react-router-dom", async (importOriginal) => {
  const actual = await importOriginal<typeof import("react-router-dom")>();
  return { ...actual, useParams: () => ({ slug: "test-studio" }), useNavigate: () => mockNavigate };
});

const mockUseGetPublicStudioQuery  = vi.fn();
const mockUseGetStudioReviewsQuery = vi.fn();

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  return {
    ...actual,
    useGetPublicStudioQuery:       (...args: unknown[]) => mockUseGetPublicStudioQuery(...args),
    useGetStudioReviewsQuery:      (...args: unknown[]) => mockUseGetStudioReviewsQuery(...args),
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

function renderPage(token: string | null = null) {
  render(
    <Provider store={makeStore(token)}>
      <MemoryRouter>
        <StudioPortfolioPage />
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("StudioPortfolioPage", () => {
  beforeEach(() => {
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
  it("renders 'Book an Appointment' CTA when showBookingCta is true, in the sidebar and the quick-book bar", () => {
    renderPage();
    const links = screen.getAllByRole("link", { name: "Book an Appointment" });
    expect(links).toHaveLength(2);
    expect(new Set(links.map((l) => l.getAttribute("href"))).size).toBe(1);
    expect(screen.getByLabelText("Quick book bar")).toContainElement(links[1]);
  });

  it("Book an Appointment links directly to /book when unauthenticated (guest checkout)", () => {
    renderPage(null);
    for (const link of screen.getAllByRole("link", { name: "Book an Appointment" })) {
      expect(link.getAttribute("href")).toMatch(/^\/book\?studio=/);
      expect(link.getAttribute("href")).not.toMatch(/\/login/);
    }
  });

  it("Book an Appointment links directly to /book when authenticated", () => {
    renderPage("fake-token");
    for (const link of screen.getAllByRole("link", { name: "Book an Appointment" })) {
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

  it("renders visible studio hours for open days only, Monday first", () => {
    renderPage();
    expect(screen.getByText("Mon 09:00–18:00")).toBeInTheDocument();
    expect(screen.getByText("Tue 09:00–18:00")).toBeInTheDocument();
    expect(screen.queryByText(/Sun /)).not.toBeInTheDocument();
  });

  // ── New tests ────────────────────────────────────────────────────────────────

  it("renders studio rating when reviewCount > 0", () => {
    renderPage();
    expect(screen.getByText(/4\.7/)).toBeInTheDocument();
    expect(screen.getByText(/12 reviews/)).toBeInTheDocument();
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
    const igLink = screen.getByRole("link", { name: /instagram/i });
    expect(igLink).toHaveTextContent("Instagram");
    expect(igLink).toHaveTextContent("@inksoultattoo");
    // Decorative neutral icon only; platform logos are not used (logo-usage terms).
    const svg = igLink.querySelector("svg");
    expect(svg).toHaveAttribute("aria-hidden", "true");
    expect(svg?.getAttribute("class") ?? "").toContain("lucide-link");
  });

  it("renders 'Get Directions' link to Google Maps when coordinates are set", () => {
    renderPage();
    const link = screen.getByRole("link", { name: /get directions/i });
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
    expect(screen.queryByRole("link", { name: /get directions/i })).not.toBeInTheDocument();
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
    expect(screen.getByText("Rua das Flores 10, 2nd Floor, Porto")).toBeInTheDocument();
  });

  it("shows the plain city text (no address) when addressLine1 is null", () => {
    renderPage();
    expect(screen.getAllByText(STUDIO.city).length).toBeGreaterThan(0);
    expect(screen.queryByText(/Rua das Flores/i)).not.toBeInTheDocument();
  });

  it("'Get Directions' link label uses the street address when present", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({
      data: { ...STUDIO, addressLine1: "Rua das Flores 10" },
      isLoading: false,
      isError: false,
    });
    renderPage();
    expect(screen.getByRole("link", { name: /get directions — rua das flores 10/i })).toBeInTheDocument();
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

  it("artist cards include ChevronRight affordance via aria-label on the Link", () => {
    renderPage();
    expect(screen.getByRole("link", { name: "View Maria Silva's portfolio" })).toBeInTheDocument();
  });

  it("renders artist specialization under artist name", () => {
    renderPage();
    expect(screen.getByText("Neo-Traditional")).toBeInTheDocument();
  });

  // The studio page is ours, on our domain: it keeps the line even when the studio has turned branding off.
  // Only the embed on the studio's own website follows that switch (Decisions Log, 14 Nov 2026).
  it("keeps 'Powered by TattooOS' even when the studio's branding switch is off", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({ data: { ...STUDIO, showPlatformBranding: false }, isLoading: false, isError: false });
    renderPage();
    expect(screen.getByRole("link", { name: "Powered by TattooOS" })).toBeInTheDocument();
  });

  it("'Browse studios' back button navigates to /discover when there's no in-app history", async () => {
    const user = userEvent.setup();
    renderPage();
    const backButton = screen.getByRole("button", { name: /back to studio discovery/i });
    await user.click(backButton);
    expect(mockNavigate).toHaveBeenCalledWith("/discover");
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
      expect(screen.getByRole("link", { name: "For studios" })).toHaveAttribute("href", "/features");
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
