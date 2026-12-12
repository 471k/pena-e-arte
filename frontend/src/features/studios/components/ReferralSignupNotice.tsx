import { useGetPublicPlansQuery } from "@/features/public/publicApi";
import { latestOfferEnd, liveOfferSummary } from "@/features/public/components/pricing/pricingPlans";
import { useMinuteClock } from "@/features/public/components/pricing/useMinuteClock";
import { offerLastDayShort } from "@/features/billing/utils/launchOffer";

/** A referral trial's length (TrialPolicy.ReferralBonusDays + the standard 14). */
const REFERRAL_TRIAL_DAYS = 44;
const DAY_MS = 86_400_000;

/**
 * RUN8 REF2: shown on the sign-up page when the link carried a referral code (`?ref=`). Nothing checks the code before
 * registering (no new anonymous endpoint), so the first line says "if it's valid"; the server refuses an invalid or
 * expired code at registration, and the page states the real trial length afterwards.
 *
 * While the launch offer runs (the server's LaunchOffer:EndsAtUtc, read from the existing anonymous public plans list)
 * and ends before a referral trial would, a second line says to choose a plan by the offer's last day. It disappears by
 * itself once the offer ends: the minute clock ticks until the latest end.
 */
export function ReferralSignupNotice() {
  const { data: plans } = useGetPublicPlansQuery();
  const now = useMinuteClock(plans ? latestOfferEnd(plans) : null);
  const offer = plans ? liveOfferSummary(plans, now) : null;
  const offerEndsBeforeTrial = offer !== null && Date.parse(offer.endsAtUtc) < now + REFERRAL_TRIAL_DAYS * DAY_MS;

  return (
    <div role="note" data-testid="referral-signup-notice" className="mb-4 space-y-1 rounded-md border bg-muted/40 p-3 text-sm">
      <p>Referral code added. If it&apos;s valid, your trial is 44 days instead of 14.</p>
      {offer !== null && offerEndsBeforeTrial && (
        <p data-testid="referral-signup-offer-line">
          The launch offer ends on {offerLastDayShort(offer.endsAtUtc)}, before your trial does. To get the launch
          price, choose a plan by then. Choosing a plan ends your trial.
        </p>
      )}
    </div>
  );
}
