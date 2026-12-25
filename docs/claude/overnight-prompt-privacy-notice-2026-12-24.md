# PRIVACY-NOTICE: tell every account holder 7 full days before the Privacy Policy changes

- **Date:** 2026-12-24, Europe/Paris
- **Requester:** Phi. Source: the doc "TattooOS ads: specs for Engineering", Spec 2, "Notice to account holders"
- **Written by:** Claude Desktop (engineering consultation), read-only against the code
- **Checked against:** `origin/main` `47e82832`. If a quoted line has moved, follow the code and say so in the PR.
- **Mode:** fully autonomous, no user present. Phi's paste is the go for **Step A** (build it, switched off, merge and deploy). **Step B sends real email to every account holder, so it needs its own go with a date** (§9).
- **Order:** after runs 15 to 18 and LAUNCH-OFFER-END. META-PIXEL's release step waits for this one.

## 0. Before you start

1. No other run is open. `/version.json` on the three hosts names the same commit as `origin/main`, and `/health` is healthy.
2. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

```bash
git fetch origin
git worktree add ../wt-privacy-notice -b feat/privacy-notice-2026-12-24 origin/main
# in the worktree: copy this file to docs/claude/ if it isn't there, then the checkpoint commit
git add docs/claude/overnight-prompt-privacy-notice-2026-12-24.md
git commit -m "docs: prompt PRIVACY-NOTICE (checkpoint before the change)"
```

## 1. Why

Section 14 of the Privacy Policy promises: "We tell account holders by email and in the app before a material change." Legal requires 7 days for the Meta change (24 Dec 2026, reported by Phi). Nothing in the app can do that today: the notification bell belongs to a studio, and campaigns go to one studio's clients.

**The risk that shapes this design:** by the code's own alert text, the app sends through Resend's free plan, 100 emails a day for the whole platform, received ones included ([Resend's limits](https://resend.com/docs/knowledge-base/account-quotas-and-limits)). `CheckPlatformAlertsCommand.cs` says it plainly: "At 100, every studio's booking emails stop until tomorrow." A notice sent to everyone at once could do exactly that. So it goes out slowly and leaves room for the studios' own email.

## 2. Decisions

**Made. Don't re-open them.**

| # | Decision |
|---|---|
| N1 | **Who:** every account that can still sign in, in all four roles: client, artist, owner, admin. Confirmed email or not. A closed account (`DisableLoginAsync` sets its lockout to the year 9999) gets nothing. A guest who booked without an account isn't an account holder. |
| N2 | **When:** the last email leaves before 00:00 Europe/Tirane, 7 days before the day the policy changes. After that moment the job sends nothing more. |
| N3 | **New accounts:** one created before that deadline gets the email like everyone else. One created after it gets the in-app notice only. |
| N4 | **In the app:** a bar in all four signed-in layouts, from the switch-on until the change day, or until the person closes it. Closing is stored on the server, so it stays closed on their other devices. |
| N5 | **Pace:** at most 40 notices a UTC day, and none once the platform has sent 60 emails that day. Both are settings, so a paid Resend plan can lift them. |
| N6 | **Failed sends are tried again,** up to 3 times, at least an hour apart. If a run stops between sending and recording, the email is sent again: for a legal notice, a duplicate is better than a gap. (Campaigns do the opposite, on purpose.) |
| N7 | It isn't marketing: `SendEmailAsync`, no unsubscribe link, no notification preference applies. |
| N8 | One notice at a time, defined in code by a key. A later change adds a new key and new text. No editor, no table of texts. |
| N9 | Built switched off. Without `PolicyNotice:EffectiveDate` there is no bar and no email, and the job only logs one line. |

**Open. Flag them, don't guess:**

- The email and in-app texts are marked "draft" in Marketing's doc, and Legal's approval of them isn't recorded. Build them word for word. Phi's go for Step B confirms them.
- Whether Resend is upgraded. That is Phi's choice and depends on the number of accounts, which the new admin page shows.

## 3. Don't touch

- `PrivacyPolicyPage.tsx`, `legalMeta.ts`, the cookie notice: META-PIXEL changes those, later.
- `NotificationLog`, the bell and notification preferences. A notice is not a studio's notification; a row for each account would flood every studio's list.
- `SendCampaignJob`. Read it for the pattern, don't change it.
- `ImpersonationAllowList`. The bar isn't shown in a support view (§5.6).
- Any overlay in Step A. Any price, plan, POK or sign-in code.

## 4. Constraints

- No new package. EF Core only. **One additive migration**, one new table, nothing dropped or renamed. Run 17 also adds migrations: rebase and regenerate if the snapshot conflicts.
- No business logic in endpoints: MediatR and FluentValidation. Every endpoint has `.RequireAuthorization()` with its policy.
- Tenant isolation: the new table belongs to a person and not to a studio, so it has no tenant filter, like `NotificationSeenMarker`. **Every read and write outside the job and the admin page is by the caller's own user id.** The one `IgnoreQueryFilters()` (§5.4) needs its row in `architecture.md`'s table.
- **No email address in the table, in a log line or in the admin page.** Counts and ids only.
- Time through `TimeProvider` (`ClockReadRatchetTests`). Explicit C# types. TypeScript strict, no `any`. No `useEffect` for data: RTK Query. Structured logs only.
- Tests and Help ship in the same PR.

## 5. Build (Step A)

### 5.1 Table: `PolicyNoticeReceipt` (Domain)

Same shape as `NotificationSeenMarker`: private constructor, private setters, a `Create` method.

| Field | Type | Note |
|---|---|---|
| `Id` | `Guid` | |
| `NoticeKey` | `string`, 64 | for example `privacy-meta-2027-01` |
| `UserId` | `Guid` | |
| `EmailState` | enum as string | `Pending`, `Sending`, `Sent`, `Failed`, `NotNeeded` |
| `Attempts` | `int` | |
| `LastAttemptAt`, `EmailSentAt`, `DismissedAt` | `DateTime?` | UTC |
| `CreatedAt`, `UpdatedAt` | `DateTime` | UTC |

Unique index on (`NoticeKey`, `UserId`); index on (`NoticeKey`, `EmailState`). `DbSet` in `IAppDbContext` and `AppDbContext`, with the comment `// No HasQueryFilter: the receipt belongs to the user (same shape as NotificationSeenMarker).` Migration `AddPolicyNoticeReceipts`. `IdentityService.DeleteUserAsync` deletes the user's receipts, next to its `UserSessions` delete.

### 5.2 Settings: section `PolicyNotice`

| Key | Default | Meaning |
|---|---|---|
| `EffectiveDate` | none | `yyyy-MM-dd`, a date in Tirana: the day the new policy is published. None = the feature is off. |
| `EmailsEnabled` | `false` | The job sends. |
| `MaxEmailsPerDay` | `40` | Notices in one UTC day. |
| `PlatformDailyCeiling` | `60` | No notice is sent once the platform's emails that UTC day reach this. `0` = no ceiling, for a paid plan. |

A start-up check like `LaunchOfferStartupCheck` refuses to start on a malformed date, on `EmailsEnabled` without a date, and on a negative number. It must **not** refuse a date that is close or past: a restart after the change day has to work.

One class works out the times, `PolicyNoticeSchedule`, with `Europe/Tirane` as in `LaunchOfferEnd`:

- `EffectiveAtUtc`: 00:00 Tirana on `EffectiveDate`.
- `EmailDeadlineUtc`: 00:00 Tirana on `EffectiveDate` minus 7 calendar days.
- `EarliestEffectiveDate(accounts, maxPerDay, firstSendDay)`: `firstSendDay + ceil(accounts / maxPerDay) + 7` days. Example: 40 accounts or fewer, sending on 28 December, gives 5 January. Test 0, 1, 40, 41 and 400 accounts, and a daylight-saving change in between.

### 5.3 The texts: `Application/Legal/PolicyNotices.cs`

Constants, word for word, typographic apostrophes included. `{date}` is `EffectiveDate` as `d MMMM yyyy` in the invariant culture.

> Subject: Our Privacy Policy changes on {date}
>
> On {date} we’re updating the TattooOS Privacy Policy.
>
> What changes: we’ll ask visitors whether we may use Meta’s cookies to see if our ads bring studios to TattooOS. They stay off unless you allow them, and you can change your choice at any time under Cookie settings.
>
> If you allow them, Meta receives details of visits to our pages for studios, such as the page address, IP address and browser details. We do not send Meta your name, email or phone number.
>
> You don’t need to do anything. Questions? Write to support@tattooos.co.

In the app:

> Our Privacy Policy changes on {date}. We’ll ask before using Meta’s ad cookies, and they stay off unless you allow them.

The email is simple HTML in the style of `PokBillingEmails.Wrap`, but without "Hi … team", without a button and without a footer line: nothing is added to the words. HTML-encode every value. The plain-text part comes from `EmailPlainText.FromHtml`, as for every email.

### 5.4 Sending: `SendPolicyNoticeEmailsCommand` and `PolicyNoticeEmailJob`

The job is a thin wrapper, like `LaunchOfferStepUpJob`: `[AutomaticRetry(Attempts = 0)]`, plus `[DisableConcurrentExecution]`. Register it in `Program.cs` beside the others as `policy-notice-emails`, every 10 minutes and off the :00 and :30 starts: `"8-59/10 * * * *"`.

New in `IIdentityService`:

```csharp
    /// <summary>The ids of every account that has an email address and isn't closed (<see cref="DisableLoginAsync"/>).
    /// A short lockout after wrong passwords doesn't count as closed.</summary>
    Task<IReadOnlyList<Guid>> GetOpenAccountIdsAsync(CancellationToken ct);
```

Put `DisableLoginAsync`'s year-9999 value in one constant that both methods use.

The handler, in this order:

1. Switched off, or no date: one Information line, stop.
2. `now >= EmailDeadlineUtc`: send nothing. If rows are still `Pending`, `Sending` or `Failed`, one Warning with the count. Stop.
3. Add a `Pending` row for each open account that has none. An account closed since then: its unsent row becomes `NotNeeded`.
4. **Too late to start?** If nothing has been sent for this key and `EarliestEffectiveDate(…, today)` is after `EffectiveDate`, send nothing and log a Warning with the earliest date. The notice must never reach only a part of the accounts.
5. Today's room: `min(MaxEmailsPerDay - noticesSentToday, PlatformDailyCeiling - platformEmailsToday)`. `platformEmailsToday` is the count that `CheckPlatformAlertsHandler` already makes (successful `NotificationLog` emails since 00:00 UTC) plus the notices sent today. Put it in one shared helper that both use, so the "70 of 100" alert counts the notices too.
6. For each row in the room, oldest first (`Pending`; `Failed` with fewer than 3 attempts and at least an hour old; `Sending` older than an hour, N6): save it as `Sending`, read the address with `GetUserEmailAsync`, send, then save `Sent` or `Failed` with `CancellationToken.None`. 200 ms between two emails, like `SendCampaignJob`; Resend allows 10 requests a second.
7. One Information line at the end: key, sent, failed, waiting, room left. No addresses.

A failed email never stops the run. A cancelled run stops cleanly.

### 5.5 The person's own notice: two endpoints

New `PolicyNoticeEndpoints.cs`, both `.RequireAuthorization("ClientAndAbove")`:

- `GET /api/v1/policy-notice`: `200` with `PolicyNoticeResponse(string Key, DateOnly EffectiveDate, string Message)`, or `204` when there is none, it is closed, or the change day has come.
- `POST /api/v1/policy-notice/dismiss` with `{ "key": "…" }`: `204`. The validator accepts only the current key. It sets `DismissedAt` on the caller's row; without a row it creates one as `NotNeeded` after the deadline, or `Pending` before it, so the email still goes. Twice is fine. Two tabs at once meet the unique index: treat that as done.

Add `"/api/v1/policy-notice"` to `TenantMiddleware.ExemptPrefixes`, with the reason in a comment: a legal notice reaches everyone, whatever the studio's plan or status. Without it, a suspended or unpaid studio's people never see the notice, and in the grace period nobody can close it. Test all three.

### 5.6 The bar: `PolicyNoticeBar.tsx`

- In `OwnerLayout`, `ArtistLayout`, `ClientLayout`: under the existing banners. In `AdminLayout`: after `<SkipToContent />`, before the header.
- Look: the shared banners' neutral version, tokens only. `role="status"`. The text, then an outline button "Got it". At least 44px to tap, and it wraps on a 320px phone and at 200% text.
- RTK Query: `getPolicyNotice`, `dismissPolicyNotice`. Skip the query without a role and during a support view (`s.auth.impersonation`): the allow-list would refuse it.
- **States:** loading: nothing. Error: nothing, no toast; the next page load asks again. None: nothing. Closing: it goes at once; if the save fails it comes back with the toast "Couldn't save that. Please try again."
- It must not break the full-height shell. `--page-min-h` in `index.css` subtracts the header, the cookie notice and `--page-notice-h`, which only `ConfirmEmailNotice` publishes today (`usePublishedHeight`). Both bars can show at once, so give this one its own variable, `--policy-notice-h`, subtract it too, and update `signedInPageHeight.test.ts` and `frontend.md`'s section on it. Check the Messages page with both bars showing.
- Give the Vitest and Playwright default API mocks an answer for the new address, so no existing test sees a surprise request.

### 5.7 The admin page: `/platform/policy-notices`

`GET /api/v1/platform/policy-notices` in the existing `AdminOnly` group of `PlatformEndpoints.cs`. One object with counts, no person:

`Key`, `EffectiveDate?`, `EmailDeadlineUtc?`, `EmailsEnabled`, `OpenAccounts`, `Sent`, `Waiting`, `Failed`, `NotNeeded`, `Dismissed`, `FirstSentAt?`, `LastSentAt?`, `MaxEmailsPerDay`, `EarliestEffectiveDate` (if the first email goes tomorrow), `State`.

`State`, worked out on the server:

| State | Shown as |
|---|---|
| `Off` | "Not switched on. If the first emails go out tomorrow, the policy can change on {EarliestEffectiveDate} at the earliest." |
| `TooLate` | "The date is too early for {n} accounts at {max} a day. Nothing was sent. Earliest date: {…}." |
| `Sending` | "{Sent} of {total} sent." |
| `AllSent` | "Everyone has the email. The policy can change on {EffectiveDate}." |
| `Incomplete` | "{Failed + Waiting} accounts didn't get the email before the deadline." |

The page looks like `LaunchOfferStepUpsPage.tsx`: header, one line of explanation, the figures, with loading, error ("Try again") and off states. Read-only. Dates in Europe/Tirane. Menu: "Policy notices" in the admin's Support group, after "Help Insights".

## 6. Tests

- **Unit:** the schedule (§5.2). The handler: off; too late to start; past the deadline; the room with other email that day, at 59 and at 60; ceiling 0; failure, retry after an hour, third failure; a stale `Sending` row; a new account between two runs; a closed account; two runs in a row send nothing twice. The texts, compared word for word with §5.3. The start-up check.
- **Integration (MySQL):** the unique index under two parallel closes. `GetOpenAccountIdsAsync` with an open account, a closed one, and one locked out for 5 minutes (that one counts as open). User A never sees or closes B's receipt. 401 without a sign-in, 403 for an owner on the admin address. The exempt prefix for a suspended, a past-due and a grace-period studio. Deleting a user deletes the receipts.
- **Frontend:** the bar's states, and its place in all four layouts; hidden in a support view; the admin page's five states plus loading and error.
- **E2E:** an owner and a client see the bar, close it, reload, and it stays closed. axe in light and dark. 320px, and 200% text.
- **Architecture test**, like `MessagePhotosProductionSettingTests`: neither overlay sets `PolicyNotice__*` in Step A. Step B updates it.

## 7. Help, part of done (rule 7)

Source: `support-kb/en/`. Then `export-manual.ts`, `validate.ts` and `export-manual.ts --check` in `frontend/`.

| Article | Change |
|---|---|
| `legal-documents` (client, artist, owner, admin) | New tip: `If we change the Privacy Policy in a way that matters, we tell you by email and with a notice at the top of the app first.` |
| New `admin-policy-notices` (admin, topic "Support", route `/platform/policy-notices`) | Title "Follow a policy notice". Summary: `When a legal text changes, everyone with an account gets an email and a notice in the app first. This page shows how far that is.` Steps: open Support → Policy notices; read how many emails are sent, waiting and failed; check the earliest date the policy can change. Tips: emails go out slowly so studios' booking emails keep their room; there are no actions on this page. Add it to `config/order.json` after `admin-launch-offer-step-ups`. |

**Tours:** no new step. The bar explains itself and is there for a few days only; the admin page is read-only and rare, like "Offer step-ups", which has none either. Check that no tour step's target is hidden while the bar shows.

## 8. `docs/claude/architecture.md`, benchmark, live check

**Architecture:** a Decisions Log row with N1 to N9 and the Resend reason; a Feature Module Map row; a row in the `IgnoreQueryFilters` table (next free number, 70 was the last) for the cross-studio email count.

**Benchmark (24 Dec 2026):** the category does the same. [Vagaro](https://www.vagaro.com/privacy) promises an additional notice in its services or a notification for material changes, and [Mindbody](https://www.mindbodyonline.com/company/legal/terms-of-service) promises one inside its software for its terms. We do both, email and in-app, because our own policy says so. The slow sending is ours, because of the Resend plan.

**Live check of Step A, read-only:** `/version.json` and `/health`; `GET /api/v1/policy-notice` signed out answers 401; the job's log line says it is off; no bar and no email anywhere. The admin page through "Staging admin checks": state `Off`, with an earliest date.

**Phi's check after Step A:** open Support → Policy notices in production and read the number of accounts and the earliest date.

Commit message: `feat(legal): account holders are told by email and in the app before the Privacy Policy changes, switched off (PRIVACY-NOTICE)`

## 9. Step B: switch it on. **Only with Phi's own go**

Phi's go looks like this, and the date is Phi's: `Go PRIVACY-NOTICE step B. The policy changes on <date>. The texts are approved.` Without a date, or without the words about the texts, don't start.

1. Compare the date with the production page's earliest date, which Phi sends along. Leave two days on top for failed emails. Too early: tell Phi the earliest date and stop.
2. One PR, `chore/privacy-notice-on-<date>`: in the **production** overlay `PolicyNotice__EffectiveDate: "<yyyy-MM-dd>"` and `PolicyNotice__EmailsEnabled: "true"`, with a comment saying who decided and when; the architecture test. If Resend was upgraded, also `PolicyNotice__MaxEmailsPerDay` and `PolicyNotice__PlatformDailyCeiling: "0"`. Staging stays off.
3. After the deploy: the job's log shows emails going out, no address in the logs, and the platform stays under 60 a day.
4. **Rollback:** `EmailsEnabled` to `"false"` stops the emails at the next deploy. Emails already sent can't be taken back. If the date has to move after that, stop: people were told a date, so Phi and Legal decide.

Commit message: `chore(legal): the Privacy Policy notice goes out, change day <date> (PRIVACY-NOTICE step B)`

## 10. Done

- [ ] Step A merged and live, switched off; CI and CodeQL green; one additive migration, applied.
- [ ] No address in a table, a log line or a response. Every person-facing query is by the caller's own id.
- [ ] Nothing in §3 changed. Every row of §6 has a test. Help regenerated, `--check` green.
- [ ] Handoff `claude-shared\handoffs\code-to-desktop-privacy-notice-2026-12-24.md`, one `log.md` line. It says that Step B waits for Phi's date.
