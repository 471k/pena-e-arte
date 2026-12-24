import { useNavigate } from "react-router-dom";
import { AlertTriangle, CreditCard } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import type { UnpaidCashMonth } from "../unpaidCashPlan";

interface UnpaidCashNoticeProps {
  month:     UnpaidCashMonth;
  planName:  string | null;
  /** False where a plan can't be bought by card (Billing:Provider = None). */
  canPayByCard: boolean;
}

/** Billing's first notice while a cash or bank transfer month is unpaid (CASH-PLANS): what happens, when, and what to do. */
export function UnpaidCashNotice({ month, planName, canPayByCard }: UnpaidCashNoticeProps) {
  const navigate = useNavigate();
  return (
    <div
      role="status"
      data-testid="cash-plan-unpaid"
      className="space-y-3 rounded-lg border border-warning-text/30 bg-warning-text/10 px-4 py-3 text-sm text-warning-text"
    >
      <p className="flex items-start gap-2">
        <AlertTriangle aria-hidden="true" className="mt-0.5 h-4 w-4 shrink-0" />
        <span className="min-w-0">
          <span className="font-medium">Your paid month ended on {month.endedOn}.</span>{" "}
          Pay the next month by {month.payBy} to keep {planName ?? "your plan"}. After that your studio moves to the Free
          plan. Nothing is deleted.
        </span>
      </p>
      <div className="flex flex-wrap gap-2">
        {canPayByCard && (
          <Button wrapLabel className="min-h-11 gap-1.5" onClick={() => navigate("/billing/subscribe")}>
            <CreditCard aria-hidden="true" className="h-4 w-4 shrink-0" />
            Switch to card billing
          </Button>
        )}
        <Button
          asChild wrapLabel variant="outline"
          className="min-h-11 border-current bg-transparent text-inherit hover:bg-current/10"
        >
          <a href={`mailto:${import.meta.env.VITE_CONTACT_EMAIL ?? "support@tattooos.co"}`}>Contact us</a>
        </Button>
      </div>
    </div>
  );
}
