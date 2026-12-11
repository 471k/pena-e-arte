import { useEffect, useEffectEvent, useRef, useState } from "react";
import { GuestCheckoutForm } from "@nebula-ltd/pok-payments-js/react";
import type { PaymentErrorResponse } from "@nebula-ltd/pok-payments-js";

interface PokCardFormProps {
  orderId:        string;
  pokEnvironment: "staging" | "production";
  onSuccess:      () => void;
  /** A card payment that failed. Never called because Apple Pay / Google Pay couldn't load (see below). */
  onError:        (error: PaymentErrorResponse) => void;
}

/**
 * POK's card form, used everywhere a client pays a deposit by card.
 *
 * Since POK's SDK 2.1 the widget also offers Apple Pay / Google Pay above the card fields, and it reports a wallet
 * that fails to LOAD (POK's capture-context call answering an error, a blocked script) through the same onError as a
 * refused card, with the same GENERAL_ERROR type. Nothing was attempted then and the card fields still work, so a
 * caller that replaces the form on an error would take a working form away (RUN7, 11 Dec 2026).
 *
 * The two differ in what the widget shows: for a card payment that failed with a GENERAL_ERROR it swaps its own form
 * for an error screen; for a wallet it keeps the form. The widget sets that state and calls onError in the same tick,
 * so an effect after the commit sees which one it was. Any other error (a refused card number, a wallet payment that
 * was authorised but refused) is always passed on.
 */
export function PokCardForm({ orderId, pokEnvironment, onSuccess, onError }: PokCardFormProps) {
  const container = useRef<HTMLDivElement>(null);
  const [reported, setReported] = useState<PaymentErrorResponse | null>(null);

  const passOn = useEffectEvent((error: PaymentErrorResponse) => {
    const cardFormStillShown = container.current?.querySelector("form") != null;
    if (error.type === "GENERAL_ERROR" && error.message && cardFormStillShown) return;
    onError(error);
  });

  useEffect(() => {
    if (reported) passOn(reported);
  }, [reported]);

  return (
    <div ref={container}>
      <GuestCheckoutForm
        orderId={orderId}
        onSuccess={onSuccess}
        // A copy, so the same error object reported twice still counts as a new report.
        onError={(error: PaymentErrorResponse) => setReported({ ...error })}
        options={{ env: pokEnvironment, locale: "en", countrySelect: "modal" }}
      />
    </div>
  );
}
