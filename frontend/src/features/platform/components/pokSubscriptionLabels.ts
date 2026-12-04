import type { PokResyncResponse } from "@/features/platform/platform.types";

// W1 S3: who bills the plan and, for POK, its state as the owner sees it.
export const BILLED_BY_LABELS: Record<string, string> = { Pok: "POK (card)", Stripe: "Stripe (card)", Cash: "Cash" };
export const POK_STATE_LABELS: Record<string, string> = {
  pending:    "checkout not completed",
  active:     "active",
  past_due:   "payment failed, POK retrying",
  cancelling: "cancelled, ends at period end",
};

/** What the admin's re-sync did, in words (PokSyncOutcome names on the server). */
export function describeResync(studioName: string, r: PokResyncResponse): string {
  if (r.outcome === "UnknownToPok") return `POK doesn't know ${r.pokSubscriptionPrefix} any more. Nothing changed for ${studioName}.`;
  const what: Record<string, string> = {
    NoChange:             "nothing to change",
    AlreadyActive:        "already up to date",
    Activated:            "the plan is now active",
    PeriodExtended:       "the paid period was extended",
    CancelScheduled:      "the cancellation at period end was recorded",
    PastDue:              "now past due (POK is retrying)",
    Recovered:            "the payment was recovered; active again",
    DroppedToFree:        "moved to the Free plan",
    PendingCheckoutEnded: "the unfinished checkout was cleared",
    NotCurrent:           "that POK subscription isn't the studio's current one; nothing changed",
    PlanRowMissing:       "its POK plan is missing here; nothing changed",
    Unhandled:            `POK says "${r.pokStatus ?? "unknown"}", which isn't handled yet; nothing changed`,
  };
  return `Re-synced ${studioName} with POK: ${what[r.outcome] ?? r.outcome}.`;
}
