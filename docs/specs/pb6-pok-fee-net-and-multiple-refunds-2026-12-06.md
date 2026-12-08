# PB6. POK fee and net per payment; more than one refund per payment

**Status:** spec only. Not built. **Blocked on:** Finance's decision C-12, and POK's answer to Q22 (the fee per
charge).
**Written:** 6 December 2026, everything-buildable run, Phase 14. Board rows C-18 and C-14.

## What

Two changes to a client's payment to a studio:

1. **C-18, fee and net.** Store what POK kept and what the studio received for every capture and refund, and show
   the owner "Client paid · POK fee · You received" on the payment page and in the revenue report and its CSV.
2. **C-14, several refunds.** Let a payment be refunded more than once, until the refunded total reaches the
   amount paid. Today a payment can be refunded once.

## Why it is blocked

- **C-12 (Finance)** decides how fees are presented and who bears them. Until it is answered, the labels, the
  rounding and whether the report's totals are gross or net are guesses.
- **Q22 (POK)** asks what the fee per charge is and whether it is returned on a refund. The 16 October probe
  measured fee behaviour on staging, but the rule was never confirmed in writing, and the refund-commission question
  is still in the unsent POK email.

C-14 does not depend on either answer, but it changes the same handler, the same page and the same Help lines, so
it is built with C-18 rather than touching them twice.

## What exists today

- `Payment` keeps the gross `Amount` and one `RefundedAmount`. POK's fee and the net exist only in POK Business;
  Help tells owners to look there.
- `RefundPaymentCommand` requires `Status == Paid` and sets `Refunded`, so a second refund is refused.
- POK allows several refunds on one transaction (proven on staging, 16 October), and returns
  `transaction.receiverAmount` (the net, unrounded) after a capture or refund.
- POK limits refunds to 55 days after the charge (shipped as #516: the refund button explains the limit).

## Proposed shape

### Entities and migration

`Payment` gains (all nullable: payments recorded before this have none, and a provider read can fail):

| Field | Notes |
|---|---|
| `ProviderFeeAmount` | what POK kept, in the payment's currency |
| `NetAmount` | what the studio received (`receiverAmount`), stored as POK returned it, rounded only for display |
| `FeeRecordedAt` | when the two were last read from POK |

New table `payment_refunds`, tenant-scoped (`StudioId`, global query filter):

| Field | Notes |
|---|---|
| `Id`, `StudioId`, `PaymentId` | |
| `Amount`, `Currency`, `Reason`, `CreatedAt`, `CreatedByUserId` | |
| `ProviderRefundId` | unique: the same POK refund is never recorded twice |
| `ProviderFeeReturned` | nullable; what POK gave back of its fee, if anything (Q22) |

`Payment.RefundedAmount` stays and becomes the sum of the rows (kept for the existing queries; written in the same
transaction). `Status` becomes `PartiallyRefunded` while the sum is below the amount and `Refunded` at the amount.
`PaymentStatus` has no `PartiallyRefunded` today (checked 6 December), so this is a new enum value that every
switch over the enum must handle.

Migration: additive columns plus one table. Existing refunded payments get one backfilled refund row each (from
`RefundedAmount` and the stored provider id), in the migration, counted before and after.

### Behaviour

- After every capture, partial capture, refund and release, read the transaction from POK and store fee and net.
  A failed read does not fail the payment: the fields stay null and a retry job fills them (hourly, for payments of
  the last 7 days with a null fee).
- `RefundPaymentCommand` accepts a payment that is `Paid` or `PartiallyRefunded`, with
  `amount <= Amount - RefundedAmount`, inside the 55-day limit. The check and the write happen under a row lock so
  two refunds at once cannot exceed the amount.
- The validator's message for an over-refund names what is left ("You can refund up to € 40.00 more").

### Endpoints

No new routes. `GET /payments/{id}` gains `providerFee`, `netAmount` and `refunds[]`. `POST
/payments/{id}/refund` keeps its shape. The revenue report and its CSV gain a net column (C-12 decides whether it
is shown by default).

### UI

- **Owner, payment page:** a three-line breakdown, with "Fee not available yet" while the fields are null (never a
  zero). A refunds list (date, amount, reason, who). The refund dialog shows what can still be refunded.
- **Owner, revenue report:** gross and net, per C-12.
- **Artist earnings:** unchanged unless C-12 says an artist's share is computed on net. That is a pay-model
  question and must be asked explicitly (see open questions).

## Tests

- Per path (capture, partial capture, partial refund, full refund, release): fee and net stored as POK returned
  them; a failed read leaves nulls and the retry job fills them.
- Two refunds summing to the amount succeed; a third is refused; two concurrent refunds cannot exceed the amount.
- The same POK refund delivered twice writes one row.
- The migration's backfill: one row per previously refunded payment, sums equal.
- Tenant isolation on `payment_refunds`.
- No fee or amount is logged with a client's name.

## Help-sync obligations

- `helpContent.ts`: the owner payment and refund articles (drop "a payment can be refunded once" and "check POK
  Business for the fee"); the revenue report article; the FAQ on POK fees.
- Manual: the same passages.
- Tours: none expected.

## Benchmark

Payment products show gross, fee and net per transaction and allow partial refunds up to the captured amount. Whether
the comparison products for this category show the processor's fee to the business owner was not checked; check
before the build.

## Open questions

1. **C-12:** are report totals gross or net by default? Is the fee shown to artists?
2. **Q22:** the fee per charge, and what happens to it on a refund (kept, returned, or returned in part)?
3. Is an artist's commission computed on gross (today) or net?
4. Should fee and net be backfilled for past payments by reading POK, or only recorded from the ship date?
