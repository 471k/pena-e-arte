# Overnight prompt: SMALL-FIXES-19DEC, three 200%-text overflows and the failing nightly clock test (19 Dec 2026)

| | |
|---|---|
| Date | 2026-12-19, written by Claude Desktop |
| Requester | Phi. Form "Three small decisions, 19 Dec afternoon" (claude.ai artifact `a1ba9148`), saved 17:16 Paris: **Q1 "A"** (Choose Free stays on `/register`: nothing to build); **Q2 "Go"** (clock sweep); **Q3 "Go"** (all three overflows, including Discover's button moving to its own line). Copy: `claude-shared\landing-page\forms\decisions-2026-12-19-afternoon.html` |
| Origin | `claude-shared\handoffs\code-to-desktop-session-full-2026-12-19.md` §4 items 2 and 3, §7; the overflow measurements in `code-to-desktop-copy-trial-wording-2026-12-19.md` (flag 3) |
| Mode | **Fully autonomous, no user present.** Two PRs, each **merged** to `main` when green and deployed, then checked live (§7). **The run ends with both merged**, not with an open PR. |
| Base | `bdad9dd7` (main = production = staging, 19 Dec 16:50) |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site. |

## 0. Before you start

```bash
git fetch origin
git log -1 --format=%H origin/main   # expect bdad9dd7…. If main moved: read git log bdad9dd7..origin/main; anything touching a
                                     # file in §6 or .github/workflows/clock-sweep.yml: stop and report.
```

Work in a **fresh worktree from `origin/main`**, not in the main checkout. The main checkout is at `6a3c24ce` (6 Dec) and
its `git pull` stops on untracked prompt copies in `docs/claude/`. Read code with `git show origin/main:<path>` or from the
worktree. Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.

## 1. Goal

| Step | What ships | Who sees it | Branch |
|---|---|---|---|
| 1 | **PUBLIC-200-TEXT-LEFTOVERS:** nothing runs past a 320 or 360px phone screen at 200% text on Discover's intro, the FAQ heading, and sign-in's "Forgot password?" | Visitors who use large text on small phones; Discover's intro row also wraps at normal size on phones | `fix/public-200-text-leftovers-2026-12-19` |
| 2 | **CLOCK-SWEEP-POK-TEST:** find why `SubscriptionConsequenceReviews.test.tsx` › "POK not answering…" fails in the nightly clock sweep, fix the cause, prove it with a hand-started sweep | Nobody (test code); the nightly alarm becomes trustworthy again | `fix/clock-sweep-pok-test-2026-12-19` |
| 3 | Close: handoff, session file, log | — | — |

Two independent branches, each from a fresh `origin/main`. Step 2 starts after Step 1 is merged and live. About 2 to 4 hours; Step 2's investigation sets the length.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| S1 | **Fix all three overflows**, including Discover's intro button moving to its own line on ordinary phones at 100% text (the copy-trial prompt's T4 ruled that out; Phi's answer now allows it for this row only). | Form Q3 "Go" |
| S2 | **Choose Free stays on `/register`** (option A): no change to the pricing page or registration. | Form Q1 "A" |
| S3 | **Clock sweep: the cause first, then a fix.** No timeout raised, no retry added, no test skipped or deleted, no `it.skip`/`.todo`, unless the investigation shows slowness is the cause and says so with evidence (§8 Step 2.2). The sweep stays report-only and its schedule and matrix stay as they are. | Form Q2 "Go"; session file §7 |
| S4 | **Each step is its own PR**, merged when green, with the live check and revert rule of §7. | Desktop |

## 3. Decisions to flag, not make

- **Step 2, a cause in app code.** If the failure comes from `CancelSubscriptionReview.tsx`, `baseQuery.ts` or another production file (for example a date read that misbehaves on some days), stop Step 2 after the diagnosis. Write the cause, the evidence and a proposed fix in the handoff. Don't change app code in this run: it's the admin's subscription-cancel path (money and POK), and that needs its own prompt.
- **Step 2, no cause found** after the work in 2.1–2.3: don't guess a fix. Write what was ruled out and what the evidence points to, and leave the test as it is.
- **Step 1, a fourth overflow** found on the same pages while measuring: fix it in the same PR only if it's the same kind (a row that doesn't wrap); otherwise list it.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds:
  - the brand package, the `[data-theme]` blocks in `index.css`, the role layouts, `SiteFooter.tsx`;
  - booking, payments, POK, billing, auth logic, migrations;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards.
- **Exceptions for Step 1:** the three elements named in §6, their classes and the markup around the Discover intro links only. `LoginPage.tsx`: the one row holding "Remember me" and "Forgot password?"; nothing in its sign-in logic.
- **Step 2 touches test code and test setup only** (`frontend/src/**/__tests__/`, `frontend/src/test/` setup files, `frontend/vitest.config.*`) unless §3 stops it. `.github/workflows/clock-sweep.yml`: no change.
- No backend change, no migration, no new package. No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching.
- **Types:** TypeScript strict, no `any`.
- **Logging:** no `console.log` in production paths.
- **Tests** ship with every change.
- **WCAG 2.2 AA:**
  - 1.4.10 reflow (no sideways scroll at 320px);
  - 1.4.4 resize text (200%);
  - visible focus.

  The shared button is **40px** tall (README fact); don't call 44px a requirement.
- Never weaken an accessibility or reflow assertion to make a test pass.
- **Mutation-check every new test:** it must fail with the fix taken out. Say in the PR how.

## 6. Read first (live source at `bdad9dd7`, verified by Desktop)

**Discover's intro**, `frontend/src/features/public/components/DiscoverPage.tsx` lines 462–490. It shows only while signed out and before the location is known (`!title && !token && !locationName`). `locationName` starts as `""` while `locationPending` and gets a value when `navigator.geolocation.getCurrentPosition` (line 160, 15 s timeout) answers or fails:
```tsx
        {!title && !token && !locationName && (
          <section aria-labelledby="hero-heading" className="py-10 text-center space-y-3">
            <h1 id="hero-heading" className="text-2xl font-bold tracking-tight">
              Discover tattoo artists near you
            </h1>
            <p className="text-sm text-muted-foreground max-w-md mx-auto"> … </p>
            <div className="flex items-center justify-center gap-3 pt-1">
              <Link to="/login" className="text-sm text-link …">Sign in</Link>
              <span aria-hidden="true" className="text-border">·</span>
              <Link to="/client-register" className="text-sm text-link …">Sign up as a client</Link>
              <span aria-hidden="true" className="text-border">·</span>
              <Link to="/register"
                className="text-sm font-medium px-4 py-1.5 rounded-md
                           bg-primary hover:bg-primary-hover text-primary-foreground transition-colors">
                Start your free trial
              </Link>
            </div>
          </section>
        )}
```
Measured by Code: 22px of sideways scroll at 320px and 2px at 360px, at 200% text.

**FAQ heading**, `frontend/src/features/public/components/FaqPage.tsx` line 91:
```tsx
      <h1 className="text-3xl font-semibold tracking-tight">Frequently asked questions</h1>
```
11px past the edge at 320px, 200% text. `page-sm` is a project breakpoint: `--breakpoint-page-sm: 26.25rem` (420px) in `index.css` line 131.

**Sign-in**, `frontend/src/features/auth/components/LoginPage.tsx` lines 217–235:
```tsx
                  <div className="flex items-center justify-between gap-4 pt-0.5">
                    <label className="flex items-center gap-2 cursor-pointer select-none">
                      <input type="checkbox" … aria-label="Remember me on this device" />
                      <span className="text-xs text-foreground/70">Remember me</span>
                    </label>
                    <Link to="/forgot-password"
                      className="text-xs text-foreground/65 underline underline-offset-4
                                 hover:text-foreground py-2 inline-block">
                      Forgot password?
                    </Link>
                  </div>
```
Runs past the edge at 320 and 360px, 200% text.

**The reflow spec**, `frontend/e2e/reflow-200-text.spec.ts`. Its public-content test (around line 51) sets 200% with an init script and checks every element in `main`:
```ts
      await page.addInitScript(() => {
        document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
      });
      …
        return Array.from(document.querySelectorAll("main *"))
          .filter((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.right > vw + 0.5; })
```
It covers `/` and `/features` only.

**The clock sweep**, `.github/workflows/clock-sweep.yml`.
- Nightly at 03:17 UTC, and `workflow_dispatch`. Report-only.
- The frontend job runs `pnpm exec vitest run` under libfaketime (`LD_PRELOAD`, `FAKETIME=@<start>`, `FAKETIME_DONT_FAKE_MONOTONIC=1`), with a matrix of moments × zones (UTC, plus `Pacific/Kiritimati` and `Pacific/Pago_Pago` on the midday control).
- **The `midday` leg is the control:** a test that fails there is not a time-of-day bug.
- Each leg uploads `clock-sweep-frontend-<moment>-<zone>` (`test-results/vitest.xml`, kept 14 days) and writes a summary table of failing tests.

**The failing test**, `frontend/src/features/platform/__tests__/SubscriptionConsequenceReviews.test.tsx` line 224:
```tsx
  it("POK not answering: says nothing was changed and keeps the review open (W1 S4a)", async () => {
    quote = POK_MONTHLY;
    server.use(http.patch(CANCEL_URL, () => HttpResponse.json({ status: 503, message: "POK unavailable" }, { status: 503 })));
    const user = userEvent.setup();
    const { onDone, review } = renderCancel();

    await user.click(await within(review()).findByRole("button", { name: /^cancel subscription$/i }));

    expect(await within(review()).findByRole("alert")).toHaveTextContent(/pok isn't answering\. nothing was changed\. try again in a few minutes/i);
    expect(onDone).not.toHaveBeenCalled();
  });
```
- The file uses msw `setupServer` and its own `renderWithStore` (line 78).
- `afterEach` resets handlers and calls `vi.useRealTimers()`.
- Other tests in the file use `vi.useFakeTimers({ toFake: ["Date"] })` with `vi.setSystemTime(...)`.
- The message comes from `frontend/src/features/platform/components/CancelSubscriptionReview.tsx` line 20 (`POK_NOT_ANSWERING`).
- `frontend/src/shared/api/baseQuery.ts` renews an access token **before a request when it looks expired** (`isAccessTokenExpired`, a 30 s margin, judged against the clock). A token in the test store with a fixed `exp` reads as expired once the faked clock is past it.

**Code's report** (session file §4 item 2):
- It failed on 18 and 19 Dec, nightly runs `50269590959` and `50470249524`.
- On all three attempts the alert never appeared.
- The failing fake dates differ between the two nights.
- It passes in normal CI.

## 7. How each step ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, `pnpm test --coverage`, `pnpm test:e2e`) and CodeQL green.
   - Fix a red check, up to three rounds.
   - Still red after three rounds, or a new code-scanning alert: stop the run (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CD: production first, then staging; `gh run watch` both.
   - CD's guard job or a checkout failing to reach GitHub (connect error, 503) before any deploy step: re-run the failed jobs.
   - A failure in or after a deploy step: stop (7.6) without reverting by hand; report.
5. **Live check (public, read-only, no sign-in)**, within 15 minutes of CD finishing:
   - `/version.json` on `https://app.tattooos.co`, `https://tattooos.co` and `https://staging.tattooos.co` shows the merge commit; `/health` "Healthy".
   - The live smoke on both hosts, every project: `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`. All pass.
   - **Step 1 also:** in a real browser against `https://tattooos.co`, at 320px and 200% text, open `/faq`, `/login`, and `/discover` with geolocation left unanswered (the stub of §8 1.2). Confirm `scrollWidth − clientWidth ≤ 0` on each. Save `step1-live-{faq,login,discover}-320.png`.
   - **Step 2:** markers don't apply (test code only); the merge commit live and the smoke passing are the check.
6. **Fail = revert and stop.**
   1. `revert/small-fixes-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert.
   3. Write the handoff with the failure at the top.
7. **Pass:** one `log.md` line per merge.

## 8. Steps

### Step 1: PUBLIC-200-TEXT-LEFTOVERS (one PR)

**1.1 The fixes.**

**(a) Discover's intro row (S1).**
- Group the two text links so their separator stays between them.
- Let the button wrap to its own line.
- Drop the separator before the button: the gap does that job, and a trailing "·" would dangle when the row wraps.

```tsx
            <div className="flex flex-wrap items-center justify-center gap-x-3 gap-y-2 pt-1">
              <span className="inline-flex flex-wrap items-center justify-center gap-x-3 gap-y-1">
                <Link to="/login" className="text-sm text-link …">Sign in</Link>
                <span aria-hidden="true" className="text-border">·</span>
                <Link to="/client-register" className="text-sm text-link …">Sign up as a client</Link>
              </span>
              <Link to="/register"
                className="text-sm font-medium px-4 py-1.5 rounded-md text-center
                           bg-primary hover:bg-primary-hover text-primary-foreground transition-colors">
                Start your free trial
              </Link>
            </div>
```
Keep each link's existing classes (shown as `…`); the button only gains `text-center`. The words don't change.

**(b) FAQ heading.** `className="text-2xl page-sm:text-3xl font-semibold tracking-tight [overflow-wrap:anywhere]"`.
- Below 420px the heading is 24px instead of 30px at normal size: a visible change on phones, and the same size as Discover's intro heading.
- `overflow-wrap:anywhere` is the guard for longer words at 400% zoom.

**(c) Sign-in row.**
- The row: `className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 pt-0.5"`.
- The link: add `text-right`.
- At normal size nothing moves (the row fits); at 200% on a narrow phone "Forgot password?" drops under "Remember me".

**1.2 Tests** in `frontend/e2e/reflow-200-text.spec.ts`, at 320 and 360px, 200% text, with the existing init script.
- **`/faq`:** add it to the public-content loop (`for (const path of ["/", "/features"])` → `["/", "/features", "/faq"]`).
- **`/login`:** a new test, the same element check over `main` or the form's card. It must find nothing running past the screen, and "Forgot password?" must be fully inside the viewport.
- **`/discover` intro, kept pending** (README fact: no suite reached this state):
  - in `addInitScript`, replace `navigator.geolocation.getCurrentPosition` and `watchPosition` with functions that never call back;
  - mock the APIs with `mockApiFallback`, signed out;
  - expect `#hero-heading` visible;
  - expect no element inside `section[aria-labelledby="hero-heading"]` past the screen, and `scrollWidth − clientWidth ≤ 0`;
  - assert the button `getByRole("link", { name: "Start your free trial" })` has `href="/register"`.
- **At 100% text on a 390px phone:** the same pending intro has all three links visible and inside the screen. Don't pin which line the button is on.
- **Mutation check:** take out `flex-wrap` on each of the three rows in turn; each matching new test must fail.
- **Run before the PR:**
  - `reflow-200-text.spec.ts`, `narrow-screens.spec.ts`, `public-pages-reflow.spec.ts`, `accessibility.spec.ts`;
  - the Login, FAQ and Discover unit tests;
  - the live suite against `vite preview`.

**1.3 Help sync (definition of done).**
- **Manual `frontend/public/user-manual/index.html`:** check the `guest-discover` wireframe of the intro (the row of Sign in · Sign up as a client · the button). If it draws the three in one row, add a note that on a phone the button sits on its own line, or redraw it as two lines. Check the FAQ and sign-in sections: their words don't change, so no change unless a wireframe shows the heading size.
- **`helpContent.ts`:** no article describes these layouts (grep "Forgot password", "Frequently asked", "Sign up as a client"); no change. Say so in the PR.
- **Tours:** none on public pages or sign-in. No change; say why.

**1.4 The PR.**
- Title: `fix(public): Discover's intro, the FAQ heading and sign-in's "Forgot password?" fit a 320px phone at 200% text`.
- Body:
  - the three before/after measurements at 320 and 360;
  - the Discover row's visible change at 100% (S1), with a 390px screenshot;
  - the mutation checks;
  - the Help verdicts.

### Step 2: CLOCK-SWEEP-POK-TEST (one PR, test code only)

**2.1 Gather the facts first** (no code change yet).
- `gh run view 50269590959` and `gh run view 50470249524`: which frontend legs (moment × zone) failed, and did the **midday control** fail?
- Download the `clock-sweep-frontend-*` artifacts that still exist (14-day retention) and read the failure text in `vitest.xml`. Is it the `findByRole("alert")` timeout? What did the DOM show? Was a different alert or message shown, a refresh call made, or nothing at all?
- List the last 14 nightly runs (`gh run list --workflow clock-sweep.yml`) and which legs failed this test in each. Is it the same legs, or random ones?

**2.2 Reproduce it locally** on Linux (or WSL) with libfaketime, as the workflow does:
```bash
cd frontend
TZ=UTC LD_PRELOAD=/usr/lib/x86_64-linux-gnu/faketime/libfaketime.so.1 FAKETIME="@2026-12-31 23:30:00" \
  FAKETIME_DONT_FAKE_MONOTONIC=1 pnpm exec vitest run src/features/platform/__tests__/SubscriptionConsequenceReviews.test.tsx
```
- Run it for each moment that failed, and for midday, 10 times each.
- Then run the **whole suite** under one failing moment (the sweep runs everything in one process; a test that passes alone and fails in the suite points at shared state or load).

Test these hypotheses in order, and write the result of each:
1. **A token that reads as expired on the faked date.** `baseQuery` renews before the request; the renewal isn't mocked, so the PATCH never sends or answers differently. Check the store's token `exp` in `renderWithStore` against the faked dates.
2. **Leaked fake timers or a faked `Date` from an earlier test.** Other tests call `vi.useFakeTimers({ toFake: ["Date"] })`. `afterEach` restores, but an earlier test failing mid-way, or `userEvent.setup()` reading the faked clock, could still leave state behind.
3. **Slowness under faketime.** `findByRole` waits 1 s by default. If the alert appears after more than 1 s on the loaded sweep runner, timing it proves it. Only then is a longer wait for this one `findByRole` acceptable (S3), with the measured time in a comment.
4. **Something in `CancelSubscriptionReview.tsx`** that reads the date (for example a quote's validity) and takes another branch on some dates. This is a §3 stop: diagnose only.

**2.3 Fix the cause** (test code only, §4):
- A fixed token `exp` → build the test token with an `exp` relative to the clock the test sees, as `baseQuery.test.ts` does (`Math.floor(Date.now() / 1000) + offset`). If other tests in `platform/__tests__` share the same fixed token, fix them the same way and list them.
- Leaked timer state → restore it in the right hook, and pin the order with a test.
- Slowness → S3's rule.

**2.4 Prove it.**
- **The unit test still checks the same thing:** the 503 message text, `onDone` not called, and the review still open.
- **Mutation check:** put the cause back (for example the fixed `exp`); the test must fail under the faked moment and pass at the real time, showing the fix is what changed the outcome.
- **Run the sweep by hand on the branch:** `gh workflow run clock-sweep.yml --ref fix/clock-sweep-pok-test-2026-12-19`, then `gh run watch`. Every frontend leg passes this test.
  - If other tests fail on a leg, list them; don't fix them in this run unless they share this exact cause.
  - The workflow's `pull_request` trigger only fires when `clock-sweep.yml` changes, so start it by hand.
- **After the merge,** start it once more on `main` and record the run id.

**2.5 Help sync.** None: test code only, nothing a user sees. Say so in the PR. Tours: none.

**2.6 The PR.**
- Title: `test(platform): the POK-not-answering cancel review passes in the clock sweep (<the cause in a few words>)`.
- Body:
  - 2.1's facts;
  - each hypothesis and its result;
  - the cause;
  - the fix;
  - the mutation check;
  - the hand-started sweep runs (branch and main).

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Reflow at 320px and 200% text** is WCAG 2.2 AA (1.4.10 and 1.4.4), the bar any public booking site is held to. Step 1 brings the three leftovers in line with the rest of TattooOS's public pages, which already pass the same spec. (Not benchmarked app by app this run: it's a conformance fix, not a feature choice.)
- **A nightly time-travel test run** is beyond what the benchmark apps publish. Keeping it trustworthy (no known-red legs) is the point of Step 2.
- **Platform admin:** Step 2 touches only a test of an admin screen; no admin behaviour changes.

## 10. Final self-check, then the deliverables

- [ ] Both steps merged (not left open), CI + CodeQL green, no `--admin`, CD green on both environments, live check passed.
- [ ] `git diff bdad9dd7..main --stat`:
  - Step 1: only `DiscoverPage.tsx`, `FaqPage.tsx`, `LoginPage.tsx`, `reflow-200-text.spec.ts`, their unit tests if touched, the manual, and `docs/claude/` (this prompt);
  - Step 2: only test files and test setup.
- [ ] No backend file, migration, package, `any` or `console.log`. No reflow, accessibility or behaviour assertion loosened; no test skipped.
- [ ] Every new test mutation-checked, and each PR says how.
- [ ] The hand-started clock sweep on `main` after Step 2: run id and result in the handoff.

**Deliverables:**
- **The two PRs, merged.**
- **This prompt**, committed in Step 1 as `docs/claude/overnight-prompt-small-fixes-2026-12-19.md` (copy it from the shared folder into the worktree).
- **The handoff** `claude-shared\handoffs\code-to-desktop-small-fixes-2026-12-19.md` (with the screenshots in `claude-shared\handoffs\small-fixes-evidence-2026-12-19\`), and a session file for Desktop with the board changes:
  - PUBLIC-200-TEXT-LEFTOVERS done;
  - CLOCK-SWEEP-POK-TEST done, or its diagnosis.
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run SMALL-FIXES-19DEC: read and follow claude-shared\handoffs\desktop-prompt-small-fixes-2026-12-19.md from §0 to the
end. Base bdad9dd7. Work in a fresh worktree from origin/main.

My go, for this run only: Step 1 (the three overflows at 200% text, including Discover's intro button moving to its own
line on phones), then Step 2 (find the cause of the failing nightly clock test, fix it in test code, prove it with a
hand-started sweep), each as its own PR, without asking me. The run ends with both PRs MERGED, not open: merge each to
main when CI and CodeQL are green, let CD deploy it to production and staging, and run the live check on
https://tattooos.co and https://app.tattooos.co (public pages, read-only, no sign-in). If a live check fails, revert
that merge, confirm the revert is live, and stop. Stop as well if a step stays red after three fix rounds or a new
code-scanning alert appears. If the clock test's cause is in app code, or no cause is found, write the diagnosis and
don't change app code. Everything else in the prompt's do-not-touch list and constraints still applies. Write the
handoff at the end, whatever happens.
```
