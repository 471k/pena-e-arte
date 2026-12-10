import { useState } from "react";
import { skipToken } from "@reduxjs/toolkit/query/react";
import { Loader2 } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/shared/components/ui/button";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle,
} from "@/shared/components/ui/dialog";
import { cn } from "@/shared/utils/cn";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { useChangePokPlanMutation, useGetPokPlanChangeQuoteQuery } from "../billingApi";
import { clearPokCardUpdateFlag } from "../pokCardUpdate";
import type { OwnerPlanResponse, PokPlanChangeQuoteResponse } from "../billing.types";

type Interval = "Monthly" | "Yearly";

interface Choice { planId: string; billingInterval: Interval }

// S4-auto: the saved card was not charged; POK's page for the same change, offered as the owner's own next step.
interface Fallback { confirmUrl: string; price: string }

export const SAVED_CARD_UNCONFIRMED =
  "We couldn't confirm the payment with POK. Check the Billing page in a few minutes before you try again.";

// The price the card shows for a plan at an interval: the launch offer's while it's open, else the POK price.
function shownPrice(plan: OwnerPlanResponse, interval: Interval): { amount: number; currency: string } | undefined {
  return plan.pokOffer?.prices.find((p) => p.interval === interval)
    ?? plan.pokPrices?.find((p) => p.interval === interval);
}

function formatDay(iso: string): string {
  return new Date(iso).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" });
}

function isStatus(error: unknown, status: number): boolean {
  return typeof error === "object" && error !== null && "status" in error && (error as { status: unknown }).status === status;
}

export interface PokChangePlanDialogProps {
  open:            boolean;
  onOpenChange:    (open: boolean) => void;
  plans:           OwnerPlanResponse[];
  currentPlanId:   string | null;
  currentInterval: Interval;
  currentPlanName: string;
}

/**
 * W1 S4c: change a card plan paid through POK. Picking a plan asks the server for the quote (what's paid now, what's
 * refunded, when it starts); confirming echoes that quote. An upgrade goes to POK's page to pay the new plan in full
 * (nothing changes until it's paid); a downgrade, or yearly → monthly, is scheduled for the period end and can't be
 * undone (POK has no undo).
 *
 * S4-auto: when the quote says `savedCardCharge` (the server's switch is on), confirming an upgrade charges the card
 * saved for the current plan and the plan changes at once, with no POK page. If the card is not charged, nothing
 * changes and POK's page is offered as a button: the owner confirmed a charge on the saved card, so the page is never
 * opened for them. Without the flag the dialog is exactly the W1 S4c one.
 *
 * For a downgrade the same flag means the saved card pays the new plan at the period end (the server's period-end
 * job); the owner can stop that charge on the Billing page before the day.
 */
export function PokChangePlanDialog(props: PokChangePlanDialogProps) {
  const { open, onOpenChange } = props;
  const [choice, setChoice] = useState<Choice | null>(null);
  const [billed, setBilled] = useState<Interval>(props.currentInterval);
  const [fallback, setFallback] = useState<Fallback | null>(null);
  const [changePlan, { isLoading: changing }] = useChangePokPlanMutation();
  const { data: quote, isFetching: quoting, error: quoteError, refetch } =
    useGetPokPlanChangeQuoteQuery(open && choice ? choice : skipToken);

  const options = props.plans.filter((p) => {
    const price = shownPrice(p, billed);
    return price !== undefined && price.amount > 0 && !(p.id === props.currentPlanId && billed === props.currentInterval);
  });

  function handleOpenChange(next: boolean) {
    if (changing) return;
    if (!next) { setChoice(null); setFallback(null); }
    onOpenChange(next);
  }

  function pickInterval(next: Interval) {
    setBilled(next);
    setChoice(null);
    setFallback(null);
  }

  function pickPlan(next: Choice) {
    setChoice(next);
    setFallback(null);
  }

  function goToPok(confirmUrl: string) {
    clearPokCardUpdateFlag(); // this checkout's return must not read as an abandoned card change
    window.location.href = confirmUrl;
  }

  async function handleConfirm(q: PokPlanChangeQuoteResponse) {
    const onSavedCard = q.kind === "Upgrade" && q.savedCardCharge === true;
    const atPeriodEnd = q.kind === "Downgrade" && q.savedCardCharge === true;
    const price = formatCurrency(q.newPrice, q.currency);
    try {
      const result = await changePlan({
        planId: q.planId, billingInterval: q.billingInterval, kind: q.kind, newPrice: q.newPrice,
        refundAmount: q.refundAmount, refundChargeId: q.refundChargeId, effectiveAt: q.effectiveAt,
        ...(onSavedCard || atPeriodEnd ? { savedCardCharge: true } : {}),
      }).unwrap();
      if (result.savedCard === "charged") {
        toast.success(`Your plan is now ${q.planName}. We charged ${price} to your saved card.`);
        handleOpenChange(false);
        return;
      }
      if (result.savedCard === "failed" && result.confirmUrl) {
        setFallback({ confirmUrl: result.confirmUrl, price });
        return;
      }
      if (result.kind === "Upgrade" && result.confirmUrl) {
        goToPok(result.confirmUrl);
        return;
      }
      toast.success(atPeriodEnd
        ? `Your plan changes to ${q.planName} on ${formatDay(q.effectiveAt)}. We charge ${price} to your saved card that day.`
        : `Your plan changes to ${q.planName} on ${formatDay(q.effectiveAt)}.`);
      handleOpenChange(false);
    } catch (error) {
      // On the saved card a 503 can come after POK was asked to charge, so "nothing was changed" would be a guess.
      if (isStatus(error, 503) && onSavedCard) toast.error(extractErrorMessage(error, SAVED_CARD_UNCONFIRMED));
      else if (isStatus(error, 503)) toast.error("POK isn't answering. Nothing was changed. Please try again in a few minutes.");
      else {
        toast.error(extractErrorMessage(error, "We couldn't change your plan. Nothing was changed."));
        if (isStatus(error, 409)) void refetch();
      }
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className="max-w-lg">
        <DialogHeader>
          <DialogTitle>Change plan</DialogTitle>
          <DialogDescription>
            You're on {props.currentPlanName} ({props.currentInterval === "Yearly" ? "yearly" : "monthly"}). A higher
            plan starts once you pay it; a lower plan, or monthly instead of yearly, starts when your current period ends.
          </DialogDescription>
        </DialogHeader>

        <fieldset className="space-y-2">
          <legend className="text-sm font-medium mb-1">Billed</legend>
          <div className="flex gap-2">
            {(["Monthly", "Yearly"] as const).map((i) => (
              <label key={i} className={cn(
                "flex items-center gap-2 rounded-md border px-3 py-1.5 text-sm cursor-pointer",
                billed === i && "border-primary bg-primary/5",
              )}>
                <input type="radio" name="pok-change-interval" value={i} checked={billed === i}
                       onChange={() => pickInterval(i)} />
                {i === "Monthly" ? "Monthly" : "Yearly"}
              </label>
            ))}
          </div>
        </fieldset>

        <fieldset className="space-y-2">
          <legend className="text-sm font-medium mb-1">New plan</legend>
          {options.length === 0 && (
            <p className="text-sm text-muted-foreground">No other plan can be bought by card at this interval.</p>
          )}
          {options.map((plan) => {
            const price = shownPrice(plan, billed)!;
            const selected = choice?.planId === plan.id && choice.billingInterval === billed;
            return (
              <label key={plan.id} className={cn(
                "flex items-center justify-between gap-3 rounded-md border px-3 py-2 text-sm cursor-pointer",
                selected && "border-primary bg-primary/5",
              )}>
                <span className="flex items-center gap-2">
                  <input type="radio" name="pok-change-plan" value={plan.id} checked={selected}
                         onChange={() => pickPlan({ planId: plan.id, billingInterval: billed })} />
                  {plan.name}
                </span>
                <span className="text-muted-foreground">
                  {formatCurrency(price.amount, price.currency)} / {billed === "Yearly" ? "year" : "month"}
                </span>
              </label>
            );
          })}
        </fieldset>

        <div aria-live="polite" className="min-h-[3rem]">
          {choice && quoting && (
            <p className="text-sm text-muted-foreground flex items-center gap-2">
              <Loader2 className="h-4 w-4 animate-spin" /> Working out the change…
            </p>
          )}
          {choice && !quoting && quoteError !== undefined && (
            <p role="alert" className="text-sm text-destructive-text">
              {extractErrorMessage(quoteError, "We couldn't work out this change. Please try again.")}
            </p>
          )}
          {choice && !quoting && quote && !fallback && <QuoteSummary quote={quote} currentPlanName={props.currentPlanName} />}
          {fallback && (
            <p role="alert" className="text-sm text-destructive-text" data-testid="pok-change-saved-card-failed">
              Your saved card was not charged and your plan has not changed. You can pay {fallback.price} on POK's
              secure page instead, with this card or another one.
            </p>
          )}
        </div>

        <DialogFooter>
          <Button variant="outline" disabled={changing} onClick={() => handleOpenChange(false)}>Not now</Button>
          {fallback ? (
            <Button onClick={() => goToPok(fallback.confirmUrl)}>Pay {fallback.price} on POK</Button>
          ) : (
            <Button disabled={!quote || quoting || changing || !choice} onClick={() => quote && void handleConfirm(quote)}>
              {changing && <Loader2 className="mr-2 h-4 w-4 animate-spin" />}
              {quote?.kind === "Downgrade"
                ? "Schedule the change"
                : quote?.savedCardCharge === true
                  ? `Charge ${formatCurrency(quote.newPrice, quote.currency)} to your saved card`
                  : quote ? `Pay ${formatCurrency(quote.newPrice, quote.currency)} on POK` : "Continue"}
            </Button>
          )}
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

function QuoteSummary({ quote, currentPlanName }: { quote: PokPlanChangeQuoteResponse; currentPlanName: string }) {
  const plan = `${quote.planName} (${quote.billingInterval === "Yearly" ? "yearly" : "monthly"})`;
  const refund = formatCurrency(quote.refundAmount, quote.currency);
  if (quote.kind === "Downgrade") {
    return (
      <div className="space-y-1 text-sm" data-testid="pok-change-summary">
        <p>
          Your plan changes to <span className="font-medium">{plan}</span> on{" "}
          <span className="font-medium">{formatDay(quote.effectiveAt)}</span>. You keep {currentPlanName} until then, with
          no refund.
        </p>
        {quote.savedCardCharge === true ? (
          <p className="text-muted-foreground">
            That day we charge <span className="font-medium">{formatCurrency(quote.newPrice, quote.currency)}</span> to
            the card saved for your current plan, and {quote.planName} starts. You can stop this automatic charge on the
            Billing page before then. If you stop it, your studio moves to the Free plan until you confirm{" "}
            {quote.planName} with your card. If the card can't be charged, you keep {currentPlanName} while we try again
            for up to a week. This can't be undone once scheduled.
          </p>
        ) : (
          <p className="text-muted-foreground">
            That day your studio moves to the Free plan until you confirm {quote.planName} with your card. We email you a
            week before, the day before and on the day. This can't be undone once scheduled.
          </p>
        )}
      </div>
    );
  }
  return (
    <div className="space-y-1 text-sm" data-testid="pok-change-summary">
      {quote.savedCardCharge === true ? (
        <p>
          <span className="font-medium">{plan}</span> starts now. When you confirm, we charge{" "}
          <span className="font-medium">{formatCurrency(quote.newPrice, quote.currency)}</span> to the card saved for
          your current plan{quote.isLaunchOffer ? " (launch offer price)" : ""}. No payment page opens. Your current
          plan stops then, and we email you the charge.
        </p>
      ) : (
        <p>
          <span className="font-medium">{plan}</span> starts as soon as you pay{" "}
          <span className="font-medium">{formatCurrency(quote.newPrice, quote.currency)}</span> on POK's secure page
          {quote.isLaunchOffer ? " (launch offer price)" : ""}. Your current plan stops then.
        </p>
      )}
      <p className="text-muted-foreground">
        {quote.refundAmount > 0
          ? quote.refundRule === "YearlyFormula"
            ? `TattooOS refunds ${refund} for the unused months of your yearly plan by bank transfer within 14 days.`
            : `TattooOS refunds ${refund} for the ${quote.unusedDays} unused days of your current ${quote.daysInPeriod}-day period by bank transfer within 14 days.`
          : "Nothing is left to refund on your current plan."}
      </p>
    </div>
  );
}
