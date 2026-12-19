# Overnight prompt: pricing page redesign (LP2)

| | |
|---|---|
| Date | 2026-12-04, Claude Desktop (Engineering Consultation) |
| Requester | Phi: "for the pricing page, copy this model and structure and everything but on the same theme" (5 screenshots of a competitor-style pricing page, 4 Dec 16:29) |
| Board row | LP2 (POK and Finance status) |
| Mode | Fully autonomous, no user present. Frontend only. The price offer is shown only when the API supplies it; nothing here changes what anyone is charged |
| Where it runs | The **main checkout**, on the same branch as LP1 or a branch stacked on it (`feat/pricing-page-2026-12-04` from `feat/landing-page-2026-12-04`). **Run after LP1 Phase 1**: this prompt relies on its `[data-theme="public"]` accent scope |
| Base | `origin/main` = `a4df2348` |

## 0. Before starting

```bash
cd "Pena e Arte"
git fetch origin
git switch feat/landing-page-2026-12-04 && git switch -c feat/pricing-page-2026-12-04
```
Never commit to `main`. The same rules as LP1 §0 apply (Vite on :5173 stays up; no backend build). If LP1 Phase 1 hasn't landed on the branch, stop and report.

## 1. What is being built: the reference layout, translated

Phi's reference is a pricing page with this structure. **Copy the structure and behaviour, not the wording, colours or brand.** All text is placeholder (`pricingCopy.ts`, `// TODO(marketing)`), styled in TattooOS's public theme (LP1 Phase 1 tokens), never the reference's lime/pink gradients.

| Reference element | TattooOS version | Decided by |
|---|---|---|
| H1 + one-line sub | Same, placeholder copy | — |
| Monthly / Annual switch with "Save up to 65%" | Monthly / Annual switch with **"Save up to 17%"**, computed from the API's `yearlyMonthsFree` (yearly = 10 × monthly, D6). Floor it, so it never overstates. Monthly is the default (D6) | D6 |
| Top "Free for 3 days" card: card required, auto-charged after, "how to cancel auto-renewal" pop-up | Top **"Free for 14 days, no card needed"** card. Its pop-up is **"What happens after the trial"**: you move to Free, nothing is charged, your data stays. CTA "Start free trial" → `/register` | Phi, 4 Dec (D11/D12 kept) |
| Model chips + "all top models" pop-up | **Feature chips** (booking, deposits, consent forms, design approvals, reminders, client profiles) + a **"What's in the trial"** pop-up listing what the trial unlocks | — |
| Two paid cards (Plus, Ultra) | **Three paid cards: Solo, Studio, Studio Plus.** Side by side from `lg`, stacked below | Assumption A1 |
| Free tier | One line under the trial card: "Or stay on Free: 1 artist, 20 appointments a month" (values from the API, never typed) | Assumption A1 |
| "Most popular" chip on Ultra | **"Best for most studios"** chip on **Studio**. "Most popular" would be untrue with no paying studios | Assumption A2 |
| Struck "was" price + "-42%" badge | **Launch offer: 80% off monthly and yearly, for everyone, for a set launch period.** Shown **only** when the API returns an `offer` for that plan (§4); otherwise plain prices | Phi, 4 Dec; §2 F1–F6 |
| "/mo, billed yearly" + "Save $1,008" | On Annual: the monthly equivalent (yearly ÷ 12, rounded down to whole ALL) "/mo, billed yearly", **and the yearly total on the line below** (the total must always be visible). Button badge: "Save 17%" | — |
| "1,000 credits → 500 images / ~67 videos" | Headline block: **artists**, then **SMS reminders a month**, then **appointments** ("Unlimited" on paid plans) | Assumption A2 |
| "Included in plan" with ✓ / ✗ | Same **rows on every card, in the same order**, ✓ or ✗ from the API flags: branding removed, email campaigns, API and webhooks, storage (value), locations (value) | — |
| Small-print note + "See how to cancel" link | A note: the trial terms, the offer's end date and what happens after it (§2 F2), the yearly refund rule (link `/terms`), and the VAT sentence (F5). The link opens the "What happens after the trial" pop-up | — |

**Assumptions taken because Phi didn't answer (the PR description repeats them, and Phi can change them):**
- **A1:** trial card on top, three paid cards, Free as a single line.
  *Status 2026-12-19: "Free as a single line" is superseded by FC1 (architecture.md, Decisions Log): Free is the first plan card.*
- **A2:** "Best for most studios" on Studio; the headline block is artists + SMS + appointments.

## 2. Decisions to flag (money: these are **not** built here)

Phi's decision (4 Dec, in chat): **80% off, monthly and yearly, for everyone, for a set launch period.** At the standard prices (2,000 / 4,500 / 9,000 ALL a month; 20,000 / 45,000 / 90,000 a year) that gives **400 / 900 / 1,800 ALL a month** and **4,000 / 9,000 / 18,000 ALL a year**.

| # | Open question | Owner | Why it matters |
|---|---|---|---|
| F1 | **End date** of the launch period | Phi | A struck price must state its limit; the page prints "until <date>" |
| F2 | **After the end date:** does a studio that subscribed during the offer keep 80% off, step up to the standard price (when, with how much notice), or keep it for N charges? | Phi, then Legal | Decides the note's wording and the POK plan design (fixed-amount plans can't change price by themselves) |
| F3 | **Founding offer (D19, 25% off, first 10 studios, 12 charges):** replaced, kept alongside, or dropped? | Phi / Finance | Two offers on one card would confuse; L13 (Terms) covers founding |
| F4 | **Margin:** at 400 / 900 / 1,800 ALL a month each plan earns less than Finance's worst-case running cost per studio (592 / 1,454 / 3,023 ALL, mostly SMS) | Finance | Every subscriber during the offer is a loss in the worst case |
| F5 | **VAT sentence:** are the prices VAT-inclusive, exclusive, or is VAT not charged? | Legal / Finance | The small print states it; don't guess |
| F6 | **Terms and checkout:** the Terms carry the ALL prices (D3/D4). Charging 80% less needs a Terms line (new Legal item) and POK plans at the offer amounts (W1). **The page shows the offer only when checkout really charges it**; that's why it reads `offer` from the API (§4) | Legal, W1/W2 | Showing a discount that checkout doesn't apply is a misleading price claim |

**Until F1, F2 and F6 are settled, the API returns no `offer` and the page shows plain prices with the yearly saving.** That's a complete, honest page on its own.

## 3. Do not touch

Everything in LP1 §3, plus:
- **`frontend/src/features/public/planHighlights.ts`**: W2's. This page stops importing it (the ✓/✗ rows replace the bullets; §5). **Don't edit or delete it.** W2 decides its fate. Note it in the PR.
- **Backend:** `GetPublicPlansQuery.cs`, `PublicPlanResponse` (C#), `PublicEndpoints.cs`, `DataSeeder`, POK plan provisioning. The `offer` field and the SMS allowance field come from W2 / W1 / W3 (§4).
- **`/register` and the checkout:** no change. "Choose Solo" etc. go to `/register` (a studio picks and pays for a plan inside the app after it registers). Phase 0 verifies this.

## 4. Data contract the page reads

Today (read at `a4df2348`, `frontend/src/features/public/publicApi.ts`):
```ts
export interface PublicPlanPriceResponse { interval: string; price: number; }
export interface PublicPlanResponse {
  name: string; currency: string; prices: PublicPlanPriceResponse[]; yearlyMonthsFree: number | null;
  allowBrandingRemoval: boolean; allowMarketingCampaigns: boolean; allowApiAccess: boolean;
  maxArtists: number | null; maxAppointmentsPerMonth: number | null; maxNotificationsPerMonth: number | null;
  maxStorageGb: number | null; maxLocations: number | null;
}
```
`GetPublicPlansHandler` returns every plan with an active price, cheapest first, with `currency` = `MrrRules.PlatformCurrency`. Today's tiers and currency are pre-W2 (EUR, old names). The page must work with whatever the API returns: **no plan name, price or limit is typed into the frontend**, except to choose which card gets the A2 chip (by name `"Studio"`, a single constant).

**Add on the frontend only, as optional fields** (the backend adds them later through W2 / W3 / W1; they're absent until then):
```ts
export interface PublicPlanOfferResponse {
  percentOff: number;                 // 80
  endsAtUtc: string;                  // ISO 8601
  prices: PublicPlanPriceResponse[];  // the amounts checkout really charges during the offer
}
// on PublicPlanResponse:
  offer?: PublicPlanOfferResponse | null;
  maxSmsPerMonth?: number | null;     // W3; until it exists, the SMS line falls back to maxNotificationsPerMonth labelled "reminders"
```
Offer rendering rule: show the struck standard price and the offer price **only if** `offer` is present, `endsAtUtc` is in the future (by the client clock, re-checked on render), and `offer.prices` has the interval being shown. Otherwise render plain prices. Never compute an offer price from `percentOff`; the badge shows `-{percentOff}%`, but the amounts come from `offer.prices`.

The note for W2/W1 (the C# side of this contract) goes in the W2 prompt. Desktop owns that; it isn't part of this run.

## 5. Constraints

As LP1 §4, plus:
- The switch is a real control: two radio buttons styled as a segmented switch (`role="radiogroup"`, arrow keys), or a `button` with `role="switch"` and `aria-checked`. 44px target. The label states the effect ("Annual, save up to 17%").
- Pop-ups use the existing `@/shared/components/ui/dialog` (Radix). It portals to `<body>`, so **extend LP1's `[data-theme="public"]` block** with `body:has([data-theme="public"]) > :not(#root)` (both schemes), exactly as After Hours does. Focus goes into the dialog and returns to the opener; Escape closes it.
- Prices through `formatCurrency(amount, plan.currency)`. Struck prices in `<s>`, with visually hidden text "was" / "now" (a struck price read aloud without context is meaningless).
- **No pre-ticked choices, no countdown timer, no fake scarcity.** The end date is a plain date.
- Loading / error / empty states keep today's behaviour and copy (skeletons, the "temporarily unavailable" line with a `/contact` link, "being finalized"). Render **three** skeleton cards.

## 6. Phases

### Phase 0: verify
- `PricingPage.tsx` matches the quote in this file's companion (read it; today it's a two-column grid of `PlanCard`s with bullets from `planHighlights`).
- How a visitor gets from "Choose <plan>" to paying: confirm `/register` → owner billing page. If registration accepts a plan parameter (`?plan=`), use it; if it doesn't, link to `/register` plainly and **don't add** a parameter (that touches `RegisterStudioPage`, out of scope).
- The trial length shown: confirm 14 days in the backend (search `TrialExpiryJob` / the subscription code for the trial length). If the code says otherwise, print what the code says and flag the mismatch with D11.

### Phase 1: layout and switch
**Change:** new `frontend/src/features/public/pricingCopy.ts` (all strings, `TODO(marketing)`). Rewrite `PricingPage.tsx` into small components in `features/public/components/pricing/`: `BillingSwitch`, `TrialCard`, `PlanCard`, `PlanPrice`, `IncludedList`, `TrialEndsDialog`, `TrialIncludesDialog`. Paid plans = plans with a non-zero monthly price. The Free plan = the plan whose prices are all 0 (feeds the "Or stay on Free" line; if there's none, hide the line). The A2 chip goes on the plan named `"Studio"`; if no such plan exists, no chip.

**Tests** (`src/features/public/__tests__/PricingPage.test.tsx`, fixture plans for Free/Solo/Studio/Studio Plus):
- Monthly is selected by default; switching to Annual changes every card to "/mo, billed yearly" and shows the yearly total; the switch label shows "Save up to 17%" from a fixture with `yearlyMonthsFree = 2`, and nothing when it's `null`.
- Three paid cards in API order; the chip is only on Studio; every card has the same included rows in the same order with the right ✓/✗ (`aria-label` "Included" / "Not included").
- The Free line shows the Free plan's limits from the fixture; hidden when there's no zero-price plan.
- Loading (three skeletons, `aria-busy`), error and empty states as before.
- No class containing `violet-`; no import of `planHighlights`.

### Phase 2: trial card and pop-ups
**Change:** `TrialCard` with chips, "What's in the trial" (`TrialIncludesDialog`) and "What happens after the trial" (`TrialEndsDialog`, also opened from the small-print link). Dialog body: trial length from Phase 0, "no card", "after the trial you move to Free and nothing is charged", "your clients, bookings and files stay", "choose a plan any time from Billing".

**Tests:** both dialogs open from their triggers, trap focus, close on Escape and return focus; the after-trial dialog never mentions a charge or a card.

### Phase 3: offer display (dormant until the API sends `offer`)
**Change:** `PlanPrice` implements the §4 rule. With an offer: `<s>` standard price + offer price + "-80%" badge on the button, and on the trial-card side a strip "Launch offer: 80% off until <date>" (date formatted in Europe/Tirane, plain). The small print gains the F2 sentence (**placeholder**, until Phi answers F2).

**Tests:** with no `offer`, nothing is struck. With an `offer` whose `endsAtUtc` is in the past, nothing is struck. With a valid offer: the struck amount equals the standard price, the shown amount equals `offer.prices` (assert it is **not** computed from `percentOff`: use a fixture where the two disagree), and the badge reads `-80%`. On Annual with an offer lacking a yearly price, the plain yearly price shows.

### Phase 4: Help and docs (part of the definition of done)
- **Manual** `frontend/public/user-manual/index.html`: there's no pricing section today, so add **`guest-pricing`** after `guest-home` (from LP1), in the same shape: the Monthly/Annual switch and the yearly saving, the trial card (14 days, no card, then Free), the three plans and the included rows, that prices come from the live catalogue, and (one sentence) that a launch offer shows only while it's active. Add a sidebar link. In `guest-register-studio`, add "Choose a plan on Pricing, then register".
- **`helpContent.ts`:** no change. The page is public and Help mounts only in signed-in layouts (LP1 Phase 2 reasoning; re-check the grep). **But** check the owner billing article (`owner-subscribe` is Code's section while S3 is open): if it describes the trial differently from this page, **don't edit it**; list the mismatch in the report for Desktop.
- **Tours:** none. No tour reaches `/pricing`.
- **`docs/claude/architecture.md`:** a Decisions Log entry "Pricing page redesign (LP2)" (reference structure, A1/A2, the offer-only-from-API rule and why, F1–F6 open) and a Feature Module Map line for `components/pricing/`.

**Benchmark note:** monthly/annual switches with the saving on the switch, one highlighted tier, the same feature rows across cards, and the total price near any per-month figure are standard on vertical booking SaaS pricing pages, as in the reference Phi supplied. Deliberate divergences: no card-required trial (D11), no "Most popular" claim, no countdown, and the offer shown only when it is really charged.

## 7. Do not build blind (spec only)

| Item | What it needs |
|---|---|
| The **offer itself**: `offer` in `PublicPlanResponse` (C#) and the POK plans at 400 / 900 / 1,800 and 4,000 / 9,000 / 18,000 ALL (+ EUR?) with checkout choosing them while the offer is active | F1, F2, F3, F6 answered; Legal's Terms line; W2 (catalogue fields) + W1 (POK plans, checkout selection, what happens at the end date per F2). Desktop specs it in W2/W1 |
| `maxSmsPerMonth` in the API | W3 |
| A plan parameter on `/register` | Its own small spec (touches registration) |

## 8. Self-check

- [ ] `npm run lint`, `npx tsc -b`, `npm test`, `npm run build` green in `frontend/`; Playwright `accessibility.spec.ts` (add `/pricing` with a dialog open, both schemes) and `reflow-200-text.spec.ts` (`/pricing` at 320px: cards stack, no sideways scroll).
- [ ] No price, plan name or limit typed in the frontend except the A2 constant `"Studio"`; no offer amount computed from a percentage.
- [ ] With the real API today (no `offer`), `http://localhost:5173/pricing` shows no struck price.
- [ ] `git diff --stat` shows no backend file, no `planHighlights.ts` edit, nothing from LP1 §3.
- [ ] Manual has `guest-pricing` + sidebar link + the `guest-register-studio` line; `helpContent.ts` and tours untouched, with reasons in the PR.

## 9. Deliverable

- PR **"Pricing page redesign (LP2)"**, stacked on LP1. Its description lists A1, A2, F1–F6 and the Help verdicts. **Merge after LP1, and only with Phi's go** (it presents prices). One merge at a time, after main's CI and CD finish.
- Commits: `feat(public): pricing page layout and billing switch (LP2 phase 1)`, `feat(public): trial card and pop-ups (LP2 phase 2)`, `feat(public): dormant launch-offer display, API-driven (LP2 phase 3)`, `docs: LP2 manual section, decisions log (LP2 phase 4)`.
- Report: `claude-shared\handoffs\code-report-pricing-page-<date>.md`, including Phase 0's findings (register path, trial length) and any Help mismatch found in `owner-subscribe`.
