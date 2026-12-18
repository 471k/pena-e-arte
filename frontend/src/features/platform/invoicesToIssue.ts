import { APP_LOCALE, formatCurrency } from "@/shared/utils/formatCurrency";
import type { InvoiceItemStatus, InvoiceStatusFilter, InvoiceToIssue, ManualPaymentMethod } from "./platform.types";

// RUN17 (D3-D6): what the "Invoices to issue" page shows and copies. Times are Tirana's: the 72-hour deadline and the
// invoice dates are Albanian.

export const TIRANE = "Europe/Tirane";
export const INVOICES_EMPTY = "Nothing to invoice.";
export const NIVF_MESSAGE = "Enter the NIVF from SelfCare: 8 to 64 letters, digits or hyphens.";
const NIVF_SHAPE = /^[A-Za-z0-9-]{8,64}$/;

export const STATUS_FILTERS: { value: InvoiceStatusFilter; label: string }[] = [
  { value: "Open",      label: "To issue (due and overdue)" },
  { value: "Overdue",   label: "Overdue" },
  { value: "Due",       label: "Due" },
  { value: "Issued",    label: "Issued" },
  { value: "NotNeeded", label: "Not needed" },
];

const STATUS_LABELS: Record<InvoiceItemStatus, string> = {
  Due: "Due",
  Overdue: "Overdue",
  Issued: "Issued",
  NotNeeded: "Not needed",
};

const MANUAL_LABELS: Record<ManualPaymentMethod, string> = {
  Cash: "Cash activation",
  BankTransfer: "Bank-transfer activation",
};

const INVOICES_TO_ISSUE = "/platform/invoices";

/** The receipt's next step for a paid activation (RUN18 add-on, D2). */
export function activationNextStep(method: ManualPaymentMethod | null | undefined) {
  if (method === "Cash") {
    return {
      text: "Cash invoice: issue it on SelfCare now, at the moment of payment, and hand it to the studio.",
      to: INVOICES_TO_ISSUE, linkLabel: "Open Invoices to issue",
    };
  }
  if (method === "BankTransfer") {
    return { text: "Bank transfer: issue the e-invoice on SelfCare within 72 hours of receipt.", to: INVOICES_TO_ISSUE, linkLabel: "Open Invoices to issue" };
  }
  return null;
}

/** Cash between businesses is limited to ALL 100,000 per payment (RUN18 add-on, D3): above it, a warning, not a block. */
export const CASH_CAP_LEK = 100_000;

export function statusLabel(status: InvoiceItemStatus): string {
  return STATUS_LABELS[status];
}

/** The row's kind. A manual activation says how the studio paid; one from before that was recorded says so. */
export function kindLabel(row: Pick<InvoiceToIssue, "kind" | "paymentMethod">): string {
  if (row.kind === "Charge") return "Card payment";
  if (row.kind === "Refund") return "Corrective invoice (refund)";
  return row.paymentMethod ? MANUAL_LABELS[row.paymentMethod] : "Manual activation: cash or transfer (not recorded)";
}

/** When a manual activation's invoice is due (RUN18 add-on, D2): cash at once, a bank transfer within 72 hours. */
export function timingLine(row: Pick<InvoiceToIssue, "kind" | "paymentMethod">): string | null {
  if (row.kind !== "ManualActivation") return null;
  if (row.paymentMethod === "Cash") return "Cash invoice: issue now, at the moment of payment";
  if (row.paymentMethod === "BankTransfer") return "Paid by bank transfer: issue within 72 hours of receipt";
  return "Cash or transfer (not recorded): issue within 72 hours";
}

/** True when a cash amount, in lek, is above the cash cap. Lek amounts that can't be worked out (no rate) are never
 *  flagged: the warning is advice, and a guess would be worse than none. */
export function exceedsCashCap(amountLek: number | null): boolean {
  return amountLek !== null && Number.isFinite(amountLek) && amountLek > CASH_CAP_LEK;
}

export function isStatusFilter(value: string | null): value is InvoiceStatusFilter {
  return STATUS_FILTERS.some((s) => s.value === value);
}

export function isMonth(value: string | null): value is string {
  return value !== null && /^\d{4}-(0[1-9]|1[0-2])$/.test(value);
}

export function isNivf(value: string): boolean {
  return NIVF_SHAPE.test(value.trim());
}

/** "17 Dec 2026, 10:00" in Tirana. */
export function formatTiraneTime(iso: string): string {
  return new Date(iso).toLocaleString("en-GB", {
    day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", hour12: false, timeZone: TIRANE,
  });
}

/** "17 Dec 2026" in Tirana; a plain "yyyy-MM-dd" date is shown as that day. */
export function formatTiraneDay(isoOrDate: string): string {
  const date = /^\d{4}-\d{2}-\d{2}$/.test(isoOrDate) ? new Date(`${isoOrDate}T12:00:00Z`) : new Date(isoOrDate);
  return date.toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: TIRANE });
}

/** Today in Tirana as "yyyy-MM-dd": the default issue date and the latest one allowed. */
export function tiraneToday(now: Date = new Date()): string {
  return now.toLocaleDateString("en-CA", { timeZone: TIRANE });
}

/** The amount the invoice is in (lek), then the euro amount and the rate for a euro item. */
/** Lek with both decimals, always: the app's money format shows ALL whole (CLDR), but the invoice
 *  amount pasted into SelfCare must be the exact converted amount, e.g. "ALL 1,962.40". */
export function formatLek(amount: number): string {
  return `ALL ${new Intl.NumberFormat(APP_LOCALE, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount)}`;
}

export function amountLines(row: InvoiceToIssue): { lek: string; euro: string | null } {
  const lek = row.amountLek === null ? "Lek amount unknown: no Bank of Albania rate stored" : formatLek(row.amountLek);
  const euro = row.currency === "EUR"
    ? `${formatCurrency(row.amount, "EUR")}${row.rate !== null && row.rateDate !== null
      ? ` at ${row.rate} lek per euro (Bank of Albania, ${formatTiraneDay(row.rateDate)})`
      : ""}`
    : null;
  return { lek, euro };
}

/** What the invoice is for. */
export function itemLine(row: InvoiceToIssue): string {
  const plan = row.planName ? `${row.planName}${row.interval ? ` (${row.interval.toLowerCase()})` : ""}` : "plan unknown";
  const period = row.periodStart && row.periodEnd
    ? `, ${formatTiraneDay(row.periodStart)} to ${formatTiraneDay(row.periodEnd)}`
    : "";
  const base = `TattooOS subscription, ${plan}${period}`;
  if (row.kind === "ManualActivation") {
    if (row.paymentMethod === "Cash") return `${base}, paid in cash`;
    if (row.paymentMethod === "BankTransfer") return `${base}, paid by bank transfer`;
    return `${base}, paid in cash or by bank transfer (not recorded)`;
  }
  if (row.kind === "Refund") {
    return `Refund on the ${base}: corrects ${row.correctsNivf ? `the invoice with NIVF ${row.correctsNivf}` : "an invoice not recorded here yet"}`;
  }
  return base;
}

/** The buyer's id as shown: NIPT, the full personal number on a due row, otherwise its last three characters. */
export function buyerIdText(row: InvoiceToIssue): string {
  const b = row.buyer;
  if (b.idKind === "Nipt" && b.nipt) return `NIPT ${b.nipt}`;
  if (b.idKind === "PersonalNumber") {
    if (b.personalNumber) return `Personal number ${b.personalNumber}`;
    if (b.personalNumberUnreadable) return "Personal number stored but unreadable: ask the owner to enter it again";
    if (b.personalNumberLast3) return `Personal number ending ${b.personalNumberLast3}`;
  }
  return "No NIPT or personal number yet";
}

/** The text "Copy for SelfCare" puts on the clipboard: what SelfCare's invoice form asks for, one line each. */
export function selfCareText(row: InvoiceToIssue): string {
  const { lek, euro } = amountLines(row);
  return [
    `Buyer: ${row.buyer.name ?? "(no business details yet)"}`,
    buyerIdText(row),
    `Address: ${row.buyer.address ?? "(none)"}`,
    `Item: ${itemLine(row)}`,
    `Amount: ${lek}${euro ? ` (${euro})` : ""}`,
    `${row.kind === "Refund" ? "Refund paid" : "Payment received"}: ${formatTiraneTime(row.receivedAt)} (Tirana)`,
  ].join("\n");
}
