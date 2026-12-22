// RUN16 (counsel's signed answer 5.10, 16 Dec 2026; record: claude-shared/legal/lawyer-pack-terms-update-2026-12-16-signed.md).
// POK's card form sends data to third parties (CyberSource, Google Analytics) as soon as it loads, before the payer
// types anything. So it loads only after the payer clicks "Pay by card", and this line stands above that button. The same
// rule holds for saved cards: the add-card form loads after "Add a card", and the line stands above "Pay with this card".
// Legal text, verbatim from the signed pack: never reword it here.
export const POK_CARD_FORM_NOTICE: string =
  "The card form is provided by POK. Opening it shares technical data with POK and its payment providers.";

/** The button that loads POK's card form. Named in the signed pack (5.10), so it is not marketing copy either. */
export const PAY_BY_CARD_LABEL: string = "Pay by card";
