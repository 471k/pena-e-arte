export interface PlatformStatsResponse {
  totalStudios:        number;
  activeSubscriptions: number;
  trialStudios:        number;
  gracePeriodStudios:  number;
  pastDueStudios:      number;
  cancelledStudios:    number;
  suspendedStudios:    number;
  mrr:                 number;
  mrrGrowthPercent:    number | null;
  trialConversionRate: number;
  newStudiosThisMonth: number;
  payingStudios:       number;
  atRiskMrr:           number;
  scheduledChurnMrr:   number;
  pausedMrr:           number;
  discountsThisMonth:  number;
  refundsThisMonth:    number;
  /** W1 S4b: refunds owed by bank transfer, not yet marked paid, and the oldest one's age in days (null when none). */
  refundsOwedCount?:      number;
  refundsOwedOldestDays?: number | null;
  /**
   * B9 (8 Dec 2026), MRR in lek. Every money figure above is a EURO figure (subscriptions billed in EUR). The three
   * fields below are optional because a page loaded during a deploy can still be answered by the older API.
   */
  lek?:       LekRevenue | null;
  /** Null when no usable Bank of Albania rate is stored: then nothing is converted. */
  euroTotal?: EuroTotalRevenue | null;
  /** Subscriptions billed in a currency that is neither EUR nor ALL: in no figure. */
  uncountedCurrencySubscriptions?: number;
}

/** Revenue of subscriptions billed in lek (ALL), in lek, never converted. Same rules as the euro figures. */
export interface LekRevenue {
  mrr:               number;
  mrrGrowthPercent:  number | null;
  payingStudios:     number;
  atRiskMrr:         number;
  scheduledChurnMrr: number;
  pausedMrr:         number;
}

/** Euro MRR plus lek MRR converted at one stored rate. The rate and its date always travel with the figure. */
export interface EuroTotalRevenue {
  mrr:              number;
  /** Both months converted at this same rate. */
  mrrGrowthPercent: number | null;
  payingStudios:    number;
  /** Lek per one euro. */
  rate:             number;
  /** "yyyy-MM-dd", the date the Bank of Albania states for the rate. */
  rateDate:         string;
  rateSource:       string;
  /** True when the rate is more than 7 days old. */
  rateIsStale:      boolean;
  /** RUN8 Phase 7, the headline: lek MRR + euro MRR x rate, the euro part rounded once to two places. Absent from a
   * server older than the headline (then the euro total is the headline, as before). */
  lekTotalMrr?:              number;
  /** Both months at this same rate. */
  lekTotalMrrGrowthPercent?: number | null;
}

export type SubscriptionStatus =
  | "Trialing"
  | "Active"
  | "PastDue"
  | "Cancelled"
  | "GracePeriod"
  | "NoSubscription";

/**
 * One row of the platform admin's studio list (D08, server-paged): the seven studio fields and the five
 * subscription fields the row renders, nothing else. `subscriptionStatus` is "NoSubscription" when the studio has
 * no subscription row; suspension is `isActive`, and the page shows "Suspended" from it whatever the status says.
 */
export interface AdminStudioListItem {
  id:                         string;
  name:                       string;
  slug:                       string;
  city:                       string;
  createdAt:                  string;
  trialExpiresAt:             string;
  isActive:                   boolean;
  subscriptionStatus:         string;
  planName:                   string | null;
  subscriptionTrialExpiresAt: string | null;
  currentPeriodEnd:           string | null;
  cancelAtPeriodEnd:          boolean;
  /** Who bills the plan now, as on the Subscriptions page (see PlatformSubscriptionResponse). */
  billedBy?:                  "Pok" | "Cash" | null;
  planId?:                    string | null;
}

/** One page of the admin studio list. `page` is the page actually served (clamped, or the focused studio's). */
export interface AdminStudioListResponse {
  items:           AdminStudioListItem[];
  totalCount:      number;
  unfilteredCount: number;
  page:            number;
  pageSize:        number;
}

/** The list's server parameters. Status is the EFFECTIVE status ("Suspended" for an inactive studio). */
export interface AdminStudioListParams {
  search?:   string;
  status?:   string;
  plan?:     string;
  sort?:     "status" | "name";
  page?:     number;
  pageSize?: number;
  focus?:    string;
}

/** One studio as a platform-admin dropdown option (D08): never the wide studio row. */
export interface PlatformStudioOption {
  id:       string;
  name:     string;
  isActive: boolean;
}

export interface PlatformSubscriptionResponse {
  studioId:        string;
  studioName:      string;
  studioSlug:      string;
  subscriptionId:  string | null;
  status:          SubscriptionStatus;
  planName:        string | null;
  trialExpiresAt:  string | null;
  currentPeriodEnd: string;
  isSuspended:     boolean;
  cancelAtPeriodEnd: boolean;
  pastDueSince?:   string | null;
  dunningExcludedManually?: boolean;
  // W1 S3: who bills the plan ("Pok", "Cash"; null = nothing billed: Free, a trial, ended), the POK
  // subscription id's first 8 characters, and its state as the owner sees it (see PokSubscriptionState).
  billedBy?:              "Pok" | "Cash" | null;
  pokSubscriptionPrefix?: string | null;
  pokState?:              "pending" | "active" | "past_due" | "cancelling" | null;
  planId?:                string | null;
  // CASH-PLANS: a month paid by hand that ended with no payment recorded, and the day the studio moves to Free if none is.
  // An excluded plan has the first and not the second.
  cashUnpaidSince?:       string | null;
  cashMovesToFreeOn?:     string | null;
}

// W1 S3: the admin's POK re-sync answer.
export interface PokResyncResponse {
  outcome:               string;
  pokStatus:             string | null;
  pokSubscriptionPrefix: string;
  subscriptionStatus:    string;
}

export interface PlatformReferralCodeResponse {
  id:               string;
  studioId:         string;
  studioName:       string;
  code:             string;
  shareUrl:         string;
  isActive:         boolean;
  isSingleUse:      boolean;
  createdAt:        string;
  expiresAt:        string | null;
  redemptionCount:  number;
}

export interface IndustryReportSummary {
  period:      string;
  generatedAt: string;
  downloadUrl: string;
}

export interface MrrDataPoint {
  month:       string;
  mrr:         number;
  /** True when the month predates the revenue ledger and was reconstructed from current state. */
  isEstimated: boolean;
  /** B9: lek MRR, in lek, never converted. Optional: an older API does not send it. */
  mrrLek?:     number;
  /** MRR2: isEstimated, for the lek figure. Optional for the same reason. */
  isLekEstimated?: boolean;
}

/** One month's movements in one currency. */
export interface MrrMovementAmounts {
  new:          number;
  expansion:    number;
  reactivation: number;
  /** Negative. */
  contraction:  number;
  /** Negative. */
  churn:        number;
  /** MRR2: studios moving between euros and lek. Negative in the currency they left. Part of net. Optional: an
   * older API does not send it. */
  currencyChange?: number;
  net:          number;
}

/** The amounts beside the month are euros. */
export interface MrrMovementsDataPoint extends MrrMovementAmounts {
  month: string;
  /** MRR2: the same amounts in lek, never converted. Optional: an older API does not send it. */
  lek?:  MrrMovementAmounts;
}

export interface CashBilledSnapshot {
  studioId:   string;
  /** Empty when the studio row no longer exists — the UI falls back to a short id. */
  studioName: string;
  studioSlug: string;
  price:      number;
}

export interface BackfillBilledAmountsResponse {
  /** Cash-billed subscriptions snapshotted from their plan's Monthly price — listed for review. */
  cashBilledSnapshots: CashBilledSnapshot[];
}

export interface BackfillRevenueLedgerResponse {
  created:               number;
  skippedAlreadyInLedger: number;
  skippedNotBilling:     number;
}

export type StorageMoveStep = 1 | 2;

/** The page never sends "Reverse": undoing a move is a rollback-runbook step. */
export interface MoveFilesToPrivateStorageRequest {
  step: StorageMoveStep;
  mode: "DryRun" | "Move";
}

/** Counts only. In a dry run they say what a move would do. */
export interface StorageMoveResponse {
  step:                number;
  mode:                "DryRun" | "Move" | "Reverse";
  rows:                number;
  files:               number;
  copied:              number;
  alreadyCopied:       number;
  missing:             number;
  keptPublic:          number;
  rowsUpdated:         number;
  publicCopiesDeleted: number;
  orphans:             number;
  bytes:               number;
  stoppedBecause:      string | null;
  kinds:               { kind: string; rows: number; files: number }[];
}

export interface RevenueRetentionResponse {
  /** Fractions (0.95 = 95%) for the last COMPLETED month; null when there was no MRR at its start. */
  grossRevenueRetention: number | null;
  netRevenueRetention:   number | null;
  /** In euros, lek included at lekRate. */
  startMrr:              number;
  /** First instant (UTC, ISO 8601) of the month the rates cover. */
  periodStart:           string;
  /** MRR2: the Bank of Albania rate (lek per euro) lek was converted at and its date (yyyy-MM-dd). Null when no lek was
   * converted. All four are optional: an older API does not send them. */
  lekRate?:              number | null;
  lekRateDate?:          string | null;
  lekRateIsStale?:       boolean;
  /** There is lek and no stored rate, so there are no percentages. */
  rateMissing?:          boolean;
}

export interface RecentRefundResponse {
  amount:           number;
  /** The refund's own currency (D07): never assumed. */
  currency:         string;
  status:           "Pending" | "Succeeded" | "Failed";
  createdAt:        string;
  /** When the row last changed: for a Failed refund, when it failed. */
  updatedAt:        string | null;
  failureReason:    string | null;
}

/** D07: a failed yearly-cancellation refund on the platform-wide list. */
export interface FailedSubscriptionRefundResponse {
  id:               string;
  studioId:         string;
  studioName:       string;
  amount:           number;
  currency:         string;
  rule:             "YearlyFormula" | "AdminFull" | "AdminNone";
  createdAt:        string;
  failedAt:         string;
  failureReason:    string | null;
}

/** W1 S4b: the admin Refunds list. "ToPay" = owed by bank transfer, oldest first; "Paid" = marked paid in 90 days. */
export type RefundTab = "ToPay" | "Paid";

export interface SubscriptionRefundListItem {
  id:                string;
  studioId:          string;
  studioName:        string;
  amount:            number;
  currency:          string;
  /** W1 S4c: "UpgradeUnusedDays" = the unused part of a POK plan the studio upgraded from. */
  rule:              "YearlyFormula" | "AdminFull" | "AdminNone" | "UpgradeUnusedDays" | "FirstMonth";
  method:            "Stripe" | "BankTransfer";
  status:            "Pending" | "Succeeded" | "Failed";
  createdAt:         string;
  /** Terms 8(f): paid within 14 days of the cancellation. */
  dueBy:             string;
  paidAt:            string | null;
  transferReference: string | null;
}

export interface SubscriptionRefundsResponse {
  items:      SubscriptionRefundListItem[];
  totalCount: number;
}

/** #596 (d): the state of a studio in the launch-offer step-up (enum names from the server). */
export type LaunchOfferStepUpState = "Pending" | "Notified" | "Scheduled" | "Moved" | "FellBack" | "Skipped";

/** #596 (d): one studio on the admin step-up list. Dates are UTC ISO; null until set. */
export interface LaunchOfferStepUpListItem {
  id:             string;
  studioId:       string;
  studioName:     string;
  planName:       string;
  interval:       string;
  state:          LaunchOfferStepUpState;
  noticeSentAt:   string | null;
  earliestMove:   string | null;
  dueAt:          string | null;
  standardAmount: number;
  currency:       string;
  outcome:        string | null;
}

export interface LaunchOfferStepUpsResponse {
  items:      LaunchOfferStepUpListItem[];
  totalCount: number;
  page:       number;
  pageSize:   number;
}

/** Where the notice before a legal text changes stands (PRIVACY-NOTICE); the server works it out. */
export type PolicyNoticeState = "Off" | "TooLate" | "Sending" | "AllSent" | "Incomplete";

/** Counts only, no person. The two dates without a time ("2027-01-05") are days in Tirana. */
export interface PolicyNoticeProgress {
  key:                   string;
  effectiveDate:         string | null;
  emailDeadlineUtc:      string | null;
  emailsEnabled:         boolean;
  openAccounts:          number;
  sent:                  number;
  waiting:               number;
  failed:                number;
  /** Open accounts whose three tries are used up: only "Send again" reaches them. */
  givenUp:               number;
  notNeeded:             number;
  dismissed:             number;
  firstSentAt:           string | null;
  lastSentAt:            string | null;
  maxEmailsPerDay:       number;
  earliestEffectiveDate: string;
  state:                 PolicyNoticeState;
}

export interface PolicyNoticeSentAgain {
  accounts: number;
}

export interface LaunchOfferStepUpsQueryParams {
  state?:   LaunchOfferStepUpState;
  page:     number;
  pageSize: number;
}

export interface FailedSubscriptionRefundsResponse {
  items:      FailedSubscriptionRefundResponse[];
  /** All failed refunds; items holds at most the newest 50. */
  totalCount: number;
}

/**
 * D03: what an admin cancellation will do. Admin cancellation is immediate. refundApplies is true only for a card
 * plan billed through POK with a charge to refund against; otherwise every rule refunds nothing.
 */
export interface AdminCancellationQuoteResponse {
  status:              string;
  planName:            string | null;
  billingInterval:     "Monthly" | "Yearly";
  refundApplies:       boolean;
  currency:            string | null;
  formulaRefund:       number;
  fullRefund:          number;
  monthsUsed:          number | null;
  amountPaid:          number | null;
  invoiceId:           string | null;
  /** W1 S4a: who bills the plan. "Pok": cancelled now on POK, which refunds nothing automatically. */
  provider:            "Pok" | "None";
}

export type CancelRefundChoice = "formula" | "AdminFull" | "AdminNone";

export interface CancelSubscriptionArgs {
  studioId:  string;
  override?: "AdminFull" | "AdminNone";
  reason?:   string;
  /** The consequence the admin reviewed; the server refuses (409) when it no longer holds. */
  confirmed: { status: string; invoiceId: string | null; refundAmount: number };
}

export interface AdminStudioSummaryResponse {
  ownerEmail:       string;
  ownerDisplayName: string;
  artistCount:      number;
  clientCount:      number;
  appointmentCount: number;
  recentRefunds:    RecentRefundResponse[];
  /** Null when the studio has no owner account. */
  ownerTwoStep?:    OwnerTwoStepResponse | null;
}

/** AUTH-SECOND-STEP: `canTurnOff` is false while it is off, and for an owner who is a platform admin too. */
export interface OwnerTwoStepResponse {
  on:         boolean;
  since:      string | null;
  canTurnOff: boolean;
}

export interface StudioPlanUsageRow {
  studioId:                string;
  studioName:               string;
  planName:                 string;
  artistCount:              number;
  maxArtists:               number | null;
  appointmentsThisMonth:    number;
  maxAppointmentsPerMonth:  number | null;
  /** W3: successful SMS this UTC month, against the plan's SMS allowance (null = unlimited). */
  smsThisMonth:             number;
  maxSmsPerMonth:           number | null;
  storageGbUsed:            number;
  maxStorageGb:             number | null;
}

export interface PlanUsageReportResponse {
  studios: StudioPlanUsageRow[];
}

export interface HelpQueryFrequency {
  query:      string;
  count:      number;
  rolesAsked: string[];
}

export type SupportFiguresPeriod = 7 | 30 | 90;

/** GET platform/support-figures (SUPPORT-ASSISTANT 17.2). */
export interface SupportFigures {
  days:             number;
  chatsByDay:       { date: string; chats: number }[];
  chats:            number;
  /** Chats that led to a request to a person. */
  chatsWithRequest: number;
  answered:         number;
  noAnswer:         number;
  helpful:          number;
  notHelpful:       number;
  requests:         number;
  modelCalls:       number;
  failedCalls:      number;
  costThisMonthUsd: number;
  costAlertUsd:     number;
  costCeilingUsd:   number;
  state:            "On" | "Paused" | "Off";
  unanswered:       { text: string; count: number }[];
}

export interface HelpSearchInsightsResponse {
  totalSearches:     number;
  days:              number;
  topQueries:        HelpQueryFrequency[];
  zeroResultQueries: HelpQueryFrequency[];
}

export interface AuditLogEntryResponse {
  id:          string;
  actorUserId: string;
  actorRole:   string;
  action:      string;
  targetType:  string;
  targetId:    string;
  studioId:    string | null;
  metadata:    string;
  createdAt:   string;
  /** Resolved by the admin read; null for a platform-wide entry. */
  studioName?: string | null;
  /** The actor's account name now (never a stored copy), for staff roles only; null when there's none on file. */
  actorName?: string | null;
  /** True when the actor's account no longer exists. */
  actorAccountDeleted?: boolean;
}

export interface AuditLogVocabularyResponse {
  actions:     string[];
  targetTypes: string[];
}

export interface AuditLogPageResponse {
  items:      AuditLogEntryResponse[];
  totalCount: number;
  page:       number;
  pageSize:   number;
}

export interface AuditLogQueryParams {
  action?:     string;
  targetType?: string;
  from?:       string;
  to?:         string;
  page?:       number;
  pageSize?:   number;
  studioId?:    string;
  actorUserId?: string;
}

export interface LiveVisitorResponse {
  visitorId:   string;
  role:        string | null;
  studioId:    string | null;
  studioName:  string | null;
  countryCode: string | null;
  city:        string | null;
  latitude:    number | null;
  longitude:   number | null;
  deviceType:  string | null;
  browser:     string | null;
  path:        string;
  connectedAt: string;
}

export interface LiveTrafficSnapshotResponse {
  totalActive: number;
  guestCount:  number;
  roleCounts:  Record<string, number>;
  visitors:    LiveVisitorResponse[];
}

export interface TrafficHistoryDataPoint {
  date:         string;
  guestCount:   number;
  clientCount:  number;
  artistCount:  number;
  ownerCount:   number;
  adminCount:  number;
}

export interface TrafficHistoryResponse {
  days:       number;
  dataPoints: TrafficHistoryDataPoint[];
}

export interface TrafficCountryCount {
  countryCode: string | null;
  country:     string | null;
  count:       number;
}

export interface TrafficNamedCount {
  name:  string;
  count: number;
}

export interface TrafficBreakdownResponse {
  days:             number;
  topCountries:     TrafficCountryCount[];
  deviceBreakdown:  TrafficNamedCount[];
  browserBreakdown: TrafficNamedCount[];
  topPages:         TrafficNamedCount[];
  topNetworks:      TrafficNamedCount[];
}

export interface ImpersonationTokenResponse {
  sessionId:   string;
  accessToken: string;
  expiresAt:   string;
  studioId:    string;
  studioName:  string;
}

export interface ImpersonationSessionResponse {
  id:          string;
  actorUserId: string;
  studioId:    string;
  reasonCode:  string;
  createdAt:   string;
  expiresAt:   string;
  endedAt:     string | null;
}

export interface ImpersonationSessionPageResponse {
  items:      ImpersonationSessionResponse[];
  totalCount: number;
  page:       number;
  pageSize:   number;
}

// ── PB5: admin Health page (GET /api/v1/platform/health) ─────────────────────
// Counts, times and fixed words only: the server never sends names, emails, studio names, job arguments or messages.

export type HealthState = "ok" | "warn" | "fail";

export type HealthSectionKey = "core" | "jobs" | "subscriptions" | "deposits" | "webhooks" | "messages";

/** One line of a tile: a count, a UTC time or a short fixed word; the other two are null. */
export interface HealthFigure {
  label: string;
  count: number | null;
  atUtc: string | null;
  text:  string | null;
}

export interface HealthSection {
  key:     HealthSectionKey;
  title:   string;
  state:   HealthState;
  reason:  string;
  figures: HealthFigure[];
}

export interface HealthJobFailure {
  jobType:       string;
  failedAtUtc:   string | null;
  exceptionType: string;
}

export interface HealthRecurringJob {
  id:           string;
  lastRunState: string | null;
  lastRunAtUtc: string | null;
  nextRunAtUtc: string | null;
  state:        "ok" | "warn";
  reason:       string | null;
}

export interface PlatformHealthResponse {
  generatedAtUtc:    string;
  sections:          HealthSection[];
  recentJobFailures: HealthJobFailure[];
  recurringJobs:     HealthRecurringJob[];
}

// ── RUN17 (D3-D6): fiscal invoices to issue on SelfCare ────────────────────────

export type InvoiceItemKind = "Charge" | "Refund" | "ManualActivation";

/** RUN18 add-on: how a studio paid for a manual activation. Cash is invoiced at once, a bank transfer within 72 hours. */
export type ManualPaymentMethod = "Cash" | "BankTransfer";
export type InvoiceItemStatus = "Due" | "Overdue" | "Issued" | "NotNeeded";
/** "Open" = due and overdue. */
export type InvoiceStatusFilter = InvoiceItemStatus | "Open";

/** The buyer the invoice names: for an issued item as recorded with its NIVF, otherwise the studio's current details.
 * `personalNumber` is the full number, only on a due or overdue item (this admin list only). */
export interface InvoiceBuyer {
  isComplete:               boolean;
  fromIssuedRecord:         boolean;
  name:                     string | null;
  address:                  string | null;
  idKind:                   "Nipt" | "PersonalNumber" | "None";
  nipt:                     string | null;
  personalNumber:           string | null;
  personalNumberLast3:      string | null;
  personalNumberUnreadable: boolean;
}

export interface InvoiceToIssue {
  kind:             InvoiceItemKind;
  sourceId:         string;
  studioId:         string;
  studioName:       string;
  isTestStudio:     boolean;
  receivedAt:       string;
  dueBy:            string;
  status:           InvoiceItemStatus;
  buyer:            InvoiceBuyer;
  planName:         string | null;
  interval:         string | null;
  periodStart:      string | null;
  periodEnd:        string | null;
  amount:           number;
  currency:         string;
  /** The amount in lek; for a euro item converted at `rate` (Bank of Albania, `rateDate`). Null when no rate is stored. */
  amountLek:        number | null;
  rate:             number | null;
  rateDate:         string | null;
  correctsSourceId: string | null;
  correctsNivf:     string | null;
  nivf:             string | null;
  issuedOn:         string | null;
  recordedAt:       string | null;
  notNeededReason:  string | null;
  /** On a manual activation: how the studio paid. Null when not recorded (older activations) and on every other kind. */
  paymentMethod:    ManualPaymentMethod | null;
}

export interface InvoiceCounts {
  due:       number;
  overdue:   number;
  issued:    number;
  notNeeded: number;
}

export interface InvoicesToIssueResponse {
  items:  InvoiceToIssue[];
  counts: InvoiceCounts;
}

export interface InvoicesToIssueCount {
  open:    number;
  overdue: number;
}

export interface InvoicesToIssueParams {
  status?: InvoiceStatusFilter;
  /** "yyyy-MM", a Tirana month of receipt. */
  month?:  string;
}

export interface RecordFiscalInvoiceArgs {
  kind:     InvoiceItemKind;
  sourceId: string;
  nivf:     string;
  /** "yyyy-MM-dd", the issue date on SelfCare. */
  issuedOn: string;
}

export interface SetFiscalInvoiceNeededArgs {
  kind:     InvoiceItemKind;
  sourceId: string;
  needed:   boolean;
  reason?:  string;
}
