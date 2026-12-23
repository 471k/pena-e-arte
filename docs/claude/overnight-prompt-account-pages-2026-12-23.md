# ACCOUNT-PAGES: sign-in, sign-up and password pages in Home's look, and Google sign-up for clients

- **Date:** 2026-12-23, 03:45 Europe/Paris
- **Requester:** Phi ("yeah go ahead", 03:09), after the audit of `/login` (02:48) and the draft
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Checked against:** `origin/main` `1e82b74a`. Step 1 was built and measured in a private copy of that commit (§8) and comes as a patch. Step 2 was read, not built.
- **Draft:** canvas "Sign-in pages, fixed: audit draft" (https://claude.ai/artifact/ASumA3XTYtgNZWcHr4cNde). Where the canvas and this file differ, this file wins; §4.6 lists the differences.
- **Copy in the repository:** §3 is shortened here.
- **Files for this run:** `claude-shared\handoffs\account-pages-assets-2026-12-23\` (`prototype.patch` and ten pictures of it; the grey bar in them stands for Google's button)
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it.

## 0. Before you start

1. No other run is open. `/version.json` on tattooos.co, app.tattooos.co and staging.tattooos.co names the same commit as `origin/main`; production and staging are healthy.
2. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

```bash
git fetch origin
git worktree add ../wt-account-pages-1 origin/main -b feat/account-pages-<date>
```

Two steps, two PRs. Step 2 starts in a fresh worktree (`feat/client-google-sign-up-<date>`) once Step 1 is live. First commit of Step 1: this prompt, copied to `docs/claude/overnight-prompt-account-pages-2026-12-23.md`. Never commit to `main` directly.

## 1. What's wrong today

| # | Fault | Cause |
|---|---|---|
| C1 | A new client who presses "Continue with Google" is told "No account found with this email. Please register first." The sign-up page then has no Google button, so there is no way on. | `ClientRegisterPage` has no `OAuthButtons`; `POST /auth/oauth/register` exists, but no page calls it, and it demands a studio |
| C2 | "Sign up" makes a client account, under a line that speaks to studio owners ("Run your studio. Book clients. Manage your team."). The owners' link is smaller. | `LoginPage` |
| C3 | A wrong password says "Invalid credentials.", offers no way on, marks no field, and drops the keyboard's place if the button was clicked. | The API's message is shown first; the button is `disabled` while it waits |
| C4 | The form moves: 20px when Google's button arrives, and 31px up and 31px down when a message appears (measured). | The card is centred in the window; the Google container is 0px high until it is filled |
| C5 | One journey, three looks: Home and `/register` are ink, sign-in and client sign-up are the old public look, the password and email-link pages have no theme and no header. | `router.tsx` 178 to 184 |
| Q1 | Google's button follows the browser's language ("Vazhdo me Google" on an English page). | No `locale` in `renderButton`, no `hl` on the script |
| Q2 | The empty password box shows eight dots and looks filled in. | `placeholder="••••••••"` |
| Q3 | "or continue with" stands on a darker rectangle; the eye icon is 2px too low in every password box of the app. | `bg-card` on `zinc-900/80`; a 44px button pinned to the top of a 40px field |
| Q4 | "Remember me" doesn't say what it does; the email typed is lost on "Forgot password?"; the footer links reload the site. | `LoginPage` |
| Q5 | No `<main>`, no skip link; footer links and "Start your free trial" are 16px high. | `LoginPage` |
| Q6 | With a `?redirect=` that names another site (`/\host`, `//host`), React Router refuses to go there by throwing, so the page does nothing after a correct password. `/client-register` doesn't check `redirect` at all. Nobody is sent to another site; they are stuck. | The check in `LoginPage` misses `/\` and `/<tab>/` |
| Q7 | Under a password with all three kinds of character and fewer than ten characters, the strength line still says "add uppercase, lowercase, and a number". | `PasswordStrengthMeter`, "fair" |

## 2. Decisions already made (don't re-open)

| # | Decision |
|---|---|
| A1 | Seven pages: `/login`, `/client-register`, `/forgot-password`, `/reset-password`, `/verify-email`, `/confirm-change-email` get the new shell; `/register` keeps its layout and words and gets only the header, the footer and the message box. |
| A2 | All seven are `data-theme="public-ink"`, dark on every device, like Home. |
| A3 | Two ways on, of equal size: "Create a client account" and "Register your studio". |
| A4 | The words for a refused sign-in are the same for an unknown email, a wrong password and a closed account. They never say which emails exist. |
| A5 | "Keep me signed in" stays on by default. What it does doesn't change. |
| A6 | The new password page shows the email as text. The pencil that let people change it goes: a reset link only ever works for the address it was sent to. |
| A7 | The three moths are Home's (`public/images/home/how/`): stencil for a new account, lines for a password, the finished piece for sign-in. Hidden below 1000px, and not fetched there. |
| A8 | New words are marked `TODO(marketing)` and ship. The handoff lists them. |
| A9 | Google sign-up for clients is allowed by Phi's paste, within §5. Studio owners keep signing up at `/register` only. |

## 3. Flag, don't build

Any other change to how people sign in is outside this run.

Also not here: a sign-in link by email, passkeys, other languages, Apple's button (no client id is set), the page's text in the first HTML.

## 4. Step 1: the account pages (one PR, frontend and docs only)

### 4.1 Start from the patch

```bash
git apply --3way <path to>/prototype.patch
```

It holds the whole of Step 1's code except the tests, the docs and §4.4. It type-checks and lints clean. Read it before you build on it: you own the result.

| New file | What it is |
|---|---|
| `features/auth/components/account/AccountPageLayout.tsx` | The shell: skip link, header, one `<main>`, the h1, the form (400px, Google's own maximum), the moth, the footer. The top of the form never moves. When one step replaces another, the new h1 takes the focus. |
| `…/AccountField.tsx`, `AccountChoices.tsx`, `accountCopy.ts`, `accountError.tsx` | A 48px field with 16px text; the two ways on and "Back to sign in"; every new word; what to say for each kind of failure |
| `shared/components/ui/status-message.tsx` | The one message box: error, wait, info, success. Icon and border carry the kind, the text stays in the page's colour. |
| `shared/utils/safeRedirect.ts` | `?redirect=` as a path of this site, or "" |

Changed: `GuestAuthHeader` (Discover and "For studios" → `/features`, 44px, on the page's own line; `/register` now uses it too, and its private copy is gone), `SiteFooter` (`variant="account"`: the five policy links at 16px and 44px), `OAuthButtons` ("or" without a box; "Signing in…" in place of the button; `signUpLinks` is gone, `isNoAccount` moved to `apiError.ts`), `GoogleSignInButton` (`locale: "en"`, 40px kept free from the start), `identityScripts.ts` (`?hl=en`), `PasswordInput` (the eye is centred on any height).

### 4.2 Constraints and "do not touch"

- No C#, endpoint, migration, `k8s/**`, nginx, Dockerfile or workflow. No new npm package. TypeScript strict, no `any`. No `useEffect` for fetching: the patch's effects move focus or navigate. No `console.log`. Tokens only, no raw colours.
- **Don't touch:** `GoogleSignInButton`'s waiting, `inert` and `opacity-0` logic (it was measured in a real Chrome); `authSlice` and where sessions are stored; `/register`'s forms, words and draft saving; `ChangePasswordPage` and the other signed-in account pages (the centred eye icon is the only change they see); `index.css` colour values.
- The email someone typed travels in router state, **never in an address or a log line**. `/reset-password` keeps reading `email` and `token` from the link in the email.

### 4.3 The words

Everything new is in `accountCopy.ts` and in the pages. Titles for `?redirect=`:

| Path starts with | Title |
|---|---|
| `/my-appointments/` | Sign in to see your appointment |
| `/my-appointments` | Sign in to see your bookings |
| `/appointments/` | Sign in to see this appointment |
| `/booking-drafts/` | Sign in to go on with your booking |
| `/book` | Sign in to book |
| `/messages` | Sign in to see your messages |
| `/s/`, `/artist/` | Sign in to leave a review |
| anything else | Sign in |

Check each prefix once against `router.tsx` and `ReviewSection.tsx`. If a path has another purpose, use "Sign in" for it and say so.

`/login` also says "Your email is confirmed. You can sign in." for `?verified=true` and "Your email is changed. Sign in with the new one." for `?email-changed=true`: the API's own redirects end there, and until now the page ignored them.

### 4.4 Not in the patch

- `PasswordStrengthMeter`, "fair": keep the hint for what is missing, and when all three kinds are there say " — a few more characters make it stronger". Unit test for both.
- Comments that list the ink pages: `PublicThemeScope.tsx`, `index.css` (the `public-ink` block) and `frontend.md` lines 213, 385, 523 to 525, 618 to 621 and 674.
- `AuthShellFooter.tsx` has no user left: delete it, and fix the comment in `SiteFooter.tsx` that names it. Look for anything else the change leaves unused.

### 4.5 Tests

**Will fail and need updating**, found by running the patch against `src/features/auth`, `src/shared/components`, `src/shared/auth`, `src/app` and three more files (80 of 935): `LoginPage` 24, `ResetPasswordPage` 15, `ForgotPasswordPage` 8, `VerifyEmailPage` 8, `ClientRegisterPage` 7, `OAuthButtons` 7, `ConfirmChangeEmailPage` 5, `PublicThemeScope` 2 (both routes are ink now), `identityScripts` 2 (the address has `?hl=en`), `GoogleSignInButton` 2 (the failure is a `status`, with new words). Desktop looked into nine of them; each asked for an old word, class or place. **Go through the rest one by one: change a test only when the thing it protects still holds.** Three to keep in substance: the refresh of an open session after confirming an email, one h1 on every page and state, and "the token is never a visible field".

**Playwright files that name these pages:** `accessibility.spec.ts` (`accentScoped`, the pages inside `PublicThemeScope`, the h1 list, `colourScheme()` and "public, default scope", which use `/login` as a page that follows the device: move those two to `/contact`), `brand-master.spec.ts` (`/login` shows the small mark below 390px now), `google-signin-tab-stop.spec.ts` (`/login` is dark on a light device too), `reflow-200-text.spec.ts`, `border-colors.spec.ts`, `identity-scripts.spec.ts`. `loginAs` in `helpers.ts` should need no change.

**New vitest:** `safeRedirect` (`//h`, `/\h`, `/<tab>/h`, `https://h`, empty, a path with query and hash); `signInTitle` per row; `accountError` for 422, 429, 500, offline; the message box's role per kind; sign-in: both fields invalid and described by the message after a refusal, neither after a 429; focus on the message; no `disabled` on a busy button and one request for a double submit; the email reaches `/forgot-password` in state and isn't in the address; `password_changed`, `verified`, `email-changed`; Caps Lock on and off; "already taken" offers sign-in; "Send it again" sends once and says so; an old link leads to a new one with the email filled in.

**New Playwright** (`e2e/account-pages.spec.ts`), device light and dark, the seven pages at 1440, 1366 × 650, 1000, 768, 390 and 320px: no sideways scroll; logo and h1 on the same left edge (not `/register`); header one row, 65px; every link and button at least 44px high except links inside a sentence and Google's own 40px; "Sign in" inside a 1366 × 650 window; the fields don't move when Google's button arrives or a message appears; the moth isn't requested below 1000px; axe finds nothing on any page or state of §8; 200% text at 320 and 360px.

Home's download limit in `pages-on-demand.spec.ts` stays as it is.

### 4.6 Where this differs from the canvas

- The footer is `SiteFooter`'s, a little taller than drawn, so `/login` is 907px high on a computer, not 900.
- "Client account" in the no-account state says "Book and manage your appointments" in Step 1; "Uses the same Google email" comes with Step 2, when it is true.
- Client sign-up has no Google button, and its terms line doesn't name Google, until Step 2.
- `/verify-email` and `/confirm-change-email` have one button, "Sign in", in both outcomes.

### 4.7 Help, manual, tours, docs

- `helpContent.ts`: `faq-stay-signed-in` ("Remember me" → "Keep me signed in", and to turn it off on a shared device); `faq-forgot-password` (the email is carried over; "Send it again"; "Send a new link" instead of "Request a new reset link"); `client-verify-email` (last step: "Sign in, then ask for a new one"). Add a FAQ "Why does it say 'Email or password is wrong'?" for all roles: check both, reset the password, use the Google button if you signed up with Google.
- Manual, `frontend/public/user-manual/index.html`: `#guest-login`, `#guest-register-client`, `#guest-forgot-password`: words, steps, wireframes and the two Google tips. The line about the token "shown read-only with a pencil icon" was already wrong; it goes. The warning about a "temporary lock" says "wait a minute".
- Tours: no selector is on these pages; no change. Say so in the PR.
- `architecture.md`: Feature Module Map, a Decisions Log row (A1 to A8), and a note at the rows of 2026-12-08 (A11Y2), 2026-12-20 (`/register`) and 2026-12-21 (OAuth reasons) that this follows them.

**Live check (read-only, signed out):** `/version.json` on the three hosts; the seven pages at 1440 and 390px on production; Google's button in English within 3 seconds in a browser set to Albanian; every link answers 200; `/`, `/discover`, `/features` as before. Don't sign in, don't send a reset email. If Google's button doesn't appear on `/login`, revert at once.

## 5. Step 2: Google sign-up for clients (one PR, server and frontend)

### 5.1 Today

`RegisterOAuthUserHandler` creates the account and its `Client` record, but `RegisterOAuthUserRequest.StudioId` is a required `Guid`, the validator refuses an empty one, and `CreateOAuthUserAsync(string email, string role, Guid studioId, string? firstName)` always writes the tenant claim. Client sign-up has no studio (`RegisterUserCommand` takes `Guid? StudioId` and skips the `Client` record without one). An expired Google token ends as a 500 here; `RegisterStudioOwnerHandler` already turns the same case into a sentence.

### 5.2 Server

- `RegisterOAuthUserRequest(string Provider, string IdToken, string Role, Guid? StudioId = null)`. Its summary speaks of studio owners: correct it.
- `RegisterOAuthUserValidator`: `StudioId` may be null, never `Guid.Empty`. The role rule stays exactly as it is.
- `CreateOAuthUserAsync(…, Guid? studioId, …)`: tenant claim and `ActiveTenantId` only with a studio, as `CreateUserAsync` does.
- `OAuthUserInfo` gets `bool EmailVerified`, a required parameter, read from the token's `email_verified` claim (Google sends a boolean, Apple sometimes a string; missing means false). **`RegisterOAuthUserHandler` refuses to create an account when it is false:** "Google hasn't confirmed this email address. Create your account with a password instead." Only this handler uses it in this run.
- The handler creates or links a `Client` only when `StudioId` is given: the same condition as `RegisterUserHandler`. The `IgnoreQueryFilters()` there is an approved use; its predicate doesn't change.
- An invalid or expired token → `BusinessRuleViolationException`, "Your Google sign-in has expired or isn't valid. Use the Google button again.", as in `RegisterStudioOwnerHandler`. Only the validator's `InvalidOperationException` is caught.
- One log line with ids only: `Client registered {@UserId} oauth={@OAuth} studio={@StudioId}`.
- The endpoint, its `AllowAnonymous` row, its limit and its 204 stay. No migration.

### 5.3 Frontend

- `authApi`: `registerOAuthUser` → `POST auth/oauth/register` with `{ provider, idToken, role: "client", studioId? }`.
- One hook, `useClientOAuth`, for both pages: try `oauth/login`; on `OAUTH_NO_ACCOUNT` create the account, then `oauth/login` with the same token (it lasts an hour and isn't single use). On success `setCredentials` and go to `redirect`, else `/book` with a studio, `/discover` without. An account that isn't a client's goes to its own home.
- `/client-register`: "or" and Google's button under "Create account"; the terms line becomes "By creating an account, with a password or with Google, you agree to our Client Terms and Privacy Policy."
- `/login`, no account for this Google email: the first row becomes a button, "Client account", "Uses the same Google email", which creates it with the token just received; under the rows, "By creating a client account you agree to our Client Terms and Privacy Policy." The studio row stays a link to `/register`.
- **The Google token lives in component state only:** never in the address, the history entry, storage, Redux or a log.
- The flow makes three requests that count towards the limit of 10 a minute. A 429 half way says "Too many tries. Wait a minute, then try again."; pressing the button again signs in, because the account exists by then. Test that.

### 5.4 Tests

- **Unit:** `RegisterOAuthUserValidatorTests` (null passes, `Guid.Empty` fails, roles unchanged); `RegisterOAuthUserCommandTests` (no studio: no `Client` record, no tenant claim; a studio: links the record with that email or creates one; unconfirmed email: nothing written; bad token: the sentence, not a 500); `OAuthTokenValidatorTests` (`email_verified` true, "true", false, missing). The ten `new OAuthUserInfo(…)` in the tests get the new argument.
- **Integration**, over HTTP with MySQL and a substitute for Google's validator, after `RegisterStudioOwnerEndpointTests`: a client signs up with Google without a studio, signs in, and picks a studio through `switch-studio`; the same with a studio; the same email twice gives one account; role `owner` is still refused.
- **Frontend:** the hook's four paths (has an account, new, 429 half way, refused); the token is in no storage, address or history entry; `identity-scripts.spec.ts` moves `/client-register` to the pages that load Google's script.
- **Playwright** with the stub of Google's script: sign up from `/client-register` and from `/login`'s no-account state, at 1440 and 390px, axe on both.

### 5.5 Help, manual, docs

- `helpContent.ts`: a client FAQ "Can I sign up with Google?" (yes, on the sign-up page or from sign-in; no password needed; the same button signs you in later). Search for "sign up" and correct what no longer holds.
- Manual: `#guest-register-client` (step and wireframe) and the no-account tip in `#guest-login`. Tours: no change; say so.
- `backend.md` line 124, `architecture.md` lines 552 and 856 to 871 and the Decisions Log (A9 and the refusal of unconfirmed emails).
- For Legal, in the handoff: `/client-register` now contacts Google too.

**Live check (read-only):** `/version.json`; `/client-register` shows Google's button in English; `POST /auth/oauth/register` with `{}` on **staging** answers 400 or 422, not 500; no error in the logs for 15 minutes. **Don't create an account on any hosted site.**

## 6. Benchmark (checked 23 Dec)

Google picks the button's language itself unless the page sets one (developers.google.com/identity/gsi/web/guides/display-button). Fresha separates signing up as a business from a client's account; A3 does the same on one page.

## 7. Stop rules

- A live check fails → revert that merge, confirm the revert is live, write the handoff, end. If Step 1 is reverted, Step 2 doesn't start.
- A step stays red after three fix rounds, a new code-scanning alert appears, or a step needs something §3 or §4.2 forbids → end with the handoff.
- Never sign in, sign up or ask for a reset email on a hosted site.

## 8. What Desktop built and measured (Step 1, on `1e82b74a`, with pretend API answers)

- axe (WCAG 2.2 A and AA, and best practice) found nothing on the seven pages at 1440 and 390px on light and dark devices, and at 1366 × 650, 1000, 768 and 320px on one of the two. Nor in these states on a phone: wrong password, 429, offline, 500, signing in, empty form, no account, signing in with Google, Google blocked, Caps Lock, link sent, password changed, old link, email taken.
- No sideways scroll at any of these widths, nor at 320 and 360px with 200% text on the four form pages.
- Logo and h1 both at x = 79 (1440px) and x = 20 (390px). Header 65px, one row. "Sign in" ends at y = 493 on a computer.
- After a wrong password, a 429, no connection or a Google message the two fields stand exactly where they stood. Caps Lock and field errors push only what is below them.
- The moth is fetched at 1440px and not at 390px.
- **Not checked:** Google's real button (the workspace can't reach Google), Playwright's own specs, a real phone, a screen reader.

## 9. Final self-check

- [ ] Two PRs merged and live; CI and CodeQL green. Step 1 changed only `frontend/` and `docs/`; Step 2 has no migration.
- [ ] Every updated test still protects what it protected. The PR says why for each file.
- [ ] No email or Google token in an address, a history entry (the token), storage or a log line.
- [ ] A refused sign-in says the same for an unknown email, a wrong password and a closed account.
- [ ] §4.5's numbers measured in a real browser, light and dark. Home's limit not raised.
- [ ] Help, manual and tours done or judged, in each PR.
- [ ] Nothing from §3 was changed.

## 10. Deliverables

- PR titles: `feat(auth): sign-in, client sign-up and the password pages in the ink look` and `feat(auth): clients can sign up with Google`.
- `claude-shared\handoffs\code-to-desktop-account-pages-<date>.md`: final words for Marketing, before and after pictures at 1440 and 390px, what Legal needs to know. One `log.md` line per change in the shared folder.

**Phi's checks** (use a private window; your own Chrome is signed in): (1) sign in with your password, then once with Google; (2) type a wrong password and use "reset your password": the email is already there; (3) open an appointment link from an email while signed out; (4) on the iPhone, sign in and look at the header; (5) after Step 2, create a client account with a Google address that has none.
