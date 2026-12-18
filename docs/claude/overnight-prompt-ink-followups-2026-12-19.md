# Overnight prompt: INK-FOLLOWUPS, the rating badge, the live check's beacon filter, and Marketing's wording (19 Dec 2026)

| | |
|---|---|
| Date | 2026-12-19, written by Claude Desktop |
| Requester | Phi. Form "After the re-land: 4 decisions, 19 Dec" (claude.ai artifact `c0779abd`), saved 00:32 Paris: **"Go, one PR"** for the two fixes; Marketing "Sent", with Marketing's answers now in the copy sheet; other public pages in ink "After RUN20"; phone check "Not yet". Copy: `claude-shared\landing-page\forms\decisions-2026-12-19-after-reland.html` |
| Origin | Code's session file `claude-shared\handoffs\code-to-desktop-session-redesign-ink-reland-2026-12-18.md` §2.4 (build plan) and the run handoff `code-to-desktop-redesign-ink-reland-2026-12-18.md` ("Read first" items 1 and 3). Marketing's answers: the "Marketing's answers" section at the end of `handoffs\code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md` |
| Mode | **Fully autonomous, no user present.** Phi's go covers building, merging to `main` and the deploy that follows, under the merge and revert rule in §7 (the same as REDESIGN-INK-RELAND). |
| Base | `6d50007b` (main = production = staging, 19 Dec 00:08) |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site. |

## 0. Before you start

```bash
git fetch origin
git checkout main && git pull --ff-only
git log -1 --format=%H        # expect 6d50007b…. If main moved: read git log 6d50007b..main; anything touching
                              # PortfolioFeed.tsx, e2e/live-public, homeCopy.ts, searchCopy.ts, ThisWeek.tsx or help: stop and report.
git status                    # clean; if not: git commit -am "chore: checkpoint before INK-FOLLOWUPS"
```

Work in a worktree if another session uses the main checkout. Not in the Tuesday 04:00–08:00 window.

## 1. Goal

| Step | What ships | Who sees it | Size |
|---|---|---|---|
| 1 | **INK-FOLLOWUPS** (one PR, Phi's go): Discover's photo **rating badge read by screen readers**; the **live check ignores only the traffic beacon's 429** | Screen-reader users on Discover; the release path | Small |
| 2 | **Marketing's wording** (one copy-only PR): 5 replacements and the `TODO(marketing)` markers removed from the placeholders Marketing kept | Every visitor (Home, Discover), owners (dashboard) | Small |
| 3 | Close: handoff, board notes, log | — | — |

About 2.5 hours, mostly CI and the two deploys. Two independent branches, each from a fresh `main` (Step 2 starts after
Step 1 is live, so its live check runs on top of Step 1's).

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| F1 | **Both fixes in one PR**, same rules as the re-land: merge when green, check live, revert and stop on a failure. | Form Q1 "Go, one PR" |
| F2 | **The rating badge uses visually hidden text, not `role="img"`.** The badge's container loses its `aria-label`; a `sr-only` span carries "Rating: {n} out of 5"; the star and the number stay `aria-hidden`. Real text reads the same way in every screen reader and is picked up by translation later; `role="img"` on a div holding text is the weaker of Code's two options. | Desktop |
| F3 | **The beacon filter matches the response, not the message.** A console error is ignored only when it is the browser's "Failed to load resource" line *and* its `location().url` path is exactly `/api/v1/public/traffic/beacon` *and* the suite saw a **429** response for that URL. Every other console error, every other status from the beacon (500 included), and every page error still fails the test. No pause between hosts. | Code §2.4 item 2, Desktop |
| F4 | **Marketing's answers ship as written** in the copy sheet's "Marketing's answers" section: City name "Tirana" (no change); owner tour step 1 confirmed (no change); Albanian word forms checked (no change); **Replace R1–R5**; every other string kept; `TODO(marketing)` removed from each kept placeholder the section lists. Desktop checked R2's claim against `pricingCopy.ts` (`TRIAL_CTA` = "Start your free trial", `TRIAL_DAYS` 14, `trialTitle` "… days free. No card needed.") and R4's against `GetOwnerExceptionsQuery.WindowDays` = 7: both true. | Copy sheet, Phi's form Q3 |
| F5 | **R2 changes only Home's band button.** "Register your studio" stays everywhere else it appears today (Discover's header, the map, the register page, FAQ, `MarketingCtaRow`). Note the mismatch in the handoff for Marketing; don't change other pages. | Desktop |
| F6 | **The other public pages in ink wait until after RUN20.** Not in this run. | Form Q2 |

## 3. Decisions to flag, not make

- **A rated photo with no average.** The badge renders when `reviewCount > 0`; if `averageRating` is `null` it shows a bare star and the hidden text reads "0". Keep today's condition; list it in the handoff if you see it can happen (check the DTO and the query).
- **Any `TODO(marketing)` in `homeCopy.ts` that Marketing's list doesn't name**: leave it, and list it in the PR and the handoff.
- **Marketing's R2 vs. the rest of the site** (F5): flag only.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds:
  - the brand package;
  - the `[data-theme]` blocks in `index.css`;
  - the role layouts;
  - every public page other than Home and Discover, and `SiteFooter.tsx`;
  - booking, payments, POK, billing, auth, migrations;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards.
- **Exceptions in this run:**
  - `PortfolioFeed.tsx`, the rating badge only (Step 1);
  - `ThisWeek.tsx`, its two strings only (Step 2).
- No backend change in either step. No migration, no new package.
- The live suite's assertions: change only `collectErrors` (F3) and the one Home CTA test Step 2 renames. Don't loosen anything else.
- No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching (RTK Query owns requests).
- **Types:** TypeScript strict, no `any`. Explicit C# types.
- **Logging:** never log PII or a search text. Serilog only, no `console.log` in production paths.
- **Tests** ship with every change.
- **WCAG 2.2 AA:**
  - contrast 4.5:1 / 3:1;
  - visible focus;
  - 320px / 400% reflow;
  - reduced motion, forced colors.
- Never weaken an accessibility assertion to make a test pass.
- **Mutation-check every new test that guards a fix:** it must fail with the fix reverted. Say in the PR how you checked.

## 6. Read first (live source at `6d50007b`, verified by Desktop)

**`frontend/src/features/public/components/PortfolioFeed.tsx`, lines 424–434:**
```tsx
        {image.reviewCount > 0 && (
          <div
            className="flex items-center gap-0.5 shrink-0"
            aria-label={`Rating: ${image.averageRating?.toFixed(1) ?? "0"} out of 5`}
          >
            <span aria-hidden="true" className="text-yellow-400 text-[10px]">★</span>
            <span aria-hidden="true" className="text-white/60 text-[10px]">
              {image.averageRating?.toFixed(1)}
            </span>
          </div>
        )}
```
A `div` with no role can't carry `aria-label` (axe `aria-prohibited-attr`, serious). No live photo has a rating yet.
Against local seed data, the live suite's Discover axe test fails on it (Code's run, 2 of 22).

**`frontend/e2e/live-public/home-discover.spec.ts`:**
```ts
/** Console errors and uncaught page errors while the page is open. */
function collectErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on("console", (msg) => { if (msg.type() === "error") errors.push(`console: ${msg.text()}`); });
  page.on("pageerror", (e) => errors.push(`pageerror: ${e.message}`));
  return errors;
}
```
and, at line 52:
```ts
test("Home: Register your studio points at /register", async ({ page }) => {
  …
  await expect(page.getByRole("link", { name: "Register your studio" })).toHaveAttribute("href", "/register");
```
The beacon: `frontend/src/shared/hooks/useTrafficBeacon.ts`, `BEACON_URL = "/api/v1/public/traffic/beacon"`, sent with
`fetch` (fire-and-forget), one per page load. The endpoint is `public-write`, 30 a minute per IP.

**Step 2's strings, as they are now:**

| # | Where | Now |
|---|---|---|
| R1 | `homeCopy.ts` line 63, `HOME_HOW_STEP_TITLES[2]` (and the comment on line 55) | "The studio confirms within 24 hours" |
| R2 | `homeCopy.ts` line 95, `HOME_STUDIOS_REGISTER_ACTION` | "Register your studio" |
| R3 | `search/searchCopy.ts` lines 44–47, `studiosTabScopeLine` | `` `Showing every studio in ${place}. ${what} to the Portfolio tab.` `` with `what` = "Styles and words apply" / "Styles apply" / "Words apply" |
| R4 | `dashboard/components/ThisWeek.tsx` line 105 | `` `Unpaid deposits (${depositWindowDays} days)` `` |
| R5 | `ThisWeek.tsx` line 101 | "A busy week: over {WEEK_DOTS_MAX} on a day, so bars instead of dots." |

Tests and Help that quote them (`git grep` again for each old string and a loose regex of it before you finish, as the
re-land found 6 tests where the prompt named 3):
- **R1:** `HomePage.test.tsx:437`.
- **R2:**
  - `HomePage.test.tsx:445` (test name and assertion);
  - `e2e/live-public/home-discover.spec.ts:52–54`;
  - manual `index.html` line ~600 (`guest-home` prose), line 647 (wireframe text), line 657 ("Studio owners: Register your studio in the violet For studios band").
- **R3:**
  - `DiscoverPage.test.tsx:650–654`;
  - `helpContent.ts:351` ("styles and words apply to the Portfolio tab, and a line says so");
  - manual line 781 ("a line says that styles and words apply to the Portfolio tab").
- **R4:**
  - `DashboardPage.test.tsx:723–727`;
  - `DayTimeline.test.tsx:197`;
  - `helpContent.ts:1042` and `:1052`;
  - manual line 2543 (wireframe) and 2569.
- **R5:** check `DayTimeline.test.tsx` / `ThisWeek` tests and the manual's `owner-dashboard` section for "A busy week".

## 7. How every step ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, `pnpm test --coverage`, `pnpm test:e2e`) and CodeQL green.
   - Fix a red check, up to three rounds.
   - A download failure before any build or test is a rerun.
   - Still red after three rounds, or a new code-scanning alert: **stop the run** (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CI on `main` triggers CD: production first, then staging. `gh run watch` both.
   - **CD's guard job "Is this main's newest commit?" or a checkout failing to reach GitHub (connect error, 503) before any deploy step:** re-run the failed jobs, as in the re-land.
   - A failure in or after a deploy step: stop (7.6) without reverting by hand; report.
5. **Live check (public, read-only, no sign-in)**, within 15 minutes of CD finishing:
   - `/version.json` on `https://app.tattooos.co`, `https://tattooos.co` and `https://staging.tattooos.co` shows the merge commit; `/health` "Healthy".
   - Fetch `/` on both production hosts and the single `/assets/index-*.js` it references; the step's markers (§8) are in it, the absent-markers aren't.
   - The live smoke on both hosts, every project (desktop and phone): `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`. All pass.
6. **Fail = revert and stop.**
   1. Branch `revert/ink-followups-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert.
   3. **Stop the run.** Write the handoff with the failure and its evidence at the top.
   4. If the revert can't go green or deploy, say so at the top of the handoff and in `log.md`; try nothing else on production.
7. **Pass = log and continue.** One `log.md` line per merge.

## 8. Steps

### Step 1: INK-FOLLOWUPS (one PR)

Branch `fix/ink-followups-2026-12-19` from `main`.

**1.1 The rating badge (F2).** Replace lines 424–434 of `PortfolioFeed.tsx` with:
```tsx
        {image.reviewCount > 0 && (
          // The rating as text for screen readers; the star and the number are its visible form (a div with no role
          // can't carry aria-label: axe aria-prohibited-attr).
          <div className="flex items-center gap-0.5 shrink-0">
            <span className="sr-only">{`Rating: ${image.averageRating?.toFixed(1) ?? "0"} out of 5`}</span>
            <span aria-hidden="true" className="text-yellow-400 text-[10px]">★</span>
            <span aria-hidden="true" className="text-white/60 text-[10px]">
              {image.averageRating?.toFixed(1)}
            </span>
          </div>
        )}
```
Nothing else in the file changes. (`sr-only` is the project's visually hidden utility: `PortfolioFeed.tsx` line 166 already uses it.)

**1.2 Tests for the badge.**
- **`PortfolioFeed.test.tsx`:**
  - with an image of `reviewCount: 3, averageRating: 4.5`, `screen.getByText("Rating: 4.5 out of 5")` exists;
  - no element in the card has an `aria-label` starting "Rating";
  - with `reviewCount: 0`, there is no "Rating" text.
- **An axe-checked e2e case** in `frontend/e2e/accessibility.spec.ts` (its WCAG tags and `violations` helper):
  - route `**/api/v1/public/portfolio/feed**` to one page holding a rated image;
  - open `/discover` (Portfolio tab);
  - expect the hidden rating text;
  - expect zero violations, in light and dark `colorScheme`.
- **Mutation check:** put the old `aria-label` `div` back; both new tests must fail.

**1.3 The beacon filter (F3).** Move the collector into a new helper, `frontend/e2e/live-public/consoleErrors.ts`, and import it in `home-discover.spec.ts`:
```ts
import type { Page } from "@playwright/test";

/** The traffic beacon (useTrafficBeacon.ts): one per page load, `public-write`, 30 a minute per IP. Running the live
 *  suite on both hosts back to back can hit that limit; its 429 is the only console error this collector ignores. */
export const BEACON_PATH: string = "/api/v1/public/traffic/beacon";

/** Console errors and uncaught page errors while the page is open, except a 429 from the beacon (matched on the
 *  response: the console line's resource URL is the beacon and the suite saw a 429 for that URL). */
export function collectErrors(page: Page): string[] {
  const errors: string[] = [];
  const rateLimitedBeacons: Set<string> = new Set<string>();
  page.on("response", (response) => {
    if (response.status() === 429 && new URL(response.url()).pathname === BEACON_PATH) rateLimitedBeacons.add(response.url());
  });
  page.on("console", (msg) => {
    if (msg.type() !== "error") return;
    const source: string = msg.location().url;
    const isBeacon429: boolean = msg.text().startsWith("Failed to load resource")
      && source !== "" && new URL(source).pathname === BEACON_PATH && rateLimitedBeacons.has(source);
    if (!isBeacon429) errors.push(`console: ${msg.text()}`);
  });
  page.on("pageerror", (e) => errors.push(`pageerror: ${e.message}`));
  return errors;
}
```
- If the console event can fire before the response event for the same request, wait for the `requestfinished`/`requestfailed` of the beacon instead, so the check stays response-based.
- The test's `expect(errors).toEqual([])` stays exactly as it is.

**1.4 A test for the filter** (`frontend/e2e/live-public-filter.spec.ts`, in the normal e2e config, not the live one):
- Route `**/api/v1/public/traffic/beacon` to **429** and open `/`: `collectErrors` returns `[]`.
- Route the beacon to **500**: it returns one console error.
- Route the beacon to 200 and make another request fail with 429 (e.g. route `**/api/v1/public/plans` on `/pricing` or any public GET the page makes): it returns one console error.
- **Mutation check:** drop the `rateLimitedBeacons.has(source)` condition; the third case must still fail. Drop the path check; the second and third must fail.

**1.5 Help sync.** No Help change: nothing new is visible, and screen-reader users now hear the rating the badge already showed. The live suite is test code. Say both in the PR. Tours: none on Discover.

**1.6 Markers and live check.**
- `/version.json` shows the merge on all three hosts.
- Bundle: `Rating: ` present (the text moved, the string didn't).
- Smoke: all pass on both hosts, desktop and phone. Run the hosts back to back on purpose: with the filter, a beacon 429 no longer fails "no console error".
- Locally, before the PR: the live suite against `vite preview` plus the local API with seed data. Its Discover axe test must now pass (it failed 2 of 22 in the re-land on exactly this).

PR title: `fix(discover): the photo rating is read by screen readers; the live check ignores only the beacon's 429 (INK-FOLLOWUPS)`.

### Step 2: Marketing's wording (one copy-only PR)

Only after Step 1 passed its live check. Branch `copy/redesign-ink-marketing-2026-12-19` from `main`.

**2.1 The five replacements (F4).**

| # | Where | Becomes |
|---|---|---|
| R1 | `HOME_HOW_STEP_TITLES[2]` | `"The studio replies within 24 hours"`. Also the line-55 comment's "the studio confirms" → "the studio replies". Step line [2] unchanged |
| R2 | `HOME_STUDIOS_REGISTER_ACTION` | `"Start your free trial"`. The link still goes to `/register`. Don't import `TRIAL_CTA` across files; keep the constant in `homeCopy.ts` with a comment that it matches `pricingCopy.ts` `TRIAL_CTA` on purpose |
| R3 | `studiosTabScopeLine` | `` `Showing every studio in ${place}. To filter by ${what}, open the Portfolio tab.` ``, with `what` = `"the style and your words"` when `parts.style && parts.rest.trim()`, `"the style"` when only `parts.style`, `"your words"` otherwise (the same three conditions as today) |
| R4 | `ThisWeek.tsx` line 105 | `` `Unpaid deposits, next ${depositWindowDays} days` `` |
| R5 | `ThisWeek.tsx` line 101 | `Busy week: more than {WEEK_DOTS_MAX} on one day, so it's shown as bars.`, keeping `{WEEK_DOTS_MAX}` as the number |

**2.2 The placeholder markers.** Remove `TODO(marketing)` from each placeholder the copy sheet's "Placeholders, now final" list names:
- `HOME_STUDIOS_HEADING`, `HOME_SEARCH_LABEL`, `HOME_STYLES_HEADING`;
- `HOME_NEARBY_HEADING`, `HOME_NEARBY_SEE_ALL`;
- `HOME_FIRST_STUDIOS_SENTENCE`, `HOME_FIRST_STUDIOS_LINK`;
- `HOME_LATEST_HEADING`, `HOME_LATEST_SEE_MORE`;
- `HOME_HOW_HEADING`, `HOME_STUDIOS_PRICING_ACTION`.

Where a marker covers a block of several constants, remove it only if every constant in the block is on that list. Leave any other marker and list it (§3). Values don't change.

**2.3 Tests.**
- Update every assertion that quotes an old string (§6 list, then `git grep` each old string and a loose regex such as `/confirms within/i`, `/Register your studio/` limited to Home's band, `/apply to the Portfolio tab/i`, `/Unpaid deposits \(/`, `/A busy week/`).
- **New in `DiscoverPage.test.tsx`:** each of the three `studiosTabScopeLine` forms ("the style", "your words", "the style and your words").
- **The live smoke test at line 52** becomes "Home: Start your free trial points at /register". Scope it to the For studios band (e.g. `page.getByRole("region", { name: … })` or the band's existing test id), so it can't match a pricing link.
- **`accessibility.spec.ts:757`** (`["/register", "Register your studio"]`) is the register page's own heading: **no change** (F5).

**2.4 Help sync (definition of done).**
- **`helpContent.ts`:**
  - **R4:** lines 1042 and 1052, "Unpaid deposits (7 days)" → "Unpaid deposits, next 7 days" (both, as Marketing asks).
  - **R3:** line 351 becomes "On the Studios tab, the city counts; to filter by a style or words, open the Portfolio tab, and a line says so."
  - **R1:** `client-book-appointment` already says the studio "replies within 24 hours": no change.
  - **R5:** add nothing unless an article quotes the bars note (grep).
- **Manual `frontend/public/user-manual/index.html`:**
  - **R2:** `guest-home` prose (~600) and the step at 657: "Start your free trial" in the violet For studios band, and the wireframe text at 647.
  - **R3:** the tip at 781: "…and a line says that to filter by a style or words you open the Portfolio tab."
  - **R4:** the wireframe at 2543 and the step at 2569: "Unpaid deposits, next 7 days".
  - **R5:** wherever the `owner-dashboard` section describes the bars note.
  - **R1:** if `guest-home` names the three How steps, update the third.
- **Tours:** `ownerTour.ts` step 1 confirmed by Marketing, **no change**. No tour quotes R1–R5 (grep `frontend/src/features/help/tours`); say so in the PR.

**2.5 Markers and live check.**
- **Present:** `The studio replies within 24 hours`, `To filter by`, `Unpaid deposits, next`, `Busy week: more than`.
- **Absent:** `The studio confirms within 24 hours`, `apply to the Portfolio tab`, `Unpaid deposits (`, `A busy week: over`.
- **Smoke:** all pass on both hosts, every project, including the renamed Home CTA test.

PR title: `copy(redesign-ink): Marketing's wording for Home, Discover and the owner dashboard`.
PR body:
- a table R1–R5 with old → new;
- the markers removed;
- any marker left (§3);
- F5's note.

### Step 3: Close

- **Copy sheet:** append to `handoffs\code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md` a line "Shipped 19 Dec in #<n> (<sha>): R1–R5 live; markers removed", plus F5's note ("Register your studio" still appears on Discover's header, the map, the register page, FAQ and `MarketingCtaRow`) for Marketing to decide.
- **Handoff:** `claude-shared\handoffs\code-to-desktop-ink-followups-2026-12-19.md`. Any stop or revert at the top; per step the PR, merge sha, CI/CD runs and the live check with smoke output; the mutation checks; the §3 flags.
- **Session file** for Desktop with the board changes:
  - PORTFOLIO-RATING-A11Y and LIVE-SMOKE-BEACON-429 done;
  - H68's Marketing answers shipped.
- **`log.md`:** one line per merge, one per revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Ratings for screen readers.** Booking marketplaces in the benchmark set (Fresha, Booksy, Vagaro) show a star average on each listing. The accessible pattern is the rating as text ("4.5 out of 5"), with the star glyph hidden. F2 matches that; an `aria-label` on a role-less `div` is ignored by some screen readers, which is why axe calls it serious.
- **Trial wording (R2).** The benchmark apps' studio-side calls to action name the trial ("Start free trial" style) rather than "Register". R2 brings Home's band in line with TattooOS's own pricing page.
- **Platform admin:** not touched.

## 10. Final self-check, then the deliverables

- [ ] Steps in order; each merged step: CI + CodeQL green, no `--admin`, CD green on both environments, live check passed.
- [ ] `git diff 6d50007b..main --stat` shows only:
  - `PortfolioFeed.tsx`;
  - `e2e/live-public/*`, `e2e/live-public-filter.spec.ts`, `e2e/accessibility.spec.ts`;
  - `homeCopy.ts`, `searchCopy.ts`, `ThisWeek.tsx`;
  - their tests;
  - `helpContent.ts`, the manual;
  - `docs/claude/` (this prompt).
- [ ] No backend file, migration, package, `any` or `console.log`. No live-suite assertion loosened beyond F3.
- [ ] Every new test mutation-checked, and the PR says how.
- [ ] Help sync exactly as 1.5 and 2.4 say, with each "no change" reason written in its PR.
- [ ] Every old string `git grep`ped to zero in `frontend/src`, `frontend/e2e` and the manual, except F5's pages.

**Deliverables:**
- **The two PRs.**
- **This prompt**, committed in Step 1 as `docs/claude/overnight-prompt-ink-followups-2026-12-19.md` (Desktop left a copy in the working tree; use it if identical, else copy from the shared folder).
- **The copy-sheet line, the handoff and the session file.**
- **`log.md` lines:** `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run INK-FOLLOWUPS: read and follow claude-shared\handoffs\desktop-prompt-ink-followups-2026-12-19.md from §0 to the end.
Base 6d50007b. Same rules as the REDESIGN-INK-RELAND run.

My go, for this run only: do Step 1 (the rating badge read by screen readers, and the live check ignoring only the
traffic beacon's 429, in one PR), then Step 2 (Marketing's wording from the copy sheet, one copy-only PR), in that
order, without stopping and without asking me. Merge each step to main when CI and CodeQL are green, let CD deploy it to
production and staging, and run the live check on https://tattooos.co and https://app.tattooos.co (public pages,
read-only, no sign-in). If a live check fails, revert that merge, confirm the revert is live, and stop the run. Stop as
well if a step stays red after three fix rounds, a new code-scanning alert appears, or a migration or new package turns
out to be needed. Everything else in the prompt's do-not-touch list and constraints still applies. Write the handoff at
the end, whatever happens.
```
