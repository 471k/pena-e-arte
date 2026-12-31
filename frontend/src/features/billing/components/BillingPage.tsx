import { useEffect, useMemo, useState } from "react";
import { useNavigate } from "react-router-dom";
import {
  AlertTriangle, Banknote, Calendar, CalendarClock,
  CreditCard, ExternalLink, Loader2, RefreshCw, RotateCw, ShieldX, XCircle, Zap,
} from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/shared/components/ui/button";
import { Badge } from "@/shared/components/ui/badge";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent,
  AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/shared/components/ui/alert-dialog";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import {
  useGetSubscriptionQuery,
  useGetPlansQuery,
  useGetPlanUsageQuery,
  useCancelPlanChangeMutation,
  useGetCancellationQuoteQuery,
  useCancelSubscriptionMutation,
  useKeepSubscriptionMutation,
  useStartPokCardUpdateMutation,
  useRetryPokPaymentMutation,
  useCreatePokCheckoutMutation,
  useStopPokAutomaticChargeMutation,
  billingApi,
} from "../billingApi";
import { markPokCardUpdateStarted, clearPokCardUpdateFlag } from "../pokCardUpdate";
import { PokChangePlanDialog } from "./PokChangePlanDialog";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { formatPokRetryDate } from "@/shared/utils/pokRetryDate";
import { refundOwedSentence } from "@/features/billing/refundOwed";
import { useGetMyStudioQuery, studiosApi } from "@/features/studios/studiosApi";
import { useAppDispatch } from "@/app/hooks";
import { priceFor, toConfirmation, type SubscriptionResponse, type OwnerPlanResponse, type PlanUsageDimension, type PlanUsageResponse } from "../billing.types";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { BookingCapCallout } from "./BookingCapCallout";
import { BillingDetailsCard } from "./BillingDetailsCard";
import { PokPlanEndingText } from "./PokPlanEndingText";
import { UnpaidCashNotice } from "./UnpaidCashNotice";
import { formatBillingDate as formatDate } from "../utils/formatBillingDate";
import { unpaidCashMonth } from "../unpaidCashPlan";

// GetCancellationQuoteQuery's response has no currency field of its own (there's only ever
// one platform currency, MrrRules.PlatformCurrency) — used only where no PlanResponse with
// its own .currency is in scope (the cancel-quote dialog below).
const PLATFORM_CURRENCY = "EUR";

function daysUntil(iso: string): number {
  return Math.max(0, Math.ceil((new Date(iso).getTime() - Date.now()) / 86_400_000));
}

// Owner-facing cancel flow. Shown from both the card-billed (POK) and cash-billed trigger points below.
// W9: a plan that isn't billed by card through POK is a cash/transfer plan; there is no third kind.
//
// E05b-2 (O07): every plan gets a quote, cash-billed too (its zero-refund answer is real, not
// absent), and "Cancel plan" stays disabled until one has loaded. A failed quote blocks the
// confirmation with a retry, never a bypass. The confirmation sends back exactly the quote on
// screen; if the server's quote has moved on (a month boundary passed while the dialog was open),
// it answers 409 CANCELLATION_QUOTE_CHANGED, nothing is cancelled, and the dialog shows the new one.
interface CancelSubscriptionDialogProps {
  open:         boolean;
  onOpenChange: (open: boolean) => void;
  isYearly:     boolean;
  /** W1 S4a: a plan billed by card through POK: can't be undone (POK has no undo). Monthly ends at the period end;
   * yearly (S4b) ends now with the formula refund owed by bank transfer. */
  isPok:        boolean;
  /** The POK plan's currency (ALL or EUR); the quote carries none. */
  pokCurrency?: string | null;
}


// W1 S4a: POK didn't answer; the server changed nothing.
const POK_NOT_ANSWERING = "POK isn't answering. Nothing was changed. Try again in a few minutes.";

function isServiceUnavailable(error: unknown): boolean {
  return typeof error === "object" && error !== null && "status" in error && (error as { status: unknown }).status === 503;
}

function isQuoteChanged(error: unknown): boolean {
  if (typeof error !== "object" || error === null || !("data" in error)) return false;
  const data = (error as { data: unknown }).data;
  return typeof data === "object" && data !== null && (data as { code?: unknown }).code === "CANCELLATION_QUOTE_CHANGED";
}

function CancelSubscriptionDialog({ open, onOpenChange, isYearly, isPok, pokCurrency }: CancelSubscriptionDialogProps) {
  const { currentData: quote, isFetching: loadingQuote, isError: quoteFailed, error: quoteError, refetch: refetchQuote, fulfilledTimeStamp } =
    useGetCancellationQuoteQuery(undefined, { skip: !open, refetchOnMountOrArgChange: true });
  // W1 S4d (dormant): the server only sends rule "FirstMonth" once the first-month refund is switched on.
  const firstMonth = isPok && quote?.rule === "FirstMonth";
  const pokYearly = isPok && isYearly;
  const endsNow = pokYearly || firstMonth;
  const pokMoney = (amount: number) => formatCurrency(amount, (pokCurrency ?? PLATFORM_CURRENCY).toUpperCase());
  const [cancelSubscription, { isLoading: cancelling }] = useCancelSubscriptionMutation();
  const [quoteChanged, setQuoteChanged] = useState(false);
  const canConfirm = Boolean(quote) && !loadingQuote && !quoteFailed && !cancelling;

  function handleOpenChange(next: boolean) {
    if (!next) setQuoteChanged(false);
    onOpenChange(next);
  }

  async function handleConfirm() {
    if (!quote) return;
    try {
      await cancelSubscription(toConfirmation(quote)).unwrap();
      toast.success(endsNow
        ? quote.refundAmount > 0
          ? `Your plan has ended. ${refundOwedSentence(pokMoney(quote.refundAmount))}`
          : "Your plan has ended. Your studio is on the Free plan."
        : isPok
          ? `Your plan ends on ${formatDate(quote.accessEndDate)}. You keep everything until then.`
          : "Your subscription has been cancelled.");
      handleOpenChange(false);
    } catch (error) {
      if (isQuoteChanged(error)) {
        setQuoteChanged(true);
        void refetchQuote();
        return;
      }
      if (isServiceUnavailable(error)) {
        toast.error(POK_NOT_ANSWERING);
        return;
      }
      toast.error(isPok
        ? extractErrorMessage(error, "Failed to cancel your subscription. Please try again.")
        : "Failed to cancel your subscription. Please try again.");
    }
  }

  function body() {
    if (quoteFailed) {
      // W1 S4b: a POK plan's refusal says what to do (e.g. write to support); show it rather than a generic line.
      return isPok
        ? extractErrorMessage(quoteError, "We couldn't work out what you'd get back, so your plan can't be cancelled yet. Nothing has changed.")
        : "We couldn't work out what you'd get back, so your plan can't be cancelled yet. Nothing has changed.";
    }
    if (loadingQuote || !quote) {
      return "Checking your refund eligibility…";
    }
    if (firstMonth) {
      // RUN8 HN4-FIX: a yearly plan qualifies only within 30 days of the first payment (the server decides; this says why).
      return isYearly
        ? `Your plan ends today and your studio moves to the Free plan. As you're cancelling your first yearly plan within 30 days of the first payment, you get all of it back. ${refundOwedSentence(pokMoney(quote.refundAmount))}`
        : `Your plan ends today and your studio moves to the Free plan. As this is your first paid month, you get all of it back. ${refundOwedSentence(pokMoney(quote.refundAmount))}`;
    }
    if (pokYearly) {
      return quote.refundAmount > 0
        ? `Your plan ends today and your studio moves to the Free plan. ${refundOwedSentence(pokMoney(quote.refundAmount))}`
        : "Your plan ends today and your studio moves to the Free plan. No refund: you've used the full value of this year's plan.";
    }
    if (isPok) {
      return `Your plan ends on ${formatDate(quote.accessEndDate)}. You keep everything until then. After that your studio moves to the Free plan. No refund: you've already paid for this period.`;
    }
    // W5: a paid cash/transfer plan keeps its paid period (the quote's access end is in the future); a plan with
    // nothing billed still ends today. The quote is what the server will honour, so it decides: an access end
    // more than a minute after the quote arrived is a kept period (no clock read during render).
    return new Date(quote.accessEndDate).getTime() > (fulfilledTimeStamp ?? 0) + 60_000
      ? `You'll keep your plan until ${formatDate(quote.accessEndDate)}, then your studio moves to the Free plan. This subscription is billed in cash or by transfer — no refund applies.`
      : "You'll lose access today. This subscription is billed in cash — no refund applies.";
  }

  const breakdown =
    isPok && !quoteFailed && !loadingQuote && quote?.billingInterval === "Yearly" && quote.monthsUsed !== null
      ? `${quote.monthsUsed} month${quote.monthsUsed === 1 ? "" : "s"} used of ${pokMoney(quote.amountPaid ?? 0)} paid`
      : null;

  return (
    <AlertDialog open={open} onOpenChange={handleOpenChange}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Cancel your {isYearly ? "yearly" : "monthly"} plan?</AlertDialogTitle>
          <AlertDialogDescription className="space-y-1">
            <span className="block">{body()}</span>
            {breakdown && <span className="block text-xs">{breakdown}</span>}
            {isPok && quote && !loadingQuote && !quoteFailed && (
              <span className="block font-medium text-foreground" data-testid="pok-cancel-no-undo">
                {endsNow
                  ? "This can't be undone. You can choose a plan again at any time."
                  : `This can't be undone. You can subscribe again after ${formatDate(quote.accessEndDate)}.`}
              </span>
            )}
          </AlertDialogDescription>
        </AlertDialogHeader>
        {quoteChanged && !quoteFailed && (
          <p className="rounded-md border border-border bg-muted px-3 py-2 text-sm" role="alert" data-testid="quote-changed">
            Your refund changed while this was open, so nothing was cancelled. The amount above is the new one.
            Confirm again if you still want to cancel.
          </p>
        )}
        {quoteFailed && (
          <div className="flex justify-start">
            <Button variant="outline" size="sm" className="gap-1.5" onClick={() => void refetchQuote()}>
              <RefreshCw className="h-3.5 w-3.5" />
              Try again
            </Button>
          </div>
        )}
        <AlertDialogFooter>
          <AlertDialogCancel disabled={cancelling}>{isPok ? "Don't cancel" : "Keep my plan"}</AlertDialogCancel>
          <AlertDialogAction
            onClick={(e) => { e.preventDefault(); void handleConfirm(); }}
            disabled={!canConfirm}
            className="bg-destructive text-destructive-foreground hover:bg-destructive/90"
          >
            {cancelling ? <Loader2 className="mr-2 h-4 w-4 animate-spin" /> : null}
            Cancel plan
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}

// W1 S3: a plan billed by card through POK. "Update card" opens POK's own card page in a new tab (Active or past due):
// POK doesn't send the owner back after a card change (4 Dec staging run), so Billing stays open here and re-reads the
// plan when the owner returns to this tab. "Retry
// payment" charges the card now (past due only) and says first that it uses one of POK's scheduled tries. W1 S4a:
// "Cancel plan" (not already ending) opens the cancel dialog: monthly ends at the period end, yearly (S4b) ends now
// with its refund owed by bank transfer.
interface PokCardActionsProps {
  pastDue:           boolean;
  cancelAtPeriodEnd: boolean;
  onCancel:          () => void;
  // W1 S4c: open the plan change (not while past due or ending).
  onChangePlan:      () => void;
}

// RUN8 YRCX1 (Phi, 10 Dec 2026; Terms §8(b)): a yearly card plan set to end (cancelled on POK's page) can still be
// ended now in TattooOS, with the formula refund. The sentence is the "ends on" email's, with the live quote; it and
// the button are left out when there is nothing to refund (from month 10), as in the email.
function YearlyCancelNow({ currency, onCancel }: { currency: string | null | undefined; onCancel: () => void }) {
  const { currentData: quote } = useGetCancellationQuoteQuery(undefined, { refetchOnMountOrArgChange: true });
  if (!quote || quote.billingInterval !== "Yearly" || quote.refundAmount <= 0) return null;
  const refund = formatCurrency(quote.refundAmount, (currency ?? PLATFORM_CURRENCY).toUpperCase());
  return (
    <div className="space-y-2 pt-1" data-testid="pok-yearly-cancel-now">
      <p className="text-sm text-muted-foreground">
        Changed your mind about waiting? Cancel in TattooOS instead: your plan ends today and we refund {refund} by
        bank transfer.
      </p>
      <Button size="sm" variant="ghost" className="gap-1.5 text-destructive-text hover:text-destructive-text"
              onClick={onCancel}>
        <XCircle className="h-3.5 w-3.5" />
        Cancel plan
      </Button>
    </div>
  );
}

function PokCardActions({ pastDue, cancelAtPeriodEnd, onCancel, onChangePlan }: PokCardActionsProps) {
  const [startCardUpdate, { isLoading: openingCardPage }] = useStartPokCardUpdateMutation();
  const [retryPayment, { isLoading: retrying }] = useRetryPokPaymentMutation();
  const [confirmRetry, setConfirmRetry] = useState(false);
  const [cardTabOpen, setCardTabOpen] = useState(false);
  const dispatch = useAppDispatch();
  const busy = openingCardPage || retrying;

  // Back from POK's tab: re-read the plan and the studio (the app-wide banner reads the studio).
  useEffect(() => {
    if (!cardTabOpen) return;
    const refresh = () => {
      dispatch(billingApi.util.invalidateTags(["Subscription"]));
      dispatch(studiosApi.util.invalidateTags(["Studio"]));
    };
    window.addEventListener("focus", refresh);
    return () => window.removeEventListener("focus", refresh);
  }, [cardTabOpen, dispatch]);

  async function handleUpdateCard() {
    // The tab is opened inside the click (one opened after the request would be blocked as a pop-up), then pointed at
    // POK's page once the server answers.
    const tab = window.open("", "_blank");
    try {
      const { confirmUrl } = await startCardUpdate().unwrap();
      if (tab) {
        tab.opener = null;
        tab.location.href = confirmUrl;
        setCardTabOpen(true);
      } else {
        // New tabs blocked: this tab goes to POK instead (the owner comes back to Billing by hand).
        markPokCardUpdateStarted();
        window.location.href = confirmUrl;
      }
    } catch (error) {
      tab?.close();
      toast.error(extractErrorMessage(error, "We couldn't open POK's card page. Please try again."));
    }
  }

  async function handleRetry() {
    try {
      const result = await retryPayment().unwrap();
      setConfirmRetry(false);
      if (result.charged) toast.success("The payment went through. Your plan is active again.");
      else toast.error(`${result.message ?? "The bank declined the payment."} Update your card, then try again.`);
    } catch (error) {
      setConfirmRetry(false);
      toast.error(extractErrorMessage(error, "We couldn't retry the payment. Please try again in a few minutes."));
    }
  }

  return (
    <div className="space-y-2 pt-1" data-testid="pok-card-actions">
      <div className="flex items-center gap-2 flex-wrap">
        <Button size="sm" variant={pastDue ? "default" : "outline"} className="gap-1.5" disabled={busy}
                onClick={() => void handleUpdateCard()}>
          {openingCardPage ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <CreditCard className="h-3.5 w-3.5" />}
          Update card
          {!openingCardPage && <ExternalLink className="h-3 w-3 opacity-40" />}
        </Button>
        {!pastDue && !cancelAtPeriodEnd && (
          <Button size="sm" className="gap-1.5" disabled={busy} onClick={onChangePlan}>
            <RefreshCw className="h-3.5 w-3.5" />
            Change plan
          </Button>
        )}
        {pastDue && (
          <Button size="sm" variant="outline" className="gap-1.5" disabled={busy} onClick={() => setConfirmRetry(true)}>
            {retrying ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <RotateCw className="h-3.5 w-3.5" />}
            Retry payment
          </Button>
        )}
        {!cancelAtPeriodEnd && (
          <Button size="sm" variant="ghost" className="gap-1.5 text-destructive-text hover:text-destructive-text"
                  disabled={busy} onClick={onCancel}>
            <XCircle className="h-3.5 w-3.5" />
            Cancel plan
          </Button>
        )}
      </div>
      {cardTabOpen && (
        <p role="status" className="text-xs text-muted-foreground">
          POK's card page opened in a new tab. Save your card there, then come back to this tab
          {pastDue ? " and retry the payment" : ""}.
        </p>
      )}

      <AlertDialog open={confirmRetry} onOpenChange={(next) => { if (!retrying) setConfirmRetry(next); }}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Retry the payment now?</AlertDialogTitle>
            <AlertDialogDescription>
              We'll charge the card on file now. This uses one of POK's scheduled retries, so there's one fewer
              automatic try left. If your card changed, update it first.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={retrying}>Not now</AlertDialogCancel>
            <AlertDialogAction onClick={(e) => { e.preventDefault(); void handleRetry(); }} disabled={retrying}>
              {retrying ? <Loader2 className="mr-2 h-4 w-4 animate-spin" /> : null}
              Retry payment
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  );
}

interface StatusConfig {
  label: string;
  color: string;
  icon:  React.ReactNode;
}

function statusConfig(status: SubscriptionResponse["status"]): StatusConfig {
  switch (status) {
    case "Trialing":    return { label: "Trial",          color: "text-blue-700 dark:text-blue-400", icon: <Zap className="h-3.5 w-3.5" /> };
    case "Active":      return { label: "Active",         color: "text-success-text",      icon: <Zap className="h-3.5 w-3.5" /> };
    case "GracePeriod": return { label: "Grace Period",   color: "text-warning-text",      icon: <AlertTriangle className="h-3.5 w-3.5" /> };
    case "PastDue":     return { label: "Payment Failed", color: "text-red-700 dark:text-red-400", icon: <AlertTriangle className="h-3.5 w-3.5" /> };
    case "Cancelled":   return { label: "Cancelled",      color: "text-muted-foreground",  icon: <RefreshCw className="h-3.5 w-3.5" /> };
  }
}

/**
 * W1 S4c: a POK change scheduled for the period end. No "Keep current plan": POK can't undo it.
 * S4-auto: when the server scheduled a saved-card charge for that day, the card says so, with the amount, and the
 * owner can stop the charge (then the day works as without it: Free, then "Confirm with your card").
 * S5b: the step-up keeps the same plan at the standard price.
 */
function PokScheduledChangeCard({ sub, planName }: { sub: SubscriptionResponse; planName: string }) {
  const [stopCharge, { isLoading: stopping }] = useStopPokAutomaticChargeMutation();
  const day = formatDate(sub.currentPeriodEnd);
  const charge = sub.pokScheduledChargeKind && sub.pokScheduledChargeAmount != null && sub.pokScheduledChargeCurrency
    ? formatCurrency(sub.pokScheduledChargeAmount, sub.pokScheduledChargeCurrency)
    : null;
  const stepUpPrice = sub.launchOfferStepUpAmount != null && sub.launchOfferStepUpCurrency
    ? formatCurrency(sub.launchOfferStepUpAmount, sub.launchOfferStepUpCurrency)
    : null;
  const stepUp = sub.pokScheduledChargeKind === "step_up" || (stepUpPrice !== null && sub.pendingPlanId === sub.planId);
  const name = <span className="font-medium text-foreground">{planName}</span>;

  async function handleStop() {
    try {
      await stopCharge().unwrap();
      toast.success("The automatic charge is stopped. On that day you confirm the plan with your card.");
    } catch (error) {
      toast.error(extractErrorMessage(error, "We couldn't stop the automatic charge. Please try again."));
    }
  }

  return (
    <Card data-testid="pok-change-scheduled">
      <CardContent className="p-5 space-y-2">
        <p className="text-sm font-medium flex items-center gap-2">
          <CalendarClock className="h-4 w-4" />
          {stepUp ? "Your plan moves to the standard price" : "Scheduled plan change"}
        </p>
        {charge !== null ? (
          <p className="text-sm text-muted-foreground" data-testid="pok-scheduled-charge">
            {stepUp
              ? <>The launch offer has ended. Your plan at the offer price ends on {day}. That day we charge the standard
                  price of {charge} to your saved card, and {name} continues.</>
              : <>Your plan changes to {name} on {day}. You keep your current plan until then. That day we charge {charge}{" "}
                  to your saved card, and {name} starts.</>}
            {" "}If you stop the automatic charge, your studio moves to the Free plan until you confirm the plan with your
            card. If the card can't be charged, you keep your current plan while we try again for up to a week. A
            scheduled change can't be undone.
          </p>
        ) : stepUp ? (
          <p className="text-sm text-muted-foreground">
            The launch offer has ended. Your plan at the offer price ends on {day}. That day your studio moves to the Free
            plan until you confirm {name} at the standard price of {stepUpPrice} with your card. Your data stays.
          </p>
        ) : (
          <p className="text-sm text-muted-foreground">
            Your plan changes to {name} on {day}. You keep your current plan until then. That day your studio moves to the
            Free plan until you confirm the new plan with your card; we email you a week before, the day before and on the
            day. A scheduled change can't be undone.
          </p>
        )}
        {charge !== null && sub.pokScheduledChargeStoppable && (
          <Button size="sm" variant="outline" className="gap-1.5" disabled={stopping} onClick={() => void handleStop()}>
            {stopping && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
            Stop the automatic charge
          </Button>
        )}
      </CardContent>
    </Card>
  );
}

function pendingPlanName(sub: SubscriptionResponse, plans: OwnerPlanResponse[]): string | null {
  if (!sub.pendingPlanId) return null;
  return plans.find((p) => p.id === sub.pendingPlanId)?.name ?? null;
}

interface UsageRowConfig {
  label: string;
  dim:   PlanUsageDimension;
  unit?: string;
}

function formatUsageValue(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}

function UsageRow({ label, dim, unit }: UsageRowConfig) {
  const isUnlimited = dim.max === null;
  const pct = isUnlimited ? 0 : Math.min(100, (dim.current / Math.max(dim.max!, 1)) * 100);
  const isNearCap = !isUnlimited && pct >= 80;

  return (
    <div className="space-y-1">
      <div className="flex items-center justify-between text-xs">
        <span className="text-muted-foreground">{label}</span>
        <span className={cn("font-medium tabular-nums", isNearCap && "text-warning-text dark:text-amber-400")}>
          {isUnlimited
            ? `${formatUsageValue(dim.current)}${unit ?? ""} · Unlimited`
            : `${formatUsageValue(dim.current)} / ${dim.max}${unit ?? ""}`}
        </span>
      </div>
      {!isUnlimited && (
        <div className="h-1.5 w-full rounded-full bg-muted overflow-hidden">
          <div
            className={cn("h-full rounded-full", isNearCap ? "bg-amber-500" : "bg-primary")}
            style={{ width: `${pct}%` }}
          />
        </div>
      )}
    </div>
  );
}

// W3: SMS never block anything. A plan with no SMS (Free) says where reminders go instead, and a used-up
// allowance says the same rather than looking like an error.
// RUN8 Phase 9: during the trial the allowance covers the whole trial, not a month (the server counts from the trial's
// start), so the row and the used-up note don't mention a month.
function SmsUsageRow({ dim, isTrial }: { dim: PlanUsageDimension; isTrial: boolean }) {
  if (dim.max === 0) {
    return (
      <div className="flex items-center justify-between text-xs">
        <span className="text-muted-foreground">SMS this month</span>
        <span className="font-medium tabular-nums">0 of 0 — reminders go by email</span>
      </div>
    );
  }
  const usedUp = dim.max !== null && dim.current >= dim.max;
  return (
    <div className="space-y-1">
      <UsageRow label={isTrial ? "SMS" : "SMS this month"} dim={dim} />
      {usedUp && (
        <p className="text-xs text-muted-foreground">
          {isTrial
            ? "Trial SMS used up. Messages now go by email for the rest of your trial. Everything else keeps working."
            : "SMS for this month used up. Messages go by email until the 1st of next month. Everything else keeps working."}
        </p>
      )}
    </div>
  );
}

/** More artists than the plan has room for (a smaller plan was chosen): the numbers in orange, and what it means. */
function ArtistsUsageRow({ dim }: { dim: PlanUsageDimension }) {
  return (
    <div className="space-y-1">
      <UsageRow label="Artists" dim={dim} />
      {dim.max !== null && dim.current > dim.max && (
        <p className="text-xs text-muted-foreground">
          Your plan includes {dim.max} {dim.max === 1 ? "artist" : "artists"}. Everyone keeps working, but you can&apos;t add another.
        </p>
      )}
    </div>
  );
}

function PlanUsagePanel({ usage }: { usage: PlanUsageResponse }) {
  // FU10: during the trial (no plan yet) only SMS has a limit; the heading and a note say so.
  const isTrial = usage.isTrial === true;
  const trialSmsMax = usage.smsPerMonth?.max;
  return (
    <Card>
      <CardContent className="p-5 space-y-4">
        <p className="text-sm font-medium">{isTrial ? "Usage during your trial" : "Plan usage"}</p>
        {isTrial && typeof trialSmsMax === "number" && (
          <p className="text-xs text-muted-foreground">
            Your trial includes {trialSmsMax} SMS in total. Everything else is unlimited.
          </p>
        )}
        <BookingCapCallout appointments={usage.appointmentsPerMonth} />
        <div className="space-y-3">
          <ArtistsUsageRow dim={usage.artists} />
          <UsageRow label="Appointments this month"     dim={usage.appointmentsPerMonth} />
          {usage.smsPerMonth && <SmsUsageRow dim={usage.smsPerMonth} isTrial={isTrial} />}
          <UsageRow label="Storage"                     dim={usage.storageGb} unit=" GB" />
        </div>
      </CardContent>
    </Card>
  );
}

function BillingPageSkeleton() {
  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="flex items-center gap-2">
          <CreditCard className="h-5 w-5 text-muted-foreground" />
          <Skeleton className="h-5 w-16" />
        </div>
      </header>
      <main className="max-w-2xl mx-auto px-4 py-8 space-y-4" aria-label="Loading billing information">
        <div className="rounded-xl border bg-card p-5 space-y-3">
          <Skeleton className="h-5 w-20 rounded-full" />
          <Skeleton className="h-4 w-32" />
          <Skeleton className="h-4 w-44" />
          <div className="flex gap-2 pt-1">
            <Skeleton className="h-8 w-28 rounded-md" />
            <Skeleton className="h-8 w-32 rounded-md" />
          </div>
        </div>
      </main>
    </div>
  );
}

export function BillingPage() {
  useDocumentMeta({ title: "Billing — TattooOS", canonical: "/billing" });

  const navigate = useNavigate();
  // Always refetch on mount — subscription/plan can change out of band (webhooks,
  // admin actions, a switch in another tab), and stale cache must not mislead the owner.
  const { data: sub,   isLoading: loadingSub,   isError: subError } =
    useGetSubscriptionQuery(undefined, { refetchOnMountOrArgChange: true });
  const { data: plans, isLoading: loadingPlans } =
    useGetPlansQuery(undefined, { refetchOnMountOrArgChange: true });
  const { data: studio } =
    useGetMyStudioQuery(undefined, { refetchOnMountOrArgChange: true });
  const { data: usage } =
    useGetPlanUsageQuery(undefined, { refetchOnMountOrArgChange: true });
  const [cancelPlanChange, { isLoading: cancellingChange }] = useCancelPlanChangeMutation();
  const [keepSubscription, { isLoading: keepingSubscription }] = useKeepSubscriptionMutation();
  const [cancelDialogOpen, setCancelDialogOpen] = useState(false);
  const [pokChangeOpen, setPokChangeOpen] = useState(false);
  const [createPokCheckout, { isLoading: confirmingPending }] = useCreatePokCheckoutMutation();

  // W1 S4c: after a scheduled POK change the studio is on Free with the new plan kept as pending; the owner confirms it
  // with a card on a new POK checkout (POK can't move a card subscription to another plan by itself).
  async function handleConfirmPendingPlan(planId: string, billingInterval: "Monthly" | "Yearly") {
    try {
      const { confirmUrl } = await createPokCheckout({ planId, billingInterval }).unwrap();
      clearPokCardUpdateFlag();
      window.location.href = confirmUrl;
    } catch (error) {
      toast.error(extractErrorMessage(error, "Could not start the card payment. Please try again."));
    }
  }

  async function handleKeepSubscription() {
    try {
      await keepSubscription().unwrap();
      toast.success("Your subscription will continue as normal.");
    } catch {
      toast.error("Failed to keep your subscription. Please try again.");
    }
  }

  async function handleCancelPlanChange() {
    try {
      await cancelPlanChange().unwrap();
      toast.success("Scheduled plan change cancelled.");
    } catch {
      toast.error("Failed to cancel the scheduled plan change.");
    }
  }

  // Resolve the full PlanResponse so we can show price information.
  // Must be before early returns to satisfy Rules of Hooks.
  const currentPlan = useMemo<OwnerPlanResponse | null>(
    () => (sub?.planId && plans ? (plans.find((p) => p.id === sub.planId) ?? null) : null),
    [sub, plans],
  );

  if (loadingSub || loadingPlans) {
    return <BillingPageSkeleton />;
  }

  if (subError || !sub) {
    return (
      <div className="min-h-page bg-background flex items-center justify-center">
        <p className="text-sm text-destructive-text">Failed to load subscription. Please try again.</p>
      </div>
    );
  }

  const cfg           = statusConfig(sub.status);
  // W1 S3: billed by card through POK: "Update card", "Retry payment", "Change plan" and "Cancel plan" (PokCardActions).
  // W9: every other plan is settled in cash or by transfer, or is Free.
  const isPokBilled   = sub.pokBilled === true;
  const isCashBilled  = !isPokBilled;
  // W9: Billing:Provider = None (staging, local): a paid card plan can't be bought here.
  const paidUnavailable = sub.billingProvider === "None";
  const currentPrice  = currentPlan ? priceFor(currentPlan, sub.billingInterval) : undefined;
  // W1 S5a: what the studio is actually billed (the stored billed amount: a launch-offer subscriber's offer price, not
  // the list price). The list price only stands in if the billed amount is missing.
  const pokPrice      = !isPokBilled
    ? undefined
    : sub.pokBilledAmount != null && sub.pokBilledCurrency
      ? { amount: sub.pokBilledAmount, currency: sub.pokBilledCurrency }
      : currentPlan?.pokPrices?.find((p) => p.interval === sub.billingInterval);
  const isFreePlan    = (currentPrice?.price ?? -1) === 0;
  // #596: past the period end, the plan is kept while the saved card is charged or tried again (server switch on only).
  const chargeHold    = !isPokBilled && sub.pendingPlanId ? (sub.pokChargeHold ?? null) : null;
  // CASH-PLANS: a month paid by hand is over and none is recorded for the next one: seven days, then Free.
  const unpaidMonth   = unpaidCashMonth(sub, studio?.timezone);
  // Free-plan studios are Active + cash-billed by the existing model, but still need a
  // way to move to a paid plan — canSubscribe therefore also covers "Active on Free".
  // A POK past-due studio keeps its plan while POK retries: it fixes the card, it doesn't buy again.
  const canSubscribe  = !isPokBilled && (sub.status !== "Active" || isFreePlan);

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="flex items-center gap-2">
          <CreditCard className="h-5 w-5" />
          <span className="font-semibold tracking-tight">Billing</span>
        </div>
        {canSubscribe && (
          <Button size="sm" onClick={() => navigate("/billing/subscribe")} className="gap-1.5">
            <Zap className="h-3.5 w-3.5" />
            {isFreePlan && sub.status === "Active"
              ? "Upgrade"
              : sub.status === "Trialing" || sub.status === "GracePeriod"
                ? "Subscribe"
                : "Reactivate"}
          </Button>
        )}
      </header>

      <main className="max-w-2xl mx-auto px-4 py-8 space-y-4">

        {/* W1 S4b: a refund TattooOS owes by bank transfer after a card plan was cancelled (until marked paid). */}
        {sub.refundOwedAmount != null && sub.refundOwedAmount > 0 && (
          <div role="status" data-testid="refund-owed"
               className="rounded-xl border border-border bg-card px-4 py-3 text-sm">
            {refundOwedSentence(formatCurrency(sub.refundOwedAmount, (sub.refundOwedCurrency ?? PLATFORM_CURRENCY).toUpperCase()))}
          </div>
        )}

        {/* Studio suspended — shown when admin has suspended the studio independently of billing */}
        {studio && !studio.isActive && (
          <Card className="border-red-500/50">
            <CardContent className="p-4 flex items-start gap-3 bg-red-500/10 rounded-lg">
              <ShieldX className="h-5 w-5 text-destructive-text shrink-0 mt-0.5" />
              <div className="space-y-1">
                <p className="text-sm font-medium text-red-700 dark:text-red-400">
                  Studio suspended
                </p>
                <p className="text-xs text-destructive-text dark:text-red-400/80">
                  Your studio has been suspended by the platform administrator. Your billing
                  subscription below remains active, but your studio is not accessible to
                  clients until the suspension is lifted. Contact{" "}
                  <a
                    href={`mailto:${import.meta.env.VITE_CONTACT_EMAIL ?? "support@tattooos.co"}`}
                    className="font-medium underline underline-offset-4"
                  >
                    support
                  </a>{" "}
                  to resolve this.
                </p>
              </div>
            </CardContent>
          </Card>
        )}

        {/* W1 S2: a POK card payment was started but hasn't activated the plan (paid and confirming, or never finished). */}
        {sub.pokSubscriptionState === "pending" && (
          <Card>
            <CardContent className="p-4 text-sm space-y-2">
              <p className="font-medium">Card payment not confirmed yet</p>
              <p className="text-muted-foreground">
                If you paid on POK's secure page, your plan activates within a minute or two: refresh this page. If you
                didn't finish paying, choose the same plan again: it reopens the same payment page for 30 minutes.
              </p>
              <Button size="sm" variant="outline" onClick={() => navigate("/billing/subscribe")}>
                Back to plans
              </Button>
            </CardContent>
          </Card>
        )}

        {unpaidMonth && (
          <UnpaidCashNotice month={unpaidMonth} planName={currentPlan?.name ?? null} canPayByCard={!paidUnavailable} />
        )}

        {/* Status card */}
        <Card>
          <CardContent className="p-5 space-y-4">

            {/* Row 1: Plan badge + Status badge */}
            <div className="flex items-center gap-2 flex-wrap">
              {currentPlan ? (
                <Badge variant="outline" className="text-sm font-medium px-2.5 py-0.5">
                  {currentPlan.name}
                </Badge>
              ) : (
                <span className="text-sm text-muted-foreground">No plan selected</span>
              )}
              <span
                className={cn(
                  "inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-xs font-medium",
                  sub.status === "Active"      && "border-green-500/20 bg-green-500/10 text-success-text dark:text-green-400",
                  sub.status === "Trialing"    && "border-blue-500/20 bg-blue-500/10 text-info-text dark:text-blue-400",
                  sub.status === "GracePeriod" && "border-amber-500/20 bg-amber-500/10 text-warning-text dark:text-amber-400",
                  sub.status === "PastDue"     && "border-red-500/20 bg-red-500/10 text-red-700 dark:text-red-400",
                  sub.status === "Cancelled"   && "border-border bg-muted text-muted-foreground",
                )}
              >
                {cfg.icon}
                {cfg.label}
              </span>
            </div>

            {/* Row 2: Price + renewal date (Active states only) */}
            {sub.status === "Active" && (
              <div className="space-y-1">
                {currentPlan && (
                  isFreePlan ? (
                    <p className="text-sm font-medium text-success-text dark:text-green-400">Free</p>
                  ) : isPokBilled ? (
                    pokPrice && (
                      <p className="text-sm font-medium">
                        {formatCurrency(pokPrice.amount, pokPrice.currency)}
                        <span className="text-muted-foreground font-normal"> / {sub.billingInterval === "Yearly" ? "year" : "month"} · paid by card</span>
                      </p>
                    )
                  ) : (
                    <p className="text-sm font-medium">
                      {formatCurrency(currentPrice?.price ?? 0, currentPlan.currency)}
                      <span className="text-muted-foreground font-normal"> / {sub.billingInterval === "Yearly" ? "year" : "month"}</span>
                    </p>
                  )
                )}
                {/* Free plan's period end is a far-future sentinel — showing it would confuse users */}
                {!isFreePlan && (
                  <div className="flex items-center gap-1.5 text-sm text-muted-foreground">
                    <Calendar className="h-3.5 w-3.5 shrink-0" />
                    {sub.cancelAtPeriodEnd && isPokBilled && sub.pendingPlanId
                      ? <span>Changes to {pendingPlanName(sub, plans ?? []) ?? "another plan"} on {formatDate(sub.currentPeriodEnd)}</span>
                      : sub.cancelAtPeriodEnd
                      ? <span className="text-warning-text dark:text-amber-400">Cancels on {formatDate(sub.currentPeriodEnd)}</span>
                      : isPokBilled
                        ? <span>Renews on {formatDate(sub.currentPeriodEnd)}</span>
                        : <span>Paid until {formatDate(sub.currentPeriodEnd)}</span>
                    }
                  </div>
                )}
              </div>
            )}

            {/* Trial remaining (Trialing) */}
            {sub.status === "Trialing" && (
              <div className="space-y-1">
                <p className="text-sm">
                  Trial ends <span className="font-medium">{formatDate(sub.trialExpiresAt ?? sub.currentPeriodEnd)}</span>
                </p>
                <p className="text-xs text-muted-foreground">
                  {daysUntil(sub.trialExpiresAt ?? sub.currentPeriodEnd)} day{daysUntil(sub.trialExpiresAt ?? sub.currentPeriodEnd) !== 1 ? "s" : ""} remaining
                </p>
              </div>
            )}

            {/* Grace period warning (GracePeriod) */}
            {sub.status === "GracePeriod" && (
              <div className="rounded-md border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-xs text-warning-text dark:text-amber-400 space-y-0.5">
                <p className="font-medium">Trial expired — your studio is in read-only mode.</p>
                <p>Subscribe before {formatDate(sub.gracePeriodEnd)} to restore full access.</p>
                <p className="text-muted-foreground">
                  {daysUntil(sub.gracePeriodEnd)} day{daysUntil(sub.gracePeriodEnd) !== 1 ? "s" : ""} left.
                </p>
              </div>
            )}

            {/* Payment failed warning (PastDue). W1 S3: a POK-billed studio keeps working while POK retries. */}
            {sub.status === "PastDue" && (isPokBilled ? (
              <div className="rounded-md border border-red-500/30 bg-red-500/10 px-3 py-2 text-xs text-red-700 dark:text-red-400 space-y-0.5"
                   data-testid="pok-past-due">
                <p className="font-medium">
                  Your last card payment didn't go through{sub.pastDueSince ? ` (${formatDate(sub.pastDueSince)})` : ""}.
                </p>
                <p>
                  {sub.pokNextRetryAt
                    ? <>POK tries your card again on <span className="font-medium" data-testid="pok-next-retry">{formatPokRetryDate(sub.pokNextRetryAt, studio?.timezone)}</span>, and your studio keeps working meanwhile.</>
                    : "POK tries the card again automatically, and your studio keeps working meanwhile."}{" "}
                  Update your card or retry the payment now. If every try fails, your studio moves to the Free plan.
                </p>
              </div>
            ) : (
              <div className="rounded-md border border-red-500/30 bg-red-500/10 px-3 py-2 text-xs text-red-700 dark:text-red-400">
                <p className="font-medium">Your last payment failed.</p>
                <p>Choose a plan again to restore access.</p>
              </div>
            ))}

            {/* W1 S3: card actions for a plan billed by card through POK (Active or past due). */}
            {isPokBilled && (sub.status === "Active" || sub.status === "PastDue") && (
              <PokCardActions
                pastDue={sub.status === "PastDue"}
                cancelAtPeriodEnd={sub.cancelAtPeriodEnd}
                onCancel={() => setCancelDialogOpen(true)}
                onChangePlan={() => setPokChangeOpen(true)}
              />
            )}
            {isPokBilled && (
              <PokChangePlanDialog
                open={pokChangeOpen}
                onOpenChange={setPokChangeOpen}
                plans={plans ?? []}
                currentPlanId={sub.planId}
                currentInterval={sub.billingInterval === "Yearly" ? "Yearly" : "Monthly"}
                currentPlanName={currentPlan?.name ?? "your current plan"}
              />
            )}

            {/* Cancelled */}
            {sub.status === "Cancelled" && (
              <p className="text-sm text-muted-foreground">
                Your subscription has been cancelled. Reactivate to continue using the platform.
              </p>
            )}

          </CardContent>
        </Card>

        {/* W1 S3/S4a: cancelled on POK (in the app or POK's email link). The plan runs to the period end, then Free.
            No "Keep my plan": POK has no undo, so the owner chooses a plan again after the end date. */}
        {sub.status === "Active" && sub.cancelAtPeriodEnd && isPokBilled && !sub.pendingPlanId && (
          <Card className="border-amber-500/20" data-testid="pok-cancelling">
            <CardContent className="p-5 space-y-2">
              <p className="text-sm font-medium flex items-center gap-2 text-warning-text dark:text-amber-400">
                <AlertTriangle className="h-4 w-4" />
                Subscription ending
              </p>
              <p className="text-sm text-muted-foreground">
                <PokPlanEndingText endsAtIso={sub.currentPeriodEnd} />
              </p>
              {sub.billingInterval === "Yearly" && (
                <YearlyCancelNow currency={sub.pokBilledCurrency} onCancel={() => setCancelDialogOpen(true)} />
              )}
            </CardContent>
          </Card>
        )}

        {/* W5: a cash/transfer plan scheduled to cancel at its period end (set via the in-app cancel; "Keep my
            plan" reverses it). At the period end it moves to the Free plan, so the copy says so. */}
        {sub.status === "Active" && sub.cancelAtPeriodEnd && !isPokBilled && (
          <Card className="border-amber-500/20">
            <CardContent className="p-5 space-y-3">
              <p className="text-sm font-medium flex items-center gap-2 text-warning-text dark:text-amber-400">
                <AlertTriangle className="h-4 w-4" />
                Subscription ending
              </p>
              <p className="text-sm text-muted-foreground">
                Your subscription is set to cancel on{" "}
                <span className="font-medium text-foreground">{formatDate(sub.currentPeriodEnd)}</span>.
                {" You keep your plan until then; then your studio moves to the Free plan."}
              </p>
              <Button
                variant="outline"
                size="sm"
                className="w-full gap-1.5"
                disabled={keepingSubscription}
                onClick={() => void handleKeepSubscription()}
              >
                {keepingSubscription
                  ? <Loader2 className="h-4 w-4 animate-spin" />
                  : <RefreshCw className="h-3.5 w-3.5" />
                }
                Keep my plan
              </Button>
            </CardContent>
          </Card>
        )}

        {/* Plan usage — current vs. cap across all five dimensions */}
        {usage && <PlanUsagePanel usage={usage} />}

        {/* W1 S4c: a POK change scheduled for the period end (S4-auto: with the saved-card charge, if any). */}
        {sub.pendingPlanId && isPokBilled && (
          <PokScheduledChangeCard sub={sub} planName={pendingPlanName(sub, plans ?? []) ?? "another plan"} />
        )}

        {/* S5b: the notice was sent; the move waits for the first renewal at least a month later. */}
        {!sub.pendingPlanId && isPokBilled && sub.launchOfferStepUpAmount != null && sub.launchOfferStepUpCurrency
          && sub.launchOfferStepUpFrom && (
          <Card data-testid="launch-offer-step-up">
            <CardContent className="p-5 space-y-2">
              <p className="text-sm font-medium flex items-center gap-2">
                <CalendarClock className="h-4 w-4" />
                The launch offer has ended
              </p>
              <p className="text-sm text-muted-foreground">
                Your plan stays at the offer price for now. From your first renewal on or after{" "}
                {formatDate(sub.launchOfferStepUpFrom)}, it costs the standard price of{" "}
                {formatCurrency(sub.launchOfferStepUpAmount, sub.launchOfferStepUpCurrency)}. To stop before then, cancel
                your plan; you keep it until the end of the period you paid for.
              </p>
            </CardContent>
          </Card>
        )}

        {/* #596 (a)/(b): the period has ended; the studio keeps its plan while the saved card is charged, or tried
            again on days 1, 3 and 7. The owner can confirm the new plan with a card meanwhile. */}
        {chargeHold !== null && (
          <Card className="border-primary/30" data-testid="pok-charge-hold">
            <CardContent className="p-5 space-y-3">
              <p className="text-sm font-medium flex items-center gap-2">
                <CalendarClock className="h-4 w-4" />
                {chargeHold === "charging"
                  ? `We are charging your saved card for ${pendingPlanName(sub, plans ?? []) ?? "your new plan"}`
                  : `Confirm your ${pendingPlanName(sub, plans ?? []) ?? "new"} plan with your card`}
              </p>
              {chargeHold === "charging" ? (
                <p className="text-sm text-muted-foreground">
                  You keep your current plan meanwhile. This takes a few minutes. Reload the page to see the result.
                </p>
              ) : (
                <>
                  <p className="text-sm text-muted-foreground" data-testid="pok-charge-retrying">
                    The saved card was not charged. You keep your current plan
                    {sub.pokPlanKeptUntil ? <> until <span className="font-medium text-foreground">{formatDate(sub.pokPlanKeptUntil)}</span></> : null}.
                    {sub.pokChargeNextTryAt ? <> We try your card again on {formatDate(sub.pokChargeNextTryAt)}.</> : null}
                    {" "}If it isn't paid by then, your studio moves to the Free plan.
                  </p>
                  <Button size="sm" className="w-full gap-1.5" disabled={confirmingPending}
                          onClick={() => void handleConfirmPendingPlan(sub.pendingPlanId!, sub.pendingBillingInterval ?? "Monthly")}>
                    {confirmingPending ? <Loader2 className="h-4 w-4 animate-spin" /> : <CreditCard className="h-3.5 w-3.5" />}
                    Confirm with your card
                  </Button>
                </>
              )}
            </CardContent>
          </Card>
        )}

        {/* W1 S4c: the scheduled change came due: Free now, the new plan waits for the owner's card. */}
        {sub.pendingPlanId && !isPokBilled && sub.billingProvider === "Pok" && isFreePlan && sub.status === "Active" && (
          <Card className="border-primary/30" data-testid="pok-plan-ready">
            <CardContent className="p-5 space-y-3">
              <p className="text-sm font-medium flex items-center gap-2">
                <CalendarClock className="h-4 w-4" />
                Your {pendingPlanName(sub, plans ?? []) ?? "new"} plan is ready
              </p>
              {sub.pokScheduledChargeKind ? (
                // S4-auto: the saved card is being charged for it (the job runs every few minutes after the period end).
                <p className="text-sm text-muted-foreground" data-testid="pok-period-end-charging">
                  We are charging your saved card for it now. This takes a few minutes. Reload the page to see the result.
                </p>
              ) : (
                <>
                  <p className="text-sm text-muted-foreground">
                    Your studio is on the Free plan until you confirm it with your card on POK's secure page.
                  </p>
                  <Button size="sm" className="w-full gap-1.5" disabled={confirmingPending}
                          onClick={() => void handleConfirmPendingPlan(sub.pendingPlanId!, sub.pendingBillingInterval ?? "Monthly")}>
                    {confirmingPending ? <Loader2 className="h-4 w-4 animate-spin" /> : <CreditCard className="h-3.5 w-3.5" />}
                    Confirm with your card
                  </Button>
                </>
              )}
            </CardContent>
          </Card>
        )}

        {/* Scheduled plan change (downgrade at period end) */}
        {sub.pendingPlanId && !isPokBilled && chargeHold === null
          && !(sub.billingProvider === "Pok" && isFreePlan && sub.status === "Active") && (
          <Card>
            <CardContent className="p-5 space-y-3">
              <p className="text-sm font-medium flex items-center gap-2">
                <CalendarClock className="h-4 w-4" />
                Scheduled plan change
              </p>
              <p className="text-sm text-muted-foreground">
                Your plan changes to{" "}
                <span className="font-medium text-foreground">
                  {pendingPlanName(sub, plans ?? []) ?? "another plan"}
                </span>{" "}
                on {formatDate(sub.currentPeriodEnd)}. You keep your current plan until then.
              </p>
              <Button
                variant="outline"
                size="sm"
                className="w-full"
                disabled={cancellingChange}
                onClick={handleCancelPlanChange}
              >
                {cancellingChange
                  ? <Loader2 className="h-4 w-4 animate-spin" />
                  : "Keep current plan"}
              </Button>
            </CardContent>
          </Card>
        )}

        {/* Cash-billed: keep cash (admin-handled) or self-serve switch to card billing */}
        {sub.status === "Active" && isCashBilled && !isFreePlan && chargeHold === null && (
          <Card>
            <CardContent className="p-5 space-y-3 text-sm">
              <p className="font-medium flex items-center gap-2">
                <Banknote className="h-4 w-4" />
                Cash-billed subscription
              </p>
              <p className="text-muted-foreground">
                {paidUnavailable || unpaidMonth
                  ? "Your subscription is settled in cash."
                  : "Your subscription is settled in cash. Want to pay by card instead? Switch to card billing below: you pay on POK's secure page and your plan renews automatically from the end of your paid period."}
              </p>
              {!paidUnavailable && !unpaidMonth && (
                <Button
                  size="sm"
                  className="w-full gap-1.5"
                  onClick={() => navigate("/billing/subscribe")}
                >
                  <CreditCard className="h-3.5 w-3.5" />
                  Switch to card billing
                </Button>
              )}
              {/* While a month is unpaid, the notice at the top has both ways to pay. */}
              {!unpaidMonth && (
                <p className="text-xs text-muted-foreground">
                  {paidUnavailable ? "Questions about your payment?" : "Prefer to keep paying cash?"}{" "}
                  <a
                    href={`mailto:${import.meta.env.VITE_CONTACT_EMAIL ?? "contact@tattooos.co"}`}
                    className="font-medium underline underline-offset-4"
                  >
                    Contact us
                  </a>
                  .
                </p>
              )}
              {/* W5: once a cancel is scheduled, the "Subscription ending" card above offers "Keep my plan" instead. */}
              {!sub.cancelAtPeriodEnd && (
                <Button
                  size="sm"
                  variant="ghost"
                  className="w-full gap-1.5 text-destructive-text hover:text-destructive-text"
                  onClick={() => setCancelDialogOpen(true)}
                >
                  <XCircle className="h-3.5 w-3.5" />
                  Cancel plan
                </Button>
              )}
            </CardContent>
          </Card>
        )}

        {/* Free plan: informational card with an upgrade path */}
        {sub.status === "Active" && isFreePlan && (
          <Card>
            <CardContent className="p-5 space-y-3 text-sm">
              <p className="font-medium flex items-center gap-2">
                <Zap className="h-4 w-4" />
                Free plan
              </p>
              <p className="text-muted-foreground">
                You're on the permanent Free plan. Upgrade to a paid plan to unlock more
                artists, appointments, storage, and features.
              </p>
              <Button
                size="sm"
                className="w-full gap-1.5"
                onClick={() => navigate("/billing/subscribe")}
              >
                <Zap className="h-3.5 w-3.5" />
                Upgrade plan
              </Button>
            </CardContent>
          </Card>
        )}

        {/* RUN17 (D1): who the tax invoice for each payment names. */}
        <BillingDetailsCard />

        <CancelSubscriptionDialog
          open={cancelDialogOpen}
          onOpenChange={setCancelDialogOpen}
          isYearly={sub.billingInterval === "Yearly"}
          isPok={isPokBilled}
          pokCurrency={sub.pokBilledCurrency}
        />

      </main>
    </div>
  );
}
