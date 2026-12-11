const DAY_MS = 86_400_000;

/** RUN8 REF2: the trial length a registration response gives, in whole days from `nowMs` (for the message after
 * registering with a referral code). */
export function trialLengthDays(trialExpiresAtUtc: string, nowMs: number): number {
  return Math.round((Date.parse(trialExpiresAtUtc) - nowMs) / DAY_MS);
}
