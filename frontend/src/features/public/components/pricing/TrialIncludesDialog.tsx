import type { ReactElement } from "react";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "@/shared/components/ui/dialog";
import { TRIAL_INCLUDES_INTRO, TRIAL_INCLUDES_POINTS, TRIAL_INCLUDES_TITLE } from "../../pricingCopy";

interface TrialIncludesDialogProps {
  /** The element that opens it (a button). Radix returns focus to it on close. */
  trigger: ReactElement;
}

// "What's in the trial": what the trial unlocks (the reference page's "all top models" pop-up, translated).
export function TrialIncludesDialog({ trigger }: TrialIncludesDialogProps) {
  return (
    <Dialog>
      <DialogTrigger asChild>{trigger}</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{TRIAL_INCLUDES_TITLE}</DialogTitle>
          <DialogDescription>{TRIAL_INCLUDES_INTRO}</DialogDescription>
        </DialogHeader>
        <ul className="list-disc space-y-2 pl-5 text-sm">
          {TRIAL_INCLUDES_POINTS.map((point) => (
            <li key={point}>{point}</li>
          ))}
        </ul>
      </DialogContent>
    </Dialog>
  );
}
