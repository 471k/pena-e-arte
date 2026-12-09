# D29. "No contract, cancel in the app, export your data" on the pricing page

**Status:** **step 1 built on 8 December 2026** (the line on `/pricing` behind `Pricing:ShowCancelExportLine`, the
Help article and the manual section; see `docs/claude/architecture.md`, "D29 step 1"). **Step 2 is not built**: every
part of it waits on an open question below. Phi's decision D29 (2 December): the line goes on `/pricing` **once
cancelling in the app works on POK** (verified on POK staging on 8 December).
**Written:** 7 December 2026, everything-buildable run, Phase 14. Also answers Finance's question E23.

## What

One line on the public pricing page, under the plans: **No contract. Cancel in the app any time. Export your
data.** Each of the three statements must be true for every studio before the line is shown, so this spec is
mostly a list of what makes each one true.

## Why it is blocked

Cancelling in the app on POK is built and merged (W1 S3, `PokCancellation`), but production studios are not billed
through POK yet: that is W1 step 4, which waits on POK's verification of the production business. Until a
production studio has cancelled a POK subscription from the Billing page, "cancel in the app" is a promise nobody
has seen kept.

## E23: what is true today (read from the code on 7 December)

| Promise | Today | Gap |
|---|---|---|
| **No contract** | Monthly and yearly plans; no minimum term in the product. Yearly has refund terms of its own | The wording must not contradict the yearly refund terms (Legal's review brief is still open) |
| **Cancel in the app** | Owner, Billing page: cancel works for Stripe and, in code, for POK (at period end, or now) | Not yet exercised on production POK (W1 step 4) |
| **Export clients** | `GET /clients/export.csv`, owner only: first name, last name, email, phone, assigned artist, client since, marketing opt-in | See below |
| **Export appointments** | `GET /appointments/export.csv`, owner only, optional date range: date, end time, duration, artist, client, status, deposit status, deposit amount, currency, cancellation reason | See below |
| **Export payments** | Payment history and the revenue ledger export as CSV (#354) | none found |

**What "export your data" does not cover today.** An owner who leaves cannot take these out of the app in one
step:

1. **Client detail beyond the contact row:** the profile (date of birth, medical notes, allergies, the body map)
   and the client's archived state (the export includes archived clients but has no column saying which they
   are). The profile holds health data: see the open questions.
2. **Signed consent forms and intake answers.** These are the records a studio is most likely to be legally
   required to keep. Each can be opened one by one; there is no bulk download.
3. **Designs, reference images and portfolio images** (files in object storage).
4. **Tattoo records** (the body map history), **reviews**, **messages**, **gift cards and packages**, **services
   and prices**.
5. **Appointment detail:** service name, notes, the appointment's price and the session split are not columns of
   the appointment export.

A client's own data export exists (`GET /clients/me/export`, self-service) and is a different thing: it is the
client's right, not the studio's portability.

## Proposed shape

### Step 1 (small, no decision needed once W1 step 4 is live)

The line on `/pricing`, with "Export your data" linking to a Help article that says exactly what exports exist.
Wording is Marketing's; the facts above bound what it may claim. If only step 1 ships, the honest line is
"Export your clients, appointments and payments", not "your data".

### Step 2 (makes the short line true)

**"Download everything"** in Studio Settings, owner only: a background job builds one ZIP and emails the owner a
link.

- `POST /api/v1/studios/me/export` (`OwnerOnly`): starts the job; one at a time per studio; rate-limited to one a
  day. `GET /api/v1/studios/me/export` returns the state and, when ready, a short-lived signed link.
- Contents: one CSV per kind (clients with an Archived column and, subject to open question 5, the profile, appointments with service
  and price, payments, services, gift cards, packages, reviews, tattoo records), the signed consent forms and
  intake answers as PDF, and design and portfolio files in folders. Messages are an open question (below).
- Entity: `StudioDataExport` (tenant-scoped): state, requested by, requested at, ready at, object key, expires at.
  Migration: one new table. The file lives in the private bucket and is deleted after 7 days by the existing
  orphan-cleanup pattern.
- The job runs with the studio's tenant scope. No `IgnoreQueryFilters`.
- Works while the studio is on Free or cancelled, for as long as the account exists: leaving is exactly when it is
  needed.
- Audit-logged (who, when; never the contents).

### UI

- Pricing page: the line, in both themes, wrapping cleanly at 320 px.
- Studio Settings, "Your data": what the download contains, a button, the state ("Preparing…", "Ready until
  14 December", "Failed, try again"), and the three existing CSV links.
- Billing, cancel dialog: a link to "Download everything" before the owner confirms.

## Tests

- Step 1: the line is absent while a `Pricing:ShowCancelExportLine` setting is off (so the page can ship before
  the promise is true) and present when on; the Help link resolves.
- Step 2: owner only (artist 403, client 403); studio A's export never contains studio B's rows or files; the
  link expires; a second request while one runs is refused with 409; the ZIP's CSV row counts equal the tables'
  counts for the studio; health notes and consent forms are in the export (it is the owner's record) but never in
  a log line; the job's failure is reported to the owner, not swallowed.

## Help-sync obligations

- `helpContent.ts`: a new owner article ("Take your data with you"), an FAQ ("Can I leave and keep my data?"),
  `owner-billing` (cancel) updated to link to it.
- Manual: an owner section; the pricing FAQ.
- Tours: none expected.
- Public pricing page FAQ, if it has one by then.

## Benchmark

Saying "no contract, cancel any time" beside the price is common in this category. Whether the comparison products
offer a one-step full export was not checked for this spec: check before claiming parity or a lead.

## Open questions

1. **Marketing:** the exact line. **Legal:** does "no contract" sit correctly beside the yearly refund terms?
2. Are messages between studio and client part of the studio's export? They contain the client's words.
3. How long after cancellation can an owner still download? (Tied to the retention purge.)
4. Is step 1's narrower wording acceptable for launch, with step 2 after, or does the line wait for step 2?
5. **Legal:** medical notes and allergies are health data. The studio recorded them and is their controller, so
   they belong in the studio's export; but a ZIP emailed as a link is a new way for them to leave the system.
   Is a signed link with a short life enough, or does the download need a second confirmation (password again)?
