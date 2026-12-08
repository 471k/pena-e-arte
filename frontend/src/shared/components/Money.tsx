import { useContext } from "react";
import { formatCurrency, formatWithReference, lekReferenceApplies } from "@/shared/utils/formatCurrency";
import { MoneyStudioContext } from "@/shared/components/moneyStudioContext";
import {
  frozenReference,
  isUsableRate,
  referenceAtLatestRate,
  useEurAllRate,
  type FrozenReference,
  type MoneyStudio,
} from "@/shared/hooks/useEurAllRate";

interface MoneyProps {
  amount:     number;
  currency:   string;
  /** The studio the amount belongs to; lek is shown only for Albanian EUR studios. Defaults to the
   * signed-in staff member's studio (MoneyStudioContext) on staff screens. */
  studio?:    MoneyStudio | null;
  /** The lek frozen on the payment or purchase, once the client has paid. */
  frozen?:    FrozenReference | null;
  className?: string;
}

/**
 * A client-facing money amount (docs/specs/spec-eur-with-lek-display-2026-10-26.md): "€50", or for
 * Albanian EUR studios "€50 (≈ ALL 4,537)" before payment and "€50 (ALL 4,537)" once paid. EUR first,
 * the lek in the same element, same size and weight, so a screen reader reads both; it may wrap at
 * narrow widths but is never truncated. Picks, in order: the frozen lek; else, for an AL + EUR studio,
 * the latest BoA rate (the only case that fetches it); else the plain amount, exactly as before.
 */
export function Money({ amount, currency, studio, frozen, className }: MoneyProps) {
  const contextStudio = useContext(MoneyStudioContext);
  const owner = studio ?? contextStudio;
  const frozenLek = frozenReference(frozen, amount);
  if (frozenLek) {
    return <MoneyText text={formatWithReference(amount, currency, frozenLek)} className={className} />;
  }
  if (!lekReferenceApplies(owner?.countryCode, currency)) {
    return <MoneyText text={formatCurrency(amount, currency)} className={className} />;
  }
  return <MoneyAtLatestRate amount={amount} currency={currency} className={className} />;
}

function MoneyAtLatestRate({ amount, currency, className }: { amount: number; currency: string; className?: string }) {
  // While the rate loads, if it fails (404 before the first fetch, network), or if the answer is not a
  // usable rate (malformed, zero, not a number), the euro amount shows alone — never a bare number, never
  // "ALL NaN", and no error for the client.
  const { data: rate } = useEurAllRate();
  const reference = isUsableRate(rate) ? referenceAtLatestRate(amount, rate) : null;
  return <MoneyText text={formatWithReference(amount, currency, reference)} className={className} />;
}

// Bare text unless styled: the amount then reads as part of the sentence around it, and for every studio
// that shows no lek the DOM is exactly what formatCurrency produced before (spec §10).
function MoneyText({ text, className }: { text: string; className?: string }) {
  return className ? <span className={className}>{text}</span> : <>{text}</>;
}
