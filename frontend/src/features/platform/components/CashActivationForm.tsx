import { useCallback, useState } from "react";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import {
  useActivateSubscriptionManuallyMutation, useGetAdminStudioSummaryQuery, useGetStudioBillingDetailsQuery,
} from "@/features/platform/platformApi";
import type { BillingDetailsResponse, PlanResponse } from "@/features/billing/billing.types";
import { buyerIdLine, draftFrom, draftProblems, draftToRequest, type BillingDetailsDraft } from "@/features/billing/billingDetails";
import { BillingDetailsFields } from "@/features/billing/components/BillingDetailsFields";
import { useEditBuffer } from "@/shared/hooks/useEditBuffer";
import { formatCurrency, toWholeLek } from "@/shared/utils/formatCurrency";
import { useGetEurAllRateQuery } from "@/features/public/publicApi";
import { isUsableRate } from "@/shared/hooks/useEurAllRate";
import type { ManualPaymentMethod } from "../platform.types";
import { activationNextStep, CASH_CAP_LEK, exceedsCashCap, formatLek } from "../invoicesToIssue";
import { manualPaymentPeriod } from "../manualPaymentPeriod";
import { NO_PLAN, type CurrentPlan, type SubscriptionKnowledge } from "./subscriptionKnowledge";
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
  /** RUN18 add-on: how the studio paid (null for a free plan). Cash: the invoice is due now. */
  paymentMethod?: ManualPaymentMethod | null;
  /** CASH-PLANS: through when the studio has paid, when this was the next month of the plan it was already on. */
  renewedThrough?: string | null;
}

const PAYMENT_METHODS: { value: ManualPaymentMethod; label: string; hint: string }[] = [
  { value: "Cash",         label: "Cash",          hint: "Issue the cash invoice on SelfCare now, at the moment of payment, and hand it to the studio." },
  { value: "BankTransfer", label: "Bank transfer", hint: "Issue the e-invoice on SelfCare within 72 hours of receipt." },
];

/** Cash activation's receipt: the shared ActionReceiptNotice (D04), so every admin action has one implementation. */
export function ActivationReceiptNotice({ receipt, onDismiss }: { receipt: ActivationReceipt; onDismiss: () => void }) {
  return (
    <ActionReceiptNotice
      receipt={{
        summary:  receipt.renewedThrough
          ? `Payment recorded for ${receipt.studioName}: ${receipt.planName} is paid through ${formatUtc(receipt.renewedThrough)}.`
          : `Subscription activated for ${receipt.studioName}: now ${receipt.status} on ${receipt.planName}.`,
        action:   AUDIT_ACTIONS.subscriptionActivated,
        studioId: receipt.studioId,
        at:       receipt.at,
        nextStep: activationNextStep(receipt.paymentMethod),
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
  /** The subscription as the page now knows it: what the form starts from, and whether a retry is still meaningful. */
  knowledge:        SubscriptionKnowledge;
  /** True while the subscription is being re-read (the query's isFetching): old data must not decide a retry. */
  checking:         boolean;
  /** Re-read the studio's subscription. Called after a failure, before any retry is allowed. */
  onRecheck:        () => void;
  onClose:          () => void;
  onActivated:      (receipt: ActivationReceipt) => void;
}

/**
 * Manual activation for a studio that paid outside the app, in cash or by bank transfer (D04; RUN18 add-on: the
 * method is recorded, because a cash payment is invoiced at once and a transfer within 72 hours). CASH-PLANS (23 Dec
 * 2026): it also records the next month of a cash plan. A failure keeps the chosen plan and the note, shows the reason
 * inline and moves focus to it, then re-reads the subscription and compares its period end with the one this form
 * opened with: when that moved, the payment may have been recorded after all, so the retry is withheld rather than
 * sent a second time. The status can't tell: a cash plan is Active before and after.
 */
export function CashActivationForm({
  studioId, studioName, plans, idSuffix, notePlaceholder = "e.g. Paid at the desk on 17 Dec",
  knowledge, checking, onRecheck, onClose, onActivated,
}: CashActivationFormProps) {
  // The plan as it was when the form opened: the dates below are counted from it, and its period end goes with the
  // request. A change behind the open form must not turn one payment into two.
  const [current]             = useState<CurrentPlan>(() => (knowledge.kind === "known" ? knowledge.plan : NO_PLAN));
  const onCashPlan            = current.billedBy === "Cash";
  const [planId, setPlanId]   = useState(() =>
    (onCashPlan && plans.some((p) => p.id === current.planId) ? current.planId ?? "" : ""));
  const [note, setNote]       = useState("");
  const [paymentMethod, setPaymentMethod] = useState<ManualPaymentMethod | null>(null);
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
  const now                 = settled && knowledge.kind === "known" ? knowledge.plan : null;
  const unchanged           = now !== null && now.periodEnd === current.periodEnd && now.status === current.status;
  const changed             = now !== null && !unchanged;
  const recordedAfterAll    = changed && now.status === "Active" && now.planId === planId;

  async function submit() {
    if (!planId) return;
    setTriedToConfirm(true);
    if (needsDetails && !detailsReady) return;
    if (needsDetails && paymentMethod === null) return;
    try {
      const billingDetailsToSend = needsDetails && detailsFormOpen && detailsDraft ? draftToRequest(detailsDraft) : undefined;
      const methodToSend = needsDetails ? paymentMethod ?? undefined : undefined;
      const result = await activate({
        studioId, planId, note: note || undefined, billingDetails: billingDetailsToSend, paymentMethod: methodToSend,
        expectedPeriodEnd: current.periodEnd,
      }).unwrap();
      onActivated({
        studioId,
        studioName,
        planName: plans.find((p) => p.id === planId)?.name ?? "the chosen plan",
        status:   result.status,
        at:       new Date().toISOString(),
        paymentMethod: methodToSend ?? null,
        renewedThrough: result.renewal ? result.currentPeriodEnd : null,
      });
      onClose();
    } catch (err) {
      setFailure((prev) => ({
        message: extractErrorMessage(err, onCashPlan ? "The payment wasn't recorded." : "The subscription wasn't activated."),
        attempt: (prev?.attempt ?? 0) + 1,
      }));
      onRecheck();
    }
  }

  // What ActivateSubscriptionManuallyHandler does: Active on the chosen plan, Monthly, the plan's monthly price in the
  // platform currency, the month from manualPaymentPeriod, trial cleared, and a row in the revenue ledger.
  const plan         = plans.find((p) => p.id === planId);
  const monthlyPrice = plan?.prices.find((p) => p.interval === "Monthly" && p.isActive)?.price ?? 0;
  const paidAt     = new Date();
  const month        = manualPaymentPeriod(current, { id: planId, isPaid: monthlyPrice > 0 }, paidAt);
  const paidThrough  = formatUtc(month.end);
  const lastMonthEnd = current.periodEnd === null ? "" : formatUtc(current.periodEnd);
  const price        = `at ${formatCurrency(monthlyPrice, PLATFORM_CURRENCY)} a month`;

  // A free plan needs no invoice. A paid one needs the saved details, or complete ones typed here.
  const needsDetails     = plan !== undefined && monthlyPrice > 0;
  const savedLast3       = billingDetails?.idKind === "PersonalNumber" ? billingDetails.personalNumberLast3 : null;
  const detailsProblems  = detailsFormOpen && detailsDraft ? draftProblems(detailsDraft, savedLast3 !== null) : {};
  const detailsReady     = billingDetails !== undefined
    && (detailsFormOpen ? detailsDraft !== null && Object.keys(detailsProblems).length === 0 : billingDetails.isComplete);

  // D3: cash between businesses is capped at ALL 100,000 per payment. A warning, never a block; no rate, no warning.
  const { currentData: eurAll } = useGetEurAllRateQuery(undefined, { skip: !(needsDetails && paymentMethod === "Cash") });
  const cashLek = needsDetails && paymentMethod === "Cash" && isUsableRate(eurAll) ? toWholeLek(monthlyPrice, eurAll.rate) : null;
  const overCashCap = exceedsCashCap(cashLek);
  const methodMissing = triedToConfirm && needsDetails && paymentMethod === null;

  // A plan with room for fewer artists than the studio has. It only stops the next one (PlanLimitBehavior and
  // AcceptStudioJoinInviteCommand), so it is a line to read and never a block. No count, no line.
  const { currentData: summary, isError: summaryFailed } = useGetAdminStudioSummaryQuery(studioId);
  const artistsLine = plan && typeof plan.maxArtists === "number" && summary && !summaryFailed && summary.artistCount > plan.maxArtists
    ? `${plan.name} includes ${plan.maxArtists} ${plan.maxArtists === 1 ? "artist" : "artists"} and this studio has ${summary.artistCount}. They keep working, but the studio can't add another.`
    : null;

  const methodLine = !needsDetails ? null
    : paymentMethod === "Cash" ? "Paid in cash: the invoice is due now. Issue the cash invoice on SelfCare at the moment of payment and hand it to the studio."
    : paymentMethod === "BankTransfer" ? "Paid by bank transfer: issue the e-invoice on SelfCare within 72 hours of receipt."
    : "Choose how the studio paid: it decides when the invoice is due.";
  const happens = !plan
    ? ["Choose a plan to see what activating will do."]
    : [
        ...(month.renewal
          ? [
              `${studioName} stays on ${plan.name}, ${price}.`,
              month.start === paidAt // manualPaymentPeriod starts with the payment itself
                ? `Paid through ${paidThrough}, one month from now: the month after ${lastMonthEnd} is over already.`
                : `Paid through ${paidThrough}, one month after ${lastMonthEnd}.`,
            ]
          : [
              `${studioName} is on ${plan.name} from now, ${price}, paid through ${paidThrough}.`,
              ...(onCashPlan && current.periodEnd !== null && new Date(current.periodEnd) > paidAt
                ? [`Starts now. The days left on ${current.planName ?? "the current plan"} (until ${lastMonthEnd}) are lost.`]
                : []),
              current.status === "Trialing" || current.status === "GracePeriod"
                ? "Its trial ends, and the studio has full access straight away."
                : "The studio has full access straight away.",
            ]),
        ...(artistsLine ? [artistsLine] : []),
        "Nothing is charged: this records a payment the studio has already made.",
        ...(methodLine ? [methodLine] : []),
      ];

  const alert = failure ? (
    // Keyed by attempt so each new failure remounts the alert and takes focus again.
    <ReviewAlert key={failure.attempt}>
      <p className="font-medium">{onCashPlan ? "Recording failed" : "Activation failed"}: {failure.message}</p>
      <p>
        {rechecking && "Checking the studio's current status before you retry…"}
        {recheckFailed && "The current status couldn't be checked, so retrying is paused. Reload the page to check again."}
        {recordedAfterAll && now.periodEnd !== null
          && `The payment was recorded after all: paid through ${formatUtc(now.periodEnd)}. Close this form; there is nothing left to do.`}
        {changed && !recordedAfterAll
          && `The studio's plan changed meanwhile: it's now ${now.status}${now.planName ? ` on ${now.planName}` : ""}. Close this form and check it before you record anything.`}
        {unchanged && "Nothing was recorded, and your plan and note are kept. You can try again."}
      </p>
    </ReviewAlert>
  ) : null;

  return (
    <ConsequenceReview
      id={`activate-${idSuffix}`}
      title={onCashPlan ? "Record payment (cash or bank transfer)" : "Activate (cash or bank transfer)"}
      studioName={studioName}
      happens={happens}
      permanent={["It's recorded as revenue. Cancelling later records the loss as churn; it doesn't remove this."]}
      alert={alert}
      confirmLabel={failure ? "Try again" : month.renewal ? "Record payment" : "Activate subscription"}
      busy={isLoading}
      confirmDisabled={!planId || rechecking || recheckFailed || changed || (needsDetails && billingDetails === undefined)}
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
        <fieldset className="space-y-1 rounded-md border border-input p-3">
          <legend className="px-1 text-xs font-medium">How the studio paid</legend>
          {PAYMENT_METHODS.map((m) => (
            <label key={m.value} className="flex items-start gap-2 text-xs">
              <input
                type="radio"
                name={`method-${idSuffix}`}
                value={m.value}
                checked={paymentMethod === m.value}
                onChange={() => setPaymentMethod(m.value)}
                disabled={isLoading}
                aria-invalid={methodMissing || undefined}
                aria-describedby={methodMissing ? `method-error-${idSuffix}` : undefined}
                className="mt-0.5"
              />
              <span>
                {m.label}
                <span className="block text-muted-foreground">{m.hint}</span>
              </span>
            </label>
          ))}
          {methodMissing && (
            <p id={`method-error-${idSuffix}`} className="text-xs text-destructive-text">
              Choose how the studio paid: cash or bank transfer.
            </p>
          )}
          {overCashCap && cashLek !== null && (
            <p className="text-xs text-warning-text" data-testid="cash-cap-warning">
              About {formatLek(cashLek)} in cash: above the ALL {CASH_CAP_LEK.toLocaleString("en-US")} limit for a cash payment
              between businesses. Ask for a bank transfer instead, unless you're sure it's allowed.
            </p>
          )}
        </fieldset>
      )}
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
