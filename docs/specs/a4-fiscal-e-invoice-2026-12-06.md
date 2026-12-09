# A4. Fiscal e-invoice for every TattooOS charge

**Status:** spec only. Not built. **Blocked on:** Legal and Finance (board row A4).
**Written:** 6 December 2026, everything-buildable run, Phase 14.
**Re-read:** 9 December 2026, against main after W1 step 4 (production studios billed through POK since
8 December 2026, 22:42 Tirana) and W9 (Stripe removed from subscription billing, #597). "What exists today" is
updated; the proposal and the open questions are unchanged.

## What

Every time TattooOS charges a studio (a subscription payment, monthly or yearly), the studio receives a fiscal
invoice: issued by the TattooOS legal entity, in lek, carrying the studio's NIPT, registered with the Albanian tax
authority's e-invoicing system, and downloadable from the Billing page.

Target: in place before about 30 paying studios (Finance's threshold on the board).

## Why it is blocked

Two decisions are not Code's to make:

1. **The fiscalisation route.** Either the app registers each invoice with the tax authority's system itself (an
   integration with certificates, a signing step and a fiscal number returned per invoice), or the accountant issues
   the invoices from accounting software and the app only stores and shows the result. The first is a build of
   several weeks with a legal dependency (certificates in the entity's name); the second is a small build and a
   monthly manual task.
2. **The issuing entity.** TattooOS operates today as a sole trader (the legal pages carry a NIPT only). Whether
   invoices are issued by that entity or by a company formed before launch changes the seller block on every
   invoice and who holds the certificate.

Until both are answered, building either route risks throwing the work away.

## What exists today

- `Studio.Nipt` (optional, unique): the buyer's tax number is already collected.
- `SubscriptionInvoicePayment`: one row per succeeded POK charge, written by `PokChargeRecorder` from POK's
  webhook, with `AmountPaid`, `Currency`, `PaidAt`, `PeriodStart` and the POK charge id. This is the record an
  invoice is issued for. Since W9 nothing writes a row for a Stripe invoice any more, and no production studio was
  ever billed through Stripe, so there are no Stripe rows to invoice. `DiscountAmount` is always 0 for a POK charge
  (POK has no coupons): the launch offer is a separate, cheaper POK plan, so the offer price is simply the amount
  paid.
- POK charges studios in ALL or EUR depending on the studio's currency. An invoice "in lek" for a EUR charge needs
  an exchange rate and a rule for which day's rate applies (see open questions). The app already stores the Bank of
  Albania EUR/ALL rate (`ExchangeRate` rows, fetched by `ExchangeRateFetchJob`, read through
  `IExchangeRateProvider`); deposit emails and the admin MRR card use it today.
- Money going back to a studio is recorded as `SubscriptionRefund` rows (paid by bank transfer: unused days after
  an upgrade, a yearly plan cancelled early). A corrective invoice (`CorrectsInvoiceId` below) would be issued for
  each.
- The card page a studio pays on is POK's, and it shows the business name of the sole trader that operates
  TattooOS today (Help tells owners so). That is the seller a studio sees at payment, which matters for open
  question 2 (issuing entity).
- Dormant since 9 December 2026 (#596, switches off): a saved-card charge at the end of a period for a scheduled
  downgrade, and the step-up of launch-offer subscribers to the standard price. When switched on, their charges
  arrive through the same POK webhook and write the same `SubscriptionInvoicePayment` rows, so nothing extra is
  needed here.
- One email template already takes a NIPT parameter (`IEmailRenderer`); none renders an invoice.
- No invoice document, no numbering and no fiscal data are stored anywhere.

## Proposed shape (both routes share this)

### Entity

`FiscalInvoice`, not tenant-scoped (the platform admin reads across studios), one per `SubscriptionInvoicePayment`:

| Field | Notes |
|---|---|
| `Id`, `SubscriptionInvoicePaymentId` (unique), `StudioId` | one invoice per charge, never two |
| `Number` | the seller's own sequence, gapless per year; assigned in a transaction |
| `IssuedAt`, `Currency`, `NetAmount`, `VatRate`, `VatAmount`, `GrossAmount` | amounts as issued |
| `AmountInLek`, `ExchangeRate`, `ExchangeRateDate` | when the charge was not in lek |
| `BuyerName`, `BuyerNipt`, `BuyerAddress` | a snapshot: later edits to the studio must not change an issued invoice |
| `SellerName`, `SellerNipt`, `SellerAddress` | a snapshot, from configuration |
| `Status` | `Pending`, `Registered`, `Failed`, `Cancelled` |
| `FiscalNumber`, `VerificationUrl`, `RegisteredAt` | filled by the registration step |
| `DocumentKey` | the stored PDF, in the private bucket |
| `CorrectsInvoiceId` | a refund issues a corrective invoice; nothing is edited or deleted |

Migration: one new table, additive. Two unique indexes (`Number` per year, `SubscriptionInvoicePaymentId`).

### Flow

1. The handler that writes `SubscriptionInvoicePayment` enqueues `IssueFiscalInvoiceJob(paymentId)`. The payment is
   never blocked by invoicing.
2. The job snapshots buyer and seller, assigns the number, computes VAT, writes the row as `Pending`.
3. **Route A (integration):** the job signs and registers the invoice, stores the fiscal number and verification
   link, renders the PDF, sets `Registered`. Failures retry; after the last retry the row is `Failed` and an admin
   alert fires.
4. **Route B (accountant):** the job stops at `Pending`. A platform-admin page lists pending invoices with a CSV
   export for the accountant, and an upload that attaches the issued PDF and fiscal number and sets `Registered`.
5. A refund (bank transfer or card) issues a corrective invoice linked by `CorrectsInvoiceId`.

### Endpoints

| Route | Policy | Purpose |
|---|---|---|
| `GET /api/v1/billing/invoices` | `OwnerOnly` | the studio's own invoices |
| `GET /api/v1/billing/invoices/{id}/document` | `OwnerOnly` | a short-lived signed link to the PDF |
| `GET /api/v1/platform/fiscal-invoices` | `AdminOnly` | all, filter by status and month |
| `POST /api/v1/platform/fiscal-invoices/{id}/register` | `AdminOnly` | route B: attach the issued document |
| `POST /api/v1/platform/fiscal-invoices/{id}/retry` | `AdminOnly` | route A: retry a failed registration |

Each with a MediatR handler and a FluentValidation validator. No anonymous route.

### UI

- **Owner, Billing:** an "Invoices" list (date, number, period, amount, status, Download). A studio without a NIPT
  sees a prompt to add it, with what happens if it does not (see open questions).
- **Admin:** "Fiscal invoices" under Billing: pending and failed first, with the reason for a failure.
- **Email:** the payment receipt links to the invoice once it is registered.

## Tests

- One invoice per charge under concurrent delivery of the same payment event.
- Numbers are gapless and unique under concurrency.
- An issued invoice does not change when the studio's name, address or NIPT changes.
- A refund creates a corrective invoice; the original is untouched.
- Owner A cannot list or download owner B's invoices; the document link expires.
- Route A: registration failure retries, then `Failed` and an alert; a retry after success is a no-op.
- No NIPT, name or address in any log line.

## Help-sync obligations

- `helpContent.ts`: a new owner article (where invoices are, what the fiscal number is), an FAQ ("Do I get an
  invoice with my NIPT?"), a new admin article; `owner-billing` updated.
- Manual: owner Billing section and admin section.
- Tours: none expected (Billing's tour step text stays true).
- Legal pages: Terms and the refund policy name the invoice.

## Benchmark

Subscription products issue a tax invoice per charge and keep them downloadable from the billing page; in countries
with a mandatory e-invoicing system the invoice is registered before it is sent. Which Albanian rules apply to this
entity is Legal's answer, not an assumption of this spec.

## Open questions (for Legal and Finance)

1. Route A or route B? If B first, at what studio count does A become necessary?
2. Which entity issues, and is it VAT-registered? At what rate, and does the price shown today include VAT?
3. For a EUR charge: is the invoice in lek mandatory, and which day's exchange rate applies (charge day, issue day)?
4. A studio without a NIPT (an individual artist): is an invoice to a private person acceptable, and what must it
   carry instead?
5. How long must invoices be kept, and does that conflict with account deletion (the retention purge)?
6. Are invoices needed retroactively for charges made before this ships?
7. Launch-offer prices: is the discount shown as a line on the invoice, or is the reduced price the price?
