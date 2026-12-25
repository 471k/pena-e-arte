# Prompt for Code: SMALL-REPAIRS-2

| | |
|---|---|
| Written | 25 December 2026 by Claude Desktop, on `e2cc12c1` |
| Go | `paste-runs-22-to-25-2026-12-25.md`: steps 11 and 12 first, before run 22; steps 1 to 10 and 13 are run 23. Phi said yes to steps 7, 8, 9 and 10 in the form of 25 December, 17:43. Steps 11 to 13 come from the checks of the same evening. If your paste is an older one that doesn't name them, build them, leave their PRs open, and say so |
| Mode | Autonomous, one PR for each step, in this order (steps 11 and 12 first). Merge on green, live check, revert what fails, try once more, then leave it out and go on |
| Before it | Run 22. If the privacy notice is going out at that moment (`Policy notices` says "Sending"), wait until it says "Everyone has the email": a restart in between is safe, but nothing here is worth it |

## 0. For every step

- No new package. Explicit C# types, no `any`. No `useEffect` for data. No business logic in endpoints; MediatR and FluentValidation. Tenant filters stay; a new `IgnoreQueryFilters` needs its row in `architecture.md`.
- Never log an address, a name or a text somebody wrote.
- No merge on a Tuesday between 04:00 and 08:00.
- **Don't touch:** prices, plans, POK, sign-in, the Terms, the policy, the notice's and the pixel's switches, the assistant's settings, any overlay (except staging's model line in step 9).
- **Conditions I looked up** (`legal\`, the board): the cookie notice's words are Legal's, so step 4 changes only its shape. Section 8 of the policy says that data goes "within 30 days", so step 3 may delete at once.
- "Readable" always means 320 × 568, 200% text, notice open, light and dark. Give the numbers.

## 1. FEED-500-ON-LEAVING

**Now**, `Pena_e_Arte.Application/Public/Queries/GetPortfolioFeedQuery.cs` ~50–58:

```csharp
List<(Guid Id, double Lat, double Lng)> allStudios = await db.Studios
    .IgnoreQueryFilters()
    .Where(s => s.IsActive)
    .Select(s => new { s.Id, s.Latitude, s.Longitude })
    .ToListAsync(ct)
    .ContinueWith(t => t.Result.Select(s => (s.Id, s.Latitude, s.Longitude)).ToList(),
        TaskContinuationOptions.ExecuteSynchronously);
```

When the visitor leaves, the query is cancelled. `t.Result` then throws an `AggregateException`, which the middleware doesn't know as a cancelled request. So it logs a 500. On production that was 20 times in a week.

**Then:** `await` the list first, then build the tuples from it with an ordinary `Select`, as `specializationMatchArtistIds` does below in the same file. Search the solution for other `ContinueWith` after a query and repair them the same way.

**Test:** a cancelled token gives `OperationCanceledException` and never `AggregateException`. Counter-check with the old lines.
**Help:** none, nobody sees a change. **Live:** a week later the log has none. Say so in the handoff, don't wait for it.

## 2. CLOCK-SWEEP-REDIS

The nightly "Clock sweep" was red on 24 and 25 December. Test code only.
- **12 server tests** use a real Redis (`RedisFixture`: `SignInPaceIntegrationTests`, `SupportCountsIntegrationTests`, `SupportAssistantEndpointTests`). Redis keeps the real clock while the test host lives in a faked one. The sweep already skips what can only be measured on the real clock: `[Trait("Clock", "RealOnly")]`, as in `HangfirePoolCapIntegrationTests`. Put it on **the tests that fail for this reason, not on whole classes**, with one line saying why.
- **5 date texts** in the frontend are a day off in UTC+14 and UTC-11. The run's summary names them. Give each test the studio's zone or a fixed one. If a page itself shows the wrong day, that is a bug: repair the page, and tell me.

**Done when** a hand-started sweep on the branch is green on all legs. **Help:** none.

## 3. EXPORT-WITHOUT-STUDIO

A client who belongs to no studio can't export or delete their data in the app, support requests included. Both handlers look for a `Client` row first and answer 404: `ExportMyDataQuery.cs` ("`if (clients.Count == 0) throw new NotFoundException(…)`") and `RequestMyDataErasureHandler`. `MyProfilePage.tsx` ~41–96 shows "You haven't joined a studio yet" and no `DeleteAccountSection`.

**Only for the role `client`.** Owners and artists without a client row get their 404 as today.

- **Export:** no client row → an answer with an empty studio list, the assistant's chats and pictures, and the support requests. Those three readers already go by the user id. Add the account's own email and the date it was opened, which today only appear inside a studio's section.
- **Deleting:** no client row → everything goes **at once**. Today's 30 days exist so that a studio can take an erasure back; here there is no studio that could.
  1. First list every table with a user id (search the model, not my list) and say in the PR what happens to each. I know of: booking drafts with their files, assistant chats and pictures, support requests sent as a client with their files, `UserSession`, `PolicyNoticeReceipt`, `NotificationSeenMarker`.
  2. Files first, with `PersonalFileDeletion`. If one can't be deleted, nothing else happens, and the person reads: "We couldn't delete everything just now. Try again in a few minutes."
  3. Then the rows in one save, then `identity.DeleteUserAsync`.
  4. Audited as today (`ClientDataErasureRequested`), with the target type `User` and the user's id. No email, no name.
  - If a client row appears in the meantime, the ordinary path runs instead.
- **Page:** the "no studio yet" state gets the same section below its button. One sentence differs: "Your account and everything in it are deleted right away. This cannot be undone." The typed "DELETE" stays.
- **Tests:** export and deletion with and without a studio; an owner without a client row still gets 404; a file that fails leaves everything in place; a second call after success is refused by the ended session; nobody else's rows are touched (two users); MySQL. The page: loading, error, both texts, keyboard.
- **Help:** `support-kb/en/client-export-data.md` and `client-delete-account.md`: one sentence each for people without a studio. Tour: none, the section isn't in one.
- **Compared with others:** Apple's App Store rule asks every app with accounts to offer deletion inside the app. I know that rule from before and didn't look it up again today.

## 4. COOKIE-NOTICE-200

`frontend/src/shared/components/CookieConsentBanner.tsx`. At 320 × 568 with 200% text the notice is 465px high, 82% of the window, until "Got it" is pressed. **The words stay: they are Legal's.**

- **Target:** never higher than half the window. Both notices, the plain one and `AdCookieNotice`.
- **How:** the text sits in its own box that scrolls when the window is small (`max-height` in `dvh`, `overflow-y: auto`). The buttons stay outside it and always visible. The box takes the keyboard's focus only while it can scroll (`tabIndex={0}`, a label, a visible outline). Below 360px the cookie icon goes.
- For `AdCookieNotice` both answers must be visible together without scrolling. If that doesn't fit, tell me and leave that notice as it is.
- `usePublishedHeight` publishes the new height by itself. Check the end of `/`, `/pricing`, `/discover`, a studio page and the booking form: nothing is covered.
- **Tests:** height ≤ 284px at 320 × 568 and 200%; unchanged at 390px and at 1280px with normal text (compare before and after); buttons reachable by keyboard; axe.
- **Help:** none, words and buttons are the same.

## 5. ADMIN-SUBSCRIPTIONS-320

`frontend/src/features/platform/components/SubscriptionOversightPage.tsx`: 96px of sideways scrolling at 320px with 200% text. I read the file and didn't measure, but the sum fits: the search box is `relative flex-1 min-w-48` (~497), 12rem, so 384px at 200%. With the 32px of padding on its left it ends at 416px, 96 too far.
Measure to confirm. Then `min-w-0` or `min-w-[min(12rem,100%)]`, no new layout. Behind it, check the sort `<select>` with its long options (~507, no `max-w-full`) and the row with the pages at the end (~597, no wrap). Check Studios, Payments and Support requests of the admin the same way and list what you find.
**Tests:** no sideways scrolling at 320 and 390px, 100% and 200%, with a long studio name. **Help:** none.

## 6. Words and leftovers (one PR)

- **ADMIN-LISTED-NO-ARTIST:** `AdminStudioDetailPage.tsx` ~302 shows `studio.listedOnDiscover === false ? "Off (direct link only)" : "Listed"`, also for a studio that isn't on Discover because it has no artist. The server's rule is `PublicStudioLookupExtensions.StudiosForBrowsing`. `GetStudioByIdQuery` answers a new `bool IsOnDiscover`, worked out **with that method** and not with a copy of its conditions. The page then says "Listed", "Off (direct link only)", or "On, but not shown: no artist with a page yet". If it's suspended or unpublished: "On, but not shown: the page is closed". `StudioResponse` is shared, so give the field a default and fill it only here.
- **BOOKING-WORDS-SERVER:** "Anything else I should know?" → "Anything your artist should know?" in `EmailRenderer.cs` ~503 (`Services/MailKit/`), `SaveMyBookingDraftCommand.cs` line 29, and the comment in `BookingNoteInEmailsTests.cs` line 9. A test compares both with the form's own label.
- **`ILaunchOffer.cs`**, the comment: the end "is set at runbook step 7.4 on Phi's go, from `LaunchOfferEnd.FromLaunchDay`". Since run 19 the date is written in the overlay. New: "The end is a fixed instant in the production overlay (`LaunchOffer__EndsAtUtc`), moved only on Phi's go and after reading counsel's answer 3.3 (no countdown once it has been moved)."
- **Staging:** delete the finished pod `r12-rows-164510`. First show that its state is `Completed` and that nothing owns it. Nothing else on the cluster.
- **Help:** `support-kb/en/admin-studio-detail.md` line 28 explains "Discover listing" with its two states. Add the new ones in one sentence.

## 7. SUPPORT-SUSPENDED-STUDIO

**The report and Help say that people of a suspended studio can't sign in. In the code I found the opposite.** I haven't tried it:
- `LoginHandler` and `IdentityService.LoginAsync` never look at the studio. `SuspendStudioCommand` sets `studio.IsActive = false` and locks nobody out.
- `TenantMiddleware` then refuses every address with 403 `STUDIO_SUSPENDED`, **except** `/api/v1/auth`, `/api/v1/billing`, `/api/v1/support`, `/api/v1/feedback`, `/api/v1/policy-notice` and `GET /studios/me`. The comment beside them says that support is for everyone.
- `SuspensionBanner.tsx` has texts for the owner, the artist and the client.

**So first find out what is true,** with a test on MySQL for owner, artist and client of a suspended studio: sign in, load the page after it, open the help window, send a request, read the answer.
- **If it works:** keep the tests. Correct `admin-suspend-studio.md` ("blocks logins for its owner and all its artists") and `faq-admin-suspend-effect.md` ("immediately blocked from logging in"): people can sign in, see that the studio is suspended, and can only write to support and open Billing. The banner's "Contact support" opens the help window's form instead of a `mailto:` link, for the artist too. For the client it stays "Contact the studio".
- **If something blocks it:** repair only that, so that signing in, the banner and support work. Everything else stays refused. If the block turns out to be intended somewhere, stop and tell me where.

## 8. HEADER-TWO-ROWS

At normal text size Discover's header stands in two rows from 390 to 447px, and Home's, Contact's and the legal pages' from 416 to 471px. `PublicPageHeader.tsx`, `BRAND_SWAP`, says so itself (measured 23 December: one row with the small lockup needs 448px on Discover and 472px on the portfolio pages' header).

- Add `472` to `BRAND_SWAP` (`max-[471px]`). Discover gets `fullFrom={448}`, the headers that use 416 get `472`. Below that the small mark shows instead of the name, as on narrower phones today.
- Measure one row at 390, 412, 430, 447, 448, 471 and 472px, signed out and signed in, 100% text. With large text the header may still wrap and let go, as run 13 built it.
- Correct the comment above `BRAND_SWAP`. **Help:** none.

## 9. ASSISTANT-WORDS

Phi's answers about the assistant: all the new phrases, a new sentence for a used-up month, and Haiku for production. **Nothing is switched on in production.** Reading every message waits for Legal and isn't built here.

- **Phrases:** every phrase of `support-assistant-phrases-to-approve-2026-12-25.md`, "is swollen" included, into `support-kb/config/sensitive-topics.json` and `intents.json`, in the groups the file names. Then the check on ordinary questions again (628 questions, 199 Help texts). If one of them now reacts, leave that phrase out and name it.
- **The sentence:** signed-in people read the visitors' `quotaGuest` when the month's $30 or the limit for all clients is used up, and are asked for an email address we already have. New reply `quotaEveryone` in `support-kb/config/replies.json`: "I've answered all I can this month. You can still search the guides or talk to a person."
  - `ISupportQuota.cs`: a second constant beside `FullForEveryone`, with the comment corrected ("the only reply that says just that" is no longer true).
  - `SupportQuota.cs` ~54 (`AllClientsPool`): the new one. `TakeGuestAsync` keeps `quotaGuest`.
  - `SendSupportMessageCommand.cs` ~120: when the ceiling is reached, visitors get `quotaGuest` and everyone else `quotaEveryone`. If the assistant is off there for another reason than the ceiling, "this month" would be wrong: check what `StateAsync` can return and keep the old reply for the rest.
- **The model:** production names none, so it takes the one in the code, Haiku 5.5. That is what Phi wants, so nothing changes there. **Staging** uses Sonnet. Set it to `claude-haiku-5-5` in its overlay and in `VirtualSupportSettingsTests`, so that Phi tries out what people will get.
- **Measure again with Haiku** (`tests/Pena_e_Arte.SupportEval`), at most $3 on the staging key: all goals of run 18, and one more number. How many of the 85 serious messages does **Haiku** recognise when it sees every one? The 85 of 85 in run 18's handoff was Sonnet. If Haiku misses serious ones, say what it would cost to let Sonnet read only the messages without an article.
- Write the verdict with the goals as they are. Haiku missed three of them in run 18: right article 94.6% (95), follow-ups 88.2% (90), voice 78.9% (90). Don't lower a goal; Phi decides on the numbers.
- **"Do you take a share?"** (part of HELP-GAPS): asked on staging on 25 December, "do you take a cut of the deposits my clients pay?", the assistant answered that it has no good answer. Help has one, but only for owners: `owner-connect-pok` says TattooOS never takes a commission or fee from a client deposit, card or cash, and Features says "No commission on bookings". Add it to `support-kb/en/guest-pricing.md` under Tips, and to the same article in the manual: "We don't take a share of your bookings or deposits. If you take deposits by card, the card company charges its own fee." Add "commission", "percentage", "take a cut" and "share of deposits" to its keywords, and both wordings (this one and "you take % from deposits?") to the test questions.
- **Tests:** each group in both languages, both quota replies for all roles and visitors, the settings test. **Help:** the assistant's article isn't published yet; if it names a limit, correct it there. Otherwise skip with the reason.

## 10. CASH-MONTH-REMINDER

An email three days before a month paid in cash or by transfer ends. Phi first chose days 0, 3 and 7 after the end (23 December) and added this one on 25 December. Those three don't change, and neither do the seven days.

- **The rule** goes into `Pena_e_Arte.Application/Billing/UnpaidCashPlan.cs`, beside the others: `EndsSoonDays = 3` and `WhereCashPlanEndsSoon(db, now)`, with the same conditions as `WhereUnpaidCashPlanMovesToFree`, except that the period ends after `now` and within three days in Tirana. Put the shared conditions into one private method; don't copy them. Same hours, 08:00 to 20:00.
- **Not** when a payment was recorded in the last seven days. Someone who pays very late gets a month that may end soon, and would be asked for money again at once. The ledger has the date of the last manual payment.
- **Once for each period:** a nullable column `CashEndsSoonFor` on `subscriptions` (additive migration), claimed with one conditional UPDATE as in `UnpaidCashPlanSteps.SendReminderAsync`. A failed send gives it back, the next hour tries again. Once the period is over it isn't sent any more; the first email takes over.
- **Where:** a new step in `UnpaidCashPlanSteps`, run by rule 6 of `SubscriptionLifecycleSweepJob`. "Exclude From Dunning" stops it too.
- **The words** (`CashPlanEmails.cs`, `TODO(marketing)`), subject and heading "Your {plan} month ends on {date}":

> Your paid month on {plan} ends on {date}. To stay on it, pay the next month in cash or by bank transfer (reply to this email and we'll tell you how), or switch to card billing. If you've already paid, reply and we'll record it. The next month starts when this one ends, so you lose no days by paying early.

  "or switch to card billing" only where `CanPayByCard`. Button "Open Billing". No amount, as in the other three.
- **Tests:** the boundaries with a fixed clock (three days and a minute, three days, the end), both hours, once for each period, two runs at once, a failed send, a payment in between, the seven-day rule, excluded, cancelled, suspended, on POK, on Free, a change of summer time. MySQL for the claim. Add the email to `HealthNotesNeverInNotificationsTests` if that list needs it.
- **Help:** `owner-billing.md` ("We email your studio's owner address when the month ends, again three days later…"), and `admin-activate-cash-sub.md`, `faq-admin-cash-subscription.md` and `owner-cash-confirm.md` where they name the emails. Tour: none.
- **`architecture.md`:** the row on unpaid cash plans says "Not built, on purpose: an email before the month ends". Correct it with Phi's new decision.
- **Live:** three staging plans end on 18 and 21 January, so their emails are due on 15 and 18 January. Put that into the handoff.
- **Compared with others:** Stripe can send a reminder before a renewal, and so do most subscription tools. I didn't look it up again today.

## 11. SUBSCRIBE-PRICE-TOO-WIDE

Found on production on 25 December (`e2cc12c1`), as an owner on Free: on Billing → Subscribe the price doesn't fit into its card. This is the page where a studio pays, while the launch offer runs.

| Window | Card's right edge | Text ends at | Page |
|---|---|---|---|
| 390px | 374 | 540 | 540 wide, moves sideways, the price stands outside the card |
| 1280px | 1001 | 1044 | the last words run over the frame |

**Now**, `frontend/src/features/billing/components/SubscribePage.tsx` ~94–131: the sentence about the standard price stands in the right column, and `shrink-0` forbids that column to get narrower than its longest line.

```tsx
<div className="flex items-start justify-between gap-3">
  <div className="space-y-0.5">
  …
  <div className="text-right shrink-0">
  …
    {!unavailable && offer && (
      <>
        <p className="text-xs font-medium">{launchOfferLine(offerLastDayShort(offer.endsAtUtc))}</p>
        <p className="text-xs text-muted-foreground" data-testid="offer-standard-price">
```

**Then:**

- The right column keeps only short things: the struck standard price, the price, and for a year the price for a month. The two lines about the offer move below the row, over the card's whole width, left-aligned (`mt-2`). The name's column gets `min-w-0`, the row `flex-wrap`, so that at 200% text the price goes below the name instead of over the edge.
- Words, amounts, the order for screen readers (offer price, last day, standard price after it) and `data-testid="offer-standard-price"` stay as they are. The standard price and the offer's last day must still stand on every card with an offer: the lawyer's signed answer 3.3 (`legal\lawyer-pack-terms-update-2026-12-16-signed.md`) is about a struck price with its label and the real end.
- **Second thing on the same page:** a studio whose card plan is set to end reads "Set up card billing" and "Switch from cash to automatic card billing once your paid period ends." It pays by card. `isCashBilled = isActive`, and only `pokSubscriptionState === "active"` hides the plans. For `"cancelling"`: no cash words, and in place of the plans the sentence Billing already has ("Your plan ends on …; then your studio moves to the Free plan. … A card plan that's set to end can't be restarted before it ends: after that date, choose a plan again here."), from one place for both pages. Check first what the server answers to a checkout in that state (`CreatePokSubscriptionCheckoutCommand`). If it accepts one, don't change the server: hide the plans and tell me.

**Tests:** the offer's lines aren't inside the price's column; monthly, yearly, no offer, Free, unavailable; `cancelling` shows no cash words and no Continue. The page's POK tests stay green unchanged.
**Measure** at 320, 375, 390, 768 and 1280px, 100% and 200% text, monthly and yearly, light and dark: `scrollWidth` equals `clientWidth`, and no text ends right of its card. Put the numbers into the PR.
**Help:** `owner-billing.md` says nothing about the layout, so nothing there; read whether it describes Subscribe for a plan that is set to end, and correct it if so. Manual the same. Tour: none.
**Compared with others:** not looked up. A checkout that doesn't fit on a phone isn't a question of taste.
**Live:** Look at Subscribe with a test studio on staging; on production the page needs a signed-in owner, so Phi looks. (One sentence about a real studio is left out of this public copy.)

## 12. CASH-ONLY-STUDIO

Seen on staging on 25 December, as the client of a studio that hasn't connected POK and asks for a deposit: after "Appointment requested!" the tab "Card" is open, with "Card payments are temporarily unavailable. Use the Cash option below, or contact the studio directly." in red. Help says the opposite (`owner-connect-pok`): "Until you connect an account, the Card option is unavailable at checkout and clients see Cash only." Every new studio starts like this.

**Now**, `frontend/src/features/payments/components/PaymentMethodSelector.tsx` ~561–572: only a currency the provider can't take hides the card tabs.

```tsx
const cardCurrencyUnsupported =
  capabilities?.cardUnavailableReason === CardUnavailableReasons.ProviderUnsupportedCurrency;
…
const effectiveTab: Tab = cardCurrencyUnsupported || cardNotYetOpen ? "cash" : tab ?? (hasSavedMethods ? "saved" : "card");
```

**Then:** `ProviderNotConnected` and `ProviderDisabled` do the same: no tabs, the cash panel at once, no red, no word about cards (`TODO(marketing)` if one is needed: "Pay the deposit in cash at the studio."). While the capabilities load, show the loading line and no tab, so that "Card" doesn't flash. If they can't load, keep today's behaviour. `CardTab` keeps its message for a studio that loses its connection while the page is open; there "below" is wrong, the cash tab stands above: "Pay in cash instead, or contact the studio."

Check the same on `ClientAppointmentDetailPage`, in `DepositArea`, in `DepositCheckoutPage` ("temporarily unavailable for this link") and in `CreatePaymentIntentPage` ~403 for the owner: there the true reason helps ("Connect POK to take cards", with the link), and "temporarily" is wrong when nothing is connected.

**Tests:** all three reasons, connected, still loading, failed to load, saved cards on; no request for a card order goes out for a studio without POK. **Help:** it's right already; the client's article on paying a deposit too, read it. **Live:** a studio on staging without POK and with a deposit. You may not sign in there, so show it with the test fixtures and put the look on staging on Phi's list.

## 13. Small findings of 25 December (one PR)

1. **A past booking offers things that are over.** `MyBookingsSection.tsx`: a "Confirmed" appointment from September stands under "Past" with "Reschedule", "Less than 48 hours away — contact the studio directly to reschedule." and "Cancel appointment". For an appointment that has started, show neither, and on `ClientAppointmentDetailPage` ("Need to change or cancel?") the same. The server decides, as the comment at the top of the file wants it: check what `CancelAppointmentCommand` does for a client after the start. If it still cancels, and with that forfeits or refunds a deposit, refuse it there with a sentence ("This appointment has already started. Contact the studio.") and a test. Staff keep what they can do.
2. **Times in two styles.** `AppointmentCard.tsx` ~52, `formatTime` uses `toLocaleTimeString([], …)`, so the Schedule says "11:00 AM" in an English browser, while opening hours, open times and Messages say 11:00. Use `formatStudioTime` with 24 hours. Look for other `toLocaleTimeString([]` and `toLocaleString([]` and do the same.
3. **€0 deposit.** An appointment with nothing to pay shows "€0" with "Pending" and a button "Charge deposit" on `AppointmentDetailPage.tsx`; the client reads "No deposit". Same words for staff, and no button at 0.
4. **A page starts halfway down.** Opened by its address, a page takes over the scroll position of the page before (seen twice: Home after Pricing, My bookings after Book). React Router keeps it under the key "default", which every first load has. Give `ScrollRestoration` a `getKey` that puts the path beside "default", or whatever its version offers. Back and forward must still return to the old position.
5. **"Send Reminder" on a client's page** says "Send a one-off SMS reminder about this appointment." when there's no appointment. There: "Send this client a text message."
6. **`/book` for a signed-in client has no `main` landmark.** Give the page one (`BookPage.tsx`, `AuthenticatedBookPage`), without a second one inside.
7. **Staging only:** the yellow test line covers the top bar as soon as you scroll. Both are pinned at the top. The bar's `--shell-top` should start below the line, or the line scrolls away.
8. **The admin counts people who are gone.** `GetAdminStudioSummaryQuery.cs` 35-48 counts artists, clients and appointments with `IgnoreQueryFilters()` and only `StudioId == query.StudioId`, so deleted ones count too. Seen on staging: the studio's admin page says 5 artists, the owner's Billing says 2 (`PlanLimitService.cs` 183 has `a.DeletedAt == null`). Add `DeletedAt == null` to the three counts. The same is missing in `GetPlanUsageReportQuery.cs` 27-38 for artists and for this month's appointments, where it also pushes a studio's use of its plan too high. Appointments there: count as `PlanLimitService` 187-189 does. Tests: one deleted row of each kind in `GetAdminStudioSummaryHandlerTests` and `GetPlanUsageReportHandlerTests`. No new `IgnoreQueryFilters()`; the rows in `architecture.md` stay as they are.
9. **Activating a plan that's too small says nothing.** `CashActivationForm.tsx`: Solo includes one artist, the test studio has two, and "What happens" doesn't mention it. The owner then reads "Artists 2 / 1" in orange on Billing with no words. When the studio has more artists than the chosen plan, add a line to "What happens": "Solo includes 1 artist and this studio has 2. They keep working, but the studio can't add another." First check in the code that this is all that follows (`EnsureWithinLimitAsync` for artists is called only in `AcceptStudioJoinInviteCommand`). It's a line to read, it doesn't stop the admin. The count: `useGetAdminStudioSummaryQuery(studioId)`, correct after point 8; while it loads or fails, leave the line out. The same sentence, for the owner, under "Artists" in Billing's "Plan usage" when it's over: "Your plan includes 1 artist. Everyone keeps working, but you can't add another."
10. **"Prefer to keep paying cash?"** stands on Billing even when there's no card to choose (`BillingPage.tsx` ~1078; `paidUnavailable`). There: "Questions about your payment? Contact us." With the card offer above it, the sentence stays.

**Tests:** one for each. **Help:** `client-cancel-booking` and `client-reschedule-booking`: one sentence that both end when the appointment starts. `admin-activate-cash-sub` (step "Read \"What happens\""): one sentence about too many artists; the manual's section for it the same. The rest skipped with the reason. **Tour:** none.

## 14. Done when

- [ ] Each step: its own PR, tests, counter-check, live check on all three hosts, 15 minutes of logs
- [ ] Help done or skipped with its reason in the PR's last commit
- [ ] Nothing on the "don't touch" list changed
- [ ] `architecture.md` and `frontend.md` where a rule changed
- [ ] A repo copy of this prompt under `docs/claude/`

**Commits:** `fix(public): …`, `test: …`, `feat(privacy): …`, `fix(a11y): …`, `fix(billing): …`, one for each step with its board name in brackets.

**Handoff:** `handoffs\code-to-desktop-small-repairs-2-<date>.md`, what was left out first, plus one line in `log.md`. Board: each name above.
