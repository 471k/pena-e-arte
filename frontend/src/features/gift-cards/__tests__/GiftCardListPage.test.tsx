import { describe, it, expect, vi, afterEach, beforeEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";

import { GiftCardListPage } from "@/features/gift-cards/components/GiftCardListPage";
import type { GiftCardResponse } from "@/features/gift-cards/giftCards.types";

const CARD: GiftCardResponse = {
  id: "gc-1", studioId: "s-1", code: "AB12CD34EF56", initialBalance: 50, remainingBalance: 50,
  purchaserEmail: "buyer@example.com", recipientEmail: null, status: "Active", createdAt: "2026-11-01T00:00:00Z", currency: "EUR",
};
const NOTICE = "Clients can’t buy gift cards online yet.";

let mockCards: GiftCardResponse[] = [];
let mockSales: { onSale: boolean; isLoading: boolean };

vi.mock("@/features/payments/useGiftCardAndPackageSales", () => ({ useGiftCardAndPackageSales: () => mockSales }));
vi.mock("@/features/gift-cards/giftCardsApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/gift-cards/giftCardsApi")>();
  return {
    ...actual,
    useGetGiftCardsQuery: () => ({ data: mockCards, isLoading: false, isError: false }),
    useVoidGiftCardMutation: () => [vi.fn(), { isLoading: false }],
  };
});

beforeEach(() => { mockCards = []; mockSales = { onSale: false, isLoading: false }; });
afterEach(() => cleanup());

function renderPage() {
  render(<MemoryRouter><GiftCardListPage /></MemoryRouter>);
}

describe("<GiftCardListPage>", () => {
  it("not on sale: says so, keeps the list and Void", () => {
    mockCards = [CARD];
    renderPage();
    expect(screen.getByRole("note")).toHaveTextContent(NOTICE);
    expect(screen.getAllByText("AB12CD34EF56").length).toBeGreaterThan(0);
    expect(screen.getAllByRole("button", { name: "Void" }).length).toBeGreaterThan(0);
  });

  it("not on sale and empty: says there are none, without promising purchases", () => {
    renderPage();
    expect(screen.getByText("No gift cards")).toBeInTheDocument();
    expect(screen.queryByText(/purchased by clients/i)).not.toBeInTheDocument();
  });

  it("doesn't show the notice before the answer arrives, or once they are on sale", () => {
    mockSales = { onSale: false, isLoading: true };
    renderPage();
    expect(screen.queryByRole("note")).not.toBeInTheDocument();
    cleanup();

    mockSales = { onSale: true, isLoading: false };
    renderPage();
    expect(screen.queryByRole("note")).not.toBeInTheDocument();
    expect(screen.getByText(/purchased by clients/i)).toBeInTheDocument();
  });
});
