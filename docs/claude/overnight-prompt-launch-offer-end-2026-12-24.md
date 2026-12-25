# LAUNCH-OFFER-END: the 80% launch offer runs through 25 January 2027

- **Date:** 2026-12-24, Europe/Paris
- **Requester:** Phi. Source: the doc "TattooOS ads: specs for Engineering", Spec 1 (Marketing)
- **Written by:** Claude Desktop (engineering consultation), read-only against the code
- **Checked against:** `origin/main` `47e82832`. If a quoted line has moved, follow the code and say so in the PR.
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything here, merge and deploy included, and for nothing outside it.
- **Deadline:** live in production before **8 January 2027, 00:00 Europe/Tirane** (`2027-01-07T23:00:00Z`). After that the offer has closed, and reopening it is a new decision: stop and tell Phi.

## 0. Before you start

1. Runs 15 to 18 (support assistant) also change `support-kb/`, the generated Help files and `api-config-patch.yaml`. Start after them. **If they aren't finished by 3 January, run this between two of their steps:** it is small and has a deadline, and they don't.
2. `/version.json` on `tattooos.co`, `app.tattooos.co` and `staging.tattooos.co` names the same commit as `origin/main`, and `/health` is healthy.
3. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

```bash
git fetch origin
git worktree add ../wt-offer-end -b fix/launch-offer-end-2026-12-24 origin/main
# in the worktree: copy this file to docs/claude/ if it isn't there, then the checkpoint commit
git add docs/claude/overnight-prompt-launch-offer-end-2026-12-24.md
git commit -m "docs: prompt LAUNCH-OFFER-END (checkpoint before the change)"
```

One PR.

## 1. Decisions

**Made. Don't re-open them.**

| # | Decision | By |
|---|---|---|
| E1 | The offer's last day is 25 January 2027 in Tirana. It ends at 00:00 on 26 January, `2027-01-25T23:00:00Z`. This replaces the 8 December decision "do not move the date later". | Phi, 24 Dec 2026 |
| E2 | The Terms carry the new date. Only the date changes; every other word of the clause stays. | Legal, 24 Dec 2026, reported by Phi |
| E3 | Studios don't have to be told first. The Terms stay version 2, so `legalMeta.ts` does not change, "Last updated: 16 December 2026" included. | Legal, 24 Dec 2026, reported by Phi |
| E4 | `LaunchOfferEnd.FromLaunchDay` stays as it is, with its own tests. It is the default rule for proposing a date. The production value is now an approved exception to it, so the production test checks the approved day and no longer the rule. | Desktop |

**Flag in the handoff, don't decide:** Legal's approval is only reported. Ask Phi to save Legal's written answer in `claude-shared\legal\`, beside the signed pack of 16 December.

## 2. Don't touch

- Prices, `PercentOff`, `PokPlanCatalog`, the POK plans, plan limits, checkout and anything that talks to POK. The end date is a setting that checkout already reads.
- `LaunchOffer:StepUpEnabled`: stays false, and in no overlay.
- `LaunchOfferEnd.cs`, `LaunchOffer.cs` and the step-up handler. The step-up reads the same setting and does nothing before it.
- `legalMeta.ts` (E3) and every other sentence of the Terms.
- The staging overlay. Staging sets no end, so it shows no offer.
- Old prompts and reports that mention 7 January. They are history.

## 3. Constraints

No new package, no migration, no endpoint. TypeScript strict, no `any`; explicit C# types. No business logic in endpoints, no `useEffect` for data, tenant isolation and `.RequireAuthorization()` unchanged. Structured logs only, no PII. Tests and Help ship in the same PR. No skipped test, no raised limit. The repo is public: no real studio, artist or client in it.

## 4. Build

### 4.1 The setting: `k8s/overlays/production/api-config-patch.yaml`

Now:

```yaml
  # Launch offer (W1 S5a): 80% off every paid plan for studios that subscribe before this instant. Set on Phi's go
  # of 8 Dec 2026: production started billing through POK on 8 Dec 2026 (Europe/Tirane), so the offer ends at 00:00
  # Europe/Tirane on 8 Jan 2027, one month later (LaunchOfferEnd.FromLaunchDay; the pages name 7 January as the
  # last day). A UTC instant ending in "Z": anything else stops the API at start-up (LaunchOfferStartupCheck).
  # LaunchOfferProductionSettingTests checks this value against the rule. No value = no offer; a subscription
  # started during the offer keeps its price after this instant (the price is the POK plan's, not this setting's).
  LaunchOffer__EndsAtUtc: "2027-01-07T23:00:00Z"
```

Change to:

```yaml
  # Launch offer (W1 S5a): 80% off every paid plan for studios that subscribe before this instant. Phi moved the end
  # on 24 Dec 2026 (LAUNCH-OFFER-END), with Legal's approval of the new date in the Terms: the last day is 25 January
  # 2027, so the offer ends at 00:00 Europe/Tirane on 26 Jan 2027. It was 8 Jan, one month after the launch day.
  # A UTC instant ending in "Z": anything else stops the API at start-up (LaunchOfferStartupCheck). The date is also
  # in clause 6 of the Terms and in two Help articles: change them together, and only with Phi's and Legal's approval.
  # LaunchOfferProductionSettingTests checks this value. No value = no offer; a subscription started during the offer
  # keeps its price after this instant (the price is the POK plan's, not this setting's).
  LaunchOffer__EndsAtUtc: "2027-01-25T23:00:00Z"
```

### 4.2 The guard: `tests/Pena_e_Arte.UnitTests/Architecture/LaunchOfferProductionSettingTests.cs`

Today the first test compares the setting with `LaunchOfferEnd.FromLaunchDay(LaunchDayTirane)`, and the second works out the last day as `LaunchDayTirane.AddMonths(1).AddDays(-1)`. Both fail with the new value.

- Replace `LaunchDayTirane` with:

```csharp
    /// <summary>The offer's last day in Tirana, approved by Phi and Legal on 24 Dec 2026 (LAUNCH-OFFER-END). It is an
    /// exception to <see cref="LaunchOfferEnd.FromLaunchDay"/>, which gave 7 January. The Terms name the same day.</summary>
    private static readonly DateOnly ApprovedLastDayTirane = new(2027, 1, 25);
```

- First test, renamed `The_production_end_is_midnight_after_the_approved_last_day`: the parsed setting equals 00:00 Europe/Tirane of the day after `ApprovedLastDayTirane`, as UTC, with `Kind == Utc`. Assert the literal too: `new DateTime(2027, 1, 25, 23, 0, 0, DateTimeKind.Utc)`.
- Second test: the same assertions, with `lastDay = ApprovedLastDayTirane`. Open at 23:59 on 25 January, closed at 00:00 on 26 January.
- **New third test**, `The_terms_name_the_same_last_day_as_the_setting`: read `frontend/src/features/public/legal/platformTermsContent.ts` from the repo root and assert that it contains `subscribe by 25 January 2027`, built from `ApprovedLastDayTirane` with `"d MMMM yyyy"` and the invariant culture. It stops the setting and the Terms from drifting apart.
- Rewrite the class summary: it checks an approved day, not the rule.

Mutation-check: put the old value back and confirm that all relevant tests fail, then restore it.

### 4.3 The Terms: `frontend/src/features/public/legal/platformTermsContent.ts`, clause 6

`Studios that subscribe by 7 January 2027 pay 80% less` becomes `Studios that subscribe by 25 January 2027 pay 80% less`. Nothing else in the paragraph. Above it, extend the RUN16 comment: `The launch offer's date: 25 January since LAUNCH-OFFER-END (Legal, 24 Dec 2026); the rest is counsel's signed 3.1, verbatim.`

`frontend/src/features/public/__tests__/LegalTextsRun16.test.tsx`: the `["3.1", …]` row gets the new date, with a comment that the date, and only the date, differs from the signed pack. Add to "the replaced sentences are gone": the Terms don't contain `7 January 2027`.

### 4.4 Two code comments

- `frontend/src/features/billing/utils/launchOffer.ts`, above `offerLastDayShort`: `(no year: it is always within a month)` is no longer true. Change to `(no year: the end is always a few weeks away)`. No behaviour change.
- `frontend/src/features/public/pricingCopy.ts`, above `offerStandardPriceLine`: the example `"7 January 2027"` becomes `"25 January 2027"`.

### 4.5 Nothing to change, but prove it

`/pricing` (strip, countdown, price lines), the in-app plan page and `ReferralSignupNotice` read `endsAtUtc` from the API. Add one case each, with `endsAtUtc: "2027-01-25T23:00:00Z"`:

- the test file that covers `offerLastDay`: returns `25 January 2027`;
- `frontend/src/features/billing/__tests__/launchOffer.test.ts`: `offerLastDayShort` returns `25 January`;
- `pricingTimeLeft.test.ts`: more than 31 days left reads correctly, for example `32 days 4 h`.

`ReferralSignupNotice` says "before your trial does". That stays true for everyone who can still see it: a referred trial lasts 44 days, so one started on 24 December or later ends in February.

## 5. Help, part of done (rule 7)

The source is `support-kb/en/`. **Never edit `helpContent.ts` or `frontend/public/user-manual/index.html` by hand.**

| Article | Now | Change to |
|---|---|---|
| `owner-subscribe`, tip "A launch offer runs until…" | `7 January 2027, its last day` and `"Launch offer: last day 7 January"` | `25 January 2027, its last day` and `"Launch offer: last day 25 January"` |
| `owner-subscribe`, tip "The struck-through price…" | `"Launch offer until 7 January 2027.` | `"Launch offer until 25 January 2027.` |
| `owner-referral`, tip "Launch offer:" | `The launch offer ends on 7 January, before your trial does.` | `The launch offer ends on 25 January, before your trial does.` It stays true: the tip is about a studio that signs up now (§4.5). |

Then, in `frontend/`:

```bash
node scripts/kb/export-manual.ts
node scripts/kb/validate.ts
node scripts/kb/export-manual.ts --check
node scripts/kb/fact-check.ts origin/main owner-subscribe owner-referral
```

`fact-check` **will** report these sentences, because it protects dates and prices. The only accepted reports are the ones about 7 and 25 January. Paste its output in the PR.

`frontend/src/features/help/__tests__/referralCopy.test.ts`: the expected tip gets `25 January`.

**Onboarding tours:** no change. No step names the offer or a date.

## 6. `docs/claude/architecture.md`

1. In the row "W1 step 4 and the launch offer's end in production (2026-12-08)", put this before "Do not move the date later": `**Superseded 24 Dec 2026 by LAUNCH-OFFER-END below: the last day is 25 January.**` Leave the rest as history.
2. New Decisions Log row:

> | The launch offer runs through 25 January 2027 (Phi, 2026-12-24) | **LAUNCH-OFFER-END.** `LaunchOffer__EndsAtUtc` in the production overlay is `2027-01-25T23:00:00Z`: 00:00 Europe/Tirane on 26 January, so 25 January is the last day. It replaces "do not move the date later" of 8 Dec. **Why:** the ads name 25 January, and the site has to show the same offer. **Legal (24 Dec, reported by Phi):** the new date is approved in clause 6 of the Terms; studios needn't be told first; the Terms stay version 2. `LaunchOfferEnd.FromLaunchDay` stays the default rule, and `LaunchOfferProductionSettingTests` now checks the approved day and that the Terms name it. Studios already on an offer plan are untouched, and the step-up stays off. | An end date that moves once, before it is reached and in the customer's favour, takes nothing away from anyone. A second extension would make "last day" untrue: ask Legal and Marketing before another. |

3. In "`One month after the launch at 12 midnight` (Q5)": add "(production uses an approved later date since 24 Dec 2026, LAUNCH-OFFER-END)".

## 7. Benchmark

None used: this is a commercial date, not a product pattern. The pattern itself stays as built: one end date from the server, a countdown, and the standard price shown beside the offer price.

## 8. Live check, read-only

1. `GET https://tattooos.co/api/v1/public/plans`: each paid plan's `offer.endsAtUtc` is `2027-01-25T23:00:00Z`.
2. `/pricing` on `tattooos.co` and `app.tattooos.co`: "last day 25 January 2027", and a countdown to it.
3. `/terms`: 25 January in clause 6, and "Last updated: 16 December 2026. Version 2."
4. `/user-manual/index.html`: no "7 January".
5. `/health` healthy, and the API pods restarted without `LaunchOfferStartupCheck` failing.
6. Staging still shows no offer.

Don't sign in, sign up or subscribe on a hosted site. If a check fails, revert the merge and confirm production is healthy. Then find the cause and try once more. If it fails again, revert and tell Phi at once, because of the deadline.

## 9. Done

- [ ] CI and CodeQL green; one PR merged and live **before 7 January 2027, 23:00 UTC**. The PR gives the time it went live.
- [ ] `git grep -nE "7 January|2027-01-07" -- frontend/src frontend/public support-kb k8s` returns only the lines that explain the old date.
- [ ] No change in prices, POK code, `legalMeta.ts`, the staging overlay or the step-up switch.
- [ ] Help regenerated, `--check` green, the `fact-check` output in the PR.
- [ ] No PII in logs, no real person or studio in the repo.
- [ ] Handoff `claude-shared\handoffs\code-to-desktop-launch-offer-end-2026-12-24.md`, one `log.md` line. **Phi's checks:** tell Marketing that the date is live, so the video end cards can say 25 January; sign in as an owner and look at Billing → Subscribe.

Commit message: `fix(billing): the launch offer runs through 25 January 2027 (LAUNCH-OFFER-END)`
