import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { render, screen, fireEvent, act, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";

import { ReviewSection } from "@/features/public/components/ReviewSection";
import type { ReviewListResponse, ReviewResponse, ReviewableAppointmentResponse } from "@/features/public/publicApi";
import { toast } from "sonner";

// ── Mocks ──────────────────────────────────────────────────────────────────────

const mockCreateArtistReview         = vi.fn();
const mockCreateStudioReview         = vi.fn();
const mockCreatePortfolioImageReview = vi.fn();
const mockRespondToReview            = vi.fn();

// The list the artist query returns; the summary defaults to "no reviews" unless a test sets one, so it
// is never derived from the list here either.
const mockArtistReviewsResult = {
  data: [] as ReviewResponse[],
  isLoading: false,
  averageRating: null as number | null,
  reviewCount: 0,
};
const EMPTY_LIST: ReviewListResponse = { reviews: [], averageRating: null, reviewCount: 0 };

// Defaults to a single eligible visit so most tests exercise the form directly,
// without needing to interact with the "which visit?" picker.
const ELIGIBLE_APPOINTMENT: ReviewableAppointmentResponse =
  { id: "appt-1", date: "2026-05-01T00:00:00Z", durationMinutes: 60, studioTimezone: "Europe/Tirane" };
const mockReviewableAppointmentsResult =
  { data: [ELIGIBLE_APPOINTMENT] as ReviewableAppointmentResponse[], isLoading: false };

vi.mock("@/features/public/publicApi", () => ({
  useGetArtistReviewsQuery:                () => ({
    isLoading: mockArtistReviewsResult.isLoading,
    data: {
      reviews:       mockArtistReviewsResult.data,
      averageRating: mockArtistReviewsResult.averageRating,
      reviewCount:   mockArtistReviewsResult.reviewCount,
    } satisfies ReviewListResponse,
  }),
  useGetStudioReviewsQuery:                () => ({ data: EMPTY_LIST, isLoading: false }),
  useGetPortfolioImageReviewsQuery:        () => ({ data: EMPTY_LIST, isLoading: false }),
  useGetReviewableStudioAppointmentsQuery: () => mockReviewableAppointmentsResult,
  useGetReviewableArtistAppointmentsQuery: () => mockReviewableAppointmentsResult,
  useCreateArtistReviewMutation:         () => [mockCreateArtistReview,         { isLoading: false }],
  useCreateStudioReviewMutation:         () => [mockCreateStudioReview,         { isLoading: false }],
  useCreatePortfolioImageReviewMutation: () => [mockCreatePortfolioImageReview, { isLoading: false }],
}));

vi.mock("@/features/reviews/reviewsApi", () => ({
  useRespondToReviewMutation: () => [mockRespondToReview, { isLoading: false }],
}));

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

// ── Helpers ────────────────────────────────────────────────────────────────────

function renderSection(
  token:   string | null = "test-token",
  target:  "studio" | "artist" | "tattoo" = "artist",
  imageId?: string,
  canRespond?: boolean,
) {
  render(
    <MemoryRouter>
      <ReviewSection slug="maria-silva" target={target} token={token} imageId={imageId} canRespond={canRespond} />
    </MemoryRouter>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

beforeEach(() => {
  vi.clearAllMocks();
  mockArtistReviewsResult.data = [];
  mockArtistReviewsResult.isLoading = false;
  mockArtistReviewsResult.averageRating = null;
  mockArtistReviewsResult.reviewCount = 0;
  mockReviewableAppointmentsResult.data = [ELIGIBLE_APPOINTMENT];
  mockReviewableAppointmentsResult.isLoading = false;
});

describe("ReviewSection — heading", () => {
  it("renders the Reviews heading at the size of every other section's", () => {
    renderSection();
    const heading = screen.getByRole("heading", { name: /reviews/i });
    expect(heading).toBeInTheDocument();
    expect(heading.classList.contains("text-lg")).toBe(true);
    expect(heading.classList.contains("font-semibold")).toBe(true);
  });
});

describe("ReviewSection — success auto-dismiss", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    mockCreateArtistReview.mockReturnValue({
      unwrap: () => Promise.resolve(),
    });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  async function submitReview() {
    renderSection();

    const ratingButtons = screen.getAllByRole("radio", { name: /rate \d of 5/i });
    fireEvent.click(ratingButtons[4]);

    const textarea = screen.getByRole("textbox", { name: /write a review/i });
    fireEvent.change(textarea, { target: { value: "Excellent work, highly recommend!" } });

    const submitBtn = screen.getByRole("button", { name: /post review/i });
    await act(async () => {
      fireEvent.click(submitBtn);
    });
  }

  it("renders success message with role='status' after submission", async () => {
    await submitReview();
    const status = screen.getByRole("status");
    expect(status).toBeInTheDocument();
    expect(status).toHaveTextContent(/review submitted/i);
  });

  it("success message disappears after 4 seconds", async () => {
    await submitReview();
    expect(screen.getByRole("status")).toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(4001);
    });

    expect(screen.queryByRole("status")).not.toBeInTheDocument();
  });

  it("the success message uses the palette's own success colour", async () => {
    await submitReview();
    const status = screen.getByRole("status");
    expect(status.tagName).toBe("DIV");
    expect(status.className).toContain("border-success-text/40 bg-success-text/10");
  });
});

describe("ReviewSection — unauthenticated gate", () => {
  it("shows sign-in gate instead of form when unauthenticated", () => {
    renderSection(null);
    const link = screen.getByRole("link", { name: "Sign in to leave a review" });
    expect(link).toHaveAttribute("href", "/login?redirect=%2Fartist%2Fmaria-silva");
    expect(link.parentElement).toHaveTextContent("Had a session here? Sign in to leave a review");
    expect(screen.queryByRole("textbox", { name: /write a review/i })).not.toBeInTheDocument();
  });

  it("shows the form when authenticated", () => {
    renderSection("test-token");
    expect(screen.getByRole("textbox", { name: /write a review/i })).toBeInTheDocument();
    expect(screen.queryByText(/had a session here/i)).not.toBeInTheDocument();
  });
});

describe("ReviewSection — the words of each kind", () => {
  const AFTER_APPOINTMENT = "No reviews yet. Reviews come from clients after a completed appointment.";

  it.each(["studio", "artist"] as const)("an empty %s list says who writes reviews, and shows no stars", (target) => {
    renderSection(null, target);
    expect(screen.getByText(AFTER_APPOINTMENT)).toBeInTheDocument();
    expect(document.querySelector("svg.lucide-star")).toBeNull();
    expect(screen.getByText(/had a session here\?/i)).toBeInTheDocument();
  });

  // Anyone signed in may review a photo, so its words must not claim a session or an appointment.
  it("a photo's review asks for no session", () => {
    renderSection(null, "tattoo", "img-001");
    expect(screen.getByText("No reviews yet.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Sign in to review this tattoo" })).toHaveAttribute("href", "/login?redirect=%2Fdiscover");
    expect(screen.queryByText(/session|appointment/i)).not.toBeInTheDocument();
  });
});

describe("ReviewSection — tattoo target", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    mockCreatePortfolioImageReview.mockReturnValue({
      unwrap: () => Promise.resolve(),
    });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("renders review form for tattoo target when authenticated", () => {
    renderSection("test-token", "tattoo", "img-001");
    expect(screen.getByRole("textbox", { name: /write a review/i })).toBeInTheDocument();
  });

  it("shows sign-in gate for tattoo target when unauthenticated", () => {
    renderSection(null, "tattoo", "img-001");
    expect(screen.getByRole("link", { name: "Sign in to review this tattoo" })).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: /write a review/i })).not.toBeInTheDocument();
  });

  it("calls createPortfolioImageReview on submission", async () => {
    renderSection("test-token", "tattoo", "img-001");

    const ratingButtons = screen.getAllByRole("radio", { name: /rate \d of 5/i });
    fireEvent.click(ratingButtons[3]);

    const textarea = screen.getByRole("textbox", { name: /write a review/i });
    fireEvent.change(textarea, { target: { value: "Beautiful tattoo work!" } });

    const submitBtn = screen.getByRole("button", { name: /post review/i });
    await act(async () => {
      fireEvent.click(submitBtn);
    });

    expect(mockCreatePortfolioImageReview).toHaveBeenCalledWith({
      imageId: "img-001",
      rating: 4,
      body: "Beautiful tattoo work!",
    });
    expect(mockCreateArtistReview).not.toHaveBeenCalled();
    expect(mockCreateStudioReview).not.toHaveBeenCalled();
  });
});

describe("ReviewSection — Post Review button state", () => {
  it("'Post Review' button is disabled when rating is 0", () => {
    renderSection();
    const btn = screen.getByRole("button", { name: /post review/i });
    expect(btn).toBeDisabled();
  });

  it("'Post Review' button enables after selecting a star", async () => {
    const user = userEvent.setup();
    renderSection();
    const btn = screen.getByRole("button", { name: /post review/i });
    expect(btn).toBeDisabled();
    await user.click(screen.getByRole("radio", { name: /rate 3 of 5/i }));
    expect(btn).not.toBeDisabled();
  });

  it("pressing Enter in textarea without a rating shows an error and does not submit", async () => {
    const user = userEvent.setup();
    renderSection();
    const textarea = screen.getByRole("textbox", { name: /write a review/i });
    await user.type(textarea, "This is a long enough review body");
    await user.keyboard("{Enter}");
    expect(await screen.findByRole("alert")).toHaveTextContent(/please select a star rating/i);
    expect(mockCreateArtistReview).not.toHaveBeenCalled();
  });
});

describe("ReviewSection — rating summary", () => {
  const REVIEW: ReviewResponse = {
    id: "r-1", authorName: "Ana Costa", rating: 5, body: "Fantastic work",
    createdAt: "2026-06-01T00:00:00Z", isVerifiedBooking: true, ownerResponse: null, ownerResponseAt: null,
  };

  it("shows the server's average and count, not a mean of the reviews it lists", () => {
    // The list holds only the newest 50; here one 5-star review, while the server's summary covers 51
    // reviews averaging 4.9. A client-side mean would print 5.0 and "1 review".
    mockArtistReviewsResult.data = [REVIEW];
    mockArtistReviewsResult.averageRating = 4.9;
    mockArtistReviewsResult.reviewCount = 51;
    renderSection();

    expect(screen.getByText("4.9")).toBeInTheDocument();
    expect(screen.getByText(/51 reviews/)).toBeInTheDocument();
    expect(screen.queryByText("5.0")).not.toBeInTheDocument();
  });

  it("prints the server's 4.3 for ratings 4, 4, 4, 5, the number the studio page shows", () => {
    mockArtistReviewsResult.data = [4, 4, 4, 5].map((rating, i) => ({ ...REVIEW, id: `r-${i}`, rating }));
    mockArtistReviewsResult.averageRating = 4.3;
    mockArtistReviewsResult.reviewCount = 4;
    renderSection();

    expect(screen.getByText("4.3")).toBeInTheDocument();
    expect(screen.getByText(/4 reviews/)).toBeInTheDocument();
  });

  it("shows no summary when the server says there are no reviews", () => {
    renderSection();
    expect(screen.getByText(/no reviews yet/i)).toBeInTheDocument();
    expect(screen.queryByText(/· \d+ review/)).not.toBeInTheDocument();
  });
});

describe("ReviewSection — Verified client badge", () => {
  it("shows 'Verified client' badge when isVerifiedBooking is true", () => {
    mockArtistReviewsResult.data = [{
      id: "r-1",
      authorName: "Ana Costa",
      rating: 5,
      body: "Fantastic work",
      createdAt: "2026-06-01T00:00:00Z",
      isVerifiedBooking: true,
      ownerResponse: null,
      ownerResponseAt: null,
    }];
    renderSection();
    expect(screen.getByText(/verified client/i)).toBeInTheDocument();
  });
});

describe("ReviewSection — form DOM order", () => {
  it("the write form appears after the review list in DOM order", () => {
    renderSection();
    const section = screen.getByRole("region", { name: /reviews/i });
    const children = Array.from(section.children);
    const headingIdx = children.findIndex((el) =>
      el.querySelector("[id='reviews-heading']") !== null
    );
    const formIdx = children.findIndex((el) =>
      el.querySelector("[aria-label='Write a review']") !== null ||
      el.textContent?.includes("Write a review")
    );
    expect(formIdx).toBeGreaterThan(headingIdx);
  });
});

describe("ReviewSection — appointment eligibility gate", () => {
  it("shows a loading skeleton while eligibility is being fetched", () => {
    mockReviewableAppointmentsResult.isLoading = true;
    mockReviewableAppointmentsResult.data = [];
    renderSection();
    expect(screen.queryByRole("textbox", { name: /write a review/i })).not.toBeInTheDocument();
  });

  it("shows a gated message and no form when there are no eligible appointments", () => {
    mockReviewableAppointmentsResult.data = [];
    renderSection();
    expect(screen.getByText("You can leave a review after a completed appointment with this artist.")).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: /write a review/i })).not.toBeInTheDocument();
  });

  it("auto-selects the only eligible appointment without showing a picker", () => {
    renderSection();
    expect(screen.getByRole("textbox", { name: /write a review/i })).toBeInTheDocument();
    expect(screen.queryByLabelText(/which visit are you reviewing/i)).not.toBeInTheDocument();
  });

  it("shows a picker when there are multiple eligible appointments", () => {
    mockReviewableAppointmentsResult.data = [
      { id: "appt-1", date: "2026-05-01T00:00:00Z", durationMinutes: 60, studioTimezone: "Europe/Tirane" },
      { id: "appt-2", date: "2026-01-15T00:00:00Z", durationMinutes: 90, studioTimezone: "Europe/Tirane" },
    ];
    renderSection();
    expect(screen.getByLabelText(/which visit are you reviewing/i)).toBeInTheDocument();
  });

  it("S01: names each visit's day on the studio's calendar, not the viewer's", () => {
    // 11:00 UTC on 1 May is already 2 May in Kiritimati (UTC+14) and still 1 May in Pago Pago (UTC-11). Whatever
    // zone the test runs in, each option shows its own studio's day; a missing zone says so instead of guessing.
    mockReviewableAppointmentsResult.data = [
      { id: "appt-1", date: "2026-05-01T11:00:00Z", durationMinutes: 60, studioTimezone: "Pacific/Kiritimati" },
      { id: "appt-2", date: "2026-05-01T11:00:00Z", durationMinutes: 60, studioTimezone: "Pacific/Pago_Pago" },
      { id: "appt-3", date: "2026-05-01T11:00:00Z", durationMinutes: 60, studioTimezone: null },
    ];
    renderSection();
    const options = screen.getAllByRole("option").map((o) => o.textContent);
    expect(options).toEqual(["2 May 2026", "1 May 2026", "Time unavailable"]);
  });

  it("submits the review with the selected appointmentId", async () => {
    mockCreateArtistReview.mockReturnValue({ unwrap: () => Promise.resolve() });
    renderSection();

    const ratingButtons = screen.getAllByRole("radio", { name: /rate \d of 5/i });
    fireEvent.click(ratingButtons[4]);
    fireEvent.change(screen.getByRole("textbox", { name: /write a review/i }), {
      target: { value: "Loved this visit, will come back!" },
    });
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: /post review/i }));
    });

    expect(mockCreateArtistReview).toHaveBeenCalledWith({
      slug: "maria-silva",
      appointmentId: "appt-1",
      rating: 5,
      body: "Loved this visit, will come back!",
    });
  });

  it("maps a 409 conflict to an already-reviewed message", async () => {
    mockCreateArtistReview.mockReturnValue({ unwrap: () => Promise.reject({ status: 409 }) });
    renderSection();

    fireEvent.click(screen.getAllByRole("radio", { name: /rate \d of 5/i })[4]);
    fireEvent.change(screen.getByRole("textbox", { name: /write a review/i }), {
      target: { value: "Trying to review twice here" },
    });
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: /post review/i }));
    });

    expect(await screen.findByRole("alert")).toHaveTextContent(/already reviewed that visit/i);
  });

  it("maps a 400 business-rule error to a retry message", async () => {
    mockCreateArtistReview.mockReturnValue({ unwrap: () => Promise.reject({ status: 400 }) });
    renderSection();

    fireEvent.click(screen.getAllByRole("radio", { name: /rate \d of 5/i })[4]);
    fireEvent.change(screen.getByRole("textbox", { name: /write a review/i }), {
      target: { value: "This visit is somehow no longer valid" },
    });
    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: /post review/i }));
    });

    expect(await screen.findByRole("alert")).toHaveTextContent(/can no longer be reviewed/i);
  });
});

describe("ReviewSection — owner reply", () => {
  beforeEach(() => {
    mockArtistReviewsResult.data = [{
      id: "r-1",
      authorName: "Ana Costa",
      rating: 5,
      body: "Fantastic work",
      createdAt: "2026-06-01T00:00:00Z",
      isVerifiedBooking: true,
      ownerResponse: null,
      ownerResponseAt: null,
    }];
  });

  it("submitting a reply shows a success toast and collapses the form", async () => {
    mockRespondToReview.mockReturnValue({ unwrap: () => Promise.resolve() });
    const user = userEvent.setup();
    renderSection("test-token", "artist", undefined, true);

    await user.click(screen.getByRole("button", { name: /^reply$/i }));
    await user.type(screen.getByLabelText(/write a reply/i), "Thank you!");
    await user.click(screen.getByRole("button", { name: /post reply/i }));

    await waitFor(() => expect(mockRespondToReview).toHaveBeenCalledWith({
      reviewId: "r-1", response: "Thank you!",
    }));
    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Reply posted."));
    expect(screen.queryByLabelText(/write a reply/i)).not.toBeInTheDocument();
  });

  it("a failed reply submission shows an error toast, not a silent no-op", async () => {
    mockRespondToReview.mockReturnValue({ unwrap: () => Promise.reject(new Error("fail")) });
    const user = userEvent.setup();
    renderSection("test-token", "artist", undefined, true);

    await user.click(screen.getByRole("button", { name: /^reply$/i }));
    await user.type(screen.getByLabelText(/write a reply/i), "Thank you!");
    await user.click(screen.getByRole("button", { name: /post reply/i }));

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith("Failed to post reply."));
    expect(toast.success).not.toHaveBeenCalled();
    // Form stays open — a failed reply must not silently discard the draft.
    expect(screen.getByLabelText(/write a reply/i)).toBeInTheDocument();
  });
});
