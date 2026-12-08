import { describe, it, expect, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { StudioCard, StudioMonogram, StudioSkeleton } from "@/features/public/components/StudioCard";
import type { NearbyStudioResponse } from "@/features/public/publicApi";

// LP3 PR-1 moved these out of DiscoverPage.tsx unchanged; these pin what Discover showed before the move.

const STUDIO: NearbyStudioResponse = {
  studioId:      "studio-1",
  name:          "Ink & Soul",
  slug:          "ink-soul",
  city:          "Tirana",
  coverImageUrl: null,
  distanceKm:    2.4,
  artistCount:   3,
  averageRating: 4.5,
  reviewCount:   12,
};

function renderCard(studio: NearbyStudioResponse) {
  render(<MemoryRouter><StudioCard studio={studio} /></MemoryRouter>);
}

afterEach(() => cleanup());

describe("StudioCard", () => {
  it("links to the studio's public page and shows name, city, rating, distance and artist count", () => {
    renderCard(STUDIO);
    expect(screen.getByRole("link")).toHaveAttribute("href", "/s/ink-soul");
    expect(screen.getByText("Ink & Soul")).toBeInTheDocument();
    expect(screen.getByText("Tirana")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: /rating/i })).toBeInTheDocument();
    expect(screen.getByText("(12)")).toBeInTheDocument();
    expect(screen.getByText(/2\.4/)).toBeInTheDocument();
    expect(screen.getByText("3 artists")).toBeInTheDocument();
  });

  it("without a cover photo shows the monogram (first letters of the first two words), hidden from assistive tech", () => {
    renderCard(STUDIO);
    expect(screen.queryByRole("img", { name: /cover/i })).not.toBeInTheDocument();
    const monogram = screen.getByText("I&");
    expect(monogram.closest("[aria-hidden='true']")).not.toBeNull();
  });

  it("with a cover photo shows it, lazy-loaded, with the studio's name in its alt text", () => {
    renderCard({ ...STUDIO, coverImageUrl: "https://example.com/cover.jpg" });
    const img = screen.getByRole("img", { name: "Ink & Soul cover" });
    expect(img).toHaveAttribute("src", "https://example.com/cover.jpg");
    expect(img).toHaveAttribute("loading", "lazy");
  });

  it("says 'No reviews yet' with no reviews, '1 artist' singular, and metres under 1 km", () => {
    renderCard({ ...STUDIO, reviewCount: 0, averageRating: null, artistCount: 1, distanceKm: 0.35 });
    expect(screen.getByText(/no reviews yet/i)).toBeInTheDocument();
    expect(screen.getByText("1 artist")).toBeInTheDocument();
    expect(screen.getByText(/350/)).toBeInTheDocument();
  });

  it("hides the artist line when the studio has no artists", () => {
    renderCard({ ...STUDIO, artistCount: 0 });
    expect(screen.queryByText(/artist/)).not.toBeInTheDocument();
  });
});

describe("StudioMonogram", () => {
  it("uses up to two initials, upper-cased", () => {
    render(<StudioMonogram name="black   ink studio" />);
    expect(screen.getByText("BI")).toBeInTheDocument();
  });
});

describe("StudioSkeleton", () => {
  it("is a busy region labelled 'Loading studios' with six placeholder cards", () => {
    render(<StudioSkeleton />);
    const region = screen.getByLabelText("Loading studios");
    expect(region).toHaveAttribute("aria-busy", "true");
    expect(region.children).toHaveLength(6);
  });
});
