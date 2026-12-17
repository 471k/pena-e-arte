import { useCallback, useState } from "react";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useActivateSubscriptionManuallyMutation, useGetStudioBillingDetailsQuery } from "@/features/platform/platformApi";
import type { BillingDetailsResponse, PlanResponse } from "@/features/billing/billing.types";
import { buyerIdLine, draftFrom, draftProblems, draftToRequest, type BillingDetailsDraft } from "@/features/billing/billingDetails";
import { BillingDetailsFields } from "@/features/billing/components/BillingDetailsFields";
import { useEditBuffer } from "@/shared/hooks/useEditBuffer";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { CASH_ACTIVATABLE, type SubscriptionKnowledge } from "./subscriptionKnowledge";
import { ConsequenceReview, ReviewAlert } from "./ConsequenceReview";
import { ActionReceiptNotice } from "./ActionReceipt";
import { AUDIT_ACTIONS } from "./receipts";
import { formatUtc } from "./subscriptionConsequences";

/** MrrRules.PlatformCurrency: a cash activation is recorded in the platform currency. */
const PLATFORM_CURRENCY = "EUR";

export interface ActivationReceipt {
  studioId:   string;
  studioName: string;
  planName:   string;
  status:     string;
  at:         string;
}

/** Cash activation's receipt: the shared ActionReceiptNotice (D04), so every admin action has one implementation. */
export function ActivationReceiptNotice({ receipt, onDismiss }: { receipt: ActivationReceipt; onDismiss: () => void }) {
  return (
    <ActionReceiptNotice
      receipt={{
        summary:  `Subscription activated for ${receipt.studioName}: now ${receipt.status} on ${receipt.planName}.`,
        action:   AUDIT_ACTIONS.subscriptionActivated,
        studioId: receipt.studioId,
        at:       receipt.at,
      }}
      onDismiss={onDismiss}
    />
  );
}

interface CashActivationFormProps {
  studioId:         string;
  studioName:       string;
  plans:            PlanResponse[];
  /** Element ids stay unique per row: e.g. "detail" or the studio id. */
  idSuffix:         string;
  notePlaceholder?: string;
  heading?:         string;
  /** The subscription status before activating, for the consequence ("NoSubscription" when there is none). */
  status?:          string;
  /** The subscription as the page now knows it, used to decide whether a retry is still meaningful. */
  knowledge:        SubscriptionKnowledge;
  /** True while the subscription is being re-read (the query's isFetching): old data must not decide a retry. */
  checking:         boolean;
  /** Re-read the studio's subscription. Called after a failure, before any retry is allowed. */
  onRecheck:        () => void;
  onClose:          () => void;
  onActivated:      (receipt: ActivationReceipt) => void;
}

/**
 * Manual cash activation (D04). A failure keeps the chosen plan and the note, shows the reason inline and moves
 * focus to it, then re-reads the subscription: if the studio is no longer activatable (the first attempt may
 * have gone through), the retry is withheld rather than sent a second time.
 */
export function CashActivationForm({
  studioId, studioName, plans, idSuffix, notePlaceholder = "e.g. Cash paid in person", heading = "Activate (cash payment)",
  status, knowledge, checking, onRecheck, onClose, onActivated,
}: CashActivationFormProps) {
  const [planId, setPlanId]   = useState("");
  const [note, setNote]       = useState("");
  const [failure, setFailure] = useState<{ message: string; attempt: number } | null>(null);
  const [activate, { isLoading }] = useActivateSubscriptionManuallyMutation();
  // RUN17 (D1): a paid plan needs the business details for the tax invoice: the saved ones confirmed, or entered here.
  const { currentData: billingDetails, isLoading: detailsLoading, isError: detailsError, refetch: refetchDetails } =
    useGetStudioBillingDetailsQuery(studioId);
  const [changingDetails, setChangingDetails] = useState(false);
  const [triedToConfirm, setTriedToConfirm]   = useState(false);
  const detailsFormOpen = billingDetails !== undefined && (changingDetails || !billingDetails.isComplete);
  const toDraft = useCallback((d: BillingDetailsResponse): BillingDetailsDraft => draftFrom(d), []);
  const [detailsDraft, setDetailsDraft] = useEditBuffer(billingDetails, detailsFormOpen ? studioId : undefined, toDraft);

  const settled             = failure !== null && !checking;
  const rechecking          = failure !== null && (checking || knowledge.kind === "loading");
  const recheckFailed       = settled && knowledge.kind === "failed";
  const stillActivatable    = settled && knowledge.kind === "known" && CASH_ACTIVATABLE.has(knowledge.status);
  const noLongerActivatable = settled && knowledge.kind === "known" && !CASH_ACTIVATABLE.has(knowledge.status);

  async function submit() {
    if (!planId) return;
    setTriedToConfirm(true);
    if (needsDetails && !detailsReady) return;
    try {
      const billingDetailsToSend = needsDetails && detailsFormOpen && detailsDraft ? draftToRequest(detailsDraft) : undefined;
      const result = await activate({ studioId, planId, note: note || undefined, billingDetails: billingDetailsToSend }).unwrap();
      onActivated({
        studioId,
        studioName,
        planName: plans.find((p) => p.id === planId)?.name ?? "the chosen plan",
        status:   result.status,
        at:       new Date().toISOString(),
      });
      onClose();
    } catch (err) {
      setFailure((prev) => ({
        message: extractErrorMessage(err, "The subscription wasn't activated."),
        attempt: (prev?.attempt ?? 0) + 1,
      }));
      onRecheck();
    }
  }

  // What ActivateSubscriptionManuallyHandler does: Active on the chosen plan, Monthly, the plan's monthly price in the
  // platform currency, paid through one month from now, trial cleared, and an activation row in the revenue ledger.
  const plan         = plans.find((p) => p.id === planId);
  const monthlyPrice = plan?.prices.find((p) => p.interval === "Monthly" && p.isActive)?.price ?? 0;
  const paidThrough  = new Date();
  paidThrough.setUTCMonth(paidThrough.getUTCMonth() + 1);

  // A free plan needs no invoice. A paid one needs the saved details, or complete ones typed here.
  const needsDetails     = plan !== undefined && monthlyPrice > 0;
  const savedLast3       = billingDetails?.idKind === "PersonalNumber" ? billingDetails.personalNumberLast3 : null;
  const detailsProblems  = detailsFormOpen && detailsDraft ? draftProblems(detailsDraft, savedLast3 !== null) : {};
  const detailsReady     = billingDetails !== undefined
    && (detailsFormOpen ? detailsDraft !== null && Object.keys(detailsProblems).length === 0 : billingDetails.isComplete);

  const happens = !plan
    ? ["Choose a plan to see what activating will do."]
    : [
        `${studioName} is on ${plan.name} from now, billed in cash at ${formatCurrency(monthlyPrice, PLATFORM_CURRENCY)} a month, paid through ${formatUtc(paidThrough)}.`,
        status === "Trialing" || status === "GracePeriod"
          ? "Its trial ends, and the studio has full access straight away."
          : "The studio has full access straight away.",
        "Nothing is charged: this records cash the studio has already paid.",
      ];

  const alert = failure ? (
    // Keyed by attempt so each new failure remounts the alert and takes focus again.
    <ReviewAlert key={failure.attempt}>
      <p className="font-medium">Activation failed: {failure.message}</p>
      <p>
        {rechecking && "Checking the studio's current status before you retry…"}
        {recheckFailed && "The current status couldn't be checked, so retrying is paused. Reload the page to check again."}
        {noLongerActivatable && knowledge.kind === "known"
          && `The studio's subscription is now ${knowledge.status}, so there is nothing to activate. The earlier attempt may have gone through: check the audit log.`}
        {stillActivatable && "Your plan and note are kept. The studio still needs activating, so you can try again."}
      </p>
    </ReviewAlert>
  ) : null;

  return (
    <ConsequenceReview
      id={`activate-${idSuffix}`}
      title={heading}
      studioName={studioName}
      happens={happens}
      permanent={["It's recorded as revenue. Cancelling later records the loss as churn; it doesn't remove this."]}
      alert={alert}
      confirmLabel={failure ? "Try again" : "Activate subscription"}
      busy={isLoading}
      confirmDisabled={!planId || rechecking || recheckFailed || noLongerActivatable || (needsDetails && billingDetails === undefined)}
      onConfirm={() => void submit()}
      onBack={onClose}
    >
      <div className="space-y-1">
        <Label htmlFor={`plan-${idSuffix}`} className="text-xs">Plan</Label>
        <select
          id={`plan-${idSuffix}`}
          value={planId}
          onChange={(e) => setPlanId(e.target.value)}
          className="h-8 w-full rounded-md border border-input bg-background px-2 text-xs"
        >
          <option value="">Select a plan…</option>
          {plans.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
        </select>
      </div>
      <div className="space-y-1">
        <Label htmlFor={`note-${idSuffix}`} className="text-xs">Note (optional)</Label>
        <Input id={`note-${idSuffix}`} value={note} onChange={(e) => setNote(e.target.value)}
          placeholder={notePlaceholder} className="h-8 text-xs" />
      </div>
      {needsDetails && (
        <section className="space-y-2 rounded-md border border-input p-3" aria-labelledby={`invoice-${idSuffix}`}>
          <p id={`invoice-${idSuffix}`} className="text-xs font-medium">Invoice details</p>
          {detailsLoading && <p className="text-xs text-muted-foreground">Loading the studio's invoice details…</p>}
          {detailsError && (
            <p role="alert" className="text-xs text-destructive-text">
              The invoice details couldn't be loaded.{" "}
              <button type="button" className="underline" onClick={() => void refetchDetails()}>Try again</button>
            </p>
          )}
          {billingDetails && !detailsFormOpen && (
            <div className="space-y-0.5 text-xs text-muted-foreground" data-testid="activation-billing-summary">
              <p className="text-foreground">{billingDetails.billingName}</p>
              <p>{billingDetails.addressLine}, {billingDetails.city}, {billingDetails.countryCode}</p>
              <p>{buyerIdLine(billingDetails)}</p>
              <button type="button" className="underline" onClick={() => setChangingDetails(true)}>Change details</button>
            </div>
          )}
          {billingDetails && detailsFormOpen && detailsDraft && (
            <>
              <p className="text-xs text-muted-foreground">
                {billingDetails.isComplete
                  ? "These replace the studio's saved details."
                  : "Needed for the tax invoice: the studio's NIPT, or the owner's personal number if it has none."}
              </p>
              <BillingDetailsFields
                idPrefix={`activation-billing-${idSuffix}`}
                draft={detailsDraft}
                onChange={(patch) => setDetailsDraft((d) => (d ? { ...d, ...patch } : d))}
                problems={detailsProblems}
                showProblems={triedToConfirm}
                savedLast3={savedLast3}
                disabled={isLoading}
                compact
              />
            </>
          )}
        </section>
      )}
    </ConsequenceReview>
  );
}
