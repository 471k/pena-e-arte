# Overnight prompt: OAUTH-ERROR-HIDDEN, Google and Apple sign-in show the server's real reason, and "no account" leads to sign-up (21 Dec 2026)

| | |
|---|---|
| Date | 2026-12-21, written by Claude Desktop |
| Requester | Phi, 02:58 and 03:35: Code to diagnose, Desktop to write the prompt; **high, before SIGNUP-CLEANUP** |
| Origin | `claude-shared\handoffs\code-to-desktop-session-full-2026-12-21.md` §3 (Code, 03:05): Phi's own Incognito sign-in at 02:50 answered 422 and the page said "Sign-in failed. Please try again." |
| Risk class | **Sign-in (auth), with a small backend change.** Phi's paste of this prompt is his go to merge it, backend change included |
| Mode | **Fully autonomous, no user present.** One PR, **merged** when green, deployed, checked live (§7). |
| Base | `origin/main` when the run starts, no earlier than `e4bcea9d` |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. **No sign-in, and no call to a sign-in endpoint**, on a hosted site. |

## 0. Before you start

```bash
git fetch origin
git log -1 --format=%H origin/main   # e4bcea9d or later. If later: read git log e4bcea9d..origin/main; anything touching a file in §6:
                                     # re-read it on origin/main and follow the live code; say so in the PR.
```

- **Order:** this runs **before** SIGNUP-CLEANUP, OLD-BUILD-FILES and OWNER-DASHBOARD.
- **Worktree:** a **fresh worktree from `origin/main`**.
- Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.
- **Dependabot PRs:** leave them alone.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | `fix/oauth-error-shown-2026-12-21` | When Google or Apple sign-in reaches the server and is refused, the page shows the server's reason, not "Sign-in failed. Please try again." When the reason is "no account for this email", it offers **Sign up** and **Start your free trial**. The server marks that case with a code (`OAUTH_NO_ACCOUNT`), so the page never matches English text. | Everyone who uses Google sign-in on `/login`, now that the button appears (#721) |
| 2 | — | Close: handoff, session file, log | — |

About 2 to 3 hours.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| O1 | **The cause:** `OAuthButtons.tsx` shows `err.message` only when `err instanceof Error`; `LoginPage.handleOAuthToken` uses `oauthLogin(...).unwrap()`, which rejects with RTK Query's `{ status, data }` object, so every server answer (422, 429, 500) becomes "Sign-in failed. Please try again." | Code's diagnosis, verified by Desktop in the code |
| O2 | **The code option, not text matching (Desktop's choice):** a new `OAuthAccountNotFoundException : BusinessRuleViolationException`, mapped in `ExceptionMiddleware` to **422** with code **`OAUTH_NO_ACCOUNT`**, placed **before** its base type (as `PaidPlansUnavailableException` and `BillingDetailsRequiredException` are). Status and message stay as today; only the code is added. | Code §3.2 (preferred) |
| O3 | **Telling the person "no account" is safe:** they've just proven to Google (or Apple) that they own the email, the server sends this text today, and the page only stops hiding it. This adds no account enumeration. A **locked-out** account gets the same answer as today ("No account found…", the same code). Telling the two apart would reveal a lockout. Unchanged by design. | Code §3.2; Desktop |
| O4 | **The words** (Marketing may polish later): **422 with a message:** the server's `message`, else `detail`. **`OAUTH_NO_ACCOUNT`:** the server's message, then two links, **"Sign up"** (the client sign-up, same `href` as `/login`'s footer link, `studioId` kept) and **"Start your free trial"** (`/register`). **429:** "Too many sign-in attempts. Please try again in a few minutes." (the email form's words). **500 or no message:** "Something went wrong on our side. Please try again, or sign in with your email." **Network failure** (`FETCH_ERROR`, `TIMEOUT_ERROR`): "Unable to reach the server. Please try again." (the email form's words). **An `Error`:** its message, as now. **Anything else:** "Sign-in failed. Please try again." | Desktop |
| O5 | **A bad Google token keeps answering 500** (`InvalidOperationException` from the validator). Not changed in this run. | Code §3.3 |
| O6 | **Apple's cancel and dismiss handling stays** (no error shown when the person closes Apple's window). | Code §3.2 |

## 3. Decisions to flag, not make

- **The 500 for a bad or expired Google token** could become a clearer 4xx with its own words. That's a change to the token path. Flag it in the handoff with a short design; don't build it.
- **The server's message is English only** ("No account found with this email. Please register first."), while Google's button may be in Albanian ("Vazhdo me Google"). The app is English-only. Flag for later; don't translate.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds (brand, themes, booking, payments, POK, billing, migrations, legal texts, `docs/user-manual.html`, provider dashboards, Vault).
- **This run's exceptions:**
  - `frontend/src/shared/components/OAuthButtons.tsx`;
  - a small typed helper for RTK Query errors (for example `shared/utils/apiError.ts`), reused by `OAuthButtons`;
  - `LoginPage.tsx` **only** to pass the sign-up links' `href`s to `OAuthButtons`, if the component needs them;
  - `Pena_e_Arte.Domain/Exceptions/OAuthAccountNotFoundException.cs` (new);
  - `Pena_e_Arte.Application/Auth/Commands/OAuthLoginCommand.cs` (the `throw` only);
  - `Pena_e_Arte.API/Middleware/ExceptionMiddleware.cs` (one mapping line);
  - their tests; the manual's `#guest-login`; `frontend.md`, `backend.md`, `architecture.md`.
- **Not:** `GoogleSignInButton.tsx` (just fixed in #721), the token validator (`IOAuthTokenValidator` and its implementation), `IdentityService.LoginWithVerifiedEmailAsync`'s rule or text, Google Cloud, `useStudioSignUp.ts` (see §8 1.4), the email/password form's handling.
- No migration, no new package. No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Types:** TypeScript strict, no `any`: a type guard of our own for `FetchBaseQueryError` (RTK ships the type, not a guard; `features/app-version/reloadRequired.ts` already imports the type). Explicit C# types.
- **Backend:** no logic in the endpoint; the exception carries no PII (the message is the same fixed text as today; never put the email in it).
- **Logging:** no `console.log`; never log PII (the email from the token stays out of every log line).
- **Tests** ship with the change; mutation-check each new test, and say how in the PR.
- **WCAG 2.2 AA:** the message stays `role="alert"`; the two links are real `<a>`/`<Link>` elements with visible focus, text contrast 4.5:1 in every theme where the buttons appear (default, After Hours, `public-ink`), and targets at least 24px.

## 6. Read first (live source at `e4bcea9d`, verified by Desktop)

**`frontend/src/shared/components/OAuthButtons.tsx`:**
```tsx
async function handleGoogleCredential(idToken: string) {
  setError(null);
  setLoadingProvider("google");
  try {
    await onToken({ provider: "google", idToken });
  } catch (err) {
    const msg = err instanceof Error ? err.message : "Sign-in failed. Please try again.";
    setError(msg);
  } finally {
    setLoadingProvider(null);
  }
}
```
- `handleApple` is the same, plus: `if (!msg.toLowerCase().includes("dismiss") && !msg.toLowerCase().includes("cancel")) setError(msg);`.
- The error renders as `<p className="text-xs text-destructive-text text-center" role="alert">{error}</p>` under the buttons.

**`frontend/src/features/auth/components/LoginPage.tsx`:**
- `handleOAuthToken` (~120): `const { accessToken, refreshToken } = await oauthLogin({ provider, idToken }).unwrap();`, then `decodeToken` and `setCredentials`.
- The email form's error (~133):
  ```tsx
  const serverError = error
    ? "data" in error
      ? error.status === 429
        ? "Too many sign-in attempts. Please try again in a few minutes."
        : (error.data as { message?: string; detail?: string })?.message ??
          (error.data as { message?: string; detail?: string })?.detail ??
          "Invalid email or password."
      : "Unable to reach the server. Please try again."
    : null;
  ```
- The footer links: "Sign up" to `` `/client-register${studioId ? `?studioId=${studioId}` : ""}` `` (~92, ~265) and "Start your free trial" to `/register` (~271–274).
- `<OAuthButtons onToken={handleOAuthToken} disabled={isLoading} />` (~256).

**The other user of `OAuthButtons`:** `features/studios/components/register/StudioAccountStep.tsx:71`, `onToken={signUp.chooseOAuth}`. `useStudioSignUp.ts:147` `chooseOAuth` only reads the token's email inside its own `try/catch` and stores the choice; Desktop found no `await` that can reject. The sign-up's final submit has its own error list.

**`Pena_e_Arte.Application/Auth/Commands/OAuthLoginCommand.cs`:**
```csharp
(bool success, string? accessToken, string? refreshToken, string? error) =
    await identity.LoginWithVerifiedEmailAsync(info.Email);

if (!success)
    throw new BusinessRuleViolationException(
        error ?? "No account found. Please register first.");
```
- `IdentityService.cs:513,517` returns `"No account found with this email. Please register first."` for both "no user" and "locked out".
- An unsupported provider throws `BusinessRuleViolationException($"Unsupported OAuth provider: …")`: keep that one as it is (it's not "no account").

**`Pena_e_Arte.API/Middleware/ExceptionMiddleware.cs`:**
- `(int statusCode, string message, string? code) = ex switch { … }`, with coded 422s placed before the base type, for example:
  ```csharp
  PaidPlansUnavailableException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "PAID_PLANS_UNAVAILABLE"),
  BillingDetailsRequiredException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "BILLING_DETAILS_REQUIRED"),
  BusinessRuleViolationException => (StatusCodes.Status422UnprocessableEntity, ex.Message, null),
  ```
- The body is `new { status = statusCode, message, code }` when a code is set, else `new { status = statusCode, message }`.

**Tests that exist:** `frontend/src/features/auth/__tests__/LoginPage.test.tsx`, `tests/Pena_e_Arte.UnitTests/Auth/OAuthLoginCommandTests.cs`. `git grep -n "OAuthButtons" frontend/src --include=*.test.tsx` for the component's own.

## 7. How the step ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, **full** `pnpm test --coverage`, **full** `pnpm test:e2e`) and CodeQL green. The `narrow-screens.spec.ts:112` flake (about 1 in 10) is known and not this PR's: a retry is fine. Fix a real red check, up to three rounds; still red, or a new code-scanning alert: stop (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CD: production first, then staging; `gh run watch` both. A guard or checkout failure reaching GitHub before any deploy step: re-run the failed jobs. A failure in or after a deploy step: stop (7.6) without reverting by hand.
5. **Live check (public, read-only, no sign-in)**, within 15 minutes of CD finishing:
   - `/version.json` on the three hosts shows the merge commit; `/health` "Healthy";
   - the live smoke on both hosts, every project, all pass.
   - **Don't call `/auth/oauth/login` on a hosted site,** not even with a fake token. A fake token answers 500, so it would prove nothing.
6. **Fail = revert and stop.** `revert/oauth-error-shown`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD; confirm `/version.json`; stop and write the handoff with the evidence at the top. If the revert can't go green or deploy, say so at the top and in `log.md`; try nothing else on production.
7. **Pass:** one `log.md` line for the merge.

## 8. Step 1

**1.1 Backend (O2).**
- `OAuthAccountNotFoundException : BusinessRuleViolationException`, a fixed message (the text `LoginWithVerifiedEmailAsync` returns), no email in it.
- `OAuthLoginHandler`: `if (!success) throw new OAuthAccountNotFoundException(error ?? "No account found. Please register first.");`. The unsupported-provider throw stays a plain `BusinessRuleViolationException`.
- `ExceptionMiddleware`: `OAuthAccountNotFoundException => (StatusCodes.Status422UnprocessableEntity, ex.Message, "OAUTH_NO_ACCOUNT"),` **before** `BusinessRuleViolationException`.
- Tests (`OAuthLoginCommandTests`, and the middleware's tests if they exist):
  - no user → `OAuthAccountNotFoundException`;
  - locked out → the same;
  - a valid user → tokens, as today;
  - the middleware answers 422 with `{ status: 422, message, code: "OAUTH_NO_ACCOUNT" }`.
  - Mutation check: map it after the base type; the code test must fail.

**1.2 The error reader.** A small module (for example `shared/utils/apiError.ts`):
- `isFetchBaseQueryError(e: unknown): e is FetchBaseQueryError` and `apiErrorBody(e)` → `{ status, message?, detail?, code? } | null`, typed, no `any`.
- Unit tests for each shape:
  - `{ status: 422, data: { status, message, code } }`;
  - `{ status: 429, data: … }`;
  - `{ status: "FETCH_ERROR", error }`;
  - `{ status: "PARSING_ERROR", … }`;
  - an `Error`;
  - `null`;
  - a string.

**1.3 `OAuthButtons.tsx` (O4, O6).**
- One function, used by both handlers, maps the rejection to `{ text, noAccount }` per O4.
- When `noAccount`, render the message and, under it, the two links: **"Sign up"** and **"Start your free trial"**.
  - The component gets their `href`s from a prop (for example `signUpLinks?: { client: string; studio: string }`) that `LoginPage` passes with its existing values, so `studioId` survives.
  - Without the prop (the sign-up page), show the message only.
- Keep `role="alert"` on the message. The links sit inside the same alert container or right after it; either way they must be reachable by Tab right after the buttons.
- **Apple:** the dismiss/cancel check runs on the **mapped text of an `Error` only**, as now. A server error from Apple's path is shown like Google's.
- The loading overlay and `disabled` behaviour stay.

**1.4 The sign-up page's Google path.** Confirm in the PR, from the code, that `chooseOAuth` (`useStudioSignUp.ts:147`) can't reject. If it can (anything `await`ed outside its `try`), it gets the same mapping through `OAuthButtons` without changes to `useStudioSignUp.ts`. If it can't, write "no change needed, because …".

**1.5 Tests (frontend).**
- **`OAuthButtons`** (its test file, or a new one beside it), with `onToken` rejecting:
  - `{ status: 422, data: { status: 422, message: "X" } }` shows "X";
  - **`{ status: 422, data: { status: 422, message: "No account found with this email. Please register first.", code: "OAUTH_NO_ACCOUNT" } }`** shows the message and both links with the passed `href`s;
  - 429 shows the rate-limit words;
  - `{ status: 500, data: { status: 500, message: "An unexpected error occurred." } }` shows O4's 500 words;
  - `{ status: "FETCH_ERROR" }` shows the network words;
  - `new Error("Y")` shows "Y";
  - `42` shows the generic line;
  - an Apple `Error("popup_closed_by_user … cancel")` shows nothing.
- **`LoginPage.test.tsx`:** MSW answers `POST /api/v1/auth/oauth/login` with 422 and the real body shape (`{ status: 422, message, code: "OAUTH_NO_ACCOUNT" }`); trigger the Google path through the existing stub (the `"needs-visible"` mode from #721 or the test's own); the page shows the message and both links, with the client link keeping `?studioId=` when the page has one.
- **Mutation check:** put back `err instanceof Error ? err.message : generic`; the 422 tests must go red. Remove the code mapping in the frontend; the links test must go red.
- Full vitest, full e2e, the backend suite.

**1.6 Help sync (definition of done).**
- **The manual** (`frontend/public/user-manual/index.html`, `#guest-login`), one tip after the steps, next to #721's tip: "If you sign in with Google and see 'No account found with this email', that Google account isn't a TattooOS account yet. Use **Sign up** or **Start your free trial** under the message, or sign in with the email you used before."
- **`helpContent.ts`:** no change, because Help serves signed-in roles and has no article on signing in. Say so in the PR.
- **Tours:** none covers `/login`. Say so.
- **Marketing:** the O4 words and the two links in the handoff's "For Marketing".

**1.7 Docs.**
- `frontend.md`, next to the Google button notes: "A rejected RTK Query call isn't an `Error`: read it with `apiErrorBody` (`shared/utils/apiError.ts`); never `err instanceof Error ? … : generic` for an API call."
- `backend.md`: the `OAUTH_NO_ACCOUNT` code beside the other codes, if they're listed there.
- `architecture.md` Decisions Log: "2026-12-21 · OAuth sign-in shows the server's reason; 'no account' (also for a locked account, by design) carries `OAUTH_NO_ACCOUNT` and offers sign-up (Phi)."

**1.8 Live check:** §7.5 only. **Phi checks it himself** (put it on his queue in the session file): in an Incognito window, open `https://tattooos.co/login`, press "Continue with Google" with a Google account that has no TattooOS account, and see "No account found with this email…" with **Sign up** and **Start your free trial** under it.

**1.9 PR title:** `fix(auth-ui): Google/Apple sign-in shows the server's reason; "no account" (OAUTH_NO_ACCOUNT) offers sign-up`.

## 9. Close

- **The handoff,** `claude-shared\handoffs\code-to-desktop-oauth-error-hidden-2026-12-21.md`: any stop or revert at the top; the PR, merge sha, CI/CD runs; the mutation checks; the live smoke; the `chooseOAuth` finding (1.4); §3's two flags; the words for Marketing.
- **A session file for Desktop** with the board change (OAUTH-ERROR-HIDDEN), Phi's queue (the Incognito check), and README facts.
- **`log.md`:** one line for the merge, one for a revert if any, one for the close.

## 10. Industry-standard note (CLAUDE.md rule 6)

- **A failed social sign-in should say why and offer the way forward** (sign up, or use another method). A generic "try again" for a permanent condition ("this account doesn't exist") is a dead end. This is a general usability norm for sign-in flows, not measured against the benchmark set.
- **Machine-readable error codes** for the UI to branch on, instead of matching English text, follow the codebase's own pattern (`RESET_TOKEN_INVALID`, `CARD_REFUND_WINDOW_CLOSED`, …).
- **Platform admin:** no admin change.

## 11. Final self-check, then the deliverables

- [ ] The PR merged: CI + CodeQL green, no `--admin`, CD green on both environments, live smoke passed.
- [ ] No sign-in and no sign-in endpoint call on a hosted site.
- [ ] `git diff <base>..main --stat`: only the files §4 allows, their tests, the manual, the docs, and `docs/claude/` (this prompt).
- [ ] No migration, package, `any` or `console.log`; no email in any message or log line.
- [ ] The email/password form's behaviour unchanged (its tests unchanged and green).
- [ ] Every new test mutation-checked.

**Deliverables:** the PR, merged; this prompt committed as `docs/claude/overnight-prompt-oauth-error-hidden-2026-12-21.md`; the handoff and session file; the `log.md` lines.

---

## Paste this into Claude Code (Phi)

```
Run OAUTH-ERROR-HIDDEN first, before SIGNUP-CLEANUP, OLD-BUILD-FILES and OWNER-DASHBOARD: read and follow
claude-shared\handoffs\desktop-prompt-oauth-error-hidden-2026-12-21.md from §0 to the end. Base: origin/main now
(e4bcea9d or later). Work in a fresh worktree from origin/main.

My go, for this run only, and it is my go to merge this sign-in change, the small backend change included: Google and
Apple sign-in show the server's reason instead of "Sign-in failed. Please try again."; the server marks "no account"
with the code OAUTH_NO_ACCOUNT (a new exception mapped to 422 before its base type, same status and message as today),
and the page then offers "Sign up" and "Start your free trial"; 429, 500 and network failures get their own words; the
manual gets a tip. One PR, without asking me: it ends MERGED, not open. Merge it when CI and CodeQL are green, let CD
deploy it to production and staging, and run the live smoke on https://tattooos.co and https://app.tattooos.co (public
pages, read-only, no sign-in, never call a sign-in endpoint). I'll check the "no account" message myself in Incognito
afterwards. If the live smoke fails, revert the merge, confirm the revert is live, and stop. Stop as well if the change
stays red after three fix rounds, a new code-scanning alert appears, or it turns out to need a migration, a new package,
a change to the token validator or Google Cloud. Everything else in the prompt's do-not-touch list and constraints still
applies. Write the handoff at the end, whatever happens.
```
