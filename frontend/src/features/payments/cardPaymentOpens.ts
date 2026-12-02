import { formatStudioTime, type StudioZone } from "@/shared/utils/formatInStudioTimezone";

/**
 * The 50-day card-deposit rule (2 Dec 2026): card payment for a deposit opens 50 days before the appointment, because
 * POK refuses refunds after 55 days. Worded once for the deposit area and the payment method selector.
 */
const OPENS_ON: Intl.DateTimeFormatOptions = { weekday: "short", day: "numeric", month: "long", year: "numeric" };

/** "Card payment for this booking opens on …", in the studio's calendar. */
export function cardPaymentOpensText(opensAtIso: string, zone: StudioZone): string {
  return `Card payment for this booking opens on ${formatStudioTime(opensAtIso, OPENS_ON, zone)}. Until then, you can pay the deposit in cash at the studio.`;
}
