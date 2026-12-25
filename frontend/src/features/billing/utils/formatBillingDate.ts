/** A billing date as the owner reads it on Billing and Subscribe, e.g. "11 Jan 2027". */
export function formatBillingDate(iso: string): string {
  return new Date(iso).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
}
