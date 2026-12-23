import { describe, it, expect, vi, beforeEach } from "vitest";
import { render, screen, fireEvent, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import { ArtistPortfolioPage } from "@/features/public/components/ArtistPortfolioPage";
import type { ArtistInstagramPostResponse, PublicArtistResponse, ArtistPortfolioImage } from "@/features/public/publicApi";

// ── Mocks ──────────────────────────────────────────────────────────────────────

vi.mock("react-router-dom", async (importOriginal) => {
  const actual = await importOriginal<typeof import("react-router-dom")>();
  return { ...actual, useParams: () => ({ slug: "maria-silva" }) };
});

const mockUseGetPublicArtistQuery  = vi.fn();
const mockUseGetArtistReviewsQuery = vi.fn();
const mockUseGetDesignCatalogQuery = vi.fn();
const mockUseGetEurAllRateQuery    = vi.fn();
const mockUseSlots                 = vi.fn();
let mockInstagram: { data?: ArtistInstagramPostResponse[]; isLoading: boolean } = { data: [], isLoading: false };

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  return {
    ...actual,
    useGetPublicArtistQuery:       (...args: unknown[]) => mockUseGetPublicArtistQuery(...args),
    useGetArtistReviewsQuery:      (...args: unknown[]) => mockUseGetArtistReviewsQuery(...args),
    useCreateStudioReviewMutation:         () => [vi.fn(), { isLoading: false }],
    useCreateArtistReviewMutation:         () => [vi.fn(), { isLoading: false }],
    useCreatePortfolioImageReviewMutation: () => [vi.fn(), { isLoading: false }],
    useGetPortfolioImageReviewsQuery:      () => ({ data: { reviews: [], averageRating: null, reviewCount: 0 }, isLoading: false }),
    useGetReviewableArtistAppointmentsQuery: () => ({ data: [], isLoading: false }),
    useGetReviewableStudioAppointmentsQuery: () => ({ data: [], isLoading: false }),
    useRecordArtistViewMutation:           () => [vi.fn(), { isLoading: false }],
    useGetArtistInstagramPostsQuery:       () => mockInstagram,
    useGetPublicServicesQuery:             () => ({ data: [], isLoading: false }),
    useGetPublicDepositRuleQuery:          () => ({ data: null, isLoading: false }),
    useGetPublicAvailableSlotsQuery:       (...args: unknown[]) => mockUseSlots(...args),
    useGetDesignCatalogQuery:              (...args: unknown[]) => mockUseGetDesignCatalogQuery(...args),
    useGetEurAllRateQuery:                 (...args: unknown[]) => mockUseGetEurAllRateQuery(...args),
  };
});

// ── Seed data ──────────────────────────────────────────────────────────────────

const ARTIST: PublicArtistResponse = {
  artistId:        "artist-001",
  name:            "Maria Silva",
  slug:            "maria-silva",
  bio:             "Specialises in neo-trad and blackwork.",
  profileImageUrl: null,
  portfolioImages: [
    { imageId: "img-001", imageUrl: "https://cdn.example.com/port1.jpg", style: null, category: null },
    { imageId: "img-002", imageUrl: "https://cdn.example.com/port2.jpg", style: null, category: null },
  ] satisfies ArtistPortfolioImage[],
  specializations: ["blackwork", "neo-traditional"],
  hourlyRate:      120,
  averageRating:   4.5,
  reviewCount:     8,
  studioName:      "Ink Soul",
  studioSlug:      "ink-soul",
  studioCity:      "Porto",
  studioTimezone:  "Europe/Lisbon",
  showBookingCta:  true,
  isOwnProfile:    false,
  socialLinks: [
    { platform: "Instagram", handle: "mariasilva.ink", isVerified: true, profileUrl: "https://instagram.com/mariasilva.ink" },
  ],
  currency: "EUR",
};

const POST: ArtistInstagramPostResponse = {
  id: "p1", instagramMediaId: "m1", mediaUrl: "https://cdn.example.com/ig1.jpg", thumbnailUrl: null, caption: "a rose",
  mediaType: "IMAGE", postedAt: "2026-12-01T09:00:00Z", isVisible: true,
};

// ── Helpers ────────────────────────────────────────────────────────────────────

const refetch = vi.fn();
const answer = (artist: PublicArtistResponse) => ({ currentData: artist, error: undefined, isFetching: false, refetch });
const LOADING = { currentData: undefined, error: undefined, isFetching: true, refetch };
/** What RTK Query keeps of a refused request: the server's status, or its own name for a request that never got there. */
const failed = (status: number | "FETCH_ERROR") =>
  ({ currentData: undefined, error: status === "FETCH_ERROR" ? { status, error: "Failed to fetch" } : { status, data: {} }, isFetching: false, refetch });

function show(artist: Partial<PublicArtistResponse>) {
  mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, ...artist }));
  renderPage();
}

function makeStore(token: string | null = null) {
  return configureStore({
    reducer: { auth: authReducer },
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    preloadedState: { auth: { user: null, token, tenantId: null, role: null } as any },
  });
}

function renderPage(token: string | null = null) {
  render(
    <Provider store={makeStore(token)}>
      <MemoryRouter>
        <ArtistPortfolioPage />
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("ArtistPortfolioPage", () => {
  beforeEach(() => {
    mockUseGetPublicArtistQuery.mockReturnValue(answer(ARTIST));
    mockUseGetArtistReviewsQuery.mockReturnValue({ data: { reviews: [], averageRating: null, reviewCount: 0 }, isLoading: false });
    mockUseGetDesignCatalogQuery.mockReturnValue({ data: [], isLoading: false });
    mockUseGetEurAllRateQuery.mockReturnValue({ data: undefined, isLoading: false });
    mockUseSlots.mockReset().mockReturnValue({ currentData: { slots: [], nextAvailable: "2099-12-24T09:00:00Z" }, isError: false });
    mockInstagram = { data: [], isLoading: false };
    refetch.mockClear();
  });

  it("renders artist name", () => {
    renderPage();
    expect(screen.getByRole("heading", { name: "Maria Silva" })).toBeInTheDocument();
  });

  describe("Flash catalog", () => {
    it("does not render the Flash section when there are no catalog items", () => {
      renderPage();
      expect(screen.queryByRole("heading", { name: "Flash" })).not.toBeInTheDocument();
    });

    it("renders a Flash section with items belonging to this artist", () => {
      mockUseGetDesignCatalogQuery.mockReturnValue({
        data: [
          { id: "d1", title: "Rose", description: null, price: 100, artistId: "artist-001", artistName: "Maria Silva", imageUrl: "https://cdn.example.com/flash1.jpg", currency: "EUR" },
          { id: "d2", title: "Other artist's flash", description: null, price: 80, artistId: "artist-002", artistName: "Someone Else", imageUrl: null, currency: "EUR" },
        ],
        isLoading: false,
      });
      renderPage();
      expect(screen.getByRole("heading", { name: "Flash" })).toBeInTheDocument();
      expect(screen.getByText("Rose")).toBeInTheDocument();
      expect(screen.queryByText("Other artist's flash")).not.toBeInTheDocument();
    });

    it("shows the price and a 'Book this design' link for each item", () => {
      mockUseGetDesignCatalogQuery.mockReturnValue({
        data: [
          { id: "d1", title: "Rose", description: null, price: 100, artistId: "artist-001", artistName: "Maria Silva", imageUrl: null, currency: "EUR" },
        ],
        isLoading: false,
      });
      renderPage();
      expect(screen.getByText("€100")).toBeInTheDocument();
      const link = screen.getByRole("link", { name: /book this design/i });
      expect(link.getAttribute("href")).toContain("/book?studio=ink-soul&artist=maria-silva");
    });

    it("is left out while the artist can't be booked: there would be nothing to do with a design", () => {
      mockUseGetDesignCatalogQuery.mockReturnValue({
        data: [{ id: "d1", title: "Rose", description: null, price: 100, artistId: "artist-001", artistName: "Maria Silva", imageUrl: null, currency: "EUR" }],
        isLoading: false,
      });
      show({ showBookingCta: false });
      expect(screen.queryByRole("heading", { name: "Flash" })).not.toBeInTheDocument();
      expect(screen.queryByRole("link", { name: /book/i })).not.toBeInTheDocument();
    });
  });

  it("names the social platform in visible text and draws no brand logo", () => {
    renderPage();
    // Its name is what it shows, plus the new tab (WCAG 2.5.3): it used to be announced as "Maria Silva on Instagram".
    const link = screen.getByRole("link", { name: "Instagram @mariasilva.ink (opens in a new tab)" });
    expect(link).toHaveAttribute("href", "https://instagram.com/mariasilva.ink");
    expect(link.querySelector("svg, img")).toBeNull();
    expect(screen.getByText("Verified")).toBeInTheDocument();
  });

  it("sets og:title meta tag with artist name", () => {
    renderPage();
    const ogTitle = document.head.querySelector('meta[property="og:title"]');
    expect(ogTitle?.getAttribute("content")).toContain("Maria Silva");
  });

  it("sets canonical link to /artist/{slug}, matching the router path", () => {
    renderPage();
    const canonical = document.head.querySelector('link[rel="canonical"]');
    expect(canonical?.getAttribute("href")).toBe("https://tattooos.co/artist/maria-silva");
  });

  it("injects JSON-LD structured data with Person schema for the artist", () => {
    renderPage();
    const script = document.head.querySelector('script[type="application/ld+json"]');
    expect(script).not.toBeNull();
    const json = JSON.parse(script!.textContent ?? "{}");
    expect(json["@type"]).toBe("Person");
    expect(json.name).toBe("Maria Silva");
    expect(json.url).toBe("https://tattooos.co/artist/maria-silva");
  });

  it("renders monogram avatar when profileImageUrl is null", () => {
    renderPage();
    // No <img> with profile photo alt text — only portfolio images
    const imgs = screen.queryAllByRole("img");
    const profileImg = imgs.find((img) =>
      img.getAttribute("alt")?.includes("Profile photo"),
    );
    expect(profileImg).toBeUndefined();
  });

  it("renders profile photo when profileImageUrl is set", () => {
    const artistWithAvatar = { ...ARTIST, profileImageUrl: "https://cdn.example.com/avatar.jpg" };
    mockUseGetPublicArtistQuery.mockReturnValue(answer(artistWithAvatar));
    renderPage();
    const profileImg = screen.getByAltText("Profile photo of Maria Silva");
    expect(profileImg).toBeInTheDocument();
    expect(profileImg.getAttribute("src")).toBe("https://cdn.example.com/avatar.jpg");
  });

  it("renders rating badge when reviewCount > 0", () => {
    renderPage();
    expect(screen.getByText(/8 review/i)).toBeInTheDocument();
  });

  // Five empty stars read as a rating of zero.
  it("shows no rating without reviews", () => {
    show({ reviewCount: 0, averageRating: null });
    expect(screen.queryByText(/be the first to review/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/\d reviews?/i)).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 2, name: "Reviews" })).toBeInTheDocument();
  });

  it("renders specialization chips when specializations is set", () => {
    renderPage();
    expect(screen.getByText("Blackwork")).toBeInTheDocument();
    expect(screen.getByText("Neo-Traditional")).toBeInTheDocument();
  });

  it("does not render specialization chips when specializations is empty", () => {
    mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, specializations: [] }));
    renderPage();
    expect(screen.queryByText("Blackwork")).not.toBeInTheDocument();
  });

  it("renders hourly rate when hourlyRate is not null", () => {
    renderPage();
    expect(screen.getByText(/€120\/hr/i)).toBeInTheDocument();
  });

  it("shows the lek beside the hourly rate for an Albanian EUR studio, at the latest rate", () => {
    mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, countryCode: "AL" }));
    mockUseGetEurAllRateQuery.mockReturnValue({
      data: { rate: 90.74, rateDate: "2026-12-04", source: "BoA-Fix", isStale: false }, isLoading: false,
    });
    renderPage();
    expect(screen.getByText(/€120 \(≈ ALL\s10,889\)\/hr/)).toBeInTheDocument();
  });

  // The page used to print "€120 (≈ ALL NaN)/hr" when the exchange-rate answer was not a usable rate.
  it.each([
    ["null",          null],
    ["a zero rate",   { rate: 0, rateDate: "2026-12-04", source: "BoA-Fix", isStale: false }],
    ["text",          { rate: "abc", rateDate: "2026-12-04", source: "BoA-Fix", isStale: false }],
    ["an empty list", []],
  ])("shows only the studio's own price when the exchange-rate answer is %s", (_label, data) => {
    mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, countryCode: "AL" }));
    mockUseGetEurAllRateQuery.mockReturnValue({ data, isLoading: false });
    renderPage();

    expect(screen.getByText(/^€120\/hr$/)).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/NaN|≈|ALL\s/);
  });

  it("does not render hourly rate when hourlyRate is null", () => {
    mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, hourlyRate: null }));
    renderPage();
    expect(screen.queryByText(/\/hr/i)).not.toBeInTheDocument();
  });

  // Three Book links: the card's, the phone box's for large text and the quick-book bar's (see StudioPortfolioPage.test).
  // Guest checkout (Decision #1/#13, 2026-08-31): /book itself branches on auth state, so they go straight there for
  // everyone, never through a forced /login hop. This page was missed when guest checkout shipped, 2026-09-02.
  it.each([["signed out", null], ["signed in", "test-token"]])("'Book with Maria' leads straight to booking, %s", (_label, token) => {
    renderPage(token);
    const links = screen.getAllByRole("link", { name: "Book with Maria" });
    expect(links).toHaveLength(3);
    expect(new Set(links.map((l) => l.getAttribute("href")))).toEqual(new Set(["/book?studio=ink-soul&artist=maria-silva"]));
    expect(screen.getByRole("region", { name: "Quick book bar" })).toContainElement(links[2]);
  });

  it("has no Book link and no next open time while the artist can't be booked", () => {
    show({ showBookingCta: false });
    expect(screen.queryByRole("link", { name: /^book/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Quick book bar" })).not.toBeInTheDocument();
    expect(screen.queryByText("Next open time")).not.toBeInTheDocument();
    expect(mockUseSlots).toHaveBeenLastCalledWith(expect.anything(), { skip: true });
  });

  it("names this artist's next open time, on the studio's clock", () => {
    renderPage();
    expect(mockUseSlots).toHaveBeenLastCalledWith(expect.objectContaining({ slug: "ink-soul", artistId: "artist-001" }), { skip: false });
    expect(screen.getAllByText("Next open time").map((el) => el.nextElementSibling?.textContent)).toEqual(["Thu 24 Dec, 09:00", "Thu 24 Dec, 09:00"]);
  });

  // An older API can still answer during a deploy, without the studio's city and zone.
  it("shows the page and the Book button without the studio's city and zone", () => {
    show({ studioCity: undefined, studioTimezone: undefined });
    expect(screen.getByRole("heading", { level: 1 }).nextElementSibling).toHaveTextContent(/^at Ink Soul$/);
    expect(screen.queryByText("Next open time")).not.toBeInTheDocument();
    expect(screen.getAllByRole("link", { name: "Book with Maria" })).toHaveLength(3);
  });

  it("renders portfolio images as buttons with aria-labels", () => {
    renderPage();
    const imageButtons = screen.getAllByRole("button", { name: /view portfolio image/i });
    expect(imageButtons).toHaveLength(2);
  });

  it("clicking a portfolio image opens the lightbox", () => {
    renderPage();
    const imageButtons = screen.getAllByRole("button", { name: /view portfolio image/i });
    fireEvent.click(imageButtons[0]);
    const lightboxImg = screen.getByAltText(/tattoo portfolio by maria silva/i);
    expect(lightboxImg).toBeInTheDocument();
  });

  it("renders profile strength nudge only when isOwnProfile is true", () => {
    const ownProfileArtist = {
      ...ARTIST,
      isOwnProfile:    true,
      bio:             null,
      profileImageUrl: null,
      specializations: [],
      hourlyRate:      null,
      portfolioImages: [] as ArtistPortfolioImage[],
    };
    mockUseGetPublicArtistQuery.mockReturnValue(answer(ownProfileArtist));
    renderPage();
    expect(screen.getByText(/profile.*% complete/i)).toBeInTheDocument();
  });

  it("an unlisted studio's artist page asks search engines not to list it, and tells only the artist why", () => {
    mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, listedOnDiscover: false }));
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')?.getAttribute("content")).toBe("noindex");
    // A visitor is not told the studio chose to stay off Discover.
    expect(screen.queryByText(/not listed on Discover/i)).not.toBeInTheDocument();
    cleanup();

    mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, listedOnDiscover: false, isOwnProfile: true }));
    renderPage();
    expect(screen.getByRole("note")).toHaveTextContent(/Your studio is not listed on Discover/);
    expect(screen.getByRole("note")).toHaveTextContent(/Your link still works/);
  });

  it("a listed studio's artist page carries no robots tag and no notice, own page included", () => {
    mockUseGetPublicArtistQuery.mockReturnValue(answer({ ...ARTIST, listedOnDiscover: true, isOwnProfile: true }));
    renderPage();
    expect(document.head.querySelector('meta[name="robots"]')).toBeNull();
    expect(screen.queryByText(/not listed on Discover/i)).not.toBeInTheDocument();
  });

  it("hides profile strength nudge when isOwnProfile is false", () => {
    renderPage();
    expect(screen.queryByText(/profile.*% complete/i)).not.toBeInTheDocument();
  });

  describe("without a portfolio", () => {
    const headings = () => screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent);

    it("a visitor sees no empty box: the Instagram photos are the work, and it says where they come from", () => {
      mockInstagram = { data: [POST], isLoading: false };
      show({ portfolioImages: [] });
      expect(headings()).toEqual(["Work", "Reviews"]);
      expect(screen.getByText("From Maria’s Instagram")).toBeInTheDocument();
      expect(screen.queryByText(/no portfolio images yet/i)).not.toBeInTheDocument();
    });

    it("beside a portfolio they keep their own heading", () => {
      mockInstagram = { data: [POST], isLoading: false };
      renderPage();
      expect(headings()).toEqual(["Portfolio", "Instagram", "Reviews"]);
      expect(screen.queryByText("From Maria’s Instagram")).not.toBeInTheDocument();
    });

    it("and without photos it says so, also when none of them loads, but not before they are here", () => {
      const none = "Maria hasn’t added any work yet.";
      show({ portfolioImages: [] });
      expect(screen.getByText(none)).toBeInTheDocument();
      cleanup();
      mockInstagram = { isLoading: true };
      show({ portfolioImages: [] });
      expect(screen.queryByText(none)).not.toBeInTheDocument();
      cleanup();
      mockInstagram = { data: [POST], isLoading: false };
      show({ portfolioImages: [] });
      fireEvent.error(screen.getByRole("img", { name: "a rose" }));
      expect(screen.getByText(none)).toBeInTheDocument();
      expect(headings()).toEqual(["Reviews"]);
    });

    it("the artist keeps the empty box on their own page: it's where the work will go", () => {
      show({ portfolioImages: [], isOwnProfile: true });
      expect(screen.getByRole("heading", { level: 2, name: "Portfolio" })).toBeInTheDocument();
      expect(screen.getByText(/no portfolio images yet/i)).toBeInTheDocument();
      expect(screen.queryByText(/hasn’t added any work yet/)).not.toBeInTheDocument();
    });
  });

  it("names the studio once under the artist's name, with its city, and leads back to it", () => {
    renderPage();
    expect(screen.getByRole("heading", { level: 1 }).nextElementSibling).toHaveTextContent(/^at Ink Soul, Porto$/);
    const links = screen.getAllByRole("link", { name: "Ink Soul" }); // the back link and the line under the name
    expect(links.map((l) => l.getAttribute("href"))).toEqual(["/s/ink-soul", "/s/ink-soul"]);
    expect(screen.queryByRole("button", { name: "Back" })).not.toBeInTheDocument(); // opened directly
    expect(screen.queryByRole("heading", { name: "Studio" })).not.toBeInTheDocument();
  });

  it("has no 'Powered by TattooOS', and ends in the site footer", () => {
    renderPage();
    expect(screen.queryByText(/powered by/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /powered by/i })).not.toBeInTheDocument();
    expect(document.querySelectorAll("footer")).toHaveLength(1);
    expect(screen.getAllByRole("main")).toHaveLength(1);
  });

  it("shows loading skeleton while fetching", () => {
    mockUseGetPublicArtistQuery.mockReturnValue(LOADING);
    renderPage();
    expect(screen.getByLabelText(/loading artist profile/i)).toBeInTheDocument();
  });

  it("404: the artist isn't there", () => {
    mockUseGetPublicArtistQuery.mockReturnValue(failed(404));
    renderPage();
    expect(within(screen.getByRole("alert")).getByRole("heading", { level: 1 })).toHaveTextContent("We can’t find this artist");
    expect(screen.getByText("The link may have a typing mistake, or the artist has left TattooOS.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Find an artist" })).toHaveAttribute("href", "/discover");
    expect(document.title).toContain("We can’t find this artist");
  });

  it.each([429, 500, "FETCH_ERROR"] as const)("%s: it didn't load, and can be tried again", async (status) => {
    mockUseGetPublicArtistQuery.mockReturnValue(failed(status));
    renderPage();
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("This page didn’t load");
    await userEvent.setup().click(screen.getByRole("button", { name: "Try again" }));
    expect(refetch).toHaveBeenCalledTimes(1);
  });

  describe("ClientPageHeader on ArtistPortfolioPage", () => {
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
      mockUseGetPublicArtistQuery.mockReturnValue(LOADING);
      renderPage();
      expect(screen.getByLabelText(/loading artist profile/i)).toBeInTheDocument();
    });

    it("header is present in the not-found error state", () => {
      mockUseGetPublicArtistQuery.mockReturnValue(failed(404));
      renderPage(null);
      expect(screen.getByRole("heading", { level: 1, name: "We can’t find this artist" })).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Sign in" })).toBeInTheDocument();
    });
  });

  describe("category filtering", () => {
    it("does not render category tabs when fewer than 2 distinct categories are present", () => {
      renderPage();
      expect(screen.queryByRole("group", { name: "Show" })).not.toBeInTheDocument();
    });

    it("renders category tabs and filters images when >= 2 distinct categories are present", () => {
      mockUseGetPublicArtistQuery.mockReturnValue(answer({
          ...ARTIST,
          portfolioImages: [
            { imageId: "img-fresh", imageUrl: "https://cdn.example.com/fresh.jpg", style: null, category: "fresh" },
            { imageId: "img-design", imageUrl: "https://cdn.example.com/design.jpg", style: null, category: "design" },
          ] satisfies ArtistPortfolioImage[],
        }));
      renderPage();

      const group = screen.getByRole("group", { name: "Show" });
      expect(group).toBeInTheDocument();

      expect(screen.getAllByRole("button", { name: /view portfolio image/i })).toHaveLength(2);

      fireEvent.click(screen.getByRole("button", { name: "Flash & designs" }));
      expect(screen.getAllByRole("button", { name: /view portfolio image/i })).toHaveLength(1);
    });

    it("combines an active category with an active style filter", () => {
      mockUseGetPublicArtistQuery.mockReturnValue(answer({
          ...ARTIST,
          portfolioImages: [
            { imageId: "img-1", imageUrl: "https://cdn.example.com/1.jpg", style: "blackwork", category: "fresh" },
            { imageId: "img-2", imageUrl: "https://cdn.example.com/2.jpg", style: "realism", category: "fresh" },
            { imageId: "img-3", imageUrl: "https://cdn.example.com/3.jpg", style: "blackwork", category: "design" },
          ] satisfies ArtistPortfolioImage[],
        }));
      renderPage();

      fireEvent.click(screen.getByRole("button", { name: "Fresh" }));
      fireEvent.click(screen.getByRole("button", { name: "Blackwork" }));

      expect(screen.getAllByRole("button", { name: /view portfolio image/i })).toHaveLength(1);
    });
  });
});
