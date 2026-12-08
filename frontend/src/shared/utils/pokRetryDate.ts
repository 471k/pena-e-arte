/**
 * W1 S4 (S4-8): POK's next try at a past-due card, as a date in the STUDIO's time zone ("12 Dec 2026"). The same date
 * the reminder email prints (PokBillingEmails.FormatDateIn), so the banner, Billing and the email agree. A deliberate
 * exception to the S01 audit's "billing dates are reader-zone" row: this one is told to the owner by email too.
 * Falls back to the reader's zone when the studio's isn't known.
 */
export function formatPokRetryDate(iso: string, studioTimeZone: string | null | undefined): string {
  const options: Intl.DateTimeFormatOptions = { day: "numeric", month: "short", year: "numeric" };
  return new Date(iso).toLocaleDateString("en-GB", studioTimeZone ? { ...options, timeZone: studioTimeZone } : options);
}
