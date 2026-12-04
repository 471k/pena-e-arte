/**
 * W1 S3: POK sends the owner back to the plan's redirect URL (`/billing/pok-return?subscriptionId=…`) after both a
 * checkout and a card change, so the return page can't tell them apart from the URL. The Billing page sets this flag
 * just before it sends the owner to POK's card page; the return page reads it once (at mount) and clears it.
 * sessionStorage: per tab, gone when the tab closes, so a stale flag can't relabel a later checkout in another tab.
 */
const POK_CARD_UPDATE_FLAG = "tattooos:pok-card-update";

export function markPokCardUpdateStarted(): void {
  try {
    window.sessionStorage.setItem(POK_CARD_UPDATE_FLAG, "1");
  } catch {
    // Storage blocked (private mode, quota): the return page then shows the checkout wording. Harmless.
  }
}

/** Whether the owner left for POK's card page from this tab. A pure read (safe in a useState initializer). */
export function readPokCardUpdateFlag(): boolean {
  try {
    return window.sessionStorage.getItem(POK_CARD_UPDATE_FLAG) === "1";
  } catch {
    return false;
  }
}

/** Clears the flag, so it applies to exactly one return. */
export function clearPokCardUpdateFlag(): void {
  try {
    window.sessionStorage.removeItem(POK_CARD_UPDATE_FLAG);
  } catch {
    // Nothing to clear.
  }
}
