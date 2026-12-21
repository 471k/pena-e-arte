import type { SessionSplitResponse } from "@/features/payments";

export interface MonthlyRevenuePoint {
  month:   string;
  revenue: number;
}

export interface ArtistRevenuePoint {
  artistId:   string;
  artistName: string;
  revenue:    number;
}

export interface RevenueSummaryResponse {
  monthlyTrend:               MonthlyRevenuePoint[];
  perArtist:                  ArtistRevenuePoint[];
  currency:                   string;
  excludedOtherCurrencyCount: number;
  /** OWNER-DASHBOARD: what the studio kept in the period, every payment (artist or not), studio currency only.
   *  Optional: a server from before the change doesn't send it. */
  periodTotal?:               number;
  /** How many of those payments kept money. */
  periodPaymentCount?:        number;
}

export interface EarningsPaymentLine {
  paymentId:        string;
  appointmentId:    string;
  /** When the session is or was; not when it was paid. */
  appointmentDate:  string | null;
  /** When the payment came in (UTC ISO). The "last 30 days" list filters on this. */
  paidAt:           string;
  clientName:       string;
  /** What the studio kept: amount minus refunds. 0 when fully refunded, so never label it "paid" alone. */
  clientPaidAmount: number;
  /** The artist's share; null when shareIsKnown is false. */
  artistAmount:     number | null;
  shareIsKnown:     boolean;
  splits:           SessionSplitResponse[];
  /** The payment's status, e.g. "Paid" or "Refunded" (E05b-1). */
  status:           string;
  /** What the client paid, before any refund. */
  amount:           number;
  refundedAmount:   number | null;
}

/** One month of the artist's trend (A07a). A month with payments and an unknown share is null, never 0. */
export interface EarningsMonthPoint {
  month:        string;
  artistAmount: number | null;
  clientPaid:   number;
  shareIsKnown: boolean;
}

/** GET /reports/my-earnings (A07a): the artist's share under their arrangement, with what clients paid. */
export interface ArtistEarningsResponse {
  monthlyTrend:               EarningsMonthPoint[];
  /** The artist's share for the period; null when the share is unknown. */
  periodTotal:                number | null;
  clientPaidTotal:            number;
  payments:                   EarningsPaymentLine[];
  currency:                   string;
  excludedOtherCurrencyCount: number;
  shareIsKnown:               boolean;
  arrangement:                string;
  commissionRate:             number | null;
  flatFeePerSession:          number | null;
}

/** W6: one stored monthly summary (GET reports/monthly-summaries). `month` is "yyyy-MM" in the studio's time zone. */
export interface OwnerMonthlySummary {
  month: string;
  depositsKeptCount: number;
  depositsKeptAmount: number;
  currency: string;
  depositsOtherCurrencyCount: number;
  afterHoursBookingsCount: number;
  remindersSentSms: number;
  remindersSentEmail: number;
  generatedAt: string;
}
