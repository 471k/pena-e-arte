import { useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { ArrowLeft, Banknote, CheckCircle, Loader2, Lock, RefreshCw, Zap } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import {
  useGetPlansQuery,
  useGetSubscriptionQuery,
  useCreateCheckoutMutation,
  useCreatePokCheckoutMutation,
  useChangePlanMutation,
  useCreateSubscriptionMutation,
} from "../billingApi";
import { priceFor, purchasablePriceFor, type OwnerPlanResponse, type OwnerPlanPriceResponse } from "../billing.types";
import { yearlySavingLabel, yearlySavingPercentFloor } from "../utils/yearlySavingLabel";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { clearPokCardUpdateFlag } from "../pokCardUpdate";
import { cardOffer, offerLastDayShort, type CardOffer } from "../utils/launchOffer";
import { launchOfferLine, WAS_PRICE_LABEL } from "../billingCopy";

// W1 S2: in Pok mode a paid card shows the POK price in the studio's own currency (ALL or EUR), shaped like a plan
// price so PlanCard renders it unchanged. Free keeps its own (zero) price: it's activated without a checkout.
function pokCardPrice(plan: OwnerPlanResponse, cycle: "Monthly" | "Yearly"): OwnerPlanPriceResponse | undefined {
  const pok = plan.pokPrices?.find((p) => p.interval === cycle);
  return pok
    ? { id: `pok-${plan.id}-${cycle}`, interval: cycle, price: pok.amount, isActive: true, isPurchasable: true }
    : undefined;
}

function isFreePlan(plan: OwnerPlanResponse): boolean {
  return purchasablePriceFor(plan, "Monthly")?.price === 0;
}

// Purchasable price for a plan card at the given cycle. Free is a special case: it has
// no Yearly PlanPrice row (D5) but must still render as a selectable "Free" card while
// the toggle is on Yearly, so we fall back to its Monthly ($0) price for that one card.
function purchasableCardPrice(plan: OwnerPlanResponse, cycle: "Monthly" | "Yearly"): OwnerPlanPriceResponse | undefined {
  if (cycle === "Yearly") {
    const monthly = purchasablePriceFor(plan, "Monthly");
    if (monthly && monthly.price === 0) return monthly;
  }
  return purchasablePriceFor(plan, cycle);
}

function PlanCard({
  plan,
  price,
  selected,
  onSelect,
  disabled,
  isCurrent = false,
  deferredUntilLabel,
  currency,
  monthlyReference,
  offer = null,
}: {
  plan:                OwnerPlanResponse;
  price:               OwnerPlanPriceResponse | undefined;
  selected:            boolean;
  onSelect:            () => void;
  disabled:            boolean;
  isCurrent?:          boolean;
  deferredUntilLabel?: string | null;
  /** The currency the price is in (POK: the studio's own); defaults to the plan's platform currency. */
  currency?:           string;
  /** The monthly price the yearly saving is measured against, in the same currency as the price. */
  monthlyReference?:   number | null;
  /** W1 S5a: the launch offer on this card (price already carries its amount); the standard price is struck through. */
  offer?:              CardOffer | null;
}) {
  const unavailable = price === undefined;
  const isYearly    = price?.interval === "Yearly";
  const perMonth    = price ? (isYearly ? price.price / 12 : price.price) : 0;
  const shownCurrency = currency ?? plan.currency;
  const monthly = monthlyReference === undefined ? priceFor(plan, "Monthly")?.price ?? null : monthlyReference;
  const label = !unavailable && isYearly && monthly && price.price > 0
    ? yearlySavingLabel(monthly, price.price)
    : null;

  return (
    <button
      type="button"
      onClick={onSelect}
      disabled={disabled || isCurrent || unavailable}
      className={cn(
        "w-full text-left rounded-lg border-2 p-4 transition-colors",
        selected
          ? "border-primary bg-primary/5"
          : "border-input hover:border-ring",
        (disabled || isCurrent || unavailable) && "opacity-50 cursor-not-allowed",
      )}
    >
      <div className="flex items-start justify-between gap-3">
        <div className="space-y-0.5">
          <div className="flex items-center gap-2">
            <p className="font-medium text-sm">{plan.name}</p>
            {isCurrent && (
              <span className="text-xs px-1.5 py-0.5 rounded-full bg-muted text-muted-foreground">
                Current plan
              </span>
            )}
          </div>
          <p className="text-xs text-muted-foreground">
            {unavailable
              ? "Not available on this billing cycle yet"
              : isYearly ? "Billed yearly" : "Billed monthly"}
          </p>
        </div>
        <div className="text-right shrink-0">
          {unavailable ? null : price.price === 0 ? (
            <p className="font-semibold text-success-text dark:text-green-400">Free</p>
          ) : (
            <>
              {offer && (
                <p className="text-xs text-muted-foreground">
                  <s><span className="sr-only">{WAS_PRICE_LABEL} </span>{formatCurrency(offer.standardAmount, shownCurrency)}</s>
                </p>
              )}
              <p className="font-semibold">{formatCurrency(price.price, shownCurrency)}<span className="text-xs font-normal text-muted-foreground">/{isYearly ? "yr" : "mo"}</span></p>
            </>
          )}
          {!unavailable && offer && (
            <p className="text-xs font-medium">{launchOfferLine(offerLastDayShort(offer.endsAtUtc))}</p>
          )}
          {!unavailable && isYearly && price.price > 0 && (
            <p className="text-xs text-success-text dark:text-green-400">
              {formatCurrency(perMonth, shownCurrency)}/mo{label ? ` · ${label}` : ""}
            </p>
          )}
          {!unavailable && !isYearly && deferredUntilLabel && (
            <p className="text-xs text-muted-foreground">
              Starts when your paid year ends on {deferredUntilLabel}
            </p>
          )}
        </div>
      </div>
      {selected && (
        <div className="mt-2 flex items-center gap-1 text-xs text-link">
          <CheckCircle className="h-3.5 w-3.5" />
          Selected
        </div>
      )}
    </button>
  );
}

export function SubscribePage() {
  useDocumentMeta({ title: "Subscribe — TattooOS", canonical: "/billing/subscribe" });

  const navigate = useNavigate();
  const { data: plans = [], isLoading: loadingPlans, isError: plansError } =
    useGetPlansQuery(undefined, { refetchOnMountOrArgChange: true });
  const { data: sub } = useGetSubscriptionQuery(undefined, { refetchOnMountOrArgChange: true });
  const [createCheckout,     { isLoading: checkingOut }] = useCreateCheckoutMutation();
  const [createPokCheckout,  { isLoading: pokCheckingOut }] = useCreatePokCheckoutMutation();
  const [changePlan,         { isLoading: switching }]   = useChangePlanMutation();
  const [activateFree,       { isLoading: activating }]  = useCreateSubscriptionMutation();

  const [selectedPlanId, setSelectedPlanId] = useState<string | null>(null);
  const [submitError,    setSubmitError]    = useState<string | null>(null);
  const [billingCycle,   setBillingCycle]   = useState<"Monthly" | "Yearly">("Monthly");

  // Card-billed active studios change plans via Stripe (proration). Everyone else —
  // new subscribers AND cash-billed studios setting up card billing — goes via Checkout.
  const isActive          = sub?.status === "Active";
  const isCardBilled      = isActive && sub.stripeSubscriptionId !== null;
  const isCashBilled      = isActive && sub.stripeSubscriptionId === null;
  const hasPendingChange  = isCardBilled && sub.pendingPlanId !== null;
  const busy              = checkingOut || pokCheckingOut || switching || activating;

  // W1 S2: Billing:Provider = Pok. New card subscriptions go through POK, in the studio's own currency.
  // Stripe-billed studios keep changing plan through Stripe; a POK subscriber changes plan in S4 (not yet here).
  const isPok              = sub?.billingProvider === "Pok";
  const pokCurrency        = isPok ? sub.pokCurrency : null;
  const pokActive          = isPok && sub.pokSubscriptionState === "active";
  const pokPending         = isPok && sub.pokSubscriptionState === "pending";
  const needsCurrency      = isPok && pokCurrency === null && !isCardBilled;
  // The plan list and button are hidden while one of these blocks a new choice.
  const blocked            = hasPendingChange || pokActive || needsCurrency;

  // D7 — a card-billed Yearly studio can't switch to Monthly immediately (it always waits
  // for the paid year to end), so every Monthly card says so while browsing Monthly prices.
  const deferredUntilLabel =
    isCardBilled && sub.billingInterval === "Yearly" && billingCycle === "Monthly"
      ? new Date(sub.currentPeriodEnd).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" })
      : null;

  // Toggle badge (D7) — computed from real prices, never Plan.yearlyDiscountPercent.
  // Only paid tiers with a *purchasable* Yearly price count. All of them agreeing on one
  // label shows that label; disagreeing labels fall back to "Save up to N%" using the
  // highest floored percent; no purchasable Yearly price anywhere hides the badge.
  // In Pok mode a paid plan's prices are its POK prices (studio currency); Stripe-billed studios keep theirs.
  const usePokPrices = isPok && !isCardBilled;
  // W1 S5a: while the launch offer runs, a POK card shows the offer amount (the row checkout then sells), the standard
  // price struck through. The time is read once per visit: an offer that ends while the page is open is still refused
  // by checkout's own clock, which then sells the standard plan.
  const [nowMs] = useState<number>(() => Date.now());
  const offerFor = (p: OwnerPlanResponse, cycle: "Monthly" | "Yearly"): CardOffer | null =>
    usePokPrices && !isFreePlan(p) ? cardOffer(p, cycle, nowMs) : null;
  const cardPrice = (p: OwnerPlanResponse, cycle: "Monthly" | "Yearly"): OwnerPlanPriceResponse | undefined => {
    const base = usePokPrices && !isFreePlan(p) ? pokCardPrice(p, cycle) : purchasableCardPrice(p, cycle);
    const offer = offerFor(p, cycle);
    return base && offer ? { ...base, price: offer.amount } : base;
  };
  // The yearly saving compares like with like: the offer's yearly against the offer's monthly.
  const monthlyReferenceFor = (p: OwnerPlanResponse): number | null =>
    usePokPrices && !isFreePlan(p) ? cardPrice(p, "Monthly")?.price ?? null : priceFor(p, "Monthly")?.price ?? null;

  const yearlyLabels = plans
    .map((p) => {
      const yearly = cardPrice(p, "Yearly");
      const monthly = monthlyReferenceFor(p);
      if (!yearly || yearly.interval !== "Yearly" || yearly.price <= 0 || !monthly) return null;
      return yearlySavingLabel(monthly, yearly.price);
    })
    .filter((label): label is string => label !== null);
  const uniqueYearlyLabels = [...new Set(yearlyLabels)];

  let yearlyToggleBadge: string | null = null;
  if (uniqueYearlyLabels.length === 1) {
    yearlyToggleBadge = uniqueYearlyLabels[0];
  } else if (uniqueYearlyLabels.length > 1) {
    const percents = plans
      .map((p) => {
        const yearly = cardPrice(p, "Yearly");
        const monthly = monthlyReferenceFor(p);
        return yearly && yearly.interval === "Yearly" && yearly.price > 0 && monthly
          ? yearlySavingPercentFloor(monthly, yearly.price)
          : null;
      })
      .filter((n): n is number => n !== null);
    yearlyToggleBadge = percents.length > 0 ? `Save up to ${Math.max(...percents)}%` : null;
  }

  // Every tier stays visible in both toggle states — a tier with no purchasable price at
  // the current cycle (missing entirely, or a paid price with no linked Stripe price)
  // renders disabled instead of being silently dropped from the list or offered for a
  // checkout that would fail.
  const plansWithPrice = plans.map((p) => ({ plan: p, price: cardPrice(p, billingCycle) }));

  const selectedPlan       = plans.find((p) => p.id === selectedPlanId) ?? null;
  const selectedPrice      = selectedPlan ? cardPrice(selectedPlan, billingCycle) : undefined;
  const isFreePlanSelected = selectedPrice?.price === 0;

  // A studio already on an active Free plan is "cash-billed" in the existing model
  // (Active + no Stripe subscription) — but its copy needs to read "upgrade", not
  // "set up card billing" / "switch to card billing".
  const currentSubPlan   = plans.find((p) => p.id === sub?.planId);
  const isFreePlanActive = isActive
    && (currentSubPlan?.prices.find((p) => p.interval === sub?.billingInterval)?.price ?? -1) === 0;

  function handleCycleChange(cycle: "Monthly" | "Yearly") {
    setBillingCycle(cycle);
    setSelectedPlanId(null);   // reset selection — different cycle = different price
  }

  async function onSubscribe() {
    if (!selectedPlanId) return;
    setSubmitError(null);

    // Free plan: activate directly through the existing no-Stripe subscribe endpoint —
    // no card form, no Checkout redirect. Always Monthly — Free has no Yearly price row
    // (D5) even when the toggle is on Yearly.
    if (isFreePlanSelected) {
      const result = await activateFree({ planId: selectedPlanId, billingInterval: "Monthly" });
      if ("error" in result) {
        const err = result.error as { data?: { message?: string } } | undefined;
        setSubmitError(err?.data?.message ?? "Failed to activate the Free plan. Please try again.");
        return;
      }
      toast.success("Free plan activated. Welcome!");
      navigate("/billing");
      return;
    }

    if (isCardBilled) {
      const result = await changePlan({ planId: selectedPlanId, billingInterval: billingCycle });
      if ("error" in result) {
        const err = result.error as { data?: { message?: string } } | undefined;
        setSubmitError(err?.data?.message ?? "Failed to change plan. Please try again.");
        return;
      }
      // Backend decides: upgrade = immediate, downgrade = scheduled at period end
      if (result.data.pendingPlanId) {
        toast.success("Plan change scheduled for the end of your current billing period.");
      } else {
        toast.success("Plan upgraded — the prorated difference has been charged.");
      }
      navigate("/billing");
      return;
    }

    // W1 S2, Pok mode: the server creates the POK subscription and returns POK's own secure page.
    if (usePokPrices) {
      const result = await createPokCheckout({ planId: selectedPlanId, billingInterval: billingCycle });
      if ("error" in result) {
        const err = result.error as { data?: { message?: string } } | undefined;
        setSubmitError(err?.data?.message ?? "Could not start the card payment. Please try again.");
        return;
      }
      clearPokCardUpdateFlag(); // a card change abandoned earlier in this tab must not relabel this checkout's return
      window.location.href = result.data.confirmUrl;
      return;
    }

    // New subscription OR cash → card switch → Stripe-hosted Checkout collects the card.
    const origin = window.location.origin;
    const result = await createCheckout({
      planId:          selectedPlanId,
      billingInterval: billingCycle,
      successUrl:      `${origin}/billing?session_id={CHECKOUT_SESSION_ID}`,
      cancelUrl:       `${origin}/billing/subscribe`,
    });
    if ("error" in result) {
      const err = result.error as { data?: { message?: string } } | undefined;
      setSubmitError(err?.data?.message ?? "Could not start checkout. Please try again.");
      return;
    }
    window.location.href = result.data.url;
  }

  return (
    <div className="min-h-screen bg-background">
      <header className="flex items-center gap-3 px-6 py-3 border-b bg-background sticky top-[var(--admin-nav-height)] z-10">
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate("/billing")}
          className="gap-1.5"
          disabled={busy}
        >
          <ArrowLeft className="h-4 w-4" />
          Billing
        </Button>
        <div className="flex items-center gap-2">
          <Zap className="h-5 w-5" />
          <span className="font-semibold tracking-tight">
            {isCardBilled
              ? "Change Plan"
              : isFreePlanActive
                ? "Upgrade from Free"
                : isCashBilled
                  ? "Set up card billing"
                  : "Choose a Plan"}
          </span>
        </div>
      </header>

      <main className="max-w-lg mx-auto px-4 py-8 space-y-6">
        <p className="text-sm text-muted-foreground">
          {isCardBilled
            ? "Upgrades apply immediately (you pay only the prorated difference). Downgrades take effect at the end of your current billing period."
            : isFreePlanActive
              ? "You're on the Free plan. Choose a paid plan to unlock higher limits and additional features."
              : isCashBilled && usePokPrices
                ? "Switch from cash to automatic card billing once your paid period ends. Pick a plan and pay on POK's secure page."
                : isCashBilled
                  ? "Switch from cash to automatic card billing. Pick a plan and pay securely by card — you stay active throughout."
                  : usePokPrices && pokCurrency
                    ? `Select a plan to unlock full access for your studio. You pay on POK's secure page, in ${pokCurrency}.`
                    : "Select a plan to unlock full access for your studio."}
        </p>

        {pokActive && (
          <Card>
            <CardContent className="p-5 text-sm text-muted-foreground">
              Your studio already pays by card. Changing plan online isn't available yet: contact us and we'll
              change it for you.
            </CardContent>
          </Card>
        )}

        {needsCurrency && (
          <Card>
            <CardContent className="p-5 space-y-2 text-sm">
              <p className="text-muted-foreground">
                Card payments are charged in your studio's currency, which must be ALL or EUR. Set it first, then
                come back to choose a plan.
              </p>
              <Link to="/studios/me?section=money" className="font-medium underline underline-offset-4">
                Open Studio settings, Money
              </Link>
            </CardContent>
          </Card>
        )}

        {pokPending && !blocked && (
          <Card>
            <CardContent className="p-5 text-sm text-muted-foreground">
              You started a card payment earlier. If you paid, your plan activates within a minute or two: check the
              Billing page. If you didn't finish, choose a plan below; the same plan reopens the same payment page.
            </CardContent>
          </Card>
        )}

        {hasPendingChange && (
          <Card>
            <CardContent className="p-5 text-sm text-muted-foreground">
              A plan change is already scheduled. Cancel it from the Billing page before
              choosing another plan.
            </CardContent>
          </Card>
        )}

        {loadingPlans && (
          <div className="flex justify-center py-8">
            <Loader2 className="h-5 w-5 animate-spin text-muted-foreground" />
          </div>
        )}

        {plansError && (
          <p className="text-sm text-destructive-text">Failed to load plans. Please try again.</p>
        )}

        {!loadingPlans && !plansError && plans.length === 0 && (
          <Card>
            <CardContent className="p-5 text-center text-sm text-muted-foreground">
              No plans available.
            </CardContent>
          </Card>
        )}

        {plans.length > 0 && !blocked && (
          <div className="space-y-3">
            {/* Monthly / Yearly billing cycle toggle */}
            <div
              role="group"
              aria-label="Billing cycle"
              className="flex items-center rounded-lg border border-input bg-muted p-1 text-sm font-medium"
            >
              {(["Monthly", "Yearly"] as const).map((cycle) => (
                <button
                  key={cycle}
                  type="button"
                  disabled={busy}
                  onClick={() => handleCycleChange(cycle)}
                  aria-pressed={billingCycle === cycle}
                  className={cn(
                    "flex flex-1 items-center justify-center gap-1.5 rounded-md px-4 py-1.5 transition-colors",
                    billingCycle === cycle
                      ? "bg-background shadow-sm text-foreground"
                      : "text-muted-foreground hover:text-foreground",
                  )}
                >
                  {cycle}
                  {cycle === "Yearly" && yearlyToggleBadge && (
                    <span className="rounded-full bg-green-500/10 px-1.5 py-0.5 text-xs font-normal text-success-text dark:text-green-400">
                      {yearlyToggleBadge.startsWith("Save")
                        ? yearlyToggleBadge
                        : yearlyToggleBadge.charAt(0).toUpperCase() + yearlyToggleBadge.slice(1)}
                    </span>
                  )}
                </button>
              ))}
            </div>

            {plansWithPrice.map(({ plan, price }) => (
              <PlanCard
                key={plan.id}
                plan={plan}
                price={price}
                selected={selectedPlanId === plan.id}
                onSelect={() => setSelectedPlanId(plan.id)}
                disabled={busy}
                isCurrent={isCardBilled && plan.id === sub?.planId && billingCycle === sub?.billingInterval}
                deferredUntilLabel={deferredUntilLabel}
                currency={usePokPrices && !isFreePlan(plan) && pokCurrency ? pokCurrency : undefined}
                monthlyReference={monthlyReferenceFor(plan)}
                offer={offerFor(plan, billingCycle)}
              />
            ))}
          </div>
        )}

        {submitError && (
          <p className="text-sm text-destructive-text">{submitError}</p>
        )}

        {!blocked && (
          <Button
            className="w-full gap-1.5"
            disabled={!selectedPlanId || busy || loadingPlans}
            onClick={onSubscribe}
          >
            {busy ? (
              <>
                <Loader2 className="h-4 w-4 animate-spin" />
                {isFreePlanSelected
                  ? "Activating…"
                  : isCardBilled
                    ? "Switching…"
                    : usePokPrices
                      ? "Opening POK's secure payment page…"
                      : "Redirecting to checkout…"}
              </>
            ) : isFreePlanSelected ? (
              <>
                <CheckCircle className="h-4 w-4" />
                Activate Free plan
              </>
            ) : isCardBilled ? (
              <>
                <RefreshCw className="h-4 w-4" />
                Switch plan
              </>
            ) : usePokPrices ? (
              <>
                <Lock className="h-4 w-4" />
                Continue to secure payment
              </>
            ) : (
              <>
                <Zap className="h-4 w-4" />
                Continue to checkout
              </>
            )}
          </Button>
        )}

        {!isActive && (
        <div className="mt-6 rounded-lg border border-input p-4 space-y-2 text-sm">
          <p className="font-medium flex items-center gap-2">
            <Banknote className="h-4 w-4" />
            Prefer to pay cash?
          </p>
          <p className="text-muted-foreground">
            Contact us and we'll activate your subscription once payment is confirmed.
            Your trial continues until then.
          </p>
          <a
            href={`mailto:${import.meta.env.VITE_CONTACT_EMAIL ?? "contact@tattooos.co"}`}
            className="text-sm font-medium underline underline-offset-4"
          >
            Get in touch
          </a>
        </div>
        )}
      </main>
    </div>
  );
}
