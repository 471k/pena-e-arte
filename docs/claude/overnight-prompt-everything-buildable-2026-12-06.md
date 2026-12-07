# Overnight master prompt: everything buildable, one autonomous run (6 Dec 2026)

> **Corrections, 7 Dec** (found during and after the run; the text below is the record of what was asked and is
> left as written):
> 1. The W1-S4 "10-minute check" for Phi is neither 10 minutes nor possible on staging.tattooos.co, which has no POK
>    subscription setup. It needs the local app against POK staging, the tunnel and the staging key in the local
>    Vault (about an hour of setup, Phi enters the test card). It moves to the W1 step 4 preparation session.
> 2. There is **no demo studio in production** (seeding is off there). "The demo studio" was Phi's own test studio.
>    It is kept and unlisted from Discover (#568).
> 3. TD1: the existing database cluster **does** offer a standby (+$30.45 a month). The "about $100 a month" branch
>    does not apply. See `docs/specs/td1-db-standby-and-staging-split-2026-12-06.md`.
> 4. A patch upgrade on the single database node is **about a minute of errors** (73 s measured on 7 December, 500
>    and 502 answers), not a restart nobody notices.
> 5. "Q22" names two different POK questions in these documents. In Desktop's it means **question 22 of the 2 Dec POK
>    email** (the price per subscription charge, and refunds). Where the other meaning was intended ("can a
>    subscription checkout's card be charged later"), read the question's words, not the number.
> 6. **The POK SDK watcher runs daily.** Its state file's `checkedAt` read 7 Dec 09:30. The log file is written only
>    when a version or tag changes or the check fails, so a quiet log means "nothing new", not "not running". The
>    run's handoff said "silent since 18 November, not repaired": that read the log, not the state file.

| | |
|---|---|
| Date | 2026-12-06, written ~15:55 (Europe/Paris) by Claude Desktop (Engineering Consultation) |
| Requester | Phi: *"give a highly detailed instructions for code to implement all of them. make it run nonstop autonomously whenever possible"* (15:31), on the POK and Finance status board |
| Scope (Phi's form, ~15:40) | **Every engineering row on the board (sections A–E of Code's `code-to-desktop-not-implemented-yet-2026-12-06.md`) that can be built now.** Rows blocked by POK, Legal, Finance or Meta get a spec here (§16) but are **not built** |
| Pre-approvals (Phi, ~15:40, verbatim) | **"Merge money/migration PRs", "Read-only prod queries", "Delete prod test data", "Unpark parked backlog", "you have my go for everything including merge once green".** Recorded in §0.2. Nothing in this run waits for Phi, apart from the items in §0.3 |
| Mode | **Fully autonomous, no user present.** One Claude Code session. Runs until every phase is done or parked |
| Base | `origin/main` = **`6a3c24ce`** (W1 S5a #544 merged 15:21). Desktop read the billing code at `3856df6f` (#544's head, the same tree as the merge on those files) and everything else at `b678a65f` (#545). **Re-read every quoted file at the live `origin/main` before editing it** |
| Board | POK and Finance status (claude.ai/artifact/4Vt4Rpvp5oncbL2erA9A5T). Rows: W1-S4, W6, FU1, FU2, FU3, FU6, FU8, FU9, FU11, FU12 (new), W8, PB1–PB8, TD1–TD11 (TD11 new), A4/PB5/PB6 (spec only) |
| Report | `claude-shared\handoffs\code-report-everything-buildable-2026-12-06.md`, one section per phase (§0.6) |

> The repo is public. This file contains no secrets, no full POK ids and no production row ids. The production
> clean-up targets (§6) are named in `claude-shared\go-live-production-cleanup.md`, outside the repo.

---

## 0. Rules for the whole run

### 0.1 Run order

Phases run in this order. Each phase is one or more PRs. **While a PR waits for CI, build the next phase in its own
worktree** (overlap allowed). **Merges never overlap** (§0.4).

| Phase | What | Board rows | PRs | Merge rule |
|---|---|---|---|---|
| 0 | Preflight: worktree clean-up, base check | — | none | — |
| 1 | Clock sweep green again (BookingCapNotifier clock bug + Kiritimati frontend) | FU9, TD6 | 1 | on green |
| 2 | **W1-S4**: cancel on POK (owner, admin, suspension), next-retry date, bank-transfer refunds, plan changes, first-month refund (dormant) | W1-S4 | 4 (2a–2d) | on green (pre-approved money + migration) |
| 3 | **W6**: monthly owner report, automated | W6 | 1 | on green (migration) |
| 4 | Production: TD8 read-only Hangfire check, then TD9 test-data clean-up | TD8, TD9 | 1 (TD8 code) | on green; prod deletes per §6 |
| 5 | Vault: sealed signal outside Hangfire, fix the misleading probe comment | TD11 | 1 | on green |
| 6 | Public pages follow-up bundle | FU1, FU2, FU3, FU8, FU11, FU12, W8 | 1 | on green |
| 7 | Test infrastructure | FU6, TD4, TD5 | 2 | on green |
| 8 | Ledger idempotency + rating follow-ups | PB8, PB7 | 2 | on green (migration) |
| 9 | Client adds reference images after booking + readiness reminders | PB1, PB2 | 1 | on green (migration) |
| 10 | Per-device sessions, hashed refresh tokens, "Signed-in devices" | PB3 | 1 | on green (auth + migration, pre-approved) |
| 11 | Quick search (Ctrl K / ⌘K) for staff | PB4 | 1 | on green |
| 12 | DB restore drill + trusted-sources inventory | TD1 (part) | 0 (runbook doc in the report PR) | ops |
| 13 | Small conditionals: AGENTS.md, local MySQL 8.4, Stripe test-mode spot-check, InMemory pin | TD10, TD2, TD7, TD3 (part) | 1 | on green |
| 14 | Specs only (do not build): A4, PB5, PB6, TD1 standby/split, TD3 EF 10, D29, S5b | — | 1 docs PR | on green |
| 15 | Final self-check, report, log | — | — | — |

**Why this order:** the red Clock sweep hides regressions from every later PR, so it goes first. W1-S4 is on the
launch critical path (GAP1 → step 4 → the first real studio can't cancel in the app without it). W6 is "before
launch" (D27). Production clean-up must happen before the first real studio. The rest is quality and backlog.

**If a phase blocks, park it and go on** (§0.5). Don't stop the run for one phase.

### 0.2 What Phi has already approved (don't ask again)

| Approval | What it covers in this run | What it does **not** cover |
|---|---|---|
| Merge once green, money and migration included | Every PR in phases 1–14, including W1-S4 (money), W6/PB1/PB3/PB8 migrations | Merging with red CI, a skipped test, or a PR whose CI didn't run (stacked base) |
| Read-only production queries | TD8 (Hangfire job storage), TD9 pre-delete counts, TD1 connection inventory, §2 checks | Any write outside §6 |
| Delete production test data | TD9 rows 1, 2, 4 and 8 of `go-live-production-cleanup.md`, each with a backup first (§6) | Row 5 (the demo studio: a product decision, §0.3), anything not on the list, any real studio's data |
| Unpark the parked backlog | Build PB1, PB2, PB3, PB4, PB7, PB8 | PB5 and PB6 (blocked on decisions, §16), PB9 (Meta) |
| Revert | A merged PR that breaks main's CI/CD or production health may be reverted at once (`git revert -m 1 <merge>`, PR, merge on green) | — |

### 0.3 Still Phi's (record in the report, don't decide)

1. **H-new-1: bank details for bank-transfer refunds.** This run stores **no bank account numbers** in TattooOS.
   The owner is told the refund is owed and that support will ask where to send it. Whether to collect IBANs in the
   app later is Phi's (and Legal's) decision.
2. **H-new-2: monthly unused-days formula for upgrades (D15).** This run uses *amount paid × unused days ÷ days in the
   period*, rounded down to the currency's minor unit (ALL: whole lek). Flag it in the report as Desktop's reading.
3. **H-new-3: the demo studio** (clean-up row 5): ship it or delete it.
4. **H-new-4: switch-on of the first-month refund (D21)** waits for the lawyer's Terms line (L12, board A6).
5. **H-new-5: staging card checkout for W1-S4.** If a staging check needs a new POK checkout with card entry and 3-D
   Secure, don't do it. List it as a 10-minute check for Phi (§2.7).

### 0.4 Git, worktrees and merging

- Main checkout: `C:\Users\User\Documents\Projects\Pena_e_Artë_AIO_Studio\Pena e Arte`. **Never commit there**: Phi
  keeps 45 untracked files in it. One worktree per phase, next to it: `wt-p<phase>` (e.g. `wt-p2a`), branch
  `<type>/<slug>-2026-12-06`.
- `node_modules`: the junction pattern used since `wt-fu10`. **When removing a worktree, `rmdir` the
  `frontend\node_modules` junction first**, never delete through it.
- Deleting needs the delete permission in the connected folder: ask for it once if `rm` or git refuse.
- **Before every merge:** `gh run list --branch main --limit 3`. Wait until main's latest CI and CD runs have
  finished (`ci.yml` cancels in-progress runs). Merge with `gh pr merge <n> --merge --match-head-commit <full sha>`.
  After each merge, rebase the next branch onto the new `main` before opening or merging it.
- **Stacked PRs get no CI** (`ci.yml` `pull_request` is filtered to base `main`). Open each PR against `main` only
  after the one before it has merged.
- **After each merge:** watch CD to the end; check `https://tattooos.co/health` and one page the PR touched. If CD
  fails or health is red, revert at once (§0.2), then debug in the worktree.
- Shared files (edit only your own section; never reformat a whole file, so rebases stay clean):
  `frontend/src/features/help/helpContent.ts`, `frontend/public/user-manual/index.html`,
  `frontend/src/features/help/tours/*.ts`, `docs/claude/architecture.md` (one Decisions Log entry per phase, plus
  Feature Module Map rows), `Pena_e_Arte.API/Program.cs` (recurring jobs block).

### 0.5 When something goes wrong: park, don't stop

**Park the phase and go on** (leave its PR open as a draft, write the reason in the report) when:
a quoted line no longer matches and the right change isn't obvious; a test you didn't touch turns red because of
your change and the fix isn't obvious; CI fails three times on the same step; a phase needs a new npm or NuGet
package (§0.7); a decision in §0.3 turns out to be needed earlier than expected.

**Stop the whole run** (report and end) only if: a production delete would affect more rows than §6 counted; a
migration fails in CD; a secret or a full POK id appears in a commit, a log line or the report; main stays red after
a revert.

### 0.6 The report and the log

- **Report:** `claude-shared\handoffs\code-report-everything-buildable-2026-12-06.md`. Write it as you go, one
  section per phase: what was built, PR number, merge sha, CI and CD run ids, test counts before and after, Help
  changes, deviations from this prompt (with the reason), anything parked. Close it with the board table (§15.3).
- **`claude-shared\log.md`** (append-only; one line per merge, per production delete, per parked phase, and one when
  you stop): `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | what | path`.
- Full POK ids and production row ids may appear in the report (it's outside the repo); **never in the repo**: use
  the first 8 characters there.

### 0.7 Constraints (every phase; restated on purpose)

- **No new npm or NuGet packages.** If a phase seems to need one, park that part and say which and why. **Version
  changes of existing packages** are allowed only where a phase says so (TD3's InMemory pin).
- **No `useEffect` for data fetching.** Approved uses only: timers, DOM listeners (keyboard shortcuts in Phase 11),
  focus management. Data comes through RTK Query.
- **TypeScript strict, no `any`.** **Explicit C# types**, no `var` for non-obvious types.
- **No business logic in endpoints.** MediatR command/query + FluentValidation validator for every new endpoint.
- **Tenant isolation** through the EF Core global query filters. **No new `IgnoreQueryFilters()`** unless the phase
  says so, and then it gets a row in `docs/claude/architecture.md`'s IgnoreQueryFilters table in the same PR, with
  the reason and the AdminOnly or job justification.
- **Every endpoint has `.RequireAuthorization()` with the right policy.** No new `AllowAnonymous`.
- **Never log PII**: no names, emails, phone numbers, card or bank data, refresh tokens, IPs in clear (Phase 10
  stores a truncated IP, never logs it). Logs carry `tenant_id`, `user_id`, `request_id`. Structured Serilog only.
- **Secrets** come from the environment or Vault only. A new Vault call names its policy capability and updates the
  runbook policy section and `VaultHealthCheckJob` in the same PR (W1-S4 rule from the 4 Dec rulings).
- **Tests ship with every change**: unit tests for every Application-layer rule, integration tests for every new
  endpoint (auth, tenant isolation, validation, happy path), frontend component tests for loading, error and empty
  states, and an e2e check where a phase says so.
- **Help sync (CLAUDE.md rule 7) is part of each phase's definition of done**, not a final step: `helpContent.ts`,
  the standalone manual `frontend/public/user-manual/index.html` (the served copy; `docs/user-manual.html` is old),
  and the tours (or an explicit "no tour change, because…" in the PR).
- **Industry benchmark (CLAUDE.md rule 6):** each phase states the benchmark it was checked against (given in each
  phase below) and any deliberate divergence, in its PR description and its Decisions Log entry.

---

## Phase 0. Preflight

```bash
cd "C:/Users/User/Documents/Projects/Pena_e_Artë_AIO_Studio/Pena e Arte"
git fetch origin
git log --oneline -1 origin/main          # expect 6a3c24ce or later; record it in the report
gh run list --branch main --limit 3       # main's CI and CD for 6a3c24ce must be green before Phase 1 merges
```

1. **Remove the three merged worktrees** from the combined run: `wt-k6` (K6 #542), `wt-lp3` (#543/#545), `wt-w1s5a`
   (#544). For each: `git merge-base --is-ancestor <head> origin/main` must exit 0; `rmdir` its
   `frontend\node_modules` junction; `git worktree remove`; `git branch -d <branch>` (lower-case `-d`; if it
   refuses, leave it and note it). Delete the remote branch only if `-d` succeeded. **Leave `wt-w1s4` (#531) alone.**
2. Commit this file in Phase 1's PR as `docs/claude/overnight-prompt-everything-buildable-2026-12-06.md` (Desktop
   wrote it into the main checkout's `docs/claude/`; copy it into the worktree, don't commit from the main checkout).
3. Record in the report: `git worktree list`, `git branch -vv`, the base sha, main's last CI/CD ids.

---

## Phase 1. Clock sweep green again (FU9, TD6)

**Worktree** `wt-p1`, branch `fix/clock-sweep-booking-cap-2026-12-06`. **Merge on green.**

### 1.1 What fails (Code's own 15:14 report)

Scheduled Clock sweep run 47647486596 (head `ac791eb4`): the backend jobs `tirane-midnight`, `midday` and
`utc-midnight` all fail on `BookingCapNotifierTests.ASecondOverCapBooking_SameMonth_SendsNoSecondEmail`. The
`Frontend @ midday (Pacific/Kiritimati)` job fails too (and already did on 5 Dec, run 47518197931, head `75341da7`,
MSW).

### 1.2 Root cause (Desktop's reading; confirm before fixing)

`Pena_e_Arte.Infrastructure/Services/BookingCapNotifier.cs` (at `b678a65f`) takes the month start from the injected
clock but checks earlier notices by `NotificationLog.CreatedAt`:

```csharp
DateTime now = clock.GetUtcNow().UtcDateTime;
DateTime monthStart = new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
...
    && (n.Subject == Subject || n.Subject == LegacySubject)
    && n.IsSuccess && n.CreatedAt >= monthStart, ct);
...
    SentAt = now,
```

and `Pena_e_Arte.Domain/Entities/TenantEntity.cs:7` sets `CreatedAt` from the **wall clock**:

```csharp
public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
```

The test fixes the clock at `2026-12-15 12:00Z` (`FixedTimeProvider(Now)`). Under `faketime` the wall clock is
some other date, so the first notice's `CreatedAt` falls before the fixed `monthStart`, the "already sent" check
misses it, and a second email goes out. In production both clocks agree, so there's no live bug. But the
notifier is reading two clocks, and any code that filters `CreatedAt` against an injected clock has the same flaw.

### 1.3 Fix

1. In `BookingCapNotifier`, filter earlier notices by **`n.SentAt >= monthStart`** (set from the injected clock), not
   `CreatedAt`. Keep `n.IsSuccess`. Rows written before `SentAt` existed: if `SentAt` can be null on old rows, use
   `(n.SentAt ?? n.CreatedAt) >= monthStart`.
2. **Sweep for the same pattern:** `git grep -n "CreatedAt >=" -- 'Pena_e_Arte.Application' 'Pena_e_Arte.Infrastructure'`
   wherever the bound comes from an injected `TimeProvider`. Fix each one the same way only if the fix is local and
   obvious; list the rest in the report as TD6 follow-ups (don't refactor `TenantEntity`).
3. **Kiritimati frontend job:** reproduce with `TZ=Pacific/Kiritimati` + the sweep's faked time (read
   `.github/workflows/clock-sweep.yml` for the exact command). Find the failing test(s) from the run log. Fix the test
   or the code at the root (usually a date built from local midnight, or an MSW handler matching a date string). No
   `retry`, no skip.
4. Dispatch the sweep on the branch if `clock-sweep.yml` has `workflow_dispatch`; otherwise run its matrix locally
   for the failing cells and paste the commands and results in the PR.

### 1.4 Tests

- `BookingCapNotifierTests`: add a case where the notice row's `CreatedAt` is a different month from the injected
  clock (simulating faketime) and assert one email only.
- The frontend test(s) fixed, green under `TZ=Pacific/Kiritimati`.

### 1.5 Help, benchmark, docs

- Help: **no change** (no user-visible surface; say so in the PR). Tours: none.
- Benchmark: n/a (internal correctness).
- `architecture.md` Decisions Log: "Clock sweep: notices are compared by `SentAt` (injected clock), never by
  `TenantEntity.CreatedAt` (wall clock)."
- Commit: `fix(notifications): compare booking-cap notices by SentAt, not wall-clock CreatedAt (Clock sweep)`.

---

## Phase 2. W1-S4: cancelling on POK, refunds by bank transfer, plan changes

Four PRs, **in order**, each merged on green before the next one opens (stacked PRs get no CI):
**2a** cancel + suspension + next-retry date → **2b** bank-transfer refunds (yearly cancel, admin "Refunds to pay") →
**2c** plan changes → **2d** first-month refund, dormant.

### 2.0 Decisions already made (don't re-open)

| # | Decision | Source |
|---|---|---|
| S4-1 | Monthly: **cancel at period end, no refund** | D14 carry-over (`finance\07-phi-decisions-2026-12-02.md` row "23 Sep carry-over") |
| S4-2 | Yearly: **refund = paid − started months × monthly price at purchase; access ends that day; admin override full/none with a reason; paid by bank transfer (Terms §8(f))** | D14 |
| S4-3 | **Upgrade at once, unused days refunded by bank transfer** (yearly: the yearly rule) | D15 |
| S4-4 | Yearly → monthly waits for the end of the paid year; downgrades at period end | D14 carry-over, A3 |
| S4-5 | **Suspending a studio cancels its POK subscription at once; no refund (Terms §8(e)); to come back the studio subscribes again** | `finance\07` "New: suspension" |
| S4-6 | **First paid month refunded once, unconditionally, by bank transfer**, needs Terms line L12 → built dormant | D21 + D37 |
| S4-7 | Unpaid/canceled/terminated → Free; trial end → Free | D16, D12 (already live in S3) |
| S4-8 | Next-retry date: nullable `Subscription.PokNextRetryAt` from `subscription.dunning.retry_scheduled` (`data.nextRetryAt`), cleared on recovery or drop to Free; "POK tries again on {date}" on Billing and in the banner; reminder emails may mention it | Rulings `handoffs\desktop-rulings-w1-s3-deviations-2026-12-04.md` §3 |
| S4-9 | Admin cancel 409 is replaced by a real POK-side cancel | Same rulings, §1 row 1 |

### 2.1 What POK can and can't do (from `pok-reference\pok-api-dashboard-reference-2026-10-03.md` Part 15)

- **Cancel:** `atPeriodEnd: true` (no further charge, access to the period end) or immediate. **"Nothing is refunded
  automatically"**; no refund endpoint for subscription charges is described (S12).
- **No undo** of a scheduled cancel is described. **No plan change, proration or pause** endpoint (S18).
- Customer self-service portal can **cancel at period end**; the merchant gets `cancellation_scheduled` with
  `initiatedBy: "customer"` (S14). S3 already handles that (`ProcessPokSubscriptionEventCommand.cs:194`).

So: cancels go through `IPokSubscriptionClient.CancelSubscriptionAsync`; **refunds are bank transfers recorded in
TattooOS, never a POK call**; plan changes are a cancel plus a new POK subscription.

### 2.2 Current code (at `3856df6f`; re-read at live main)

`Pena_e_Arte.Domain/Interfaces/IPokSubscriptionClient.cs`:
```csharp
/// <summary>atPeriodEnd true: no further charge, ends at the period (or trial) end. False: ends now,
/// nothing is refunded by POK.</summary>
Task<PokSubscriptionInfo> CancelSubscriptionAsync(
    string merchantId, string pokSubscriptionId, bool atPeriodEnd, CancellationToken ct);
```

`Pena_e_Arte.Application/Billing/Commands/CancelMySubscriptionCommand.cs` (owner cancel), inside `Handle`:
```csharp
// W1 S3: this is the Stripe/cash cancel. A studio paying by card through POK can't use it until S4.
if ((await PokBilledSubscription.LoadAsync(db, command.StudioId, ct)).BilledOnPok)
    throw new ConflictException(PokBilledSubscription.CancelInAppComingSoon);
```
and `KeepMySubscriptionHandler` in the same file clears `CancelAtPeriodEnd` and calls Stripe's undo only when
`StripeSubscriptionId` is set. **For a POK-billed studio it would clear the flag locally while POK still ends the
subscription.** S4 must close that.

`Pena_e_Arte.Application/Platform/Commands/CancelSubscriptionCommand.cs` (admin cancel):
```csharp
// W1 S3: a POK-billed studio is cancelled on POK until S4 (POK's next renewal would undo a local cancel).
if ((await PokBilledSubscription.LoadAsync(db, command.StudioId, ct)).BilledOnPok)
    throw new ConflictException(PokBilledSubscription.AdminCancelOnPokFirst);
```
Note the admin handler's Stripe call is **best-effort after the local save**. For POK the order must be the
reverse (§2.3 rule 1).

`Pena_e_Arte.Application/Billing/PokSubscriptions/PokBilledSubscription.cs`: the constants `CancelInAppComingSoon`
and `AdminCancelOnPokFirst`, and `LoadAsync` (Active/PastDue + POK ids + billed on the stored POK plan row).

`Pena_e_Arte.Application/Studios/Commands/SuspendStudioCommand.cs`: pauses **Stripe** collection only
(`stripe.PauseCollectionAsync`), best-effort. **A POK-billed studio keeps being charged while suspended today.**

`Pena_e_Arte.Domain/Entities/SubscriptionRefund.cs`: one row per refunded `SubscriptionInvoicePayment` (unique
index), `StripeRefundId`, `StripeInvoiceId` (non-null string), `Amount`, `Currency`, `MonthsUsed`, `AmountPaid`,
`MonthlyReferencePrice`, `Rule`, `InitiatedByUserId`, `AdminReason`, `Status` (`RefundStatus`: Pending, Succeeded,
Failed), `FailureReason`. POK charges are `SubscriptionInvoicePayment` rows with `PokChargeId` set
(`PokChargeRecorder.cs`).

`CancellationQuotes` **filters POK rows out** of the latest-invoice lookup (S3 "smaller ones" note). S4 needs the POK
row for a POK-billed studio's quote.

### 2.3 Rules for every PR in Phase 2

1. **POK first, then local.** For every cancel: call POK; only if POK succeeds, change the local row. If POK throws
   `ServiceUnavailableException` → 503 to the caller, **nothing local changes**. If POK refuses
   (`PokSubscriptionRequestRejectedException`) → 409 with a plain message, nothing local changes, log POK's
   `serverStatusCode` only.
2. **Converge through the existing event path.** After a successful POK cancel, apply the result with the same code
   S3 uses (`PokSubscriptionSync` / re-sync). The later `cancellation_scheduled` and `canceled` webhooks must be
   **idempotent no-ops** when the row already reflects them (no second churn row, no second email). If the local save
   fails after POK succeeded, the reconciliation job and event catch-up must bring the row to the same state. Test
   both.
3. **Refunds are records, not calls.** A POK-billed refund creates a `SubscriptionRefund` with `Method =
   BankTransfer`, `Status = Pending` (= owed). Admin marks it paid (§2.5). Never call Stripe for a POK refund.
4. **The quote rule (O07) stays:** owner and admin confirm the exact quote. The handler rebuilds it and refuses
   (`CancellationQuoteChangedException`) on any mismatch **before** calling POK.
5. Every new command that changes money or access implements `IAuditableCommand` (audit action constants in
   `AuditActions`). Five admin mutations already miss it (D04 note); don't add a sixth.
6. Emails: reuse `SendSubscriptionCancelledNotificationCommand` and `PokBillingEmails`; no client or owner names in
   logs.

### 2.4 PR 2a: cancel on POK, suspension, next-retry date

Branch `feat/w1-s4a-pok-cancel-2026-12-06`. Migration: `AddPokNextRetryAt`.

**Owner cancel, monthly POK-billed** (`CancelMySubscriptionHandler`): replace the 409 with:
- quote: `BillingInterval = "Monthly"`, refund 0, access end = POK's `CurrentPeriodEnd` (from the row; refresh with
  `GetSubscriptionAsync` when the stored period end is in the past or null);
- `pok.CancelSubscriptionAsync(merchant, pokSubscriptionId, atPeriodEnd: true)`; then `CancelAtPeriodEnd = true`;
  status stays Active (or PastDue); no churn row yet (it comes with `canceled` at the period end, S3 path); email
  "Your plan ends on {date}. You keep everything until then. After that the studio moves to the Free plan."
- **Yearly POK-billed: keep refusing in 2a** with a new message (`CancelYearlyComingSoon`: "Cancelling a yearly card
  plan in the app arrives in the next update. Meanwhile write to support and we'll do it for you."). 2b replaces it.

**Keep my plan** (`KeepMySubscriptionHandler`): for a POK-billed studio with `CancelAtPeriodEnd = true`, **refuse
with 409**: "A card plan that's set to end can't be restarted before it ends. After {date}, choose a plan again on
Billing." The frontend hides "Keep my plan" for POK-billed studios (use the `pokBilled` read field from S3), and the
cancel confirm dialog says before confirming: "This can't be undone. You can subscribe again after {date}."
(Benchmark note: Stripe-based apps offer "undo"; POK has no undo endpoint, so this is a **deliberate divergence**
forced by the provider. Say so in the PR.)

**Admin cancel, POK-billed** (`CancelSubscriptionHandler`): replace the 409:
- monthly: POK cancel **immediate** (`atPeriodEnd: false`), then re-sync → Free (D16/D12 path), churn row through the
  sync path only; the quote shows refund 0 and says "Ends now; POK refunds nothing automatically." Override
  `AdminFull` on monthly: **refused in 2a** ("Refunds for card plans arrive in the next update"), allowed in 2b.
- yearly: refused in 2a (same message); 2b builds it.
- The quote endpoint (`AdminCancellationQuotes`) gets a `Provider: "Pok"` field so the admin UI can word it.

**Suspension** (`SuspendStudioHandler`): for a POK-billed studio, after `IsActive = false` is saved:
- `pok.CancelSubscriptionAsync(..., atPeriodEnd: false)`; then re-sync (→ Free). **No refund** (S4-5).
- If POK fails: the suspension stands (the studio is blocked either way). Log **Error** (structured, studio id only),
  and enqueue `PokCancelOnSuspensionJob(studioId)` with Hangfire automatic retries (exponential, cap 10). At the cap
  log Error with a stable message template so the existing alerting picks it up. The admin's suspend response carries
  `pokCancelPending: true` and the admin UI shows "POK will be told again automatically."
- **Unsuspend** does not restart billing: the studio is on Free and subscribes again (Help
  `faq-admin-suspend-effect`).

**Next-retry date** (S4-8):
- `Subscription.PokNextRetryAt` (`DateTime?`, UTC). Set on `subscription.dunning.retry_scheduled` from
  `data.nextRetryAt` (today `ProcessPokSubscriptionEventCommand.cs:132` treats `CardUpdatedEvent or
  RetryScheduledEvent` together: split them). Cleared on `charged` (recovery), `unpaid`, `canceled`, `terminated`,
  and in `FreePlanState`.
- `SubscriptionResponse` gains `pokNextRetryAt` (nullable, ISO). Billing page and the past-due banner: "POK tries
  your card again on {date, studio time zone}." `PastDueReminderJob` emails mention it when known.

**Frontend** (owner Billing, admin subscription detail): cancel dialog for POK (monthly wording, the "can't be undone"
line), hide "Keep my plan" when `pokBilled`, admin dialog wording by `provider`, next-retry line. Loading, error
(503 → "POK isn't answering. Nothing was changed. Try again in a few minutes.") and success states, with tests.

**Tests (2a):** unit: owner monthly POK cancel calls POK with `atPeriodEnd: true` and sets the flag; POK 503 → nothing
changes; POK rejected → 409, nothing changes; quote mismatch → refused before POK; yearly → 409
`CancelYearlyComingSoon`; Keep my plan on POK → 409; admin monthly POK → immediate POK cancel then Free, one churn row
even when the `canceled` webhook arrives afterwards; suspension → POK cancel; suspension with POK down → job enqueued,
suspension saved; `retry_scheduled` sets the date, `charged` clears it. Integration: owner endpoint auth (owner only,
own studio), admin endpoint AdminOnly, tenant isolation (owner A can't cancel studio B). Frontend: dialog states,
hidden Keep button, next-retry line.

**Help (2a, definition of done):**
- `helpContent.ts`: `owner-billing` (cancel a card plan: ends at period end, can't be undone, subscribe again after;
  "POK tries again on {date}"), `owner-subscribe` (one line: how cancelling works on card plans),
  `admin-cancel-subscription` (replace the "cancel in POK Business, then Re-sync" steps with the in-app cancel;
  keep Re-sync as the fallback when POK was down), `admin-suspend-studio` and `faq-admin-suspend-effect` (suspension
  cancels the card plan at once, no refund, the studio subscribes again after unsuspension).
- Manual: `#owner-billing`, `#admin-subscriptions` (and the suspension paragraph wherever the manual describes it;
  find it with a search for "Suspend").
- Tours: check `ownerTour.ts` and `adminTour.ts` for a step on the billing cancel button; if the selector still
  matches, no change; say which you checked.
- `PokBilledSubscription.CancelInAppComingSoon` and `AdminCancelOnPokFirst`: delete them once nothing uses them, or
  keep `AdminCancelOnPokFirst`'s Re-sync wording for the POK-down fallback.

**Benchmark:** Vagaro lets the owner cancel online from Settings > Manage Subscription without calling support (cite
schedulingkit.com/how-to-cancel/vagaro in the PR); Stripe-based SaaS show the next retry date in dunning. Divergence:
no undo (provider limit).

### 2.5 PR 2b: bank-transfer refunds, yearly cancel, admin "Refunds to pay"

Branch `feat/w1-s4b-bank-transfer-refunds-2026-12-06`. Migration: `AddSubscriptionRefundMethod`.

**Schema (`SubscriptionRefund`):**
- `Method` (`RefundMethod` enum: `Stripe`, `BankTransfer`; existing rows `Stripe`, default in the migration).
- `PaidAt` (`DateTime?`), `PaidByUserId` (`Guid?`), `TransferReference` (`string?`, max 64; validator: required to
  mark paid; reject anything that looks like an IBAN (`^[A-Z]{2}\d{2}[A-Z0-9]{10,30}$` after removing spaces) with
  "Enter the transfer's reference, not an account number").
- `StripeInvoiceId` stays non-null: write `""` for POK rows (as today's type requires) and document it.
- For a bank transfer, `Status = Pending` means **owed**, `Succeeded` means **paid**. `Failed` is not used.

**Yearly cancel, POK-billed (owner and admin):**
- `CancellationQuotes`: include the studio's latest **POK** `SubscriptionInvoicePayment` when the studio is POK-billed
  (keep filtering POK rows for Stripe studios). The formula is unchanged (`YearlyRefundCalculator`, monthly price at
  purchase = the row's `MonthlyReferencePrice`; S5a set the offer's monthly price as the reference for offer plans).
- Handler: quote check → `pok.CancelSubscriptionAsync(..., atPeriodEnd: false)` → re-sync (→ Free, access ends now,
  S4-2) → `SubscriptionRefund { Method = BankTransfer, Status = Pending, Rule = YearlyFormula | AdminFull | AdminNone }`
  (an `AdminNone` row is written as today, for the record). One row per invoice payment (the unique index holds).
- Owner email and Billing: "Refund of {amount} owed. We pay it by bank transfer; our support team will contact you
  for the account to send it to." (§0.3 item 1: **no bank details in the app**.) If Terms §8(f) states a deadline,
  quote it from the published Terms; if not, state none.

**Admin "Refunds to pay":** extend the existing admin failed-refunds page (Help `admin-failed-refunds`) into
"Refunds": tabs **To pay** (BankTransfer Pending), **Paid** (last 90 days), **Failed** (today's Stripe failures).
Action **Mark as paid**: confirm dialog with studio, amount, currency; required reference; `MarkRefundPaidCommand`
(AdminOnly, `IAuditableCommand`, idempotent: a paid row can't be paid again). Admin dashboard: a count of refunds to
pay (and its age in days) next to the existing failed-refunds figure. Platform stats "Refunds this month" keep
counting by `CreatedAt`; add "Owed" separately so owed money isn't counted as paid.

**Admin override on POK monthly:** now allowed: `AdminFull` → owed refund of the last charge, `AdminNone` → recorded
no-refund row.

**Tests (2b):** formula with a POK row; offer-plan reference price; one refund per invoice; mark paid needs reference,
rejects IBAN-like text, is AdminOnly and audited; owner sees "owed"; dashboard counts; owed not counted as paid;
Stripe path unchanged (existing tests stay green).

**Help (2b):** `owner-billing` (yearly cancel on card plans: the refund rule, paid by bank transfer, support contacts
you), `faq-client-cancel-refund` only if it covers studio subscriptions (check; if it's the client's deposit FAQ,
no change), `admin-cancel-subscription` (yearly on POK), `admin-failed-refunds` (renamed section "Refunds": to pay,
mark as paid, reference rule). Manual: `#owner-billing`, `#admin-subscriptions` and the admin refunds section.
Tours: `adminTour.ts` if it points at the failed-refunds card (check the selector).

**Benchmark:** B2B SaaS back offices (Stripe Billing, Chargebee) keep refunds as tracked records with a status and an
audit trail; refunds owed outside the processor are tracked the same way. Divergence: manual bank transfer (POK has
no subscription refund endpoint).

### 2.6 PR 2c: plan changes on POK (upgrade now, downgrade at period end)

Branch `feat/w1-s4c-pok-plan-change-2026-12-06`. Migration only if a column is needed (`Subscription.PendingPokPlanId`
or reuse `PendingPlanId` + `PendingBillingInterval`; prefer reuse, say which).

**Upgrade (D15), POK-billed:** owner picks a higher plan (or monthly → yearly):
1. Quote: new plan price (POK charges it in full at checkout) + **unused-days refund owed** on the current charge
   (§0.3 item 2 formula; yearly current plan → the yearly rule instead).
2. Start a **new** POK checkout for the new plan (`CreatePokSubscriptionCheckoutCommand` in an "upgrade" mode that
   allows an Active POK studio; read that handler: today it refuses Active with a Stripe id and cancels an existing
   *pending* POK subscription at line ~162; don't let it cancel the *active* one).
3. **Only when the new subscription is active** (finalize/`charged`): cancel the old POK subscription immediately,
   record the unused-days refund owed (`Method = BankTransfer`, `Rule` = new value `UpgradeUnusedDays`), revenue row
   type `Expansion` (MRR delta), switch the studio's plan. If the owner abandons the checkout, nothing changes.
4. Idempotent against the old subscription's `canceled` webhook (no Free drop, no churn row; this is an upgrade).
   **The critical test:** the old subscription's `canceled` event arriving after the switch must not drop the
   studio to Free.

**Downgrade and yearly → monthly (S4-4):** at period end only:
1. POK cancel the current subscription `atPeriodEnd: true`; store the chosen plan as pending; `CancelAtPeriodEnd =
   true`.
2. At the period end the studio drops to Free (S3 path). Billing shows a card "Your {plan} is ready: confirm with your
   card" that starts the pending plan's POK checkout; emails 7 days before, 1 day before and on the day.
3. "Cancel the change" before the end: refused like Keep my plan (POK can't undo); explain in the dialog first.
4. **Benchmark gap, flagged:** Fresha/Vagaro-class apps switch plans without re-entering a card. POK's saved-card
   charge (`confirm-with-card`) isn't in `IPokSubscriptionClient` and isn't verified, so the owner re-confirms with a
   card. Spec the automation in §16 (S4-auto), don't build it.

**Tests (2c):** upgrade quote; checkout in upgrade mode; old cancelled only after new active; abandoned checkout
changes nothing; old `canceled` event after switch doesn't drop to Free; downgrade scheduled; drop to Free at end then
pending card; reminder emails; ALL rounding (whole lek).

**Help (2c):** `owner-billing` (change plan on a card plan: upgrade now with unused days refunded by bank transfer;
downgrade at the period end, then confirm with your card), `owner-subscribe`. Manual `#owner-billing`. Tours: no new
step unless `ownerTour.ts` points at the plan picker; check and say.

### 2.7 PR 2d: first-month refund (D21), dormant

Branch `feat/w1-s4d-first-month-refund-2026-12-06`.

- Config `Billing:FirstMonthRefund:Enabled` (default **false** in every environment; not a secret). Read through an
  options class like `LaunchOffer`.
- When on: a POK-billed studio cancelling during its **first paid period** (its first POK `SubscriptionInvoicePayment`
  is the latest and no refund exists for the studio with `Rule = FirstMonth`) gets a full refund owed of that charge,
  `Rule = FirstMonth` (new `RefundRule` value; today the enum is `YearlyFormula`, `AdminFull`, `AdminNone`),
  **once per studio** (enforce with a filtered unique index or a check in the handler plus a test
  for the race), and access ends now (→ Free). Monthly and yearly both (yearly: the first charge in full, instead of
  the formula, since D21 says "first paid month… unconditionally": **flag this reading** in the report).
- When off: no change in behaviour and **no Help text** (nothing user-visible). The switch-on PR (after L12) adds the
  Help lines: put the exact draft lines for `owner-billing` and the manual in the report so that PR is copy only.
- Tests: off = unchanged; on = refund owed once; second cancel after resubscribing = no second first-month refund.

**Staging check (all of Phase 2):** if POK staging has a POK-billed test studio from the 4 Dec §9 run, use the API to
cancel at period end and confirm the webhook path end to end (log the event ids, 8 chars, in the report). **If it
needs a new checkout with card entry and 3-D Secure, don't do it** (§0.3 item 5): write the 10-minute check for Phi
(steps, expected results) in the report instead.

**Architecture docs (Phase 2):** Decisions Log entry "W1 S4" (S4-1…S4-9, the bank-transfer model, the no-undo
divergence, the formula reading for upgrades, D21 dormant); Feature Module Map rows for the new commands and the
admin Refunds page; the runbook (`docs/` W1 runbook, if it lists S4 as missing) updated.

---

## Phase 3. W6: monthly owner report, automated (D27, E21)

**Worktree** `wt-p3`, branch `feat/w6-owner-monthly-report-2026-12-06`. Migration `AddOwnerMonthlyReports`. **Merge
on green.**

### 3.1 What it is (decided)

Each month every owner gets a short report **in the app and by email**: **deposits kept** when clients didn't show
up or cancelled late (count and amount), **bookings made outside opening hours**, **reminders sent**. **Recorded
numbers only, no estimates** (`finance\from-finance\questions-for-engineering-2026-11-14.md` E21;
`pricing-recommendation-2026-11-14.md` §13.9; D27 "automated before launch").

### 3.2 Build

- **Entity** `OwnerMonthlyReport` (`TenantEntity`): `StudioId`, `Month` (first day of the month, studio time zone,
  stored as a date), `DepositsKeptCount`, `DepositsKeptAmount` (decimal), `Currency` (studio currency),
  `AfterHoursBookingsCount`, `RemindersSentSms`, `RemindersSentEmail`, `GeneratedAt`, `EmailedAt?`. Unique
  (`StudioId`, `Month`). The numbers are computed once and stored, so the email and the app always agree and a
  re-run doesn't change history (re-generation only through an admin re-run that overwrites with an audit row).
- **Definitions** (write them into the report's footnote and the Help article word for word):
  - Deposits kept = appointments of the month whose deposit ended `DepositStatus.Forfeited` (no-show or late
    cancellation, `CancellationOutcome` → `DepositKept`), amount = the retained amount
    (`Payment.RetainedAmount()` as `GetRevenueSummaryQuery` uses it), in the studio currency; other currencies are
    excluded and counted, as the revenue summary does. **Find the timestamp the forfeiture happened** (status change
    time); if none is stored, use the appointment's date and say so in the footnote.
  - Outside opening hours = appointments **created by a client or guest** (not staff) whose `CreatedAt`, in the
    studio's time zone, falls outside that weekday's `StudioHours` (closed days count as outside).
  - Reminders sent = `NotificationLog` rows with `IsSuccess` and `SentAt` in the month, of the reminder kinds (find
    the discriminator; split SMS/email).
- **Job** `OwnerMonthlyReportJob`, recurring, the 1st of each month at **08:00 Europe/Tirane** (register in
  `Program.cs` inside the `isOneTimeSetupRun` block, like `IndustryReportJob` with `Cron.Monthly()`; use a time zone
  option). Follow `IndustryReportJob`'s cross-tenant pattern. **If it needs a new `IgnoreQueryFilters()`**, add the
  row to the architecture.md table in the same PR (job, read-only aggregates, per studio).
- **Who gets it:** owners of active (not suspended) studios with **at least one appointment in the month**. A studio
  with nothing gets no email (an all-zero email reads as a reproach): Desktop's call, flag it in the report.
- **Email:** owner's email, studio currency formatting (ALL whole lek), the three numbers, a link to Reports. No
  client names. Opt-out: a toggle "Monthly summary email" in the owner's notification settings (default on); the
  in-app report is always there.
- **In app:** owner Reports page (`owner-reports`): a "Monthly summary" card with the last 12 months (empty state:
  "Your first summary arrives on the 1st of next month."), loading and error states. `GET
  /api/v1/reports/monthly-summaries` (owner policy, tenant-filtered, MediatR query + validator).
- **Admin:** `POST /api/v1/platform/reports/owner-monthly/{month}/rerun` (AdminOnly, audited, idempotent per studio).

### 3.3 Tests

Unit: each definition (forfeited counted, refunded not; staff-created booking not after-hours; closed day counts;
time zone edge at midnight Tirane); no activity → no email; opt-out → no email, report still stored; idempotent
re-run. Integration: endpoint auth, tenant isolation. Frontend: card states.

### 3.4 Help, benchmark, docs

- Help: **new article** `owner-monthly-summary` in `helpContent.ts` (what each number means, the definitions, when it
  arrives, how to turn the email off); cross-link from `owner-reports` and `owner-dashboard`. Manual: new
  subsection under `#owner-reports`. Tours: `ownerTour.ts`: **add no step** (a once-a-month card doesn't need one);
  say so.
- Benchmark: Fresha sends a daily, weekly or monthly snapshot of the key numbers so owners stay informed **without
  logging in** (fresha.com/blog/whats-new); Skio's monthly performance email works the same way with a choice of
  recipients. Divergence: TattooOS reports value proofs (deposits kept, after-hours bookings, reminders) rather than
  sales totals, by design (D27).
- Decisions Log: "W6 monthly owner report".

---

## Phase 4. Production: TD8 check, then TD9 clean-up

Ops phase plus one small PR. Run it while Phase 2/3 PRs wait for CI.

### 4.1 TD8: the legacy artist-invite overload

At `b678a65f`, `Pena_e_Arte.Infrastructure/Jobs/SendArtistInviteJob.cs:53` still has:
```csharp
public Task SendAsync(string email, string firstName, Guid studioId, bool isRejoiningArtist = false, CancellationToken ct = default) =>
```
It puts an **email and a first name into Hangfire job arguments**, so any stored job keeps PII in Hangfire storage.

1. **Read-only production query** (pre-approved), from the read-only pod/user as before: count Hangfire jobs (any
   state: scheduled, enqueued, processing, failed, and succeeded still retained) whose invocation data names
   `SendArtistInviteJob` and the 4-argument `SendAsync(String, String, Guid, Boolean…)` signature. Counts and job
   states only; **don't print arguments**.
2. **If 0:** PR `chore/remove-legacy-invite-overload-2026-12-06`: delete the overload and its test, merge on green.
3. **If > 0:** don't delete. Report the count and states. For failed/succeeded retained jobs, the PII sits in
   storage: list them by job id (report only) as a follow-up for Phi (deleting Hangfire jobs is a production write
   outside §0.2).

### 4.2 TD9: test data on production

Source of truth: `claude-shared\go-live-production-cleanup.md`. **Re-read it first.** In scope (pre-approved): rows
**1** (3 test card payments, ALL 100 each, Refunded, 28 Oct), **2** (the test appointments behind the 4 guest-pending
attachment objects: rows first, then the objects), **4** (feedback report `46fd10a8`), **8** (1 traffic event by
visitor id). **Out of scope:** row 3 (portfolio objects: check whether `OrphanedObjectSweepJob` quarantined them;
report only), row 5 (demo studio: §0.3), rows 6, 7, 9 (resolved or not data).

For each row, in this order:
1. **Count** with a read-only query, matching the row's description exactly (ids, dates, amounts). Write the count and
   the ids (full ids are fine in the report, never in the repo).
2. **Back up** the exact rows (and dependent rows: payments → their ledger/audit references; appointments →
   attachments, consent, intake, notifications) as SQL `INSERT`s to
   `claude-shared\prod-cleanup-backup-2026-12-06\row<N>.sql`. Objects (row 2): copy to a backup prefix in the bucket
   or download to the same folder. The backups contain no real customer data (test rows), but **check**: if any row
   carries a real person's name, email or phone, stop for that row and report.
3. **Delete** in one transaction per row, with `DELETE … WHERE id IN (…)` using the counted ids only. **If the
   affected-row count differs from step 1, roll back and stop the run** (§0.5).
4. Mark the row **DONE {date time} Paris** in `go-live-production-cleanup.md` (that file says: mark, never remove),
   one `log.md` line per row.
5. Re-check the dependent views: admin platform stats, the studio's revenue summary (test payments gone), the orphan
   sweep's next run for row 2's objects.

---

## Phase 5. Vault: a sealed signal outside Hangfire (TD11, new)

**Worktree** `wt-p5`, branch `fix/vault-sealed-alert-2026-12-06`. **Merge on green.**

At `b678a65f`, `k8s/base/vault-statefulset.yaml`:
```yaml
# No readinessProbe override — Vault's own default behavior (sealed = not ready)
# is the correct signal here. Do not mark this pod ready before it's unsealed.
readinessProbe:
  httpGet:
    path: /v1/sys/health?standbyok=true&sealedcode=200&uninitcode=200
```
`sealedcode=200` makes a **sealed Vault report ready**, the opposite of what the comment says (clean-up row 7:
"Vault reads `1/1 Running` while sealed"). The only seal signal today is `VaultHealthCheckJob`, a Hangfire job, so an
incident that also stops Hangfire has no signal.

1. **Don't change the probe in this run.** Making sealed = not ready changes rollout behaviour (the StatefulSet would
   wait for a manual unseal on every restart) and Service routing. That's a decision; spec it in §16 (TD11-probe).
2. **Fix the comment** to say what the probe actually does and why (sealed reports ready so the pod isn't killed;
   sealed state is watched by the alert below). Changing only a comment doesn't change the applied spec, so no
   vault-0 restart. **Verify with `kubectl diff` (or the CD dry run) that the StatefulSet spec is unchanged** before
   merging; if anything in the pod template changes, park (a restart seals Vault).
3. **Add an alert that doesn't depend on Hangfire:** in the existing Grafana alert rules (the six that cover
   readiness, 5xx, Hangfire, Vault, DB timeouts, migrations: find where they're defined in the repo), add "Vault
   sealed" from a source outside the app: Vault's own `/v1/sys/health` scraped by the monitoring stack (a blackbox
   probe or Vault's Prometheus metric `vault_core_unsealed` if telemetry is on). If neither exists without a new
   component, park this step and spec it in §16.
4. Help: no change (ops). Runbook: add "Vault sealed alert: what it means, how to unseal" next to the existing unseal
   steps. Decisions Log entry.

---

## Phase 6. Public pages follow-up bundle (FU1, FU2, FU3, FU8, FU11, FU12, W8)

**Worktree** `wt-p6`, branch `fix/public-pages-followups-2026-12-06`. Frontend only. **Merge on green.**

| Row | Today (re-measure at live main) | Target |
|---|---|---|
| FU1 | Public header nav links 32px tall. **The board cites WCAG 2.5.8; 2.5.8 (AA) needs 24×24, so 32 passes it. 44px is 2.5.5 (AAA) and the app's own `min-h-11` standard** | 44px hit area (`min-h-11`, padding, not font size) on the public header links and the account menu items (`PublicPageHeader.tsx`). Correct the WCAG reference in the PR and the board note |
| FU2 | At 320px / 200% text: `/s/<slug>` studio h1, an artist name, "Sign in to leave a review" overflow. The `/` part ("See how it works for studios") is gone since LP3 (#545); re-check `/` anyway | No horizontal scroll at 320px / 200% on `/`, `/s/<slug>`, `/a/<slug>` (or the artist route): `min-w-0`, `break-words`/`overflow-wrap:anywhere` on long names, wrapping buttons |
| FU11 | `/pricing` plan cards: `scrollWidth` 413 at 320px / 200%; the price (`€22`, `ALL 2,000`, no-break space) can't break | `min-w-0` on the card, a smaller price size under ~360px, or allow the currency to wrap above the amount; **never break inside the number** |
| FU12 (new) | `buttonVariants({ wrapLabel: true })` without `cn()` never wraps (Tailwind emits `whitespace-nowrap` after `whitespace-normal`; Code's 15:14 report). Still raw: `MarketingCtaRow.tsx:6-7` (`PRIMARY_LINK`, `SECONDARY_LINK`) and `PortfolioFeed.tsx:652` ("Show all styles") | Wrap each in `cn(...)` as `/` does; one unit test pinning that the class list contains no `whitespace-nowrap` when `wrapLabel` is on. Better: fix it once in `button.tsx` (`buttonVariants` returns `cn`-merged classes) if that doesn't change other snapshots; say which you chose |
| FU3 | Raw `violet-*` classes remain: `DiscoverPage.tsx` (9), `PortfolioFeed.tsx` (6), `ArtistPortfolioPage.tsx` (4), `NotFoundPage.tsx` (1) | Tokens (`primary`, `ring`, `accent`…) as LP3 did in `PublicPageHeader.tsx`; re-run the axe scans (contrast) on Discover and the portfolio pages |
| FU8 | `data-theme="public"` is set by `PublicContentLayout` only; Discover and the portfolio pages may render outside it | Audit which public routes render outside `PublicContentLayout` and give them the same scope (or move them into it). Screenshot before/after in the PR |
| W8 | Help doesn't advise keeping POK auto-withdraw off | Add to the owner's POK connection article (find it: search `helpContent.ts` for "POK" and "withdraw"): keep automatic withdrawal off so a refund never meets an empty balance (POK question Q24 is open: say "until POK confirms how refunds work with automatic withdrawal"). Manual: same section. **Structure only**; the wording polish is Marketing's (flag) |

- Tests: e2e min-content checks at 320px / 200% for `/`, `/pricing`, `/s/<slug>`, Discover (`scrollWidth <=
  clientWidth`), as LP3's e2e does; unit test for FU12; axe scans pass.
- Help: W8 as above; the others have no Help change (visual fixes). Tours: none (no selector changes; check
  `headerFold.ts` still matches the header after FU1).
- Benchmark: Fresha and Booksy public pages reflow at 320px with no sideways scroll; 44px targets match Apple HIG and
  the app's own standard.
- Commit `fix(public): 44px header targets, 320px/200% reflow, wrapLabel via cn, tokens, public theme scope, W8 help`.

---

## Phase 7. Test infrastructure (FU6, TD4, TD5)

Two PRs. **Merge on green.**

### 7.1 PR `test/di-boot-and-shared-db-fixture-2026-12-06` (FU6 + TD4)

- **FU6:** a `WebApplicationFactory<Program>` boot test that builds the real host with the test configuration and
  **resolves every registered MediatR handler, validator, hosted service and Hangfire job type** from the container
  (enumerate the assemblies; `GetRequiredService` each). It fails CI when a registration is missing (#538's hand-built
  host hid one). Two WAF tests already exist (`tests/Pena_e_Arte.IntegrationTests/Startup/MigrationsApplyOnStartupTests.cs`,
  `StripeHealthCheckRegistrationTests.cs`): reuse their setup.
- **TD4:** count the test projects' self-built contexts with **your** definition (Code's list says "about 30"; Desktop's
  narrower grep found 1 class deriving from a DbContext and 11 files constructing one by hand: reconcile and put both
  numbers in the report). Move them to **one** shared fixture per kind (unit: `FakeDbContext.Create()`-style;
  integration: the existing `DatabaseFixture`), so the EF version and model configuration come from one place. Don't
  rewrite assertions. If a test needs its own model, leave it and list it.
- **TD3 part (pin):** one test project references `Microsoft.EntityFrameworkCore.InMemory` **10.0.15** while the app
  is on EF Core `9.*` with Pomelo `9.0.0`. Pin it to the app's 9.x line (same version source as the app). That's a
  version change of an existing package (allowed here).
- Help: none (tests). Benchmark: n/a.

### 7.2 PR `test/register-studio-page-speed-2026-12-06` (TD5)

`RegisterStudioPage` tests re-render once per keystroke. Code recorded three fix options in its memory: pick the one
that **doesn't change the component's behaviour** (for tests: `userEvent.setup({ delay: null })` and `user.paste()`
for long fields instead of `type()`; for the component: only if it re-renders the whole form per keystroke, localise
the state). Measure the test file's run time before and after (report both).

---

## Phase 8. Ledger idempotency and rating follow-ups (PB8, PB7)

### 8.1 PR `fix/revenue-ledger-idempotency-2026-12-06` (PB8). Migration. **Merge on green.**

- The revenue ledger (`RevenueEventRecorder`) can write duplicate rows under concurrency; they're collapsed at query
  time. Known case: an old grace job and the sweep ending the same grace period in the same second both write a churn
  row, because the synthetic keys differ by `Source`
  (`claude-shared\handoffs\code-instructions-for-desktop-subscription-reconciliation-2026-11-29.md` (b)).
- Fix: an idempotency key that **doesn't include `Source`**: (`SubscriptionId`, `Type`, effective period or event key),
  unique index; the recorder catches the duplicate-key error and treats it as done (log Information, not Warning).
- **Migration safety:** production may already hold duplicates. Before adding the index: a read-only count of
  would-be duplicates (pre-approved); the migration must not fail on them. If duplicates exist, keep the earliest per
  key and **move** (not delete) the rest into a `revenue_events_duplicates_2026_12` table in the same migration, so
  nothing is lost; MRR must read the same before and after (test with a fixture holding duplicates).
- Tests: concurrent double write → one row; MRR unchanged on the duplicate fixture.

### 8.2 PR `fix/rating-followups-2026-12-06` (PB7). **Merge on green.**

From Code's memory (not re-checked by Desktop): (1) the feed lightbox is **index-addressed** (it should address items
by id, so a new item arriving or a filter change doesn't open the wrong image), (2) the admin rating is **rounded
twice** (round once, at display), (3) `PlanLimitService` feeds a **snapshot** (read the live value, or document why
the snapshot is correct). Locate each (`git grep` "lightbox", `Math.Round` near rating, `PlanLimitService`), fix,
test. If one turns out not to be a defect, say so and skip it.
- Help: none unless the lightbox URL changes (then `client-*` portfolio article: no wording change needed; say so).

---

## Phase 9. Client adds reference images after booking + readiness reminders (PB1, PB2)

**Worktree** `wt-p9`, branch `feat/client-reference-images-and-readiness-reminders-2026-12-06`. Migration if needed.
**Merge on green.**

### 9.1 Current state

- `AppointmentAttachment` rows are created only in `CreateAppointmentCommand` (Code's ✔ check at `dbc90ab8`).
- `Pena_e_Arte.Domain/Services/AppointmentReadiness.cs`: requirements `DepositPaid`, `IntakeForm`, `ConsentForm`,
  `ReferenceImage`; a `ReadinessItem.Available` is "false for a requirement the app has no client path for", which is
  today's `ReferenceImage` after booking. Readiness is advisory and never blocks.

### 9.2 Build (PB1)

- `POST /api/v1/client/appointments/{id}/attachments/presign` and `POST …/attachments` (confirm): client policy;
  **404** unless the appointment belongs to the signed-in client and is **Pending or Confirmed** and not in the past;
  same content types, size limit and count limit as booking attachments (find the booking validator and reuse its
  constants, don't duplicate them); reuse the R2 presign service and key prefix booking uses (the presign route
  accepts a caller-chosen folder today (22 Nov finding): **the new route must fix the folder server-side**).
- `AppointmentReadinessReader`: `ReferenceImage` becomes `Available = true` for the client while the appointment is
  Pending/Confirmed.
- Notify the assigned artist (in-app notification, existing pattern) "New reference image from your client" without
  the client's name in logs.
- Client UI: on the client's appointment page (`client-appointment-page` in the manual), an "Add reference images"
  control with upload progress, remove-before-confirm, limit reached, error and success states; the readiness
  checklist links to it.

### 9.3 Build (PB2)

- `ReadinessReminderJob`: once a day (09:00 Europe/Tirane), for appointments **48 hours ahead** (± the job window) that
  are Confirmed and have outstanding **available** readiness items: one **email** per appointment (not SMS, so no
  plan allowance is used) listing what's missing with links. Once per appointment (store `ReadinessReminderSentAt`
  on the appointment, or a `NotificationLog` check by `SentAt` per Phase 1's rule).
- Studio setting "Remind clients to get ready (48 h before)", default **on**, in the studio's notification settings.
- Skip if every outstanding item has `Available = false`.

### 9.4 Tests, Help, benchmark

- Tests: ownership 404 (another client's appointment, a past one, a Cancelled one); limits; folder fixed
  server-side; readiness flips; reminder sent once, not when ready, not when the setting is off, not for unavailable
  items; time zone edge.
- Help: `client-my-bookings` and the client appointment article (add images after booking; the reminder email),
  `client-book-appointment` (one line: you can add images later), `artist-appointment-detail` (new image
  notification), the owner's notification-settings article (the new toggle: find it). Manual: `#client-appointment-page`,
  `#client-my-bookings`, `#artist-appointment-detail`. Tours: `clientTour.ts`: if a step targets the appointment page,
  check the selector; no new step needed (say why).
- Benchmark: Mangomint lets clients upload up to three inspiration photos when booking and shows them in the
  appointment details; Kitomba lets clients add photos when booking **or later** from their account. Fresha's forms
  are completed before the appointment, with reminders.

---

## Phase 10. Per-device sessions, hashed refresh tokens, "Signed-in devices" (PB3)

**Worktree** `wt-p10`, branch `feat/per-device-sessions-2026-12-06`. Migration `AddUserSessions`. Auth: **merge on
green** (pre-approved), but run the full suite plus a staging sign-in check (§10.4) before merging.

### 10.1 Current code (`Pena_e_Arte.Infrastructure/Services/IdentityService.cs`, `b678a65f`)

```csharp
// One refresh token per user, replaced on every sign-in and renewal. ...
await userManager.SetAuthenticationTokenAsync(user, "App", "RefreshToken", refreshToken);
...
string? stored = await userManager.GetAuthenticationTokenAsync(user, "App", "RefreshToken");
if (stored != refreshToken) return (false, null, null, "Invalid refresh token.");
```

Three problems: signing in on a second device signs the first out (Phi deferred the fix 22 Oct, now unparked); the
token is **stored in clear** in `AspNetUserTokens`; the comparison isn't constant-time.

### 10.2 Build

- **Entity** `UserSession` (not tenant-scoped; per user): `Id`, `UserId`, `TokenHash` (SHA-256 of the random part,
  base64), `CreatedAt`, `LastUsedAt`, `ExpiresAt` (sliding, `Jwt:RefreshTokenExpiryDays`, default 30, as today),
  `DeviceLabel` (parsed from User-Agent: browser + OS, e.g. "Chrome on Windows"; max 64), `IpPrefix` (first two IPv4
  octets / first 3 IPv6 groups only; **never logged**), `RevokedAt?`. Index on `UserId`, unique on `TokenHash`.
- **Token format** `{sessionId}.{random}`; lookup by session id, compare hashes with
  `CryptographicOperations.FixedTimeEquals`. **Rotation** on every refresh (new random, same session). **Reuse
  detection:** a refresh with an old token of a live session revokes that session (token theft signal) and logs a
  Warning with user id and session id only.
- **Migration path:** old single tokens keep working **once**: if the token has the old `{userId}.{random}` form and
  matches the stored `AspNetUserTokens` value, create a session from it and return a new-format token; then delete
  the old token. Nobody gets signed out by the deploy.
- **Sign-in** creates a session (no longer replaces other devices). **Sign-out** revokes the current session.
  **Password change / reset** revokes all other sessions (keep the current one on change; all on reset). **Account
  deletion** and **suspension** revoke all (check the existing flows: suspension already blocks logins; revoking
  sessions makes it immediate).
- **Endpoints** (any signed-in role): `GET /api/v1/auth/sessions` (this user's live sessions: device, approximate
  place as the IP prefix only if shown at all (prefer "last active" + device only), created, last active, `current`
  flag), `DELETE /api/v1/auth/sessions/{id}`, `POST /api/v1/auth/sessions/revoke-others`. MediatR + validators;
  users can only see and revoke their own.
- **UI:** "Signed-in devices" in each role's account/profile page (client profile, artist/owner account settings,
  admin): list, "Sign out" per row, "Sign out of all other devices" with a confirm; loading/error/empty states.
- **Cleanup:** expired and revoked sessions older than 30 days deleted by the existing `RetentionPurgeJob` (add a
  step) or a small job.
- Rate limits: the existing auth rate limits apply to refresh; keep them in Redis (CLAUDE.md: no in-memory state).

### 10.3 Tests

Two devices stay signed in; revoke one → its refresh fails, the other works; revoke-others; reuse detection revokes;
legacy token migrates once; password reset revokes all; hashes stored, never the token; constant-time compare used;
user A can't list or revoke user B's sessions; no IP or token in logs (a log-capture test).

### 10.4 Staging check, Help, benchmark

- After CI is green and before merging: deploy the branch's image to **staging** if CD supports branch deploys;
  otherwise merge, then immediately sign in on staging/production with two browsers and confirm both stay signed in
  and revoke works. If sign-in breaks, revert at once (§0.2).
- Help: new FAQ `faq-signed-in-devices` (what it shows, signing out other devices, when to use it); update
  `faq-stay-signed-in` (several devices now stay signed in; the 30-day rule unchanged), `client-change-password` and
  `faq-forgot-password` (other devices are signed out). Manual: the account/security paragraphs for each role (search
  "signed in" and "password"). Tours: none (account pages aren't in tours; check).
- Benchmark: Stripe's dashboard lists login sessions with location, IP and time and has "Sign out all other
  sessions"; Square offers "Sign out everywhere". Divergence: TattooOS shows device and last activity, not full IPs
  (data minimisation).

---

## Phase 11. Quick search (Ctrl K / ⌘K) for staff (PB4)

**Worktree** `wt-p11`, branch `feat/quick-search-2026-12-06`. **Merge on green.**

Scope (Desktop's decision, since "scope undecided"; flag in the report): **owner and artist** (and admin for studios),
not clients or guests.

- **Open:** Ctrl K / ⌘K anywhere in the signed-in app, and a search button in the app header (for touch). A keyboard
  listener is an approved `useEffect` use (DOM listener). `Esc` closes; focus returns to the trigger.
- **Results** (debounced 200 ms, min 2 characters), grouped: **Clients** (name, phone last 4, email masked), **Upcoming
  appointments** (client name + date), **Pages** (static list of the role's routes: Today, Schedule, Clients,
  Reports, Billing, Settings, Help…, filtered client-side), **Help articles** (reuse the existing Help search). Admin:
  **Studios** by name.
- **Backend:** reuse existing list endpoints with a `q` filter where they exist (find the clients list query; if it
  has no `q`, add one there). If a combined endpoint is cleaner: `GET /api/v1/search?q=` (owner/artist policy,
  tenant-filtered, artist sees only what the artist can see today: **mirror the existing visibility rules, don't
  widen them**), max 5 per group, MediatR query + validator (`q` 2–64 chars).
- **Accessibility:** ARIA combobox/listbox pattern, arrow keys, Enter opens, `aria-activedescendant`, announced
  counts, 44px rows, works with screen readers (test with the axe scan + a keyboard e2e).
- Tests: shortcut opens, groups, artist can't see another artist's private clients if that's today's rule, empty
  ("No matches for '…'"), error, loading; backend auth and tenant isolation.
- Help: new article `staff-quick-search` (shortcut, what it finds), linked from `owner-dashboard` and the artist home
  article. Manual: a short section under the owner and artist intros. Tours: `ownerTour.ts` and `artistTour.ts`:
  **add one step** pointing at the header search button ("Press Ctrl K to find a client or page"), placed after the
  navigation step; update the tour tests.
- Benchmark: command palettes are standard in B2B tools (Linear, GitHub, Slack: Ctrl/⌘K); booking apps (Fresha,
  Vagaro) put a global client search in the header. TattooOS combines both.

---

## Phase 12. Database restore drill and trusted-sources inventory (TD1, part)

Ops only, no app code. Results go in the report and in `docs/` (a runbook section in Phase 14's docs PR).

1. **Restore drill (pre-approved spend, a few dollars at most):** restore the production DigitalOcean MySQL's latest
   backup into a **new temporary cluster** (smallest size, same region), using `doctl` if the session has it
   (`doctl databases …`); if the session has no DO access, park and write the exact steps for Phi. Then: connect
   read-only, check the migrations history table matches main, count rows in 5 key tables against production's counts
   (read-only), time the whole restore. **Destroy the temporary cluster** the same hour and confirm it's gone. Report
   the time to restore and the backup's age (that's the RPO/RTO the company actually has).
2. **Trusted sources inventory (read-only):** list who connects to the production database today (cluster's connection
   list / `information_schema.processlist` from the read-only user; group by host only, no queries printed). If every
   legitimate client is the production node, the staging node or the migration Job (same node), **write the exact
   trusted-sources change** for Phi but **don't apply it** (locking out a client Desktop doesn't know about is a
   production outage). Spec in §16.
3. **Billing alert:** if `doctl` can set one, set a monthly billing alert at **$60** (today's DO bill is about $30;
   D17) and report it; otherwise write the dashboard steps for Phi.
4. Standby node and splitting staging off the production cluster: **spec only** (§16), because they add a recurring
   monthly cost (a Finance decision).

---

## Phase 13. Small conditionals (TD10, TD2, TD7)

One PR for the repo changes (`chore/small-conditionals-2026-12-06`), plus ops checks.

- **TD10 AGENTS.md:** it's **tracked** at `dbc90ab8` (last changed in `4ce3a1a7`), not untracked as Code's list says.
  Bring it in line with `CLAUDE.md` (the Codex mirror: same non-negotiable rules 1–7, same "never do" list); its
  marketing section: remove product claims that aren't true today (compare against the live pricing page and Help),
  and mark anything left as "unreviewed by marketing". Doc only.
- **TD2 local MySQL 8.4:** check whether Phi has installed it (`Get-Service MySQL84`, port 3306). **If yes:** load the
  dumps as recorded in Code's memory, run the integration suite against it, report. **If no:** report "still waiting
  on Phi's install" and skip.
- **TD7 Stripe test-mode spot-check:** only if the session has the Stripe CLI and **test-mode** keys: portal toggle,
  webhook redelivery (`stripe events resend` to the staging endpoint), a coupon. **Never live mode.** Otherwise skip
  and note it. It becomes moot at W9; close it then.

---

## Phase 14. Specs only: do not build blind

One docs PR `docs/specs-blocked-items-2026-12-06`, files under `docs/specs/`. Each spec: what, why it's blocked (the
named decision), entities, endpoints, migration shape, UI, tests, Help-sync obligations, benchmark, open questions.
**None of these is built in this run.**

| Spec file | Blocked on |
|---|---|
| `docs/specs/a4-fiscal-e-invoice-2026-12-06.md` | Legal/Finance (A4): fiscal e-invoice in lek with the studio's NIPT for every TattooOS charge, before ~30 studios. Which fiscalisation route (Albanian e-invoicing system integration vs accountant), legal entity |
| `docs/specs/pb5-admin-observability-2026-12-06.md` | Phi's Grafana login decision (embed vs link out, SSO) |
| `docs/specs/pb6-pok-fee-net-and-multiple-refunds-2026-12-06.md` | Finance's C-12 decision; POK Q22 (fee per charge) |
| `docs/specs/td1-db-standby-and-staging-split-2026-12-06.md` | Recurring spend (Finance): standby node, separate staging cluster, the trusted-sources change from Phase 12 with its client list, costs from DO's price list |
| `docs/specs/td3-ef-core-10-2026-12-06.md` | No Pomelo build for EF Core 10 (Pomelo 9.0.0 is still the latest and caps EF Core Relational at 9.0.x); the only route is the **Microting.EntityFrameworkCore.MySql** fork (renamed namespaces) = a **new package** decision. Options, risks, the Dependabot backlog it unblocks |
| `docs/specs/d29-pricing-cancel-export-line-2026-12-06.md` | W1 step 4 (production on POK): "No contract, cancel in the app, export your data" on `/pricing` once cancelling in the app works on POK (D29), plus what E23 says is missing for exporting clients and appointments |
| `docs/specs/s4-auto-plan-switch-2026-12-06.md` | POK `confirm-with-card` unverified: switch plans at period end without re-entering a card |
| `docs/specs/td11-vault-probe-2026-12-06.md` | Ops decision: whether a sealed Vault should report not-ready (rollout and routing consequences) |
| (in the W1 docs) S5b step-up and MRR in ALL | Finance (MRR counts ALL as 0 today; Code's 15:14 report item 6) |

Add each to `docs/claude/architecture.md`'s backlog list (or wherever the parity report's whitelist/backlog split
lives) so they aren't lost.

---

## Phase 15. Final self-check, report, log

### 15.1 Self-check (run it; paste the results in the report)

- [ ] `dotnet build` clean (warnings no worse than at the base), `dotnet test` all green; frontend `tsc -b`, lint,
      vitest, e2e green on main after the last merge.
- [ ] Clock sweep green on main (dispatch it once at the end).
- [ ] Every PR merged on green with `--match-head-commit`, one at a time; no stacked PR merged without CI.
- [ ] No new npm/NuGet packages; only the InMemory pin changed a version.
- [ ] No new `AllowAnonymous`; every new endpoint has `.RequireAuthorization()` with its policy; every new
      `IgnoreQueryFilters()` (if any) is in the architecture.md table.
- [ ] Every new endpoint has a FluentValidation validator and an integration test (auth + tenant isolation).
- [ ] `git grep` the diff of the whole run for PII in log templates (`Email`, `Phone`, `FirstName`, `Iban`, `Token`
      inside `Log*` calls) → none.
- [ ] No full POK ids or production row ids in the repo (`git grep -E "[0-9a-f]{8}-[0-9a-f]{4}-"` on the run's diff,
      excluding test fixtures with obviously fake ids).
- [ ] Help: for each phase, the `helpContent.ts` article ids, manual anchors and tour decisions listed in the
      report, matching this prompt (or the deviation explained).
- [ ] Production: the §6 rows marked DONE with counts that matched; backups in place; TD8 count recorded.
- [ ] Worktrees of merged phases removed (junction first); `git worktree list` in the report.

### 15.2 Decisions Log

One entry per phase in `docs/claude/architecture.md` (each phase's PR adds its own; don't batch them at the end).

### 15.3 Board table (last section of the report)

For Desktop to update the board: one row per board id: **id | new state (closed / waiting / open) | PR | note**.
Ids: W1-S4, W6, FU1, FU2, FU3, FU6, FU8, FU9, FU11, FU12, W8, PB1, PB2, PB3, PB4, PB7, PB8, TD1, TD2, TD3, TD4,
TD5, TD6, TD7, TD8, TD9, TD10, TD11, plus the §0.3 questions as new Phi rows.

### 15.4 Commit messages

Use the ones given per phase; otherwise `<type>(<area>): <what>` in the repo's style. The last line of the report:
"Run finished at {time}. Phases done: …; parked: … (reasons in their sections)."
