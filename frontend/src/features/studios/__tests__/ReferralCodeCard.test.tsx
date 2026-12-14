import { describe, it, expect, vi, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";

// RUN8 REF2 (Marketing's strings, 10 Dec): the card matches the product. The referred studio gets 44 days free
// instead of 14; there is no referrer reward on POK, so "Rewards earned" (always 0) is gone and the card counts the
// studios that joined with the code instead.

vi.mock("@/shared/components/SubscriptionGatedButton", () => ({
  SubscriptionGatedButton: ({ children }: { children: React.ReactNode }) => <button type="button">{children}</button>,
}));

vi.mock("../studiosApi", () => ({
  useGetMyStudioQuery: () => ({ data: { id: "stud-1" } }),
  useGetReferralCodeQuery: () => ({
    data: { code: "INK2026", shareUrl: "https://app.tattooos.co/register?ref=INK2026" },
    isLoading: false,
  }),
  useGetReferralStatsQuery: () => ({
    data: { code: "INK2026", redemptionCount: 3, discountsApplied: 0, referrerRewardsApplied: 0 },
  }),
  useGenerateReferralCodeMutation: () => [vi.fn(), { isLoading: false }],
}));

import { ReferralCodeCard } from "../components/ReferralCodeCard";

afterEach(() => cleanup());

describe("ReferralCodeCard (RUN8 REF2)", () => {
  it("says what the referred studio gets, and promises nothing to the referrer", () => {
    render(<ReferralCodeCard />);

    expect(screen.getByText(
      "Share your link with other studios. A studio that signs up with your code gets 44 days free instead of 14.",
    )).toBeInTheDocument();
    expect(screen.queryByText(/free month/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/and so do you/i)).not.toBeInTheDocument();
  });

  it("counts the studios that joined, and no longer shows 'Rewards earned'", () => {
    render(<ReferralCodeCard />);

    const label = screen.getByText("Studios that joined");
    expect(label.previousElementSibling).toHaveTextContent("3");
    expect(screen.queryByText(/rewards earned/i)).not.toBeInTheDocument();
    // The same number isn't shown twice under two names.
    expect(screen.queryByText(/studios? referred/i)).not.toBeInTheDocument();
  });

  it("RUN11: shows one tile, without 'Discounts applied' (always 0 on POK)", () => {
    const { container } = render(<ReferralCodeCard />);

    expect(screen.queryByText(/discounts applied/i)).not.toBeInTheDocument();
    expect(container.querySelectorAll("p.text-xl")).toHaveLength(1);
  });
});
