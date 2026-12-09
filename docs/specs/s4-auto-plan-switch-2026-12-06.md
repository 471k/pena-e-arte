# S4-auto. Change plan without entering the card again; the launch-offer step-up (S5b); MRR in lek

**Status:** spec only. Not built. **Blocked on:** POK (whether a card saved by a subscription checkout can be
charged with `confirm-with-card`; part of the open question Q22 in the POK email), and Finance (how MRR counts
subscriptions billed in lek).
**Written:** 7 December 2026, everything-buildable run, Phase 14. Covers three items that share one mechanism.

**Status, S4-auto (9 December 2026):** POK answered yes on staging (8 December 2026: `confirm-with-card` with body
`{ cardId }` charges a card saved by a subscription checkout). Built, dormant: the client call and the **upgrade** on
the saved card, behind `PokSubscriptions:SavedCardPlanChangeEnabled` (false in every environment). It is switched on
only after the POK staging test of the branch and Phi's go. The period-end job (a downgrade on the saved card) was
added afterwards in the same change, behind the same switch: table `pok_period_end_charges` (migration
`AddPokPeriodEndChargesAndLaunchOfferStepUps`), job `pok-period-end-charges` every 15 minutes, and the owner's stop
(`POST /api/v1/billing/subscription/pok-change/automatic-charge/stop`). Differences from the shape below: the studio is
on Free for up to one job run between the old subscription's end and the charge (POK can't start the new one first),
and a failed charge falls back to Free with "Confirm with your card" at once, with an email (no deadline before Free).
Not shown: "the card ending 4242" (the masked card number is never read into the app).

**Status, S5b (9 December 2026):** built, dormant, behind `LaunchOffer:StepUpEnabled` (false in `appsettings.json`
and in no overlay). Table `launch_offer_step_ups` (same migration), hourly job `launch-offer-step-up`. The minimum
notice is one calendar month in Europe/Tirane (`LaunchOfferStepUpRules.EarliestMove`), not 30 days. The move uses the
saved card when that switch is on, otherwise the fallback ("Confirm with your card" at the standard price). The
notice text is a placeholder marked `TODO(legal L14)`. Not built: the admin step-up list.

## What

1. **S4-auto.** When a studio changes plan on POK, the new plan starts on the saved card. Today the owner pays
   again on POK's page.
2. **S5b, the step-up.** When the launch offer ends, each offer subscriber moves to the standard price at their
   own renewal, after notice, without a new checkout if POK allows it.
3. **MRR in lek.** The admin revenue figures count subscriptions billed in lek. Today they are excluded.

## Why it is blocked

- **POK has no plan change.** `IPokSubscriptionClient` has create, get, cancel, card update, retry and list
  events; there is no call that moves a subscription to another plan, and POK refuses to undo a pending
  cancellation. The only routes are (a) cancel at period end and start a new subscription with a new checkout
  (what is built), or (b) `confirm-with-card` on a card POK has saved. Whether a card saved by a **subscription**
  checkout qualifies for (b) is unanswered.
- **Finance** has not said whether lek subscriptions are converted for MRR (and at which rate) or shown as a
  second figure. `MrrRules.PlatformCurrency` is `eur` and anything else is excluded on purpose ("never converted").

## What exists today (W1 S4 and S5a, on main)

- **Upgrade:** a new POK subscription and its checkout; when it is paid, the old one is cancelled and the unused
  part is owed back by transfer (`PokUpgradeCompletion`, table `pok_upgrades`).
- **Downgrade:** POK cancels at period end and the new plan is stored as pending; at the period end the studio
  drops to Free and Billing shows "Confirm with your card".
- **Launch offer (S5a):** offer plans in the catalogue, gated by `LaunchOffer:EndsAtUtc`. Nothing moves a
  subscriber off the offer price.
- **Flagged gap:** category leaders change plan in place on the saved card with proration.

## Proposed shape

### If POK answers "yes, the saved card can be charged"

- `IPokSubscriptionClient.ConfirmWithCardAsync(merchantId, subscriptionId, savedCardId, ct)` (name to follow POK's
  reference).
- **Downgrade and step-up:** at the period end a job creates the new subscription and confirms it with the saved
  card. Success: the studio never touches Free. Failure (declined, 3DS required, card expired): fall back to
  today's "Confirm with your card", with an email, and a deadline before Free.
- **Upgrade:** the same call, immediately, then the existing completion (cancel the old one, record the refund
  owed).
- Every automatic charge is announced: the owner confirmed the plan and price in the app (the quote they
  accepted is stored), and an email says the amount and the date before it happens.

### If POK answers "no"

- Nothing changes for S4: the checkout stays.
- **S5b** uses the fallback only: notice by email at least 30 days before, then at the subscriber's renewal the
  offer subscription is cancelled at period end and Billing shows "Confirm your new price" with a deadline, then
  Free. This costs conversions and must be shown to Finance as a number (how many offer subscribers there are)
  before it is chosen.

### S5b job (either answer)

- At `LaunchOffer:EndsAtUtc`: one notice email per offer subscriber, recorded so it is sent once. The text goes
  through Legal (L14).
- At each subscriber's first renewal that is at least 30 days after their notice: the move, by the route above.
- Entity: `LaunchOfferStepUp` (studio, subscription, notice sent at, due at, state, outcome). Migration: one new
  table. One audit-log entry per move.
- Idempotent: the job can run twice on the same day and move each subscriber once.

### MRR in lek

**Status (8 December 2026): built (B9), by the run prompt's decision and until Finance rules: per-currency figures plus a euro total at the stored Bank of Albania rate on the MRR card and ARPA; the trend per currency; movements and retention still euro-only (the ledger has no currency column). See the Decisions Log row "MRR in lek".**

Two shapes, Finance picks:

- **Second figure:** MRR shown per currency ("€ 1,240 + 86,000 L"), nothing converted. The smallest change and
  the one that cannot mislead.
- **Converted:** lek converted to EUR at a rate fixed per month (the platform already stores exchange rates),
  with the rate and its date shown beside the figure. Needs a rule for which rate, and restates history when the
  rule changes unless each month's rate is stored.

Either way `MrrRules` stops silently dropping lek subscriptions: until a rule exists, the admin page should say
"n subscriptions in lek are not in this figure", which is a small, unblocked change worth doing first.

## Endpoints

No new owner routes for S4-auto (the existing change-plan route keeps its shape; the answer says whether a
checkout page is needed). Admin: `GET /api/v1/platform/launch-offer/step-ups` (`AdminOnly`) to see who has been
notified, who is due and who fell back.

## UI

- Billing: after a change, "Your plan changes on 14 January. We will charge the card ending 4242" instead of
  "Confirm with your card", when the saved-card route is available.
- Billing, offer subscribers: a banner from the notice date with the new price and the date.
- Admin: the step-up list; MRR per the chosen shape.

## Tests

- The saved-card charge: success, decline, 3DS required and timeout each leave a defined state; none leaves a
  studio paying twice or on a plan it did not confirm.
- The step-up job: once per subscriber, never before 30 days after the notice, never for a subscriber who already
  changed plan or cancelled.
- A failed automatic charge falls back and emails; the deadline moves the studio to Free.
- MRR: a lek subscription is counted (or listed as excluded) and never added to EUR as if it were EUR.
- No card number, no full POK id in any log line.

## Help-sync obligations

- `helpContent.ts`: the owner billing and change-plan articles, the launch-offer FAQ ("What happens when the
  offer ends?"), the admin revenue article.
- Manual: the same passages.
- Tours: none expected.
- Emails: the notice and the "your price changed" receipt, through Legal.

## Benchmark

Changing plan on the saved card, with proration, is the standard in subscription products; a re-entered card is a
known gap of this provider and is already flagged in the Decisions Log.

## Open questions

1. **POK:** does a subscription checkout save a card that `confirm-with-card` accepts? If yes, is 3DS required
   again, and how is a declined automatic charge reported?
2. **Finance:** MRR in lek: a second figure, or converted (which rate)?
3. **Legal (L14):** the notice text and the minimum notice period.
4. **Phi:** if POK says no, is the step-up worth the lost subscribers, or does the offer price stay for those who
   have it?
