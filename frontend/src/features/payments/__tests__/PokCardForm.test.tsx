import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, render, screen } from "@testing-library/react";
import type { PaymentErrorResponse } from "@nebula-ltd/pok-payments-js";
import { PokCardForm } from "@/features/payments/components/PokCardForm";

// Behaves like POK's SDK 2.1.2 widget: a card GENERAL_ERROR swaps its form for an error screen and calls onError in
// the same tick; a wallet (Apple Pay / Google Pay) error calls onError and leaves the form in place.
type WidgetProps = { orderId: string; onSuccess?: () => void; onError?: (e: PaymentErrorResponse) => void };
const widget: { cardError?: (e: PaymentErrorResponse) => void; walletError?: (e: PaymentErrorResponse) => void } = {};

vi.mock("@nebula-ltd/pok-payments-js/react", () => ({
  GuestCheckoutForm: function FakeWidget({ onError, onSuccess }: WidgetProps) {
    const [error, setError] = useState<PaymentErrorResponse | null>(null);
    widget.cardError = (e) => { setError(e); onError?.(e); };
    widget.walletError = (e) => onError?.(e);
    if (error?.type === "GENERAL_ERROR" && error.message) return <div>Error!</div>;
    return (
      <form aria-label="Card">
        <button type="button" onClick={() => onSuccess?.()}>Pay</button>
      </form>
    );
  },
}));

const GENERAL: PaymentErrorResponse = { type: "GENERAL_ERROR", message: "Something went wrong!" };

function renderForm() {
  const onError = vi.fn();
  const onSuccess = vi.fn();
  render(<PokCardForm orderId="o1" pokEnvironment="staging" onSuccess={onSuccess} onError={onError} />);
  return { onError, onSuccess };
}

afterEach(cleanup);

describe("PokCardForm", () => {
  it("keeps the card form and reports nothing when only the wallet failed to load", () => {
    const { onError } = renderForm();
    act(() => widget.walletError?.(GENERAL));
    expect(onError).not.toHaveBeenCalled();
    expect(screen.getByRole("form", { name: "Card" })).toBeInTheDocument();
  });

  it("reports a card payment that failed", () => {
    const { onError } = renderForm();
    act(() => widget.cardError?.(GENERAL));
    expect(onError).toHaveBeenCalledExactlyOnceWith(GENERAL);
  });

  it("reports a failed card payment after a wallet that failed to load", () => {
    const { onError } = renderForm();
    act(() => widget.walletError?.(GENERAL));
    act(() => widget.cardError?.(GENERAL));
    expect(onError).toHaveBeenCalledExactlyOnceWith(GENERAL);
  });

  it.each<PaymentErrorResponse>([
    { type: "FORM_ERROR", message: "Your card was not accepted." },
    { message: "3DS processing failed. Please try again" },
    { type: "GENERAL_ERROR" },
  ])("always reports any other error, even with the form still shown: %o", (error) => {
    const { onError } = renderForm();
    act(() => widget.walletError?.(error));
    expect(onError).toHaveBeenCalledExactlyOnceWith(error);
  });

  it("reports the same refusal again on a second try", () => {
    const { onError } = renderForm();
    const refused: PaymentErrorResponse = { type: "FORM_ERROR", message: "Your card was not accepted." };
    act(() => widget.cardError?.(refused));
    act(() => widget.cardError?.(refused));
    expect(onError).toHaveBeenCalledTimes(2);
  });
});
