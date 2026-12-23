import { describe, it, expect, vi, beforeEach } from "vitest";
import { render, screen, fireEvent } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";

import { EmbedPage } from "@/features/public/components/EmbedPage";
import type { PublicStudioResponse } from "@/features/public/publicApi";

// ── Mocks ──────────────────────────────────────────────────────────────────────

vi.mock("react-router-dom", async (importOriginal) => {
  const actual = await importOriginal<typeof import("react-router-dom")>();
  return { ...actual, useParams: () => ({ studioSlug: "tinta-alma" }) };
});

const mockUseGetPublicStudioQuery = vi.fn();

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  return {
    ...actual,
    useGetPublicStudioQuery: (...args: unknown[]) => mockUseGetPublicStudioQuery(...args),
  };
});

// ── Seed data ──────────────────────────────────────────────────────────────────

const STUDIO: PublicStudioResponse = {
  studioId:        "studio-001",
  name:            "Tinta & Alma",
  slug:            "tinta-alma",
  city:            "Porto",
  latitude:        41.1579,
  longitude:       -8.6291,
  description:     "Premier tattoo studio in Porto.",
  coverImageUrl:   null,
  phoneNumber:     null,
  averageRating:   null,
  reviewCount:     0,
  galleryImages:   [],
  artists: [
    {
      artistId:        "artist-001",
      name:            "Rafaela Costa",
      slug:            "rafaela-costa",
      bio:             null,
      profileImageUrl: null,
      specializations: [],
      averageRating:   null,
      reviewCount:     0,
    },
    {
      artistId:        "artist-002",
      name:            "João Dias",
      slug:            "joao-dias",
      bio:             "Neo-trad specialist.",
      profileImageUrl: null,
      specializations: [],
      averageRating:   null,
      reviewCount:     0,
    },
  ],
  showBookingCta: true,
  socialLinks: [],
  hours: [],
  timezone: "Europe/Lisbon",
  showPlatformBranding: true,
  addressLine1: null,
  addressLine2: null,
  postalCode: null,
  currency: "EUR",
  countryCode: "AL",
};

// ── Helpers ────────────────────────────────────────────────────────────────────

const refetch = vi.fn();
const answer = (studio: PublicStudioResponse) => ({ currentData: studio, error: undefined, isFetching: false, refetch });

function renderPage() {
  return render(
    <MemoryRouter>
      <EmbedPage />
    </MemoryRouter>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("EmbedPage", () => {
  beforeEach(() => {
    refetch.mockClear();
    mockUseGetPublicStudioQuery.mockReturnValue(answer(STUDIO));
  });

  it("shows skeleton while loading", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({ currentData: undefined, error: undefined, isFetching: true, refetch });
    renderPage();
    expect(screen.getByLabelText("Loading booking widget")).toBeInTheDocument();
  });

  it("shows error state when studio not found", () => {
    mockUseGetPublicStudioQuery.mockReturnValue({ currentData: undefined, error: { status: 404, data: {} }, isFetching: false, refetch });
    renderPage();
    expect(screen.getByRole("alert")).toHaveTextContent("Studio not found.");
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
  });

  // Only the server's 404 says that the studio doesn't exist: on the studio's own website every failure used to.
  it.each([{ status: 429, data: {} }, { status: 500, data: {} }, { status: "FETCH_ERROR", error: "Failed to fetch" }])(
    "says that it didn't load, and can try again: $status", (error) => {
      mockUseGetPublicStudioQuery.mockReturnValue({ currentData: undefined, error, isFetching: false, refetch });
      renderPage();
      expect(screen.getByRole("alert")).toHaveTextContent("This didn’t load.");
      fireEvent.click(screen.getByRole("button", { name: "Try again" }));
      expect(refetch).toHaveBeenCalledTimes(1);
    });

  it("renders studio name, book button, and artist list", () => {
    renderPage();
    expect(screen.getByText("Tinta & Alma")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Book an appointment" })).toBeInTheDocument();
    expect(screen.getByText("Rafaela Costa")).toBeInTheDocument();
    expect(screen.getByText("João Dias")).toBeInTheDocument();
  });

  it("shows an empty-state message when the studio has no artists", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, artists: [] }));
    renderPage();
    expect(screen.getByText(/artists being added soon/i)).toBeInTheDocument();
  });

  // The embed is on the studio's own website, so it follows the studio's branding switch (14 Nov 2026).
  it("shows the Powered by TattooOS badge while the studio's branding switch is on", () => {
    renderPage();
    const link = screen.getByRole("link", { name: "Powered by TattooOS" });
    // Destination unchanged by the brand master; only the artwork changed.
    expect(link.getAttribute("href")).toBe("https://app.tattooos.co");
    expect(link.getAttribute("target")).toBe("_blank");
    expect(link.getAttribute("rel")).toBe("noopener noreferrer");
    // Brand master 1.0.0 powered-by lockup, decorative: the link's aria-label is its one name.
    const img = link.querySelector("img");
    expect(img?.getAttribute("src")).toBe("/brand/after-hours/1.0.0/lockups/powered-by-on-light.svg");
    expect(img?.getAttribute("alt")).toBe("");
    expect(screen.getAllByRole("link", { name: /powered by tattooos/i })).toHaveLength(1);
  });

  it("leaves the badge out when the studio has turned branding off", () => {
    mockUseGetPublicStudioQuery.mockReturnValue(answer({ ...STUDIO, showPlatformBranding: false }));
    const { container } = renderPage();
    expect(screen.queryByRole("link", { name: /powered by tattooos/i })).not.toBeInTheDocument();
    expect(container.querySelector('img[src*="powered-by"]')).toBeNull();
    expect(screen.queryByText(/powered by tattooos/i)).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Book an appointment" })).toBeInTheDocument();
  });
});
