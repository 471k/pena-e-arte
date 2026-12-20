# Overnight prompt: GOOGLE-BUTTON-INVISIBLE, Google's sign-in button appears again in real Chrome and Brave (21 Dec 2026)

| | |
|---|---|
| Date | 2026-12-20 23:57 (for 21 Dec), written by Claude Desktop |
| Requester | Phi, 23:50 and 23:57: Code to diagnose, Desktop to write the prompt; **high, ahead of everything else** |
| Origin | `claude-shared\handoffs\code-to-desktop-google-button-invisible-2026-12-20.md` (Code, 23:55): measured in Phi's Chrome; §3 the fix, §4 what this prompt must ask for |
| Risk class | **Sign-in (auth).** Phi's paste of this prompt is his go to merge it (Phi's merge rule) |
| Mode | **Fully autonomous, no user present.** One PR, **merged** when green, deployed, checked live, including in **Phi's own Chrome** through the Claude in Chrome extension (§8 1.6). |
| Base | `origin/main` when the run starts, no earlier than `6b060e88` |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in; **never click Google's button**. |

## 0. Before you start

```bash
git fetch origin
git log -1 --format=%H origin/main   # 6b060e88 or later. If later: read git log 6b060e88..origin/main; anything touching a file in §6:
                                     # re-read it on origin/main and follow the live code; say so in the PR.
```

- **Order:** this runs **before** SIGNUP-CLEANUP and OLD-BUILD-FILES. SIGNUP-CLEANUP's white-bars item (its §8 3.1) **moves into this run** (§2 G4), because it's the same component and only Phi's Chrome shows both.
- **Worktree:** a **fresh worktree from `origin/main`**.
- Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.
- **Dependabot PRs #714–#719:** leave them alone.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | `fix/google-button-visible-2026-12-21` | Google's button is drawn and shown in real Chrome and Brave (Google's FedCM button mode); the loading state still holds no Tab stop; no white bars beside the button on dark pages; the failure message stops blaming Google | **Every visitor on Chrome or Brave** who wants to sign in or sign up with Google, on `/login`, `/register` and every page with `OAuthButtons` |
| 2 | — | Close: handoff, session file, log | — |

About 2 to 3 hours.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| G1 | **The cause is ours:** while loading, `GoogleSignInButton.tsx` gives its container `invisible` (`visibility: hidden`) and `inert`, and Google's FedCM button **doesn't size its frame inside a `visibility: hidden` container**. After 2.5 s the component reports "failed" and shows the red line. Measured in Phi's Chrome 158 (table in §6). Google accepts both origins (fixed by Phi at 23:30). | Code's diagnosis |
| G2 | **The fix:** while loading, `opacity-0` instead of `invisible`, **keeping `inert`**. `opacity-0` keeps the layout (no jump; the width passed to `renderButton()` stays real); `inert` keeps the 25 Nov promise of no Tab stop until Google has sized its button (measured: the frame can't take focus). `failed` → `hidden` (`display: none`) stays; the 2.5 s (`RENDER_CHECK_DELAY_MS`) and 8 s (`SDK_WAIT_MS`) deadlines stay. | Code §3 |
| G3 | **New failure words, in this PR:** "Google sign-in didn't load. Your browser or an ad blocker may be blocking it. You can sign in with your email instead." (today: "Google Sign-In is unavailable right now. Please try again later or sign in with email.", which blames Google). Help sync per §8 1.5; Marketing may polish later. | Code §3 (optional), Desktop includes it |
| G4 | **The white bars beside Google's button on dark pages** (new with #720, SIGNUP-FIXES handoff flag 8): `color-scheme: light` on Google's iframe, scoped to dark pages only. Moved here from SIGNUP-CLEANUP §8 3.1: same component, and the button must appear before its bars can be checked. | Desktop |
| G5 | **The test stub must behave like the real button:** a `"needs-visible"` mode that sizes its frame only when the container is shown. A stub that draws regardless is how this hid for weeks. | Code §4, §5 |

## 3. Decisions to flag, not make

- **If Phi's Chrome still shows the red line after the deploy:** don't revert (the old code fails anyway). Report what you measured, and stop.
- **If Brave Shields or another blocker stops Google's script entirely** (seen in the check, not guessed): that's the visitor's setting; the new words (G3) cover it. Report it; change nothing more.
- **Apple's button,** if it has the same loading pattern: report it; don't change it unless it's in the same component.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds (brand package, `[data-theme]` blocks, layouts' look, `SiteFooter.tsx`, booking, payments, POK, billing, **auth logic**, migrations, legal texts, `docs/user-manual.html`, provider dashboards, Vault).
- **This run's exceptions:**
  - `frontend/src/shared/components/GoogleSignInButton.tsx`;
  - its tests: `shared/components/__tests__/GoogleSignInButton.test.tsx`, `e2e/google-signin-tab-stop.spec.ts` (or a new spec beside it), and any test that asserts the old words (`git grep -n "unavailable right now" frontend` shows two in `GoogleSignInButton.test.tsx`);
  - `OAuthButtons.tsx` **only** if the words or the scoping of G4 need it;
  - Help and the manual (§8 1.5); `frontend.md` (one line).
- **Not:** the OAuth client settings in Google Cloud, the backend token check, `OAuthTokenValidator`, the sign-in and sign-up pages beyond what G4 needs, the live smoke's `livegsi.mjs` beyond the words if it asserts them, Dependabot PRs.
- No migration, no new package. No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching (Google's script loading and timers are the approved browser side effects).
- **Types:** TypeScript strict, no `any`.
- **Logging:** no `console.log`. Never log PII.
- **Tests** ship with the change; mutation-check each new test, and say how in the PR (§8 1.3).
- **WCAG 2.2 AA:** no Tab stop inside the container before "ready" (2.4.3 focus order, the 25 Nov fix); the failure message keeps `role="alert"`; text contrast 4.5:1 in every theme where the button appears.

## 6. Read first (live source at `6b060e88`, verified by Desktop)

**`frontend/src/shared/components/GoogleSignInButton.tsx`:**
- line 11 `const RENDER_CHECK_DELAY_MS = 2500;`, line 15 `const SDK_WAIT_MS = 8000;`
- lines 29–33, the comment: "Until Google has sized its iframe, our container is `inert` and invisible, so it … 0x0 but still tabbable; before this, keyboard users met an invisible stop for up to 2.5 s. `invisible` (not `hidden`) keeps the layout, so the width we pass to …"
- lines 64–65: "…give Google RENDER_CHECK_DELAY_MS to size its button. The container stays inert and invisible throughout, so waiting adds no Tab stop."
- line 78: `id.renderButton(container, { … })` (settings `filled_black`, `continue_with`, `large`, width 400, per Code)
- lines 125–131:
  ```tsx
  data-status={status}
  inert={status !== "ready"}
  …
  status === "loading" ? "invisible" : "",
  status === "failed" ? "hidden" : "",
  ```
- line 136: `Google Sign-In is unavailable right now. Please try again later or sign in with email.`
- The `invisible` class came in on 25 Nov with `7d7597f6` ("fix(a11y): the Google sign-in container holds no Tab stop until Google has rendered").

**Code's measurement in Phi's Chrome 158** (read-only, no sign-in, the page's own settings):

| Container while waiting | Google's frame sized after |
|---|---|
| visible | 0.76 s |
| `inert` only | 0.65 s |
| `visibility: hidden` | never (6 s) |
| `visibility: hidden` + `inert` (what the page does) | never (6 s) |
| `opacity: 0` + `inert` | 0.65 s and 0.63 s, and the frame can't take focus |

Google's frame address carried `is_fedcm_supported` and `fedcm_button` there.

**Why every check passed:** `GoogleSignInButton.test.tsx` (the test at lines 126–175 expects `invisible`) and `e2e/google-signin-tab-stop.spec.ts` replace Google's script with a stub that sizes its frame whether shown or not; the live check `livegsi.mjs` runs in Playwright's Chromium, without FedCM button mode.

**White bars (G4):** Code tried `color-scheme: light` on Google's iframe on the live `/register` and the bars went (`signup-fixes-evidence-2026-12-20\google-button-now.png`, `google-button-with-fix.png`). `/register` is in `public-ink`; `/login` is in the default `PublicThemeScope` and follows the light/dark theme.

**Help and the manual:** `helpContent.ts` has no article on Google sign-in (its "google" hits are Discover and search engines; Help serves signed-in roles). The manual's `#guest-login` (line ~1055) says "Supports … Google sign-in" and step "use the Google button instead"; `#guest-register-studio` step 1 mentions "the Google button".

## 7. How the step ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, **full** `pnpm test --coverage`, **full** `pnpm test:e2e`) and CodeQL green. The `narrow-screens.spec.ts:112` flake (about 1 in 10) is known and not this PR's: a retry is fine. Fix a real red check, up to three rounds; still red, or a new code-scanning alert: stop (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CD: production first, then staging; `gh run watch` both. A guard or checkout failure reaching GitHub before any deploy step: re-run the failed jobs. A failure in or after a deploy step: stop (7.6) without reverting by hand.
5. **Live check**, within 15 minutes of CD finishing:
   - `/version.json` on the three hosts shows the merge commit; `/health` "Healthy".
   - The live smoke on both hosts, every project. All pass.
   - §8 1.6, in Phi's Chrome.
6. **Fail = revert and stop**, **only if the live smoke fails** (§3: a red line still in Phi's Chrome is reported, not reverted). `revert/google-button-visible`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD; confirm `/version.json`; stop and write the handoff with the evidence at the top. If the revert can't go green or deploy, say so at the top and in `log.md`; try nothing else on production.
7. **Pass:** one `log.md` line for the merge.

## 8. Step 1

**1.1 The component** (G2, G3):
- Loading: `opacity-0` instead of `invisible`; `inert` stays exactly as it is (`inert={status !== "ready"}`).
- `failed` → `hidden` stays; the deadlines stay.
- The failure line: the G3 words, still `role="alert"`.
- Rewrite the comments at lines 29–33 and 64–65: why `opacity-0` and never `visibility: hidden` or `display: none` while waiting (Google's FedCM button doesn't size its frame in a hidden container), with the 20 Dec measurement in one line, and why `inert` still keeps the Tab stop out.

**1.2 White bars (G4).** `color-scheme: light` on Google's iframe **only where the page is dark**: the `public-ink` scope (`/register`), and the dark theme if `/login` shows the bars there too (check both themes in Phi's Chrome, §8 1.6). Light pages unchanged. Prefer a CSS rule on the container (`[data-theme="public-ink"] [data-testid="google-signin-button"] iframe { color-scheme: light; }` or the dark-theme equivalent) over script.

**1.3 Tests** (Code §4):
1. **Unit (`GoogleSignInButton.test.tsx`):** the loading-state test expects `opacity-0` and `inert`, and **never** `invisible` in any state before "failed"; once "ready", `opacity-0` and `inert` are gone. The two tests on the words assert the G3 text.
2. **Browser (`e2e/google-signin-tab-stop.spec.ts`, or a new spec beside it):** a stub mode **`"needs-visible"`** that sizes its frame only when, at the moment its timer fires, `getComputedStyle(container).visibility !== "hidden"` and the container is in the layout (not `display: none`). Assert: with `"needs-visible"`, `data-status` reaches `"ready"` and there's no alert. Keep the Tab-stop tests for the refused and rendered modes as they are: no Tab stop inside the container before "ready".
3. **Prove the new test can fail:** put `invisible` back; the `"needs-visible"` test must go red. Put it in the PR.
4. **G4:** a test that the iframe rule applies on `/register` (ink) and not on a light page.
5. Full vitest and full e2e, as for any change to sign-in.

**1.4 Live smoke words.** If `livegsi.mjs` or a live spec asserts the old failure words, update it to the new ones; nothing else in the live suite.

**1.5 Help sync (definition of done).**
- **Manual** (`frontend/public/user-manual/index.html`), `#guest-login`: one tip after the steps: "If the Google button doesn't appear and you see 'Google sign-in didn't load', your browser or an ad blocker may be blocking Google. Sign in with your email and password instead, or allow Google's sign-in for this site." The same one-line tip in `#guest-register-studio` step 1 (where the Google button is mentioned), and in `#guest-register-client` if it mentions Google.
- **`helpContent.ts`:** no change, because no article covers signing in with Google (Help serves signed-in roles); say so in the PR. Search keywords: none needed.
- **Tours:** none covers `/login` or `/register` (they start after sign-in): no change; say so.
- **Marketing:** the new words go into the handoff's "For Marketing" line (Desktop forwards).

**1.6 The real proof: Phi's own Chrome, through the Claude in Chrome extension** (Playwright's Chromium can't show this bug).
- In a **new tab of your own group**, open in turn: `https://app.tattooos.co/login`, `https://tattooos.co/login`, `https://tattooos.co/register`.
- Within 3 s of load, on each: `[data-testid="google-signin-button"]` has `data-status="ready"`, its iframe has width and height above 0, and no alert is shown. Take a screenshot of each.
- On `/register`: no white bars beside the button (screenshot). On `/login`: check light and dark if the page offers both.
- **Read-only:** never click Google's button, never sign in, change no setting; close the tab at the end.
- **If Chrome can't be reached** (extension not connected): say so at the top of the handoff and in the session file, and put this on Phi's queue: "open `/login` on both addresses and `/register` on tattooos.co in Chrome: the button should read 'Continue with Google' (or 'Vazhdo me Google')".
- If the red line still shows: §3, report and stop, no revert.

**1.7 Docs.** `frontend.md`, beside the Google button notes: "A container that must keep its place, hold no Tab stop and stay unseen while a third-party frame draws inside it uses `opacity-0` with `inert`, never `invisible`: Google's FedCM button doesn't draw in a `visibility: hidden` container. Its test stub must draw only when shown." `architecture.md` Decisions Log: "2026-12-21 · Google's button loads under `opacity-0` + `inert` (FedCM won't draw in a hidden container); found in Phi's Chrome after every automated check passed (Phi)."

**1.8 PR title:** `fix(auth-ui): Google's sign-in button appears in real Chrome (opacity-0 + inert while loading, not invisible); clearer failure line; no white bars on dark pages`.

## 9. Close

- **The handoff,** `claude-shared\handoffs\code-to-desktop-google-button-invisible-done-2026-12-21.md`: any stop or revert at the top; the PR, merge sha, CI/CD runs; the mutation check (1.3.3); the live smoke; **the Chrome check (1.6) with its screenshots**, or why it couldn't run; the words for Marketing.
- **A session file for Desktop** with the board change (GOOGLE-BUTTON-INVISIBLE; SMALL-FIXES-21DEC loses its white-bars item), Phi's queue, and README facts.
- **Evidence** in `claude-shared\handoffs\google-button-evidence-2026-12-21\`.
- **`log.md`:** one line for the merge, one for a revert if any, one for the close.

## 10. Industry-standard note (CLAUDE.md rule 6)

- **Social sign-in that appears reliably** is table stakes for booking SaaS sign-up and sign-in; a missing button on Chrome (most visitors) is a conversion loss on the two pages that matter most for growth. Not measured against the benchmark set: this is a defect, not a feature choice.
- **Testing third-party widgets:** a stub must reproduce the provider's real constraints (here: no drawing in a hidden container), and the release check must include a real browser. Both are now in the tests and in `frontend.md`.

## 11. Final self-check, then the deliverables

- [ ] The PR merged: CI + CodeQL green, no `--admin`, CD green on both environments, live smoke passed.
- [ ] The Chrome check done on the three pages (or its blocker written down and on Phi's queue).
- [ ] `git diff <base>..main --stat`: only the files §4 allows, their tests, the manual, `frontend.md`, `architecture.md`, and `docs/claude/` (this prompt).
- [ ] No Tab stop inside the container before "ready" (the existing tests, unchanged and green).
- [ ] The `"needs-visible"` test fails with `invisible` put back (in the PR).
- [ ] No migration, package, `any` or `console.log`; nothing in Google Cloud or the backend changed.

**Deliverables:** the PR, merged; this prompt committed as `docs/claude/overnight-prompt-google-button-invisible-2026-12-21.md`; the handoff, session file and evidence folder; the `log.md` lines.

---

## Paste this into Claude Code (Phi)

```
Run GOOGLE-BUTTON-INVISIBLE first, before SIGNUP-CLEANUP and OLD-BUILD-FILES: read and follow
claude-shared\handoffs\desktop-prompt-google-button-invisible-2026-12-21.md from §0 to the end. Base: origin/main now
(6b060e88 or later). Work in a fresh worktree from origin/main.

My go, for this run only, and it is my go to merge this sign-in change: in GoogleSignInButton.tsx, use opacity-0 with
inert while Google's button loads (never invisible), the new failure line ("Google sign-in didn't load. Your browser or
an ad blocker may be blocking it. You can sign in with your email instead."), and color-scheme: light on Google's frame
on dark pages only; with the "needs-visible" stub test, shown to fail with invisible put back, and the manual's tips.
One PR, without asking me: it ends MERGED, not open. Merge it when CI and CodeQL are green, let CD deploy it to
production and staging, run the live smoke on https://tattooos.co and https://app.tattooos.co, then check the button in
my own Chrome through the Claude in Chrome extension on app.tattooos.co/login, tattooos.co/login and
tattooos.co/register, in a new tab of your own, read-only: never click Google's button, never sign in, close the tab
after. If the live smoke fails, revert the merge, confirm the revert is live, and stop. If only my Chrome still shows
the red line, don't revert: report it and stop. Stop as well if the change stays red after three fix rounds, a new
code-scanning alert appears, or it turns out to need a new package, a backend change or a Google Cloud change.
Everything else in the prompt's do-not-touch list and constraints still applies. Write the handoff at the end, whatever
happens.
```
