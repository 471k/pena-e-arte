# CASH-PLANS: record the next month's payment, and move an unpaid plan to Free after 7 days

- **Date:** 2026-12-23, Europe/Paris
- **Requester:** Phi. 17 Dec: an overdue cash or transfer plan moves to Free, as clause 5 says. Form of 23 Dec, answer 5: 7 days after the paid month ends, with emails on days 0, 3 and 7
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Checked against:** `origin/main` `d1adf24b`. Runs 11 to 13 are merged before this one. If a quoted line has moved, follow the code and say so.
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it. Two lines in it are his answers to §2's questions; if one is missing or changed, follow what he wrote.

## 0. Before you start

1. Runs 11 to 13 are finished, live and handed over. No other run is open.
2. `/version.json` on all three hosts names the same commit as `origin/main`; production and staging are healthy.
3. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.
4. **Count first, read-only, on production** (the `sq.sh` way): subscriptions that are `Active`, without a `PokSubscriptionId`, with `BilledUnitAmount > 0`; how many of them have a `CurrentPeriodEnd` in the past, how many have `DunningExcludedManually`, how many belong to `PlatformTestStudios`. Numbers only. On 17 Dec there was no real paying studio. **If a real studio is already overdue, build everything, and put it on the first line of the handoff:** it gets the day-0 email within the hour after step 2's deploy.

Two steps, two PRs, one deploy at a time, each in a fresh worktree from `origin/main`: `feat/record-cash-renewal-<date>`, then `feat/unpaid-cash-plan-to-free-<date>`. First commit of step 1: this prompt, copied to `docs/claude/overnight-prompt-cash-plans-2026-12-23.md`. The repo is public: no real studio in it.

## 1. What's wrong today

| # | Fault | Where |
|---|---|---|
| P1 | **An unpaid cash or transfer plan never ends.** It stays Active after its paid month unless the owner cancels. Since Stripe was removed, nothing marks it past due; only POK's sync does. | `PokSubscriptionSync.cs` line 206 is the only place that sets `PastDue`; `SubscriptionLifecycleSweepJob` rule 4 needs `CancelAtPeriodEnd` |
| P2 | **The next month's payment can't be recorded.** "Activate" is offered only for `NoSubscription`, `PastDue`, `GracePeriod` and `Cancelled`. A cash plan is `Active`, so the button isn't there. With P1 fixed and P2 not, studios that paid would move to Free. | `CASH_ACTIVATABLE` in `subscriptionKnowledge.ts`; used in `AdminStudioDetailPage`, `AdminStudioListPage`, `SubscriptionOversightPage`, `CashActivationForm` |
| P3 | **A studio on Free or in its trial can't be switched to a cash plan either.** Free is `Active`, a trial is `Trialing`, and since 4 Dec a trial ends on Free. So today no studio with a normal history gets the button. | the same list |
| P4 | **A second payment would get no tax invoice item.** An activation with the same amount before and after writes no ledger row, and "Invoices to issue" is built from those rows. | `RevenueEventRecorder.Record`: `before.Amount == after.Amount && !recordWhenUnchanged … return`; `RecordActivationAsync` doesn't pass it; `InvoiceItems.cs` line 149 |
| P5 | The server doesn't refuse a manual activation of a studio that pays by card through POK. It would set the plan Active for a month and leave POK charging. | `ActivateSubscriptionManuallyHandler` never reads `PokSubscriptionId` |
| P6 | Recording a payment before the month is over starts the new month at once, so the studio loses the days left. | the same handler, `CurrentPeriodEnd = now.AddMonths(1)` |
| P7 | After the paid month is over, Billing says "Active until {a date in the past}" and the admin's list says "Renews: {that date}". Help says such a plan is "blocked until the overdue payment is paid", which nothing does. | `BillingPage.tsx` lines 788–789; `SubscriptionOversightPage.tsx` line 137; `helpContent.ts` `admin-dashboard`, `owner-billing` |

## 2. Decisions

**Made:**

| # | Decision |
|---|---|
| E1 | Seven days after the paid month ends, an unpaid plan moves to Free. Until then the studio keeps everything. Nothing is deleted. |
| E2 | Three emails to the owner: day 0 (the month has ended, and the date), day 3 (a reminder with the same date), day 7 (it's on Free now, and how to come back). |
| E3 | **The seven days start with the first email, not before it.** A studio that is overdue when this goes live, or whose email failed, gets its full seven days. No email, no move: when the address doesn't work, the admin's alert says so every day until it's put right. |
| E4 | The status stays `Active` during the seven days. `PastDue` isn't used: for a plan that isn't on POK it blocks the studio (402), which Phi didn't choose. |
| E5 | The admin is told too: on the day a plan becomes unpaid and the day before it moves. A transfer may have arrived without anyone recording it. |
| E6 | A suspended studio is left alone until it's active again; its seven days start then. |
| E7 | No change in the Terms: Phi, 17 Dec ("no legal line needed"). |

**Phi answers in his paste** (Desktop's recommendation is the text of the line):

| # | Question | Recommended |
|---|---|---|
| Q1 | When the next month is recorded, where does it start? | Where the last one ended, whether the payment came early or a few days late: no day lost, no day given away |
| Q2 | Does "Exclude From Dunning" also stop the move to Free, for a cash or transfer plan? | Yes: no emails and no move. It's the way to handle a studio that Phi lets use a plan without paying, or that paid a year by transfer |

## 3. Constraints for both steps

- MediatR and FluentValidation; no logic in endpoints; explicit C# types; TypeScript strict, no `any`; tokens only. No new package. No change in `k8s/**`, secrets, dashboards or Hangfire's schedule list.
- One migration, in step 2: three nullable columns, additive.
- Every change of a subscription row happens under `ClaimSubscriptionAsync` with a re-read, as `GracePeriodEndJob.EndGracePeriodAsync` does.
- **Don't touch:** anything that talks to POK; `PokSubscriptionSync`, the period-end charge, the launch offer; `FreePlanState.Apply`; rules 1 to 5 of the sweep; `TenantMiddleware`; prices; `PastDueReminderJob` (it serves card plans); the Terms.
- Logs: studio ids and counts, never a name, email or note.
- Never activate, cancel or record anything on a hosted site. Local and tests only.

## 4. Step 1: recording a payment

### 4.1 Server

`ActivateSubscriptionManuallyRequest` and its command get `DateTime? ExpectedPeriodEnd`: the `CurrentPeriodEnd` the form showed (null when there was no subscription).

In the handler, under the lock and after the re-read:

1. The row's `CurrentPeriodEnd` isn't the expected one: `ConflictException`, "This studio's plan changed while the form was open. Check it, then try again." That is what stops a double click or two tabs from recording two months. A client that sends no value while a row exists gets the same answer.
2. The studio pays by card (`PokSubscriptionStates.BilledBy(...) == "Pok"` and its state is active, past due or cancelling): `BusinessRuleViolationException`, "This studio pays by card through POK. Cancel that plan first, then record the payment." An open, unpaid checkout doesn't stop it.
3. **The new end.** The same paid plan, `Active`, and not on POK: a renewal. It ends one month after the old end; if that is already past, one month from now. Everything else (another plan, Free, trial, no row): one month from now, as today. (Q1; without Phi's line keep one month from now for all.)
4. `RecordActivationAsync` gets `recordWhenUnchanged` and passes it on; the manual path sets it for a paid plan, so that every recorded payment has its ledger row and its item under "Invoices to issue". A renewal at the same price has equal amounts before and after: check that MRR movements, retention and the monthly charts show nothing for it, and add it to their tests.
5. The response and the audit entry say whether it was a renewal, and the new end.

### 4.2 Admin

- `CASH_ACTIVATABLE` gets `Trialing` and `Active`. For `Active` the button shows only when the plan isn't billed by POK. Its label is **"Record payment"** for a cash plan and "Activate" for the rest.
- `CashActivationForm`: for a cash plan the plan is preselected; "What happens" says "Paid through {new end}, one month after {old end}." or, for another plan, "Starts now. The days left on {old plan} (until {date}) are lost." The date comes from one function with the same rule as the server's, tested against the same table of cases.
- After a failure the form re-reads the subscription. `Active` no longer means "nothing to activate": it compares the period end. Changed: "The payment was recorded after all: paid through {date}." Not changed: "Try again".
- `SubscriptionOversightPage` and the studio's page say "Paid until {date}" for a cash plan, not "Renews".

### 4.3 Tests

Unit: every branch of the handler with a fixed clock (early, on the day, 3 days late, 40 days late, another plan, from Free, from a trial, no row, on POK, open checkout, wrong expected end). Integration: two requests at once record one month; the renewal has an invoice item, due at once for cash and in 72 hours for a transfer; the MRR charts don't move. Frontend: who gets which button, the preselected plan, both date sentences, the failure path.

Live check (read-only): version, `/login`, no new error type. The admin pages can't be checked without signing in: leave them to Phi.

## 5. Step 2: the unpaid plan

### 5.1 Which plans

One expression, in one place (`UnpaidCashPlan` in `Pena_e_Arte.Application/Billing/`), used by the sweep, the queries and the alerts, with a table of cases as its test:

> `Active`, no `PokSubscriptionId`, `BilledUnitAmount > 0`, not `CancelAtPeriodEnd` (rule 4 has those), `CurrentPeriodEnd <= now`, the studio is active, not `DunningExcludedManually` (Q2; without Phi's line exclusion stops only the emails of days 0 and 3), **and no open `PokPeriodEndCharge` (`Scheduled` or `Retrying`)**.

The last one matters: during a downgrade by saved card the plan is kept past its end on purpose (`GetSubscriptionQuery`, `held`). A row with an open card checkout has a `PokSubscriptionId` and waits until the checkout is paid or cleared. That's wanted.

### 5.2 Three columns

`Subscription.CashNoticeFor` (the period end the first email was sent for), `CashNoticeAt` (when that email was accepted; the seven days start here), `CashReminderFor` (the end the day-3 email was sent for). All `DateTime?`. They follow the pattern of `TrialWarningSentFor`: a payment changes the period end, so old values stop meaning anything and need no clearing.

### 5.3 Rule 6 of the sweep

In `SubscriptionLifecycleSweepJob`, after rule 5, and only between 08:00 and 20:00 in Tirana, so that no owner gets it at night. Report-only counts and writes nothing.

| When | What |
|---|---|
| `CashNoticeFor` isn't this end | Claim it with one conditional `UPDATE` (as `TrialExpiryWarningJob.WarnAsync`) that also empties `CashNoticeAt`, send email 0, and once it's accepted set `CashNoticeAt`. A failed send releases the claim, and the next hour tries again |
| `CashNoticeFor` is this end, 3 days after `CashNoticeAt`, `CashReminderFor` isn't this end | Claim, send email 3. If it fails, the next hour tries again |
| `CashNoticeFor` is this end, 7 days after `CashNoticeAt` | Under `ClaimSubscriptionAsync`, re-read, check §5.1 again, then: churn row with the amount before (`recordWhenUnchanged: true`, source the sweep, as rule 4), `FreePlanState.Apply(..., pokSubscriptionEnded: false)`, audit entry, save, commit. Then email 7. If that email fails, the move stays |

One log line per studio (id and what happened) and the counts in the summary line. Two pods send nothing twice. A crash between the claim and the send leaves a claim without `CashNoticeAt`: treat it as released after an hour, and test it. Update the class comment.

### 5.4 The emails

In the owner's email layout, English, with the studio's own time zone for dates, `replyTo` the contact address, a row in `NotificationLog`, no amount of money in them. `TODO(marketing)`, as they ship:

| | Subject | Text |
|---|---|---|
| 0 | Your {plan} month has ended | "Your paid month on {plan} ended on {end}. Your studio keeps {plan} until {date}. To stay on it, pay the next month in cash or by bank transfer (reply to this email and we'll tell you how), or switch to card billing. If you've already paid, reply and we'll record it. After {date} your studio moves to the Free plan. Nothing is deleted." Button: "Open Billing" |
| 3 | {plan} ends on {date} | "We haven't recorded a payment since {end}. …" and the same choices |
| 7 | Your studio is on the Free plan | "We didn't record a payment, so your studio moved to the Free plan today. Clients, bookings and files are all there; the Free plan's limits apply. You can go back to {plan} at any time." Button: "Choose a plan" |

If the studio already uses more than Free allows, email 7 says what stops, with the same words the app uses for it. Read how a studio that comes from a card plan is told, and don't promise anything the code doesn't do.

### 5.5 In the app

- `SubscriptionResponse`, `PlatformSubscriptionResponse` and the studio's admin answer get `CashUnpaidSince` and `CashMovesToFreeOn` (null when §5.1 doesn't match; before the first email the second is the end plus 7 days).
- **Owner, Billing:** an amber box above the plan: "Your paid month ended on {end}. Pay the next month by {date} to keep {plan}. After that your studio moves to the Free plan. Nothing is deleted.", with "Switch to card billing" and "Contact us". The line in the plan card says "Paid until {end}" instead of "Active until". **Dashboard:** `bannerConfig` gets the same case, "Your {plan} month has ended. Pay by {date} to keep it.", button "Open billing". Owner only; artists and clients see nothing.
- **Admin:** the Subscriptions list and the studio's page show "Unpaid since {end} · Free on {date}" with "Record payment" beside it, and a chip "Unpaid" that filters the list. For an excluded plan: "Unpaid since {end} · excluded". For a cash plan "Exclude From Dunning" shows during the seven days and says what it does: "No emails, and it stays on {plan}."
- `CheckPlatformAlertsHandler`: `platform-alert-cash-unpaid`, at most once a Tirana day, from 08:00, when a plan became unpaid since the last one or moves tomorrow: studio names, the two dates, "Record the payment, or it moves to Free on {date}.", and which first emails couldn't be sent (every day while that lasts). Test studios don't count, as for the others.

### 5.6 Tests

Unit: §5.1's table; each row of §5.3 with a fixed clock, including the change to and from summer time and the hours 07:59 and 20:00; report-only writes nothing. Integration (MySQL): two sweeps at once send one email and make one move; a payment recorded between the re-read and the lock wins; a studio overdue by 60 days when the rule starts gets seven full days; excluded, suspended, cancelled, on POK, with an open period-end charge, on Free: untouched; one churn row, MRR down once; after the move the studio can be activated again (step 1). Frontend: the box, the banner and the chip in all their states, 320px and 200% text, axe.

Live check (read-only): version; the sweep's next summary line in production shows rule 6 with the counts of §0; no email went to a studio that isn't overdue.

## 6. Help, manual, tours

| Step | `helpContent.ts` | Manual |
|---|---|---|
| 1 | `admin-activate-cash-sub`: "Record payment" for the next month, where the new month starts, when "Activate" is offered, and what happens when the plan changed meanwhile. `admin-subscriptions`, `admin-studios`, `admin-studio-detail`: the button's two names | the same admin sections |
| 2 | `owner-billing`: what happens when a cash or transfer month ends, with the three emails; replace the tip "On a plan paid in cash or by transfer, where a page can't save while the payment is overdue…" (nothing does that any more). `admin-dashboard`: replace "A cash or transfer plan is blocked until…". `admin-subscriptions`: the chip and what Exclude From Dunning does for a cash plan. `admin-notifications`: the new alert | `#owner-billing` (line 4375), `#admin-subscriptions`, the dashboard section (line 4676) |

Tours: no new step. The box and the chip show only in this situation; no step points at the Billing card's text. Check the owner and admin tours for "Activate".

Docs: `architecture.md` Decisions Log (one entry per step), the Subscriptions row of the Feature Module Map, the state list of the sweep; `database.md` for the three columns.

## 7. Benchmark

Subscription platforms separate "the invoice is unpaid" from "the plan ends", tell the customer the date before it happens, retry or remind on a fixed rhythm, and warn the operator. Card plans here already do it (days 1, 3 and 7, then Free: clause 5). This gives plans paid by hand the same promise. A manual payment that is recorded against the period it pays for, and not against the day someone typed it in, is the usual rule for invoiced customers (Q1).

## 8. Flag, don't build

- An email a few days **before** the month ends. Usual for invoices; Phi chose days 0, 3 and 7. Name it.
- **A year paid by transfer.** The Terms allow it (clause 6), the activation form records only a month. Until it's built, Q2's exclusion is the way. Name it.
- The amount: a manual activation always books the plan's euro list price, also for a studio that pays in lek or at the launch price. The tax invoice item inherits it. Not changed here; for Finance.
- Bank details in the email. TattooOS has none stored; Phi answers replies by hand.

## 9. Stop rules

- A live check fails: revert that merge, confirm the revert is live, write the handoff, and don't start step 2.
- Step 2 doesn't start while step 1 isn't live: without it a paid month can't be recorded.
- Rule 6 moved or emailed a studio it shouldn't have: revert at once, and name the studio's id in the handoff. The way back is "Record payment" by Phi.

## 10. Self-check

- [ ] A renewal, a plan change, Free and a trial can each be recorded from the app, once.
- [ ] Every recorded payment has one invoice item, and MRR moves only when the price does.
- [ ] No path moves a studio less than seven days after its first email was accepted.
- [ ] Open period-end charges, POK plans, cancelled, excluded and suspended ones are untouched, each with a test.
- [ ] The three texts, the box, the banner, Help and the manual say the same dates and the same rule.
- [ ] No word anywhere still says that an unpaid cash plan is blocked.

## 11. What you hand over

`claude-shared\handoffs\code-to-desktop-cash-plans-<date>.md`: the counts of §0 on the first line; PRs, commits, deploy times; the sweep's first two summary lines from production; what differs from this prompt; the new words for Marketing; the open points of §8 (Finance: the amount); Phi's checks; board changes. One line in `log.md`.

**Phi's checks,** on staging with a staging studio: (1) Platform admin, a studio on Free: "Activate" is there; record a cash month. (2) The same studio now shows "Paid until" and "Record payment"; record a second month: the date moves by one month, and "Invoices to issue" has two items. (3) Billing as that studio's owner says "Paid until".
