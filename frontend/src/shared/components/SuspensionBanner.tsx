import { AlertTriangle, ShieldX } from "lucide-react";
import { Link } from "react-router-dom";
import { useAppSelector } from "@/app/hooks";
import type { StudioResponse } from "@/features/studios/studiosApi";
import { openAssistant } from "@/features/support/assistantWindow";
import { formatPokRetryDate } from "@/shared/utils/pokRetryDate";

type SuspensionBannerProps = {
  studio?: StudioResponse;
  role?:   "owner" | "artist" | "client";
};

// Defined outside the component so the impure Date.now() read happens in a plain helper, not
// directly in render — matches SubscriptionOversightPage.tsx's daysPastDue helper.
function daysPastDueFrom(pastDueSince: string): number {
  return Math.max(1, Math.floor((Date.now() - new Date(pastDueSince).getTime()) / (1000 * 60 * 60 * 24)));
}

/** Support answers a suspended studio too (TenantMiddleware lets it through), so its form opens right here. */
function ContactSupport() {
  return (
    <button type="button" className="font-medium underline underline-offset-4" onClick={() => openAssistant({ view: "new-request" })}>
      Contact support
    </button>
  );
}

export function SuspensionBanner({ studio, role = "owner" }: SuspensionBannerProps) {
  const studioSuspended = useAppSelector((s) => s.ui.studioSuspended);
  // While an admin looks at a studio there is no help window to open, and nothing of the studio's to subscribe to.
  const impersonating: boolean = useAppSelector((s) => Boolean(s.auth.impersonation));

  const isSuspended = studio?.isActive === false || studioSuspended;

  // W1 S3: a card payment through POK failed and POK is retrying. The studio keeps full access (the API passes it),
  // so this is a warning for the owner, not a suspension. Artists and clients see nothing: nothing changed for them.
  if (!isSuspended && role === "owner" && studio?.subscriptionStatus === "PastDue" && studio.pastDueKeepsAccess === true) {
    return (
      <div
        role="status"
        aria-live="polite"
        data-testid="pok-past-due-banner"
        className="flex items-center gap-3 px-4 py-2.5 bg-amber-500/10 border-b border-amber-500/30 text-warning-text dark:text-amber-400 text-sm"
      >
        <AlertTriangle className="h-4 w-4 shrink-0" aria-hidden="true" />
        <span className="flex-1">
          Your last card payment didn't go through.{" "}
          {studio.pokNextRetryAt
            ? `POK tries your card again on ${formatPokRetryDate(studio.pokNextRetryAt, studio.timezone)}, and your studio keeps working meanwhile.`
            : "POK will try again, and your studio keeps working meanwhile."}{" "}
          <Link to="/billing" className="font-medium underline underline-offset-4">
            Update your card or retry the payment
          </Link>
          .
        </span>
      </div>
    );
  }

  if (!isSuspended) return null;

  // Only the owner branch gets PastDue-specific copy — artist/client messages stay generic
  // regardless of the underlying subscription status, since neither role can act on billing.
  const isPastDue = role === "owner" && studio?.subscriptionStatus === "PastDue" && !!studio?.pastDueSince;
  const daysPastDue = isPastDue ? daysPastDueFrom(studio!.pastDueSince!) : 0;

  const message =
    role === "artist"
      ? "Your studio's account has been suspended by the platform. Contact your studio owner to resolve this."
      : role === "client"
      ? "This studio's account has been suspended. Your bookings and records are safe, but access is temporarily unavailable. Contact the studio for assistance."
      : isPastDue
      ? `Your subscription payment is ${daysPastDue} day${daysPastDue === 1 ? "" : "s"} overdue. Update your billing details to avoid service interruption.`
      : "Your studio has been suspended by the platform administrator. Contact support or reactivate your subscription to resolve this.";

  return (
    <div
      role="alert"
      aria-live="polite"
      className="flex items-center gap-3 px-4 py-2.5 bg-red-500/10 border-b border-red-500/30 text-red-700 dark:text-red-400 text-sm"
    >
      <ShieldX className="h-4 w-4 shrink-0" aria-hidden="true" />
      <span className="flex-1">
        {message}
        {role === "artist" && !impersonating && <>{" "}<ContactSupport />.</>}
        {role === "owner" && !impersonating && (
          <>
            {" "}
            <ContactSupport />{" "}
            or{" "}
            <Link to="/subscribe" className="font-medium underline underline-offset-4">
              reactivate your subscription
            </Link>
            .
          </>
        )}
      </span>
    </div>
  );
}
