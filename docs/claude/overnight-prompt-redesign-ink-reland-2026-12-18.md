# Overnight prompt: REDESIGN-INK-RELAND, the search fix, then the dashboard and Today (18 Dec 2026)

| | |
|---|---|
| Date | 2026-12-18, written by Claude Desktop |
| Requester | Phi. Decision form "REDESIGN-INK re-land: 7 decisions, 18 Dec" (claude.ai artifact `00e0041d`), saved 19:23 Paris, all 7 answered. Copy: `claude-shared\landing-page\forms\decisions-2026-12-18-redesign-ink-reland.html` |
| Origin | Code's REDESIGN-INK run stopped at P2 under D10. Read `claude-shared\handoffs\code-to-desktop-redesign-ink-2026-12-18.md` (the stop, per-phase shas) and `code-to-desktop-session-redesign-ink-2026-12-18.md` §2.4 (Code's re-land plan). This prompt follows that plan, with three corrections (§2 R2, R3, R4) and two additions from Desktop's review of Code's screenshots (§2 R5, R6) |
| Mode | **Fully autonomous, no user present, non-stop.** Phi's go covers building, merging to `main` and the deploy that follows, step after step, under the merge and revert rule in §7 (the same rule as the 18 Dec run). |
| Base | `cc3792c3` (main = production = staging; `app.tattooos.co/version.json` read `cc3792c36d465272c24cfca15d4fe47b8bb7cba4` at 19:15) |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site in this run. |
| The original prompt | `claude-shared\handoffs\desktop-prompt-redesign-ink-2026-12-18.md` (in the repo as `docs/claude/overnight-prompt-redesign-ink-2026-12-18.md`). Its D1 to D13, §4 and §5 still hold unless this prompt says otherwise. |

## 0. Before you start

```bash
git fetch origin
git checkout main && git pull --ff-only
git log -1 --format=%H        # expect cc3792c36d465272c24cfca15d4fe47b8bb7cba4. If main moved: read git log cc3792c3..main.
                              # Anything touching frontend/src/features/public, dashboard, today, help, or index.css: stop and report.
git status                    # clean; if not: git commit -am "chore: checkpoint before REDESIGN-INK-RELAND"
git ls-remote origin refs/heads/feat/redesign-ink-p3-owner-dashboard-2026-12-18 refs/heads/feat/redesign-ink-p4-artist-today-2026-12-18
                              # expect 88cd4ef3… (P3, PR #695) and 543026b2… (P4). Different: read what was added before continuing.
```

Work in a worktree if another session uses the main checkout. Read §1 to §7 once, then run the steps in order without
stopping, except where §7 says stop. Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or
test (Docker Hub, packages.microsoft.com, Playwright browsers) are reruns, not code failures.

**Marketing's answers.** Phi is sending the copy sheet (`handoffs\code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md`)
to Marketing on 18 Dec. If, when you start, a file `claude-shared\handoffs\marketing-to-code-redesign-ink-copy-*.md`
exists, apply **only** its answers that change a display string, and nothing that changes a URL parameter, a search word
the parser matches, or a test's search input. Apply each in the step whose files hold the string, with the Help text that
quotes it. List every answer you applied or left out (and why) in that step's PR and in the handoff. No file: ship as
built (D9 of the original prompt).

## 1. Goal

Finish REDESIGN-INK. Three merges, each live and checked before the next starts:

| Step | What ships | Who sees it | Size |
|---|---|---|---|
| 1 | **P2 back** (one-field search, Albanian words, chips, suggestions, no results), with the suggestions list **kept off the search button**; and the public **logo goes to the home page** | Every visitor | Small fix on top of a known PR |
| 2 | **P3**, the owner dashboard (PR #695), with the now-line **behind** the session blocks | Owners | Merge plus a one-class fix |
| 3 | **P4**, the artist's Today | Artists (and owners in artist mode) | Merge only |
| 4 | Close: handoff, copy sheet, log | — | — |

About 4 to 5 hours, mostly CI (28–42 min per PR) and the deploys.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| R1 | **Go, with the same rules as 18 Dec**: merge each step when green, check live, revert and stop on a failed check (§7). | Form Q1 "Go, same rules"; Q7 "Keep" |
| R2 | **Bring P2 back by reverting the revert commit `ec0b409f`, not `cc3792c3`.** `cc3792c3` is the merge commit of PR #696 (parents `081a78b4`, `ec0b409f`), so `git revert cc3792c3` without `-m` refuses to run, and `-m 1` would only do the same thing less readably. `ec0b409f` ("Revert "Merge pull request #694 (REDESIGN-INK P2: one-field search)"") is the ordinary commit that removed P2. Code's §2.4 said `git revert cc3792c3`; this replaces it. | Desktop, verified with `git log -1 --format='%H %P' cc3792c3` |
| R3 | **Order is fixed: Step 1 must be merged and live before `main` is merged into P3's or P4's branch.** Today `main` contains the revert. Both branches contain P2's commits, so merging `main` into either of them now would delete P2 from that branch (git takes the revert as the newer change). After Step 1, `main`'s P2 files equal P2 plus the fix, and the merges are clean. | Desktop |
| R4 | **The fix on Home: the list takes up room under the search line, so it pushes the chips, the hint and "Discover studios" down instead of covering them** (`listPlacement="inline"`, §8 Step 1.2). **Discover keeps today's floating list**: its Search button sits beside the field, in the grid's second column, outside the list's box. Pressing "Discover studios" must not take focus from the field (`onMouseDown` → `preventDefault()`). Otherwise the field blurs on mouse-down, the list closes, the button jumps up under the pointer and the click is lost. Code's §2.4 left the method open; this picks the one whose correctness doesn't depend on the list's height at any width. | Desktop |
| R5 | **P3's now-line runs behind the session blocks.** Code's `p3-owner-*.png` show the 2px violet line over the in-progress block's text ("Ana L.", "Blackwork", "Confirmed"). The design draws it behind. The cartridge and the time above the lanes stay on top. | Desktop, from Code's screenshots |
| R6 | **The live smoke checks that every Home image under `/images/home/` loads** (scrolled into view, `naturalWidth > 0`). Code's full-page captures show "How booking works" blank. The files exist at `cc3792c3` and are `loading="lazy"`, so this is most likely the capture, but nothing has proved it yet. | Desktop |
| R7 | **The public logo goes to `/`**, named "TattooOS — Home" (it was `/discover`, "TattooOS — Discover studios"). Signed in, `/` already sends people to their own home screen (`IndexRedirect` in `router.tsx`), so the logo takes everyone home. One change in `BrandMark`; it rides in Step 1 because it touches the same public pages and the same live smoke. | Form Q3 "Home" |
| R8 | **The header's "For studios" link stays** as it is (`/features`). No change. | Form Q4 "Keep" |
| R9 | **No artist picker on the dashboard.** Backlog, reopened when a studio has more than 6 artists. Lanes stay uncapped, as P3 built them. | Form Q5 "Backlog" |
| R10 | **The other public pages in ink are a separate run, not this one.** Phi chose "All public pages, including pricing, features and legal". Desktop writes that prompt after this run, so the do-not-touch list in §4 still holds every public page except Home and Discover. | Form Q2 |
| R11 | Too-short search text answers **422** (every FluentValidation failure here does): `GET /api/v1/public/search/suggestions?q=t` → 422, `?q=tirana` → 200 with an `artists` array. | Code's handoff, deviation 1 |
| R12 | P3's and P4's deviations in Code's handoff (unassigned lane, status word on every block, owner tour sentence, compact sessions keep details, "No show") stand. | Code's handoff |

## 3. Decisions to flag, not make

- **Marketing's wording**: see §0. Anything Marketing asks that changes a URL, a search word or a test input goes in the handoff for a copy-only PR.
- **A second live failure.** If Step 1 fails its live check again for any reason, revert and stop (§7). Don't try a different fix in the same run.
- **Anything that would need a sign-in on a hosted site** to check P3 or P4 live: don't. Bundle markers only (§7.5).

## 4. Do not touch

- Everything in the original prompt's §4, which still holds:
  - `frontend/public/brand/**`, `TattooOSLogo.tsx`, `tattooOSLogoVariants.ts`, `TattooOSLogo.css`;
  - the `[data-theme="public"]` and `[data-theme="after-hours"]` blocks in `index.css`;
  - the role layouts (`frontend/src/layouts/*Layout.tsx`);
  - every public page other than Home and Discover, and `SiteFooter.tsx`;
  - booking, payments, deposits, POK, billing, plans, auth;
  - `OwnerExceptions` data rules; `GetPortfolioFeedQuery` and `GetNearbyStudiosQuery` behaviour;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards.
- **No migration, no new package.**
- `PublicPageHeader.tsx`: change only `BrandMark`'s `to` and `aria-label` (R7). The nav, the "For studios" link (R8) and the account menu stay.
- P2's backend (endpoint, handler, validator, tests, the AllowAnonymous and IgnoreQueryFilters rows) comes back exactly as reverted. **Don't edit it.** The fix is frontend only.
- P3 and P4: no change beyond R5's class and what a merge conflict forces. If a conflict needs more than choosing sides, stop that step (§7.6).
- No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching. RTK Query owns requests; the approved exceptions are browser side effects and debounce timers.
- **Types:** TypeScript strict, no `any`. Explicit C# types.
- **Endpoints:** no business logic in endpoints (MediatR + FluentValidation).
- **Tenant isolation** through global query filters. The only `IgnoreQueryFilters()` uses are the approved, listed ones (P2's suggestions read is approved usage #67 and returns with the re-land).
- **Authorization:** every endpoint has `.RequireAuthorization()`, or `AllowAnonymous()` with its row in the AllowAnonymous Exceptions table.
- **Logging:** never log PII; never log a search text. Serilog structured logs only, no `console.log` in production paths.
- **Tests** ship with every change.
- **WCAG 2.2 AA:**
  - text 4.5:1, non-text 3:1;
  - 44px targets on frequent controls (a project goal, not the AA minimum);
  - visible focus;
  - 320px / 400% reflow with no sideways scroll;
  - reduced motion respected, forced colors usable.
- Never weaken an accessibility assertion to make a test pass.

## 6. Read first (live source, verified by Desktop at the shas named)

**`frontend/src/features/public/search/SearchField.tsx` at `081a78b4`** (P2 as merged; Step 1.1 brings it back unchanged).
The list hangs, absolutely positioned, from the box that holds only the input:

```tsx
      <div className={fieldClassName}>
        <label htmlFor={inputId} className={labelClassName}>{SEARCH_FIELD_LABEL}</label>
        {/* The list hangs from this box, not from the wrapper (Home's wrapper is positioned only from 900px). */}
        <div className="relative">
        <input
          …
          onFocus={() => setFocused(true)}
          onBlur={() => { setFocused(false); setActiveIndex(-1); }}
          className={inputClassName}
        />
        <ul
          id={listboxId}
          role="listbox"
          aria-label={SEARCH_SUGGESTIONS_LABEL}
          hidden={!open}
          data-testid="search-suggestions"
          className="absolute inset-x-0 top-full z-30 mt-2 max-h-[min(26rem,60vh)] overflow-y-auto rounded-md border border-border
                     bg-popover py-1 text-popover-foreground shadow-lg short-viewport:max-h-[50vh]"
        >
          …
        </ul>
        </div>
        {decoration}
      </div>
      {/* then the chips block (data-testid="search-chips", aboveClassName) and the hint (id={hintId}, aboveClassName) */}
```

`open` is `focused && !dismissed && text.trim() !== "" && options.length > 0`. Props include `fieldClassName`,
`aboveClassName`, `inputClassName`, `labelClassName`, `decoration`, `className`.

**`HomePage.tsx` at `081a78b4`, lines 139–180.** The form is:
1. `SearchField` with `fieldClassName="ink-fields"`, `aboveClassName={ABOVE_ART}`, and the search line plus the cartridge as `decoration`;
2. then, under it, the submit button: `type="submit"`, `buttonVariants({ variant: "default", size: "lg", wrapLabel: true, className: \`${ABOVE_ART} mt-7 min-h-[60px] px-8 text-lg font-semibold\` })`, label `HOME_SEARCH_SUBMIT` ("Discover studios").

At 1280×900 the open list spanned y 630–870 and the button y 740–800 (Code's live probe: `<span …>Every city</span> … intercepts pointer events`).

**`DiscoverPage.tsx` at `081a78b4`, lines 337–362.**
- `SearchField` with `fieldClassName="grid grid-cols-[minmax(0,1fr)_auto] gap-x-2 gap-y-1"`.
- The submit `Button` (`aria-label={SEARCH_SUBMIT}`, 44×44, `Search` icon) is passed as `decoration`, so it sits in the second column, beside the input, outside the `relative` box the list hangs from.

**`PublicPageHeader.tsx` at `cc3792c3`, line 32 on:**
```tsx
export function BrandMark({ fullFrom = 360, surface = "auto" }: BrandMarkProps) {
  …
      to="/discover"
      aria-label="TattooOS — Discover studios"
```
- `BrandMark` is rendered by `PublicPageHeader` (line 217), `DiscoverPage` (line 264) and `GuestAuthHeader` (line 17).
- Tests that pin the old name:
  - `frontend/src/features/public/__tests__/BrandMark.test.tsx:15`
  - `frontend/src/features/studios/__tests__/RegisterStudioPage.test.tsx:278`
  - `frontend/e2e/brand-master.spec.ts:87,89`

**`DayTimeline.tsx` on PR #695's branch (`88cd4ef3`).** The lanes list and the needle are siblings inside
`<div className="relative min-w-[1000px]">`. The needle comes after the list in the DOM, with no z-index, so it paints over the blocks:
```tsx
        <ul className="border-y border-rule">
          {lanes.map((lane) => ( … <TimelineBlock … /> … ))}
        </ul>

        {needle !== null && (
          <div
            className="pointer-events-none absolute top-0 bottom-0 transition-[left] duration-700 motion-reduce:transition-none"
            style={{ left: `calc(${LABEL_COLUMN} + (100% - ${LABEL_COLUMN}) * ${needle})` }}
            data-testid="timeline-needle"
          >
            <span aria-hidden="true" className="absolute top-[4.5rem] bottom-0 -ml-px w-0.5 bg-primary forced-colors:bg-[CanvasText]" />
            <CartridgeNeedle className="absolute top-3 h-[3.75rem] w-auto -translate-x-1/2" />
            <span className="absolute top-3 left-4 text-lg font-semibold tabular-nums">
              <span className="sr-only">Now </span>{nowLabel}
            </span>
          </div>
        )}
```
Blocks are `li.absolute` with an opaque `Link` (`statusShapeClass`: every status has `bg-background` or `bg-foreground`).
The phone `DayList` and P4's `NowLine` are rows in the flow, not overlays: no change.

**The live smoke**:
- At `081a78b4`, `frontend/e2e/live-public/home-discover.spec.ts` line 57, "Home: the one field reads a style and a city, says so, and opens Discover with them (P2)":
  - fills the combobox "Search styles, artists or cities" with "blackwork near Durrës";
  - checks the chips;
  - clicks "Discover studios";
  - expects `/discover?style=blackwork&where=Durr%C3%ABs` and the h1 "Blackwork in Durrës".
- `frontend/playwright.live.config.ts` has two projects, `live-light` and `live-dark`, both `devices["Desktop Chrome"]`.
- At `cc3792c3`, `HomePage.tsx` loads the How booking images as `/images/home/how/${HOW_IMAGES[i]}-1280.webp` (`HOW_IMAGES = ["stencil", "line", "shade"]`) with `loading="lazy"`.

**Help, at `081a78b4`** (comes back with Step 1.1):
- `helpContent.ts` has the article `client-find-a-studio`: "While you type, a list of suggestions opens under the box…";
- the manual's `guest-home` says "…then press **Discover studios**, or pick a suggestion from the list that opens as you type…" and "Signed-in users never see this page: visiting `/` takes them straight to their own home screen.";
- `guest-discover` has "Pick a suggestion: while you type, a list opens under the box…".

All of these stay true after the fix.

## 7. How every step ends: merge, deploy, check, revert

The same rule as the original prompt's §7, with this run's markers.

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, `pnpm test --coverage`, `pnpm test:e2e`) and CodeQL green.
   - A red check you can fix: fix it, up to three rounds.
   - A download failure: rerun.
   - Still red after three rounds, or a new code-scanning alert (even a false positive): **stop the run** (7.6).
2. **Up to date.** If `main` moved since the branch started, merge `main` in (never rebase) and wait for green again.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CI on `main` triggers CD: production first, then staging. `gh run watch` both. CD red: stop (7.6) without reverting by hand; report.
5. **Live check (public, read-only, no sign-in)**, within 15 minutes of CD finishing.
   - `/version.json` on `https://app.tattooos.co`, `https://tattooos.co` and `https://staging.tattooos.co` shows the merge commit.
   - `/health` returns "Healthy".
   - Fetch `/` on both production hosts, and the single `/assets/index-*.js` and `/assets/index-*.css` it references. The step's markers (in §8) are in the bundle; the absent-markers are absent.
   - **Step 1:**
     - the endpoint check (R11);
     - the live smoke on both hosts, every project including the new phone ones: `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`. All pass.
   - **Steps 2 and 3:** bundle markers only, plus the Step 1 live smoke again on `https://app.tattooos.co`. A later merge must not break the public pages.
6. **Fail = revert and stop.**
   1. Branch `revert/redesign-ink-reland-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert and the previous step's markers are back.
   3. **Stop the whole run.** Write the handoff (§10) with the failure, its evidence (smoke output, screenshot, probe) and the revert's PR at the top.
   4. If the revert itself can't go green or deploy, say so at the top of the handoff and in `log.md`, and try nothing else on production.
7. **Pass = log and continue.** One `log.md` line per merge, then the next step.

## 8. Steps

### Step 1: P2 back, the list off the button, the logo home (one PR)

**1.1 Bring P2 back exactly.**
```bash
git checkout -b feat/redesign-ink-p2-reland-2026-12-18 origin/main
git revert --no-edit ec0b409f
git diff 081a78b4 HEAD --stat     # must print nothing: the tree is P2 exactly as merged in #694
```
If the diff isn't empty, stop the step and report what differs.

**1.2 Keep the list off the button (R4).** In `SearchField.tsx`:

1. **The new prop.** Add it to `SearchFieldProps`:
   ```ts
   /**
    * Where the suggestions list goes. "overlay" (default, Discover): it floats under the input and covers what's
    * below. "inline" (Home): it takes up room after the search line and pushes the rest down, so it never covers the
    * form's own button (REDESIGN-INK-RELAND: the 18 Dec P2 live check failed on exactly that).
    */
   listPlacement?: "overlay" | "inline";
   ```
   Default `"overlay"`.
2. **One list, two places.** Render the `<ul role="listbox">` once, through a local `const list: ReactElement`, in one of two places:
   - `"overlay"`: where it is today (inside the `relative` box), classes unchanged.
   - `"inline"`: after the `fieldClassName` wrapper closes, so after `{decoration}` and the search line, and before the chips block. Classes:
     - drop `absolute inset-x-0 top-full z-30 mt-2`;
     - add `relative mt-3` and `aboveClassName`, so it paints above Home's cartridge art the way the chips do;
     - use `max-h-[min(20rem,45vh)]`, so the button stays near on a 390×844 phone;
     - keep the rest.

   The ARIA wiring (`aria-controls`, `aria-activedescendant`, `hidden={!open}`) is unchanged in both places.
3. **Behaviour stays the same:** keys, debounce, `open`, picks, chips.

In `HomePage.tsx`:
- pass `listPlacement="inline"` to `SearchField`;
- on the submit button, add `onMouseDown={(event) => event.preventDefault()}`, with a comment: it keeps focus in the field on mouse-down, so the list doesn't close and move the button out from under the pointer before the click lands; keyboard users are unaffected (Tab moves focus, the list closes, Enter submits).

`DiscoverPage.tsx`: **no change** (it stays `"overlay"`; its button isn't under the list).

**1.3 The logo (R7).** In `BrandMark`:
- `to="/"`;
- `aria-label="TattooOS — Home"`;
- update the doc comment if it names Discover.

Update the three tests in §6 to the new name and `href="/"`. Add to `BrandMark.test.tsx`: the link's `href` is `/`.

**1.4 Tests.**
- **`SearchField.test.tsx`:**
  - with `listPlacement="inline"`, the listbox comes after the `decoration` in document order (`compareDocumentPosition`), and its class list has no `absolute`;
  - with the default, it's inside the input's box as before.
- **`HomePage.test.tsx`:**
  - with the list open (type "blackwork near Durrës" and mock suggestions), `fireEvent.mouseDown` on "Discover studios" leaves `document.activeElement` on the combobox and the list open;
  - then `click` submits to `/discover?style=blackwork&where=Durr%C3%ABs`.
- **`e2e/search-field.spec.ts`**, new tests. **They click; they don't press Enter.** For each of Home ("Discover studios") and Discover ("Search"), at **1280×900** and **390×844** (phone: `hasTouch: true`, `isMobile: true`, use `tap()`), in **light and dark** `colorScheme`:
  1. type "blackwork near Durrës";
  2. wait for `getByRole("listbox", { name: SEARCH_SUGGESTIONS_LABEL })` to be visible;
  3. assert that `document.elementFromPoint` at the button's centre (after `scrollIntoViewIfNeeded`) is the button or inside it;
  4. click (or tap) it **without `force`**;
  5. expect the search the page writes today:
     - Home: `toHaveURL(/\/discover\?style=blackwork&where=Durr%C3%ABs$/)`;
     - Discover (from a fresh `/discover`): `expect.poll(() => Object.fromEntries(new URL(page.url()).searchParams)).toEqual({ style: "blackwork", where: "Durrës" })`, the pattern P2's own test at `search-field.spec.ts` line ~111 uses.
- Keep every existing keyboard test.
- **Live smoke**, `frontend/e2e/live-public/home-discover.spec.ts`:
  - the P2 test at line 57 stays and runs on all projects;
  - **new**: the same flow on `/discover` with its "Search" button;
  - **new (R6)**: "Home: every image under /images/home loads". For each `img[src*="/images/home/"]`, `scrollIntoViewIfNeeded()`, then `expect.poll(() => img.evaluate((i) => (i as HTMLImageElement).complete && (i as HTMLImageElement).naturalWidth))` `> 0`;
  - **new**: "The header logo goes home". On `/` and `/discover`, `getByRole("link", { name: "TattooOS — Home" })` has `href="/"`;
  - tag the two click tests `@phone`.
- **Live config** (`playwright.live.config.ts`): add projects `live-phone-light` and `live-phone-dark`, each `{ ...devices["Desktop Chrome"], viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, colorScheme }`, with `grep: /@phone/`. In the click tests, use `tap()` when `testInfo.project.use.hasTouch`.
- Run locally before the PR: the full vitest suite, `search-field.spec.ts`, `brand-master.spec.ts`, `accessibility.spec.ts`, `public-pages-reflow.spec.ts`, `public-page-breakpoints.spec.ts`, `narrow-screens.spec.ts`, and the live suite against `pnpm preview` (both desktop and phone projects).

**1.5 Help sync (definition of done for Step 1).**
- **P2's Help comes back with 1.1** (`client-find-a-studio`, the `owner-discover-listing` and `faq-not-on-discover` lines, manual `guest-home` and `guest-discover`). `git diff 081a78b4 HEAD -- frontend/src/features/help frontend/public/user-manual` must be empty before 1.2.
- **The fix (1.2):** no Help change. Every Help sentence about the list says it "opens under the box" / "opens as you type", which stays true when it pushes the button down. Say so in the PR.
- **The logo (1.3):**
  - Manual `guest-home`: add one sentence after "Signed-in users never see this page…": "The TattooOS logo at the top left of every public page brings you back here (signed in, it opens your own home screen)."
  - `helpContent.ts`: no article describes the public header or its logo (check: `grep -n -i "logo" helpContent.ts` finds only the widget's "Powered by TattooOS" badge). No change; say so in the PR.
- **Tours:** none on public pages. No change; say why in the PR.

**1.6 Markers for §7.5.**
- **Present:** `Understood as` (≥1), `Search styles, artists or cities` (≥1), `TattooOS — Home` (≥1).
- **Absent:** `TattooOS — Discover studios` (0).
- **Endpoint:** `?q=tirana` → 200 with `artists`; `?q=t` → 422.
- **Smoke:** all pass, every project, both hosts.

**1.7 Docs in the same PR.**
- Commit this prompt as `docs/claude/overnight-prompt-redesign-ink-reland-2026-12-18.md` (Desktop left a copy in the working tree; use it if identical, else copy from the shared folder).
- `docs/claude/architecture.md`: add a short "REDESIGN-INK-RELAND (Phi, 18 Dec)" Decisions Log entry under the REDESIGN-INK one, with R2–R9 in one line each.
- `docs/claude/frontend.md`: one line on `SearchField`'s `listPlacement` and when to use each.

PR title: `feat(search): one field for style, artist and city, re-landed with the list kept off the button; the logo goes home (REDESIGN-INK P2 re-land)`.
PR body:
- what 1.1 restores (link #694 and the revert #696);
- the live failure it fixes, with Code's probe numbers;
- R4's method;
- the logo;
- the Help verdicts.

### Step 2: P3, the owner dashboard (PR #695)

Only after Step 1 passed its live check (R3).

```bash
git checkout feat/redesign-ink-p3-owner-dashboard-2026-12-18 && git pull --ff-only
git merge origin/main             # no rebase. Conflicts: choose sides only; anything more → stop the step (§7.6)
git diff origin/main --stat -- frontend/src/features/public frontend/src/features/search frontend/e2e/live-public
                                  # must print nothing: P3 doesn't change Step 1's files
```

**2.1 The now-line behind the blocks (R5).**
- In `DayTimeline.tsx`, change the lanes list from `<ul className="border-y border-rule">` to `<ul className="relative z-[1] border-y border-rule">`, with a comment: the list paints above the needle, so the line runs behind the blocks and shows between them; the needle's cartridge and time sit above the lanes, where nothing covers them.
- The lane rows have no background, so the line still shows across empty time.
- Nothing else changes.

**2.2 Tests.**
- `e2e/owner-day.spec.ts`, new test, at 1440 and 390:
  1. with the page clock set inside a Confirmed session's time (`page.clock`, as the existing tests set time);
  2. take the needle line's (`[data-testid="timeline-needle"] > span:first-child`) x;
  3. take the in-progress block's (`[data-testid="timeline-block"][data-status="Confirmed"]` whose range holds now) vertical centre;
  4. `document.elementFromPoint(x, y)?.closest('[data-testid="timeline-block"]')` is that block.

  At 390 the timeline is replaced by the list, so assert there is no `timeline-needle` and the list's now row is present (as today).
- Keep every existing assertion; axe stays clean in both schemes.

**2.3 Help sync.** Help says "The needle shows the time now" (`owner-dashboard`, manual `owner-dashboard`, `ownerTour.ts` step 1). That's still true: **no change**. Say so in the PR. P3's own Help changes are already on the branch; check they still match after the merge.

**2.4 Markers.**
- `Today by artist, timeline` and `What the shapes mean`: absent from the Step 1 bundle, present after.
- Confirm both in the local `pnpm build` output first.

Push, wait for green, merge #695 (PR title as is; add a comment with 2.1 and the merge of main).

### Step 3: P4, the artist's Today

Only after Step 2 passed.

```bash
git checkout feat/redesign-ink-p4-artist-today-2026-12-18 && git pull --ff-only
git merge origin/main             # no rebase; choose-sides conflicts only
```

- Open the PR with the title `feat(today): now-line and the current session first (REDESIGN-INK P4)` and the body in
  `claude-shared\code-session-scratch-2026-12-18-redesign-ink\pr-p4.md`. Add a line that it was merged with main after #695.
- **Help sync:** already on the branch (`artist-today` article and manual section). `artistTour.ts` step 1: no change, as the PR body says. Check that both still match the page after the merge.
- **Markers:** pick two strings unique to P4's diff. They must be:
  - absent from the Step 2 bundle and present in the local build;
  - visible text or aria labels, not test ids.

  List them in the PR, then check them live.

### Step 4: Close

- **The Marketing sheet.** Append a "Re-land (18 Dec)" section to `handoffs\code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md`:
  - "TattooOS — Home";
  - the new manual sentence;
  - any Marketing answers applied or left out (§0).

  Mark which strings are now live.
- **The handoff**, `claude-shared\handoffs\code-to-desktop-redesign-ink-reland-2026-12-18.md`:
  - any stop or revert at the top;
  - per step: PR, merge sha, CI/CD run ids, the live check with the smoke output;
  - the R6 result: did every Home image load live? If one didn't, name it; that's a Step 1 failure under §7.
- **Screenshots** in `claude-shared\code-session-scratch-2026-12-18-redesign-ink\`:
  - `reland-live-<host>-home-list-open-{1280,390}.png`: the list open with the button visible under it;
  - `reland-live-<host>-home-how-{1280,390}.png`: How booking works scrolled into view;
  - `reland-p3-needle-1440.png` from the e2e run.
- **`log.md`:** one line per merge, one per revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Logo goes home (R7).** Linking the logo to the home page is a long-standing web convention. Nielsen Norman Group lists it among its homepage-link guidelines and says it reduces confusion by matching what users expect (nngroup.com/articles/homepage-links). Every benchmark app's public site follows it.
- **The suggestions list (R4).**
  - The category's search boxes (Fresha, Booksy, Airbnb-style marketplaces) float the list under the field. Their submit control sits beside the field, as Discover's does, so the list never covers it.
  - Home's large "Discover studios" button sits under the field, so the floating list hid it.
  - **Deliberate divergence on Home only:** the list takes up room and pushes the button down. This is the pattern phone search screens use, and it keeps the main button reachable at every width.
  - WCAG 2.2's Understanding text for 2.4.11 (Focus Not Obscured) treats a dropdown the user opened as non-persistent content, so the old behaviour wasn't an AA failure for keyboard users. The failure was for pointer and touch users, and the new click tests guard it.
- **Platform admin:** not touched.

## 10. Final self-check, then the deliverables

- [ ] Steps in order. Each merged step: CI + CodeQL green, no `--admin`, CD green on both environments, the live check passed (§7.5), and the earlier steps' smoke still passing.
- [ ] `git diff 081a78b4 <step 1 head>` shows only 1.2–1.7. `git diff cc3792c3..main --stat` touches no file in §4 except `PublicPageHeader.tsx` (two attributes).
- [ ] No migration, no package, no `any`, no `console.log`, no search text or PII in logs. No backend file differs from `081a78b4`'s.
- [ ] axe clean in both schemes on `/`, `/discover` (desktop and phone), the dashboard at 1440 and 390, and Today.
- [ ] Help sync exactly as 1.5, 2.3 and Step 3 say, with each "no change" reason written in its PR.
- [ ] Every new string on the Marketing sheet.

**Deliverables:**
- **The three PRs** (titles above);
- **the docs:** this prompt in `docs/claude/`, the Decisions Log entry, the `frontend.md` line;
- **the shared folder:** the Marketing sheet section, the handoff and the screenshots;
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run REDESIGN-INK-RELAND: read and follow claude-shared\handoffs\desktop-prompt-redesign-ink-reland-2026-12-18.md from §0
to the end. Base cc3792c3. Same rules as the 18 Dec REDESIGN-INK run.

My go, for this run only: do Step 1 (P2 back with the list kept off the button, and the logo going home), then Step 2
(merge main into PR #695, the now-line behind the blocks, merge #695), then Step 3 (merge main into the P4 branch, open
its PR, merge), in that order, without stopping and without asking me. Merge each step to main when CI and CodeQL are
green, let CD deploy it to production and staging, and run the live check on https://tattooos.co and
https://app.tattooos.co (public pages, read-only, no sign-in). If a live check fails, revert that merge, confirm the
revert is live, and stop the run. Stop as well if a step stays red after three fix rounds, a new code-scanning alert
appears, a merge conflict needs more than choosing sides, or a migration or new package turns out to be needed.
Everything else in the prompt's do-not-touch list and constraints still applies. Write the handoff and update the
Marketing copy sheet at the end, whatever happens.
```
