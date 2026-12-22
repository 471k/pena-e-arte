import { describe, it, expect, vi, afterEach, beforeEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";

import { PurchaseGiftCardPage } from "@/features/gift-cards/components/PurchaseGiftCardPage";

let mockStudio: { currency: string; countryCode?: string } = { currency: "EUR", countryCode: "AL" };
let mockToken: string | null = "fake";
let mockCapabilities: { data?: { currency: string; giftCardAndPackageSalesAvailable?: boolean }; isLoading: boolean };
const capabilitiesQuery = vi.fn();

const ON_SALE = { data: { currency: "EUR", giftCardAndPackageSalesAvailable: true }, isLoading: false };
const NOTICE = "Gift cards can’t be bought online yet. Contact the studio if you’d like to give one.";

vi.mock("@/app/hooks", () => ({
  useAppSelector: (select: (s: { auth: { token: string | null } }) => unknown) => select({ auth: { token: mockToken } }),
}));

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  return { ...actual, useGetPublicStudioQuery: () => ({ data: mockStudio }) };
});

vi.mock("@/features/payments/paymentsApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/payments/paymentsApi")>();
  return {
    ...actual,
    useGetPaymentCapabilitiesQuery: (...args: unknown[]) => { capabilitiesQuery(...args); return mockCapabilities; },
  };
});

vi.mock("@/features/gift-cards/giftCardsApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/gift-cards/giftCardsApi")>();
  return { ...actual, usePurchaseGiftCardMutation: () => [vi.fn(), { isLoading: false, isSuccess: false }] };
});

vi.mock("@/shared/hooks/useEurAllRate", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/shared/hooks/useEurAllRate")>();
  return {
    ...actual,
    useEurAllRate: () => ({ data: { rate: 90.84, rateDate: "2026-10-28", source: "BoA-Fix", isStale: false } }),
  };
});

beforeEach(() => {
  mockStudio = { currency: "EUR", countryCode: "AL" };
  mockToken = "fake";
  mockCapabilities = ON_SALE;
  capabilitiesQuery.mockClear();
});
afterEach(() => cleanup());

function renderPage() {
  render(
    <MemoryRouter initialEntries={["/s/ink-and-iron-studio/gift-cards/buy"]}>
      <Routes>
        <Route path="/s/:slug/gift-cards/buy" element={<PurchaseGiftCardPage />} />
      </Routes>
    </MemoryRouter>,
  );
}

function expectOnlyTheNotice() {
  expect(screen.getByRole("heading", { level: 1, name: "Gift cards" })).toBeInTheDocument();
  expect(screen.getByText(NOTICE)).toBeInTheDocument();
  expect(screen.getByRole("link", { name: "Back to the studio" })).toHaveAttribute("href", "/s/ink-and-iron-studio");
  expect(screen.queryByRole("button")).not.toBeInTheDocument();
  expect(screen.queryByRole("spinbutton")).not.toBeInTheDocument();
  expect(screen.queryByText(/check your email/i)).not.toBeInTheDocument();
}

// C-3 (a): not sold online, because nobody could pay for one.
describe("<PurchaseGiftCardPage> while gift cards aren't sold online", () => {
  it("shows a guest the notice, and never asks for the capabilities a guest can't read", () => {
    mockToken = null;
    // Even an answer left in the cache by an earlier sign-in doesn't open the form for a guest.
    renderPage();
    expectOnlyTheNotice();
    expect(capabilitiesQuery).toHaveBeenCalled();
    for (const [, options] of capabilitiesQuery.mock.calls) expect(options).toMatchObject({ skip: true });
  });

  it("shows a signed-in client the notice, also when the API doesn't send the switch yet", () => {
    for (const giftCardAndPackageSalesAvailable of [false, undefined]) {
      mockCapabilities = { data: { currency: "EUR", giftCardAndPackageSalesAvailable }, isLoading: false };
      renderPage();
      expectOnlyTheNotice();
      cleanup();
    }
  });

  it("shows a placeholder, not the notice or the form, while a signed-in client's answer loads", () => {
    mockCapabilities = { data: undefined, isLoading: true };
    renderPage();
    expect(screen.getByRole("status", { name: "Loading gift cards" })).toBeInTheDocument();
    expect(screen.queryByText(NOTICE)).not.toBeInTheDocument();
    expect(screen.queryByRole("spinbutton")).not.toBeInTheDocument();
  });

  it("shows the form once they are on sale", () => {
    renderPage();
    expect(screen.getByRole("heading", { level: 1, name: "Buy a gift card" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Buy gift card" })).toBeInTheDocument();
    expect(screen.queryByText(NOTICE)).not.toBeInTheDocument();
  });
});

// The path behind the switch (C-3): a signed-in client once gift cards are on sale.
// Intl puts a no-break space between "ALL" and the number; \s matches it.
describe("<PurchaseGiftCardPage> lek reference", () => {
  it("shows the lek of an amount typed into the box, not only of the presets", async () => {
    const user = userEvent.setup();
    renderPage();

    const box = screen.getByRole("spinbutton");
    await user.clear(box);
    await user.type(box, "75");

    // 75 x 90.84 = 6,813
    expect(screen.getByText(/You pay/)).toHaveTextContent(/^You pay €75 \(≈ ALL\s6,813\)$/);
  });

  it("follows a preset choice", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /€100/ }));

    expect(screen.getByText(/You pay/)).toHaveTextContent(/^You pay €100 \(≈ ALL\s9,084\)$/);
  });

  it("adds no line for a studio that shows no lek", () => {
    mockStudio = { currency: "ALL", countryCode: "AL" };
    mockCapabilities = { data: { currency: "ALL", giftCardAndPackageSalesAvailable: true }, isLoading: false };
    renderPage();

    expect(screen.queryByText(/You pay/)).not.toBeInTheDocument();
  });
});
