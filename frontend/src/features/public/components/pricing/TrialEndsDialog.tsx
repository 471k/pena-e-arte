import type { ReactElement } from "react";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "@/shared/components/ui/dialog";
import { TRIAL_ENDS_TITLE, trialEndsIntro, trialEndsPoints } from "../../pricingCopy";

interface TrialEndsDialogProps {
  /** The trial length, from the catalogue (trialDaysFrom). */
  days: number;
  /** The element that opens it (a button). Radix returns focus to it on close. */
  trigger: ReactElement;
  /** True when a lapsed trial moves to Free (billing on POK, trialEndsOnFreeFrom); false shows the Stripe-mode point. */
  endsOnFree: boolean;
}

// "What happens after the trial": what the active billing provider does when it ends (POK: you move to Free, nothing
// is charged; Stripe: read-only for the grace period, then choose a plan), and that your data stays (D11 / D12). It
// never mentions a card or a charge. Opened from the trial card and from the small print, each with its own trigger, so
// focus goes back to whichever opened it.
export function TrialEndsDialog({ days, trigger, endsOnFree }: TrialEndsDialogProps) {
  return (
    <Dialog>
      <DialogTrigger asChild>{trigger}</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{TRIAL_ENDS_TITLE}</DialogTitle>
          <DialogDescription>{trialEndsIntro(days)}</DialogDescription>
        </DialogHeader>
        <ul className="list-disc space-y-2 pl-5 text-sm">
          {trialEndsPoints(endsOnFree).map((point) => (
            <li key={point}>{point}</li>
          ))}
        </ul>
      </DialogContent>
    </Dialog>
  );
}
