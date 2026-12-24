import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { createMemoryRouter, RouterProvider } from "react-router-dom";

import authReducer from "@/features/auth/authSlice";
import { BookPage } from "@/features/appointments/components/BookPage";

// The signed-out booking page around the form: what it asks for, what it says when it can't show the form, and what it
// hands on. The form itself: GuestBookAppointmentForm.test.tsx.

const LUNA  = { artistId: "a-001", name: "Luna Artista", avatarUrl: null, specializations: [], hourlyRate: null };
const MARCO = { ...LUNA, artistId: "a-002", name: "Marco Artista" };
const STUDIO = {
  studioId: "s-001", name: "Test Studio", slug: "test-studio", city: "Porto", addressLine1: "Rua das Flores 1", addressLine2: null,
  logoUrl: null, phoneNumber: "+351912345678", currency: "EUR", countryCode: "PT", timezone: "Europe/Lisbon",
  socialLinks: [{ platform: "Instagram", handle: "test.studio", profileUrl: "https://instagram.com/test.studio", isVerified: false }],
  artists: [{ artistId: "a-001", slug: "luna" }, { artistId: "a-002", slug: "marco" }], showBookingCta: true,
};

let studio: { currentData?: unknown; data?: unknown; error?: unknown; isFetching: boolean; refetch: () => void };
let artists: { data?: (typeof LUNA)[]; isLoading: boolean };
const asked: string[] = [];
const retry = vi.fn();

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  const ask = (what: string, slug: unknown): void => { asked.push(`${what} ${String(slug)}`); };
  return {
    ...actual,
    useGetPublicStudioQuery:             (slug: unknown) => { ask("studio", slug); return studio; },
    useGetPublicBookingArtistsQuery:     (slug: unknown) => { ask("artists", slug); return artists; },
    useGetPublicServicesQuery:           (slug: unknown) => { ask("services", slug); return { data: [] }; },
    useGetPublicDepositRuleQuery:        (slug: unknown) => { ask("deposit rule", slug); return { data: null }; },
    useCheckPublicSlotAvailabilityQuery: () => ({ data: undefined, isFetching: false }),
    useGetPublicAvailableSlotsQuery:     () => ({ data: undefined, isFetching: false, isError: false, refetch: vi.fn() }),
    useCreateGuestAppointmentMutation:   () => [vi.fn(), { isLoading: false }],
    usePresignGuestUploadMutation:       () => [vi.fn(), { isLoading: false }],
  };
});

const found = (value: unknown = STUDIO): typeof studio => ({ currentData: value, data: value, isFetching: false, refetch: retry });

beforeEach(() => {
  studio = found();
  artists = { data: [LUNA, MARCO], isLoading: false };
  asked.length = 0;
  retry.mockReset();
});
afterEach(cleanup);

function renderPage(url = "/book?studio=test-studio", state?: unknown) {
  const [pathname, search] = url.split("?");
  const router = createMemoryRouter(
    [{ path: "/book", element: <BookPage /> }, { path: "*", element: null }],
    { initialEntries: [{ pathname, search: search ? `?${search}` : "", state }] },
  );
  const store = configureStore({ reducer: { auth: authReducer } });
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  return router;
}

describe("the signed-out booking page", () => {
  it("is in the ink look, names the studio in the title and leads back to it", () => {
    renderPage();
    expect(screen.getByRole("heading", { level: 1, name: "Book an appointment" }).closest("[data-theme]"))
      .toHaveAttribute("data-theme", "public-ink");
    expect(document.title).toBe("Book at Test Studio — TattooOS");
    expect(screen.getByRole("link", { name: /Test Studio$/ })).toHaveAttribute("href", "/s/test-studio");
  });

  it("goes back to the studio even when the visitor came from the artist's page", async () => {
    const router = renderPage("/artist/luna");
    await router.navigate("/book?studio=test-studio&artist=luna");
    await userEvent.setup().click(await screen.findByRole("link", { name: /Test Studio$/ }));
    expect(router.state.location.pathname).toBe("/s/test-studio");
  });

  it("says what to have ready, beside the form", () => {
    renderPage();
    const ready = screen.getByRole("complementary", { name: "Have these ready" });
    expect(within(ready).getAllByRole("listitem").map((item) => item.textContent)).toEqual([
      "A photo of the areaSo your artist sees the skin, the size and the place",
      "A reference imageThe style or idea you have in mind",
      "Your phone numberSo the studio can reach you",
    ]);
    expect(within(ready).getByText("Rua das Flores 1, Porto")).toBeInTheDocument();
    expect(screen.getByRole("form", { name: "Booking request" })).toBeInTheDocument();
  });

  it("asks for the studio and the form's lists at once, and shows a skeleton until the artists are there", () => {
    studio = { isFetching: true, refetch: retry };
    artists = { isLoading: true };
    renderPage();
    expect(new Set(asked)).toEqual(new Set(["studio test-studio", "artists test-studio", "services test-studio", "deposit rule test-studio"]));
    expect(screen.getByRole("status", { name: "Loading the booking form" })).toBeInTheDocument();
    cleanup();

    studio = found();
    renderPage();
    expect(screen.getByRole("status", { name: "Loading the booking form" })).toBeInTheDocument();
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
  });

  it("without the artists' list the form still opens, and asks who", () => {
    artists = { isLoading: false };
    renderPage();
    expect(screen.getByRole("combobox", { name: /^artist/i })).toBeInTheDocument();
  });

  it("where nobody can be booked it says so, offers the studio's own contacts, and shows no form", () => {
    studio = found({ ...STUDIO, showBookingCta: false });
    renderPage();
    expect(screen.getByRole("heading", { level: 1, name: "Book an appointment" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 2, name: "No online booking yet" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Call +351912345678" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Instagram @test\.studio/ })).toBeInTheDocument();
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
    expect(screen.queryByText(/within 24 hours/)).not.toBeInTheDocument();
  });

  it("404: the studio isn't there", () => {
    studio = { error: { status: 404, data: {} }, isFetching: false, refetch: retry };
    renderPage();
    expect(screen.getByRole("alert")).toHaveTextContent("We can’t find this studio");
    expect(screen.getByRole("link", { name: "Find a studio" })).toHaveAttribute("href", "/discover?tab=studios");
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
  });

  it.each([429, 500, "FETCH_ERROR"] as const)("%s: it didn't load, and can be tried again", async (status) => {
    studio = { error: { status, data: {} }, isFetching: false, refetch: retry };
    renderPage();
    expect(screen.getByRole("heading", { level: 1, name: "This page didn’t load" })).toBeInTheDocument();
    await userEvent.setup().click(screen.getByRole("button", { name: "Try again" }));
    expect(retry).toHaveBeenCalledTimes(1);
  });

  it("takes the artist from the link", () => {
    renderPage("/book?studio=test-studio&artist=marco");
    expect(screen.getByText(/^With Marco Artista at Test Studio, Porto\./)).toBeInTheDocument();
  });

  it("takes a flash design from the artist's page", () => {
    renderPage("/book?studio=test-studio&artist=luna", { flashDesignId: "f-1", flashDesignTitle: "Moth and moon", flashDesignImageUrl: null });
    expect(screen.getByText(/^Booking flash design:/)).toHaveTextContent("Booking flash design: Moth and moon");
    expect(screen.getByLabelText(/what would you like done/i)).toHaveValue('Flash design: "Moth and moon".');
  });

  it("without a studio it sends the visitor to the list of studios", () => {
    renderPage("/book");
    expect(screen.getByText(/You haven’t chosen a studio yet\./)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Browse studios" })).toHaveAttribute("href", "/discover?tab=studios");
    expect(asked).toEqual([]);
  });
});
