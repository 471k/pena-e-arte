# Overnight prompt: COPY-TRIAL-WORDING, "Start your free trial" on every sign-up link (19 Dec 2026)

| | |
|---|---|
| Date | 2026-12-19, written by Claude Desktop |
| Requester | Phi. Form "After INK-FOLLOWUPS: 3 decisions, 19 Dec" (claude.ai artifact `14959852`), saved 12:50 Paris. **Q1 "Use 'Start your free trial' everywhere now, without asking Marketing"**; Q2 "Yes"; Q3 phone check "All looked right". Copy: `claude-shared\landing-page\forms\decisions-2026-12-19-after-ink-followups.html` |
| Origin | Code's INK-FOLLOWUPS session file `handoffs\code-to-desktop-session-ink-followups-2026-12-19.md` §2.2 item 1, and the copy sheet's "Shipped 19 Dec" section (`handoffs\code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md`), point F5 |
| Mode | **Fully autonomous, no user present.** One copy-only PR. Phi's go covers building, merging to `main` and the deploy, under §7 (the same rule as INK-FOLLOWUPS). |
| Base | `fcca480d` (main = production = staging, 19 Dec 04:03) |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site. |

## 0. Before you start

```bash
git fetch origin
git checkout main && git pull --ff-only
git log -1 --format=%H        # expect fcca480d…. If main moved: read git log fcca480d..main; anything touching a file in §6: stop and report.
git status                    # clean; if not: git commit -am "chore: checkpoint before COPY-TRIAL-WORDING"
git checkout -b copy/trial-wording-2026-12-19
```

Work in a worktree if another session uses the main checkout. Not in the Tuesday 04:00–08:00 window.

## 1. Goal

Every link or button that sends a visitor to `/register` says **"Start your free trial"**, the words Home's For studios
band (#700, Marketing's R2) and the pricing page (`pricingCopy.ts` `TRIAL_CTA`) already use. The one tight header link
uses the short form **"Start free trial"**. One PR, about 1 hour, mostly CI and the deploy.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| T1 | **"Start your free trial" on every `/register` call to action**, without a round through Marketing. | Phi, form Q1 |
| T2 | **The short form "Start free trial"** where the label sits in a tight nav row: Discover's top nav (`DiscoverPage.tsx` line 604, today "Register studio"). Everywhere else, the full form. | Desktop |
| T3 | **The register page's own heading stays "Register your studio"** (`RegisterStudioPage.tsx` line 452, and its manual wireframe at `index.html` line 988). It names the form the visitor is filling in, not a call to action. "Register as an independent artist" (the solo mode) also stays. | Desktop |
| T4 | **Links keep their style, place and target.** Only the words change, plus a trailing " →" where one is there today. | Desktop |
| T5 | **Hero "confirms" and the two Discover placeholders are not in this run.** `HOME_SUBLINE` ("…a booking request the studio confirms") and `discoverCopy.ts`'s "No {style} work yet" / "Show all styles" keep their wording and markers. Phi's answer was about the sign-up wording only. | Desktop |
| T6 | **The claim is true** for the default path: `/register` opens in studio mode, `RegisterStudioCommand` sets `TrialExpiresAt = trialEnd`, and the pricing page says "{n} days free. No card needed." (`TRIAL_DAYS` 14, API `trialDays`). The solo-artist mode on the same page has no trial (`RegisterSoloArtistCommand` sets `TrialExpiresAt = DateTime.UtcNow`). Flag it in the handoff for Marketing; don't change it. | Desktop, verified at `fcca480d` |

## 3. Decisions to flag, not make

- **Solo artists and "free trial"** (T6): list it in the handoff and on the copy sheet.
- **A label that no longer fits** at 320px / 200% text after the change: fix the layout with the existing wrap utilities (`wrapLabel`, `flex-wrap`). If it needs more than that, keep the old words on that one link, and list it.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds: the brand package, the `[data-theme]` blocks, the role layouts, `SiteFooter.tsx`, booking, payments, POK, billing, auth logic, migrations, legal texts, `docs/user-manual.html`, all provider dashboards.
- **Exception for this run:** the label text, and only the label text, of the `/register` links in the files listed in §6. `LoginPage.tsx` and `ClientRegisterPage.tsx` change only in their "Registering a studio instead?" line.
- `RegisterStudioPage.tsx`: no change (T3).
- No backend change, no migration, no new package. No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Types:** TypeScript strict, no `any`.
- **Logging:** no `console.log`.
- **Tests** ship with the change.
- **WCAG 2.2 AA:**
  - 320px / 400% reflow with no sideways scroll;
  - 200% text;
  - visible focus.
- Never weaken an accessibility or reflow assertion to make it pass.
- **Assert the shown words.** For a copy change, assert the words the user sees (`getByRole("link", { name: "Start your free trial" })`), not a constant compared with itself (README fact, 19 Dec).

## 6. Read first (live source at `fcca480d`, verified by Desktop)

**The `/register` links to change:**

| # | File · line | Now | Becomes |
|---|---|---|---|
| 1 | `features/public/components/DiscoverPage.tsx` 487 (intro at the top, primary button) | Register your studio | Start your free trial |
| 2 | `DiscoverPage.tsx` 556 (no studios nearby) | Register your studio → | Start your free trial → |
| 3 | `DiscoverPage.tsx` 604 (top nav, signed out, beside "Sign up") | Register studio | Start free trial (T2) |
| 4 | `features/public/components/PortfolioFeed.tsx` 676 (no photos) | Register your studio → | Start your free trial → |
| 5 | `features/map/components/StudioMapPage.tsx` 67 (nav button) | Register your studio | Start your free trial |
| 6 | `features/auth/components/LoginPage.tsx` 274 | Registering a studio instead? Register your studio | Registering a studio instead? Start your free trial |
| 7 | `features/auth/components/ClientRegisterPage.tsx` 277 | same as 6 | same as 6 |
| 8 | `features/public/components/FaqPage.tsx` 72 ("How do I get started?") | **Register your studio** and set up your artists and deposit rules. | **Start your free trial** and set up your artists and deposit rules. |
| 9 | `features/public/components/MarketingCtaRow.tsx` 26 (Features, Pricing, use-case pages) | Register your studio | Start your free trial |

- **Comments that quote the old words:** `StudioMapPage.tsx` 32, `LoginPage.tsx` 285, `PublicPageHeader.tsx` 14 and 247–248, `DiscoverPage.tsx` 309. Update each to the new words where it describes today's label; leave history notes ("replaced … on 2026-12-04") as they are.
- **The trial wording already in use:** `homeCopy.ts` `HOME_STUDIOS_REGISTER_ACTION` and `pricingCopy.ts` `TRIAL_CTA`, both "Start your free trial". Keep the strings inline where they are today; no new shared constant (a copy run doesn't refactor).

**Tests that name the old words** (from `git grep -il "register your studio\|register studio"` on `frontend/src/**/__tests__`):
- `LoginPage.test.tsx`, `StudioMapPage.test.tsx`;
- `ArtistPortfolioPage.test.tsx`, `DiscoverPage.test.tsx`, `FeaturesPage.test.tsx`, `PortfolioFeed.test.tsx`, `PricingPage.test.tsx`, `PublicContentLayout.test.tsx`, `PublicPageHeader.test.tsx`, `StudioPortfolioPage.test.tsx`, `UseCasePages.test.tsx`;
- `RegisterStudioPage.test.tsx` (the heading: stays, T3).

e2e:
- `accessibility.spec.ts:757` (`["/register", "Register your studio"]`, the register page heading): stays (T3).
- `reflow-200-text.spec.ts` lines 7 and 70 (comments, and the /map case): re-measure (§8.2).

Check each for *negative* assertions too (an "is not there" check on the old words passes for the wrong reason after a rename; README fact, 19 Dec).

**Help that names the old words:**
- Manual `frontend/public/user-manual/index.html`:
  - line 794, Discover wireframe "List view · Sign in · Register studio";
  - line 981, "(Features → Register your studio)";
  - line 1029, login wireframe "Registering a studio instead? Register your studio".
- Line 988 is the register page heading: stays (T3).
- `helpContent.ts`: none (grep finds no match).
- Tours: grep `frontend/src/features/help/tours` before deciding; Desktop found none.

## 7. How the run ends: merge, deploy, check, revert

1. **Branch green.** CI (lint, `pnpm build`, `pnpm test --coverage`, `pnpm test:e2e`) and CodeQL green.
   - Fix a red check, up to three rounds.
   - A download failure before any build or test is a rerun.
   - Still red after three rounds, or a new code-scanning alert: stop (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CD: production first, then staging; `gh run watch` both.
   - CD's guard job or a checkout failing to reach GitHub (connect error, 503) before any deploy step: re-run the failed jobs.
   - A failure in or after a deploy step: stop (7.6) without reverting by hand; report.
5. **Live check (public, read-only, no sign-in)**, within 15 minutes of CD finishing:
   - `/version.json` on `https://app.tattooos.co`, `https://tattooos.co` and `https://staging.tattooos.co` shows the merge commit; `/health` "Healthy".
   - The single `/assets/index-*.js` that `/` references on both production hosts:
     - `Start free trial` present (≥1);
     - `Register your studio` **exactly as many times as the T3 heading needs**. Count it in the local `pnpm build` first and use that number;
     - `Register studio` absent (0).
   - The live smoke on both hosts, every project: `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`. All pass.
6. **Fail = revert and stop.**
   1. `revert/trial-wording`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert.
   3. Write the handoff with the failure at the top.
7. **Pass:** one `log.md` line, then §10.

## 8. The change

**8.1 The words.** Change rows 1–9 of §6 exactly, and the comments that describe today's label. Nothing else in those files.

**8.2 Tests.**
- Update every assertion in §6's test files that quotes an old word, to the shown new words. Check them for negative assertions.
- **New, one per place** (in the existing test file for that page or component): the link named "Start your free trial" (or "Start free trial" for row 3) has `href="/register"`. Rows 2 and 4 include the arrow in the accessible name today; assert the name you see.
- **New, in `RegisterStudioPage.test.tsx`:** the `h1` still reads "Register your studio" (T3, so a later sweep can't change it by accident).
- **Reflow:**
  - run `reflow-200-text.spec.ts`, `narrow-screens.spec.ts`, `public-pages-reflow.spec.ts` and `mobile-header.spec.ts` (if present) at 320 and 360, 200% text;
  - /map's nav button and Discover's top nav must not scroll sideways;
  - update the comment's measured widths only if you re-measured them.
- **Mutation check:** put one old label back (row 9); the new `MarketingCtaRow` test must fail. Say so in the PR.

**8.3 Help sync (definition of done).**
- **Manual:**
  - line 794 → "List view · Sign in · Start free trial";
  - line 981 → "(Features → Start your free trial)";
  - line 1029 → "Registering a studio instead? Start your free trial".
- Also any `guest-discover`, `guest-map` or FAQ prose that names the button (grep the manual for "Register" once more and judge each line by T3).
- **`helpContent.ts`:** no article names the button; no change. Say so in the PR.
- **Tours:** none name it; no change. Say why in the PR.

**8.4 The PR.**
- Title: `copy: "Start your free trial" on every sign-up link (COPY-TRIAL-WORDING)`.
- Body:
  - the §6 table, old → new;
  - T3 and T5 (what stayed, and why);
  - the reflow results at 320 and 360;
  - the mutation check;
  - the Help verdicts.

## 9. Industry-standard note (CLAUDE.md rule 6)

- The benchmark apps' studio-side calls to action name the trial ("Start free trial" style) rather than "Register". One label for one destination across a site is the consistency standard every design system in the set follows.
- T3 keeps the form's own title descriptive, as sign-up forms in the set do ("Create your account" style headings under a "Start free trial" button).
- Platform admin: not touched.

## 10. Final self-check, then the deliverables

- [ ] CI + CodeQL green, no `--admin`, CD green on both environments, live check passed.
- [ ] `git diff fcca480d..main --stat`: only the §6 source files, their tests, the e2e files you updated, the manual, and `docs/claude/` (this prompt).
- [ ] `git grep -i "register studio\|register your studio" frontend/src frontend/e2e frontend/public/user-manual`: only T3's heading, its tests, its wireframe, `accessibility.spec.ts:757`, and history comments.
- [ ] No backend file, migration, package, `any` or `console.log`. No reflow or accessibility assertion loosened.

**Deliverables:**
- **The PR.**
- **This prompt**, committed as `docs/claude/overnight-prompt-copy-trial-wording-2026-12-19.md` (Desktop left a copy in the working tree; use it if identical, else copy from the shared folder).
- **The copy sheet:** a line at the end of `handoffs\code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md`: "Shipped 19 Dec in #<n> (<sha>): 'Start your free trial' on every sign-up link (Phi's decision, without Marketing); 'Register your studio' kept as the register page's heading", plus T5 and the solo-artist flag (T6) for Marketing.
- **The handoff:** `claude-shared\handoffs\code-to-desktop-copy-trial-wording-2026-12-19.md`, and the session file for Desktop.
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run COPY-TRIAL-WORDING: read and follow claude-shared\handoffs\desktop-prompt-copy-trial-wording-2026-12-19.md from §0
to the end. Base fcca480d.

My go, for this run only: change every sign-up link to "Start your free trial" as the prompt lists (one copy-only PR),
without asking me. Merge it to main when CI and CodeQL are green, let CD deploy it to production and staging, and run
the live check on https://tattooos.co and https://app.tattooos.co (public pages, read-only, no sign-in). If the live
check fails, revert the merge, confirm the revert is live, and stop. Stop as well if it stays red after three fix
rounds or a new code-scanning alert appears. Everything else in the prompt's do-not-touch list and constraints still
applies. Write the handoff at the end, whatever happens.
```
