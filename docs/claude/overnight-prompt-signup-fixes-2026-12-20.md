# Overnight prompt: SIGNUP-FIXES, the studio sign-up page (/register): NIPT optional, one request that can't leave an orphan studio, and the new page (20 Dec 2026)

| | |
|---|---|
| Date | 2026-12-20, written by Claude Desktop |
| Requester | Phi. Form "Studio sign-up fixes: 5 decisions, 20 Dec" (claude.ai artifact `1e28bd6f`), saved 13:14 Paris: **order "Swap, one submit"** · **NIPT "Optional now"** · **solo "Words only"** · **when "After pages"** · **words "Ship now"**. Copy: `claude-shared\landing-page\forms\decisions-2026-12-20-signup.html` |
| Requester, later | Phi, 13:32 Paris, in chat: **"fix this bug"** (the orphan studio, §2 S9) and run this prompt **in the same Code session as PAGES-ON-DEMAND, straight after it** (one paste, at the end of this file). |
| Origin | Desktop's UI/UX audit of `/register` (20 Dec) and its design draft, claude.ai artifact `e732a68e` "Studio sign-up, fixed: audit draft" (boards: Before, step 1, step 2, address not found, phone). Phi can open it; Code works from this prompt, which is complete without it. |
| Mode | **Fully autonomous, no user present.** Three PRs in order, each **merged** to `main` when green, deployed, and checked live before the next (§7). **The run ends with every step merged**, not with open PRs. |
| Base | **`main` after PAGES-ON-DEMAND**, which runs first **in the same session** (`desktop-prompt-pages-on-demand-2026-12-20.md`). Desktop read the code at `a2ef8a42`; §0 says what to do about the difference. |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site. **Never submit the sign-up form on a hosted site**: it creates a real studio, schedules its trial jobs and emails the platform admin. |

## 0. Before you start

```bash
git fetch origin
git log --oneline a2ef8a42..origin/main   # expect PAGES-ON-DEMAND's merges (and only runs Desktop knows of)
gh pr list --state open --search "pages-on-demand"   # expect none
```

- **This prompt starts once PAGES-ON-DEMAND has ended in this session** (its Step 4 handoff written). No PAGES-ON-DEMAND PR may still be open: two runs must not edit `router.tsx` at once.
- **If PAGES-ON-DEMAND ended with a revert that is live and green** (its §7.6 steps 1–3 done), carry on here: §8 3.1 works whichever shape the `/register` route has.
- **If PAGES-ON-DEMAND ended with a revert that could not go green or deploy, or production is unhealthy: do not start.** Write one line at the top of this run's handoff saying so, and stop.
- PAGES-ON-DEMAND writes its own handoff, session file and `log.md` lines; this prompt writes its own. Keep them separate.
- If anything else since `a2ef8a42` touched a file named in §6, re-read that file on `origin/main` and follow the live code where it differs from §6. Say so in the PR.
- **Worktree:** a **fresh worktree from `origin/main`** for each step; read code with `git show origin/main:<path>`. The main checkout is behind and its pull stops on untracked prompt copies.
- Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | `fix/register-nipt-optional-2026-12-20` | **NIPT optional at studio registration** (backend only): the API accepts a registration with no NIPT; a NIPT that is sent is checked exactly as today | Nobody yet: the page still sends one until Step 3 |
| 2 | `fix/register-studio-owner-one-request-2026-12-20` | **The orphan fix** (backend only): a new endpoint creates the owner's account **first**, then the studio, in one request; a refused email, NIPT or referral writes nothing, and if the studio can't be saved the new account is deleted | Nobody yet: the page switches to it in Step 3 |
| 3 | `feat/signup-redesign-2026-12-20` | **The new `/register`:** account first, studio second, one submit through Step 2's endpoint; the ink look; the real web address; "Albanian lek — ALL"; visible City; a keyboard way to place the pin; no map scroll trap; autofill; an error summary; answers kept on refresh; the legal footer; NIPT optional | Every new studio owner and independent artist |
| 4 | — | Close: handoff, session file, log | — |

About 5 to 7 hours, after PAGES-ON-DEMAND.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| S1 | **Account first, studio second, one submit at the end.** Step 1 "Your account" (email, password, confirm password, or Google/Apple), step 2 "Your studio". On submit the page sends **one request** to Step 2's endpoint (S9), then signs in with `login` or `oauthLogin` exactly as `onSubmit` does today. | Form "Swap, one submit" |
| S2 | **Answers survive a refresh.** The studio form's values are kept in `sessionStorage` for this tab, **never** the password, the confirmation or an OAuth token, and cleared after a successful sign-up. | Form "Swap, one submit" |
| S3 | **NIPT is optional at sign-up.** Empty is accepted; a NIPT that is typed is still checked (a letter, 8 digits, a letter) and still refused if another owner uses it. Nothing else about NIPT changes. | Form "Optional now" (Phi chose this without asking Legal) |
| S4 | **No new "before the first payment" gate is built.** Desktop checked that it already exists for what TattooOS bills: the Billing page's "Business details for invoices" card needs a NIPT **or** a personal number before "Continue to secure payment" works (`owner-billing` Help, manual §billing). Studio Settings already shows "Add your business tax ID (NIPT)…" with "Add now" when a studio has none (`StudioProfilePage.tsx` ~line 266). Deposits a studio takes through its own POK account have never needed a NIPT (independent artists take them without one). | Desktop, from the live source |
| S5 | **Independent artists: wording and look only.** Their one-step form keeps its fields and its endpoint (`registerSoloArtist`). It gets the ink look, autofill and the error summary. | Form "Words only" |
| S6 | **Ship the engineering wording now** (§8 3.10); Marketing polishes later. Two promises are fixed by facts Desktop checked: **"No card needed"** (sign-up asks for none) and **"We'll email you 2 days before it ends"** (`TrialExpiryWarningJob` emails `studio.OwnerEmail` 48 hours before the trial ends, while the studio is Trialing). **"About 2 minutes" is dropped:** nobody has timed it. | Form "Ship now" |
| S7 | **No first and last name on the studio path.** The draft shows them, but `registerUser` takes `email, password, role, studioId` only. Adding names means an API change: not in this run. | Desktop |
| S9 | **The orphan fix: one request, account first.** Today `onSubmit` makes two anonymous calls: `POST /api/v1/studios/register` (saves the studio, its subscription, hours and referral redemption, schedules three trial jobs, emails the platform admin), then `POST /api/v1/auth/register` or `/auth/oauth/register` (the owner's account). If the second call fails (an email that already has an account, a rate limit, a network drop), the studio stays with no owner, its trial runs, the admin was told, and a retry creates `ink-and-soul-2`. **The fix is a new endpoint, `POST /api/v1/auth/register/studio-owner`, whose handler follows the order `RegisterSoloArtistHandler` already uses:** every check first (OAuth token, referral code, NIPT, email already taken) with nothing written; then the account (Identity) with the studio's id made in memory; then the studio in one `SaveChanges`; **if that save fails, the new account is deleted** (`IIdentityService.DeleteUserAsync`); the trial jobs, the admin notification and the verification email only after the save. Details in §8 Step 2. | Phi 13:32 "fix this bug"; design by Desktop |
| S10 | **The old calls stay for now.** `POST /api/v1/studios/register` and the `owner` role on `/auth/register` and `/auth/oauth/register` are unchanged in this run: a tab still showing the old page uses them until it reloads, and `e2e/staging-admin/admin-flows.spec.ts` uses them. Removing them is flagged (§3). | Desktop |
| S8 | **No slug-availability check.** There is no anonymous endpoint for it, and a new `AllowAnonymous` endpoint needs its own row in `architecture.md`'s exceptions table. The helper line says what really happens (§8 3.5). | Desktop (CLAUDE.md rule 2) |

## 3. Decisions to flag, not make

- **Legal was not asked about NIPT.** If Step 1 finds **any** code path that treats a studio's NIPT as required (a listing rule, a POK step, an invoice, an export, an admin screen that breaks on null): stop Step 1, change nothing, and report it at the top of the handoff. Desktop found none: `RegisterSoloArtistCommand` already creates studios with `Nipt = null`, the column is nullable, the admin email prints "Not provided", `UpdateMyStudio` accepts a NIPT later.
- **Removing the old owner calls (S10)** once the new page has been live about a week: the anonymous `POST /api/v1/studios/register` still lets anyone create a studio with no account (the orphan bug by API, and a spam path). Don't remove anything in this run. In the handoff, list everything that still calls each old route (code, tests, scripts) and propose the removal PR.
- **Studios already orphaned.** Production data is out of bounds for this run. In the handoff, tell Phi how to spot one (platform admin, Studios: a studio whose owner email has no account) and propose, don't run, a read-only query for it.
- **Email already taken.** The new endpoint answers it **before** writing anything, with the same message Identity's duplicate-email error gives today, so the answer reveals nothing the current `/auth/register` doesn't already (same `auth` rate limit). Don't add a separate "is this email free?" call.
- **A shorter independent-artist path** (studio address later) was not chosen. Nothing to do.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds:
  - the brand package, the `[data-theme]` blocks, the role layouts' look, **`SiteFooter.tsx`** (render it, don't change it);
  - booking, payments, POK, billing, auth logic, migrations;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards.
- **This run's exceptions, each only in its own step:**
  - **Step 1:** `Pena_e_Arte.Contracts/Requests/RegisterStudioRequest.cs`, `Pena_e_Arte.Application/Studios/Validators/RegisterStudioValidator.cs`, `Pena_e_Arte.Application/Studios/Commands/RegisterStudioCommand.cs`, their tests, `architecture.md` and `backend.md`.
  - **Step 2:**
    - new `Pena_e_Arte.Contracts/Requests/RegisterStudioOwnerRequest.cs`;
    - new `Pena_e_Arte.Application/Auth/Commands/RegisterStudioOwnerCommand.cs` and its validator (beside `RegisterUserValidator` in `Auth/Validators/`);
    - `Pena_e_Arte.Application/Studios/Commands/RegisterStudioCommand.cs` and `Studios/Validators/RegisterStudioValidator.cs`, **only** to move the shared studio-building and the request rules into one place both handlers use (§8 2.2, 2.3), with no change to what `RegisterStudioHandler` does;
    - `Pena_e_Arte.API/Endpoints/AuthEndpoints.cs` (one new route);
    - their tests (unit, and integration if the project has a registration integration test), `AuthEndpointsRateLimitingTests`;
    - `architecture.md`, `backend.md`.
  - **Step 3:**
    - `frontend/src/features/auth/authApi.ts` (one new mutation);
    - `frontend/src/features/studios/components/RegisterStudioPage.tsx` (split it into small files beside it if that helps: the account step, the studio step, the draft store, the error summary);
    - `frontend/src/features/studios/studiosApi.ts` (the request type's `nipt` only);
    - `frontend/src/app/router.tsx` (the `/register` route only);
    - `frontend/src/shared/components/ui/currency-select.tsx` (the trigger text only);
    - `frontend/src/shared/components/ui/location-picker.tsx` (§8 3.7 only);
    - their tests; `frontend/e2e/accessibility.spec.ts`, `reflow-200-text.spec.ts`, `critical-path.spec.ts` and the live smoke (§8 3.12);
    - Help: `helpContent.ts`, `frontend/public/user-manual/index.html`; `architecture.md`, `frontend.md`.
- **Not** `IdentityService.cs`, `IIdentityService.cs`, `RegisterUserCommand.cs`, `RegisterOAuthUserCommand.cs`, `RegisterSoloArtistCommand.cs`, the JWT or session code. **Not** `GuestAuthHeader.tsx`, `useAddressGeocode.ts`, `ReferralSignupNotice.tsx`, `PasswordStrengthMeter`, `OAuthButtons`, the auth API, or any other page.
- No migration, no new package. No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching (RTK Query owns requests; browser side effects such as the `sessionStorage` draft and debounce timers are the approved exceptions).
- **Types:** TypeScript strict, no `any`. Explicit C# types, no `var` for non-obvious types.
- **Backend:** no business logic in endpoints (MediatR + FluentValidation); the registration endpoint's authorization is unchanged.
- **Logging:** Serilog structured logs only; no `console.log`. **Never log PII:** no NIPT, email, name or address in a log line, PR, test name or handoff. The existing `nipt_provided={@NiptProvided}` boolean is the model.
- **Tests** ship with every change; mutation-check each new test (it fails with the fix taken out), and say how in the PR.
- **WCAG 2.2 AA:**
  - focus visible;
  - text 4.5:1, non-text 3:1 (in `public-ink`);
  - reflow at 320px / 200% text;
  - 1.3.5 input purpose (`autocomplete`);
  - 3.3.1 / 3.3.3 errors identified and described;
  - 2.1.1 keyboard (the pin, §8 3.7);
  - reduced motion respected.

## 6. Read first (live source at `a2ef8a42`, verified by Desktop)

**Step 1.**
- `Contracts/Requests/RegisterStudioRequest.cs`, a positional record:
  ```csharp
  public record RegisterStudioRequest(
      string Name, string Slug, string City, double Latitude, double Longitude,
      string OwnerEmail,
      string Nipt,
      string AddressLine1,
      string? AddressLine2 = null, string? PostalCode = null, string? ReferralCode = null,
      string? CountryCode = null, string? Currency = null, string? Timezone = null);
  ```
- `Application/Studios/Validators/RegisterStudioValidator.cs`:
  ```csharp
  RuleFor(x => x.Request.Nipt)
      .NotEmpty()
      .Length(10)
      .Must(n => NiptFormat.IsMatch(n.Trim().ToUpperInvariant()))
      .WithMessage("NIPT must be 10 characters: a letter, 8 digits, then a letter (e.g. L01234567A).");
  ```
  `UpdateMyStudioCommand.cs` (~line 118) already has the optional form: the same rule with `.When(x => !string.IsNullOrWhiteSpace(x.Request.Nipt))`.
- `Application/Studios/Commands/RegisterStudioCommand.cs`, `RegisterStudioHandler.Handle`:
  ```csharp
  string normalizedNipt = req.Nipt.Trim().ToUpperInvariant();
  Studio? conflictingStudio = await db.Studios.IgnoreQueryFilters()
      .Where(s => s.Nipt == normalizedNipt && s.IsActive)
      .FirstOrDefaultAsync(ct);
  if (conflictingStudio is not null &&
      !string.Equals(conflictingStudio.OwnerEmail, req.OwnerEmail, StringComparison.OrdinalIgnoreCase))
  {
      throw new DuplicateNiptException();
  }
  …
  Nipt = normalizedNipt,
  …
  logger.LogInformation("Studio registered {@StudioId} nipt_provided={@NiptProvided}",
      studio.Id, !string.IsNullOrEmpty(studio.Nipt));
  ```
  - **The trap:** with an empty NIPT, `s.Nipt == normalizedNipt` would compare against every studio whose NIPT is null or empty (every independent artist's studio) and throw `DuplicateNiptException` for a different owner. The lookup must not run when no NIPT was sent.
  - That `IgnoreQueryFilters()` is an existing, approved use (anonymous registration checks across tenants). Keep it exactly; add no new one.
- `Domain/Entities/Studio.cs`: `public string? Nipt { get; set; }`. Column `varchar(10)` nullable, non-unique index `ix_studios_nipt` (migration `20260722115948_AddStudioNipt`). **No migration needed.**
- `RegisterSoloArtistCommand.cs` line 80: `Nipt = null` (the precedent).

**Step 2.**
- **`Application/Auth/Commands/RegisterSoloArtistCommand.cs`, the model to copy** (it already creates a studio and its owner in one request):
  ```csharp
  // Identity user created BEFORE the Studio/Subscription are persisted — studio.Id is
  // already generated in memory (Studio.Id defaults to Guid.NewGuid() at construction), so
  // it can be passed here without saving first. … if CreateUserAsync fails (duplicate email,
  // transient Identity error), nothing has been written to db yet …
  (bool success, Guid userId, string[] errors) =
      await identity.CreateUserAsync(req.Email, req.Password, "owner", studio.Id, req.FirstName);
  if (!success)
      throw new BusinessRuleViolationException(string.Join("; ", errors));
  db.Studios.Add(studio);
  db.Subscriptions.Add(subscription);
  … StudioHours …
  await db.SaveChangesAsync(ct);
  // then the verification email, in try/catch, "Failed to send email verification for user {@UserId}"
  ```
  It has **no** delete-on-failure after `SaveChangesAsync`. This run adds one for studio owners only: don't change the solo handler; mention the same gap there in the handoff.
- **`Infrastructure/Persistence/AppDbContext.cs`:** `AppDbContext(…) : IdentityDbContext<IdentityUser>(options), IAppDbContext, …`. Identity and the studio tables share one context. No execution strategy (`EnableRetryOnFailure`) is configured.
- **`IIdentityService`:**
  - `CreateUserAsync(email, password, role, studioId, firstName)`;
  - `CreateOAuthUserAsync(email, role, studioId, firstName)` (no password, `EmailConfirmed = true`);
  - `DeleteUserAsync(userId, ct)` (ends sessions, revokes tokens, deletes the user);
  - `GetUserIdByEmailAsync(email, ct)`;
  - `GenerateEmailConfirmationTokenAsync(userId)`.
- **`RegisterUserHandler`** (owner branch):
  - refuses unless the studio's `OwnerEmail` equals the request email (`UnauthorizedAccessException("You are not authorized to register as the owner of this studio.")`);
  - then `CreateUserAsync`;
  - then the verification email (`{appSettings.BaseUrl}/verify-email?token=…&userId=…`, subject "Confirm your TattooOS account", `RenderEmailVerification`), non-blocking.
  - `RegisterUserValidator`: email `NotEmpty().EmailAddress()`, password `NotEmpty().MinimumLength(8)`.
- **`RegisterOAuthUserHandler`:**
  - `"google" => validator.ValidateGoogleTokenAsync(req.IdToken, ct)`, `"apple" => validator.ValidateAppleTokenAsync(…)`, else `BusinessRuleViolationException($"Unsupported OAuth provider: {req.Provider}")`;
  - the owner check compares `studio.OwnerEmail` with the token's `info.Email`;
  - then `CreateOAuthUserAsync(info.Email, req.Role, req.StudioId, info.FirstName)`;
  - no verification email (the provider confirmed the address).
- **`API/Endpoints/AuthEndpoints.cs`:** `group.MapPost("/register", Register).AllowAnonymous().RequireRateLimiting("auth");` and `group.MapPost("/register/solo-artist", RegisterSoloArtist).AllowAnonymous().RequireRateLimiting("auth");`. CLAUDE.md rule 2 allows `/auth` routes to be anonymous. `StudioEndpoints` answers `/studios/register` with `Results.Created($"/api/v1/studios/{result.Id}", result)`.
- **Frontend `features/auth/authApi.ts`:** `registerSoloArtist: builder.mutation<void, RegisterSoloArtistRequest>` (line 134), `useRegisterUserMutation`, `useOauthRegisterMutation`.

**Step 3.**
- **`RegisterStudioPage.tsx` (1,027 lines).** The parts that matter:
  - One `zod` schema (zod ^4.6.7) for both studio steps, with password rules in `.superRefine` (skipped when both password fields are empty: the OAuth path). `STEP_1_FIELDS = ["name","slug","city","nipt","addressLine1","latitude","longitude","countryCode","currency"]`; `handleNext()` runs `trigger([...STEP_1_FIELDS])`.
  - **The trap:** a refinement on the whole object does not run while other fields of the object are invalid. Today step 2 (the account) comes last, so the studio fields are already valid when the password rules run. **After the swap, on step 1 the studio fields are empty**, so "Password must be at least 8 characters" and "Passwords do not match" would never show on step 1. Give each step its own schema (an account schema and a studio schema, merged for the submit), or another way that keeps both messages; **a test must prove both messages on step 1 with step 2 untouched.**
  - `city` is required but has no input: it's filled only by `handleAddressGeocoded` or the map's `onChange`.
  - `latitude`/`longitude` start as `NaN` and are required.
  - Step 1 today: name ("Ink & Soul Studio"), "URL slug" with `tattooos.co/` + `<SlugPreview>` (renders `your-slug` when empty), NIPT, street address with `AddressGeocodeHint`, address line 2 + postal code, country `Select` + `CurrencySelect`, `LocationPicker`, "Next".
  - Step 2 today: email (`autoComplete="email"`), `PasswordInput` password and confirm (`new-password`), `StudioPasswordStrength`, `OAuthButtons` (the token fills the email and replaces the password fields, with "Signing in with google · Change"), Back + "Register", the terms line.
  - The mode switch: a `role="group" aria-label="Registration type"` with two `aria-pressed` buttons, "I run a studio" / "I'm an independent artist", shown except on studio step 2.
  - Above the card: `<TattooOSLogo variant="header" className="m-2" />` and "Tattoo Studio Management". `GuestAuthHeader` already shows the brand link (home) and "Discover".
  - `ReferralSignupNotice` shows when `?ref=` gave a code ("Referral code added. If it's valid, you get 44 days free instead of 14.").
  - `onSubmit`: `registerStudio({... nipt: values.nipt, ...})`, then `oauthRegister` + `oauthLogin`, or `registerUser` + `login`, then `navigate("/dashboard")`. On error, `serverError` shows under the form.
- **`studiosApi.ts` line 13:** the register request type has `nipt: string;`.
- **`router.tsx` line 184:** `{ path: "/register", element: <RegisterStudioPage /> }`, the only auth page outside `PublicThemeScope` (`/login` line 179 and `/client-register` line 185 are inside it; `/discover` line 188 uses `theme="public-ink"`). PAGES-ON-DEMAND changes this line's form to `lazy: lazyPage(…)` and keeps any wrapper.
- **`currency-select.tsx` line 39:** the trigger shows `` `${currencyLabel(value)} — ${value}` ``; `currencyLabel` returns the currency **symbol** (`formatCurrency.ts`), which for the lek is "ALL", so the trigger reads "ALL — ALL". The list items already show `{o.name} ({o.code})`. Used by `RegisterStudioPage` and `CurrencySettingsCard` only.
- **`location-picker.tsx`:** `MapContainer` with `zoomControl`, no `scrollWheelZoom` setting (on by default: the page scroll gets caught by the map), `h-[260px]`; "My location" button top right; the hint "Click the map to pin your studio"; a draggable marker; `onChange({ lat, lng, city, streetAddress, countryCode })`.
- **`SiteFooter.tsx`:** Privacy Policy, Studio Terms, Client Terms, Refund Policy, Contact, "© year TattooOS". Rendered by `DiscoverPage` and `PublicContentLayout`; **not** on `/register` today.
- **Trial facts:** `TrialPolicy.Days = 14`, `ReferralBonusDays = 30` (44 with a valid code), `GraceDays = 7`. `TrialExpiryWarningJob.WarningLead = 48h`, sent to `studio.OwnerEmail`.
- **The studio's public page** is `/s/:slug` (router line 189). Find how Studio Settings' "Studio URL" shows the full link and use the same source of the host; if none exists, `window.location.origin`.
- **Tests that pin today's page:** `features/studios/__tests__/RegisterStudioPage.test.tsx` (brand, step 1, step 2, referral, country/currency, solo blocks; "shows validation error when NIPT is left empty"; "slug shown in URL preview"; "Back button returns to step 1"); `e2e/critical-path.spec.ts` (fills "Business tax ID (NIPT)", clicks "Next"); `e2e/accessibility.spec.ts` (line 57 `/register`; line 756 `["/register", "Register your studio"]`; the "Public pages inside PublicThemeScope" list ~line 703); `e2e/reflow-200-text.spec.ts` (ready selector `[aria-label='Registration type']`); `e2e/staging-admin/admin-flows.spec.ts` (registers through the API with a NIPT: keep it).

## 7. How each step ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, `pnpm test --coverage`, `pnpm test:e2e`) and CodeQL green.
   - Fix a red check, up to three rounds.
   - Still red after three rounds, or a new code-scanning alert: stop the run (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CD: production first, then staging; `gh run watch` both.
   - CD's guard job or a checkout failing to reach GitHub (connect error, 503) before any deploy step: re-run the failed jobs.
   - A failure in or after a deploy step: stop (7.6) without reverting by hand; report.
5. **Live check (public, read-only, no sign-in, never a form submit)**, within 15 minutes of CD finishing:
   - `/version.json` on `https://app.tattooos.co`, `https://tattooos.co` and `https://staging.tattooos.co` shows the merge commit; `/health` "Healthy".
   - The live smoke on both hosts, every project: `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`. All pass.
   - Plus each step's own checks (§8).
6. **Fail = revert and stop.**
   1. `revert/signup-fixes-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert.
   3. **Stop the run.** Write the handoff with the failure and its evidence at the top.
   4. If the revert can't go green or deploy, say so at the top of the handoff and in `log.md`; try nothing else on production.
   - **Revert newest first.** The page (Step 3) depends on Step 2's endpoint and Step 1's optional NIPT: if a later step is merged, revert it before an earlier one.
7. **Pass:** one `log.md` line per merge, then the next step.

## 8. Steps

### Step 1: NIPT optional at registration (backend)

**1.1 The request.** `string Nipt` becomes `string? Nipt`, **same position** (the record is positional; every caller and test that builds it positionally keeps compiling). Update the record's doc comment: optional at registration; when given, the validator's format rule applies.

**1.2 The validator.** The NIPT rule runs only when a NIPT is given, exactly like `UpdateMyStudioValidator`:
```csharp
RuleFor(x => x.Request.Nipt)
    .Length(10)
    .Must(n => NiptFormat.IsMatch(n!.Trim().ToUpperInvariant()))
    .WithMessage("NIPT must be 10 characters: a letter, 8 digits, then a letter (e.g. L01234567A).")
    .When(x => !string.IsNullOrWhiteSpace(x.Request.Nipt));
```

**1.3 The handler.**
```csharp
string? normalizedNipt = string.IsNullOrWhiteSpace(req.Nipt) ? null : req.Nipt.Trim().ToUpperInvariant();
if (normalizedNipt is not null)
{
    // the existing IgnoreQueryFilters lookup and DuplicateNiptException, unchanged
}
…
Nipt = normalizedNipt,
```
The log line stays as it is (it already logs a boolean).

**1.4 Search before you finish (§3 first bullet).** `git grep -n -i "nipt" -- '*.cs' '*.ts' '*.tsx'` outside migrations: list every use in the PR, one line each, with why null is fine there. Desktop's list: `SendStudioRegisteredNotificationCommand` + `EmailRenderer` ("Not provided"), `UpdateMyStudioCommand` (optional), the studio responses (nullable), `StudioProfilePage` (banner when missing), billing's own business details (NIPT or personal number). Anything else: §3.

**1.5 Tests** (`RegisterStudioValidatorTests`, `RegisterStudioHandlerTests`):
- validator: null, `""` and `"   "` pass; `"L0123456"` (9) and `"10123456789"` fail with the format message; a valid one passes; mixed case passes (normalised later).
- handler: a registration with no NIPT creates the studio with `Nipt == null`;
- **handler, the trap:** with an existing **active** studio whose `Nipt` is null and whose owner email differs (an independent artist), a NIPT-less registration **succeeds** (no `DuplicateNiptException`);
- handler: the existing duplicate tests still pass unchanged (a typed NIPT used by another owner is refused; the same owner may reuse it).
- An API-level test, if the project has one for this endpoint: the JSON body without `nipt` answers 201/200, not 400/422.

**1.6 Help (Step 1).** No user-visible change yet (the page still requires a NIPT until Step 3). Say so in the PR. Help and the manual change in Step 3.

**1.7 Docs.** `architecture.md` Decisions Log: "2026-12-20 · NIPT optional at studio registration (Phi). A NIPT, when given, is validated and de-duplicated as before; Studio Settings' banner and Billing's business details already ask for it later. Legal not consulted (Phi's call)." `backend.md`: nothing unless a convention changes.

**1.8 Live check.** Public only: the §7 checks. **Do not** call the registration endpoint on a hosted site.

**1.9 PR title:** `fix(studios): NIPT is optional at studio registration; a NIPT that is sent is checked as before`.

### Step 2: one request creates the studio and its owner (the orphan fix, backend)

**2.1 The request,** `Contracts/Requests/RegisterStudioOwnerRequest.cs`:
```csharp
/// <summary>Studio sign-up in one request: the studio (as RegisterStudioRequest, NIPT optional since Step 1) and
/// exactly one way to sign in: a password, or an OAuth provider ("google" or "apple") with its ID token.</summary>
public record RegisterStudioOwnerRequest(
    RegisterStudioRequest Studio,
    string? Password = null,
    string? OAuthProvider = null,
    string? OAuthIdToken = null);
```

**2.2 The validator,** `RegisterStudioOwnerValidator : AbstractValidator<RegisterStudioOwnerCommand>`:
- **The studio:** the same rules and messages as `RegisterStudioValidator`. Move those rules into a `RegisterStudioRequestValidator : AbstractValidator<RegisterStudioRequest>` and use it from both validators (`RuleFor(x => x.Request).SetValidator(…)` / `RuleFor(x => x.Request.Studio).SetValidator(…)`). If the move changes the field names in `/studios/register`'s 422 body, keep the old names there: its clients and tests must see no change.
- **Exactly one way to sign in:**
  - either `Password` (`NotEmpty().MinimumLength(8)`, as `RegisterUserValidator`) and no OAuth fields;
  - or `OAuthProvider` in `google`/`apple`, a non-empty `OAuthIdToken`, and no password.
  - Neither, or both: one clear message.

**2.3 The handler,** `RegisterStudioOwnerHandler`, in this order:
1. **OAuth path only:** validate the token (`IOAuthTokenValidator`, as `RegisterOAuthUserHandler`). Its email must equal `Studio.OwnerEmail` (case-insensitive), else today's `UnauthorizedAccessException` message.
2. **Every refusal before anything is written:**
   - the referral code: today's rules and messages;
   - the NIPT: Step 1's rule (only when one is given);
   - the email: `identity.GetUserIdByEmailAsync(email)` not null → `BusinessRuleViolationException` with the **same text** Identity's duplicate error gives today through `/auth/register`. Read that text in a test; don't guess it.
3. **Build the studio in memory** (not yet added to the context) with **shared code** moved out of `RegisterStudioHandler`: one internal class in `Application/Studios`, used by both handlers. It covers:
   - the slug loop;
   - NIPT normalising;
   - country and currency, timezone;
   - trial and grace dates (`TrialPolicy`), the `Subscription`;
   - the Mon–Fri hours;
   - the referral redemption.

   `RegisterStudioHandler` keeps its exact behaviour, and its tests stay green unchanged.
4. **Create the account** with the in-memory `studio.Id`: `CreateUserAsync(email, password, "owner", studio.Id)` or `CreateOAuthUserAsync(info.Email, "owner", studio.Id, info.FirstName)`. On failure, `BusinessRuleViolationException(string.Join("; ", errors))`: nothing has been written.
5. **Save the studio:** add the studio, subscription, hours and redemption, then `await db.SaveChangesAsync(ct)`. **If the save throws:**
   - call `await identity.DeleteUserAsync(userId, CancellationToken.None)` inside its own `try/catch`;
   - if the delete fails, log a warning with the user id and studio id only, never the email;
   - then rethrow the original exception.
6. **Only after the save:**
   - the three trial jobs (as `RegisterStudioHandler`);
   - `SendStudioRegisteredNotificationCommand`;
   - for the password path only, the verification email (as `RegisterUserHandler`, non-blocking);
   - the log line `"Studio owner registered {@UserId} studio {@StudioId} nipt_provided={@NiptProvided} oauth={@OAuth}"`.
7. **Return** the `StudioResponse`, built as `RegisterStudioHandler` builds it.

**Races:**
- Two sign-ups with the same email at the same moment: Identity's unique user name refuses the second at step 4, before its studio is saved.
- A slug clash at step 5 (unique index): ends in the delete path.
- Say in the PR which unique indexes you relied on. Read the configurations; don't assume.

**2.4 The route,** in `AuthEndpoints.cs`, beside `/register/solo-artist`:
```csharp
group.MapPost("/register/studio-owner", RegisterStudioOwner).AllowAnonymous().RequireRateLimiting("auth");
```
- The endpoint method sends the command and returns `Results.Created($"/api/v1/studios/{result.Id}", result)`. No logic in the endpoint.
- Add the route to whatever `AuthEndpointsRateLimitingTests` checks.

**2.5 Tests** (unit; integration too, if the project has a registration integration test):
- **Password path:** one account (role owner, the studio's id) and one studio, subscription Trialing, five hours rows; jobs scheduled; admin notification sent; verification email sent.
- **OAuth path:** `CreateOAuthUserAsync`, no verification email. A token email that differs from `OwnerEmail` is refused, and nothing is written.
- **Nothing written** (no studio, no account call, no job, no notification) for each of:
  - an email that already has an account;
  - a NIPT used by another owner;
  - an invalid or expired referral code;
  - an invalid OAuth token.
- **The save fails** (a test double whose `SaveChangesAsync` throws): `DeleteUserAsync` is called with the new user id, the original exception comes out, no job, no notification.
- **The delete fails too:** the original exception still comes out, and a warning is logged without the email.
- **Validator:**
  - password only: valid;
  - OAuth only: valid;
  - neither: refused;
  - both: refused;
  - short password: refused;
  - a studio rule (for example an empty name) gives the same message as `/studios/register`.
- **`RegisterStudioHandler`'s existing tests:** unchanged and green.
- **Mutation checks:** take out the delete in 2.3 step 5, then the email pre-check in step 2. A test must fail each time.

**2.6 Help (Step 2).** No user-visible change yet: the page keeps using the old calls until Step 3. Say so in the PR.

**2.7 Docs.**
- `architecture.md`:
  - the sign-up row of the Feature Module Map gains the endpoint (anonymous under `/auth`, `auth` rate limit);
  - Decisions Log: "2026-12-20 · Studio sign-up is one request, account first: every check before any write, the account deleted if the studio can't be saved, side effects after the save. Fixes studios left without an owner when the account step failed (Phi)."
- `backend.md`: "Anything that creates a tenant and its first user in one request follows RegisterStudioOwnerHandler's order."

**2.8 Live check.** Public only: the §7 checks. **Never call the endpoint on a hosted site.**

**2.9 PR title:** `fix(auth): studio sign-up in one request, account first; nothing is left behind when a check or the save fails`.

### Step 3: the new /register

Read the draft's intent from this section; where the draft and this section differ, this section wins (S6, S7, S8 are the known differences).

**3.0 One request.** Add `registerStudioOwner: builder.mutation<StudioResponse, RegisterStudioOwnerRequest>` to `authApi.ts` (`POST /auth/register/studio-owner`). `onSubmit` sends the studio fields plus either `password` or `oAuthProvider` + `oAuthIdToken`, then signs in with `login` or `oauthLogin` exactly as today, then the referral toast, the draft clear (3.8) and `navigate("/dashboard")`. It no longer calls `registerStudio`, `registerUser` or `oauthRegister`. **If the answer is the email-taken error,** the error summary's link goes back to step 1 and focuses the email field.

**3.1 The route and the look.**
- Wrap `/register` in `<PublicThemeScope theme="public-ink">`, keeping whatever shape PAGES-ON-DEMAND gave the route (wrapper around the lazily loaded page, the same way `/discover` is done).
- The page: `GuestAuthHeader` (unchanged), then `<main>` with one column, `max-width` about 35rem, centred; then `<SiteFooter />`.
- **Remove** the second logo and "Tattoo Studio Management" above the card. The header's brand link is the only logo. Keep one `<h1>`.
- Drop the card's border box if the ink look reads better without it (as in the draft); keep the spacing tokens the other ink pages use. No new colours: the `public-ink` tokens only. Primary button = `--color-primary` (violet), like Home and Discover.

**3.2 The top of the page (both modes, every step).**
- **Progress, studio mode only:** an `<ol>` of two items, "Your account" and "Your studio", each a 4px bar above its label; the current item has `aria-current="step"`; a done step shows a check icon (`aria-hidden`) and stays readable. Wrap it in `<nav aria-label="Sign-up steps">`. Visually hidden text keeps "Step 1 of 2" / "Step 2 of 2" for screen readers.
- `<h1>`: "Register your studio" (studio) / "Register as an independent artist" (solo), as today.
- **Under it, studio mode:** a short list with check icons: "14 days free" · "No card needed". Take 14 from one constant: if the frontend has none, add `STANDARD_TRIAL_DAYS = 14` beside `REFERRAL_TRIAL_DAYS` with a comment pointing to `TrialPolicy.Days`. With a referral code, `ReferralSignupNotice` stays as it is, under this line.
- **Under it, solo mode:** "Free plan · No card needed".

**3.3 Who's signing up (step 1 only, as today).**
- A `fieldset` with `legend` "Who's signing up?" and two radio cards (real `<input type="radio">`, the whole card is the label, a 2px `--color-foreground` border on the checked one, focus ring on the input):
  - "I run a studio": "14 days to try every feature";
  - "I'm an independent artist": "Start on the Free plan; add studio details later".
- Switching keeps what was typed in each form, as today.

**3.4 Studio step 1, "Your account".**
- Email (`type="email"`, `autocomplete="email"`, placeholder "e.g. ana@yourstudio.al"), helper "We'll send your receipts and trial reminder here."
- Password and Confirm password (`PasswordInput`, `new-password`), `StudioPasswordStrength` under the password, **or** the OAuth path exactly as today (the token fills the email, read-only, "Signing in with Google · Change").
- `OAuthButtons` as today.
- The terms line (today's wording and links).
- Button **"Next: your studio"**, full width. It validates the account fields only (§6 trap) and moves to step 2 with focus on step 2's first field (or on the `h1`, if that's the pattern elsewhere; be consistent with `ClientRegisterPage` if it has one).
- "Already have an account? Sign in" under it, as today.

**3.5 Studio step 2, "Your studio"**, in this order:
1. **Studio name**, `autocomplete="organization"`, placeholder "e.g. Ink & Soul Studio".
2. **"Your studio's web address"** (was "URL slug"): a joined field with a non-editable prefix showing the real link's start, `<host>/s/`, from the same source as Studio Settings' "Studio URL" (§6), then the slug input. The prefix is `aria-hidden`; the input's `aria-describedby` helper says: "Clients find you at <host>/s/<slug>. If it's taken, we add a number. You can change it once later in Studio Settings." With an empty slug the helper shows no placeholder slug. Auto-fill from the name stays (`SlugAutoFill`).
3. **Country** (moved up, before the address), `autocomplete="country-name"` if the Select can pass it to its native element; else leave it and say so.
4. **Street address**, `autocomplete="address-line1"`, the `AddressGeocodeHint` under it as today, then the **map directly under the address** (§3.7).
5. **Address line 2 (optional)** `address-line2`, placeholder "e.g. 2nd floor"; **Postal code (optional)** `postal-code`. Two columns from about 30rem, one below.
6. **City**, a **visible** input, `autocomplete="address-level2"`, required as today. Geocoding and the pin still fill it **unless the person typed in it** (a `cityManuallyEdited` ref, like `countryManuallyEdited`).
7. **"Business details"**, a group with a `<h2>` or `legend` and the line "Needed before your first invoice":
   - **Tax ID (NIPT), optional**: label "Tax ID (NIPT)" + "(optional)", placeholder "e.g. L01234567A", helper "A letter, 8 digits and a letter. You can add it later in Studio Settings." zod: empty allowed; when typed, today's length/format rules and messages; uppercase on submit. Send `nipt: undefined` when empty (`studiosApi.ts`: `nipt?: string`).
   - **Currency** (`CurrencySelect`), helper as today ("Prices, deposits and payments in your studio use this currency. You can change it until your first payment is recorded.").
8. **Back** (outline) and **"Start your free trial"** (primary, the wider one). Under them: "No card needed. We'll email you 2 days before your trial ends."
- In solo mode nothing of this step shows.

**3.6 Errors.**
- **An error summary** at the top of the form when "Next: your studio", "Start your free trial" or "Create my account" finds errors: a box with `role="alert"`, a heading "Fix N thing(s) to continue" (singular/plural), and one link per error, in field order, whose text is the field's message and whose click focuses the field (`href="#<id>"`, plus a focus call so it works inside the SPA). Focus moves to the summary when it appears. The per-field messages stay under each field.
- `aria-invalid` and `aria-describedby` on each invalid field point at its message.
- **The map error** (no pin): "Place your studio on the map: type the address, or move the map and choose 'Pin the centre of the map'." Its link focuses the map's button.
- **Server errors** (`serverError`, `soloServerError`) go into the same summary box with no field links.

**3.7 The map (`location-picker.tsx`), for every page that uses it:**
- `scrollWheelZoom={false}` so the page scrolls past the map. Zoom stays on the +/− buttons, double-click and pinch.
- **A keyboard way to place the pin:** a button **"Pin the centre of the map"** beside "My location" (same size, `secondary`), which calls the same `handlePin` with the map's centre. Leaflet's keyboard panning (arrow keys on the focused map) is on by default; give the map container an accessible name ("Map: move it to your studio, then pin the centre") and keep it focusable.
- The hint pill "Click the map to pin your studio" becomes "Click the map, or move it and choose 'Pin the centre of the map'". It must still fit at 320px / 200% text.
- Buttons over the map are at least 44×44px touch targets (today `h-8`): raise them to 44px on touch (`pointer: coarse`) at least.
- `StudioProfilePage` uses the picker too: its tests must stay green; mention the change in that page's Help (§3.11).

**3.8 Answers survive a refresh (S2).**
- Key `tattooos.register.draft.v1` in `sessionStorage`: `{ mode, studio: { name, slug, slugEdited, countryCode, addressLine1, addressLine2, postalCode, city, cityEdited, latitude, longitude, nipt, currency }, email }`. **Never** `password`, `confirmPassword`, the OAuth provider or token.
- Write on change, debounced about 500 ms; read once on mount. Restore always lands on **step 1** (the password isn't kept), with the email and every studio field filled, and the map pin restored.
- Clear it after a successful sign-up (studio or solo), before navigating.
- Wrap every read and write in `try/catch` (private mode, quota): failure means no draft, never an error on screen.
- Solo mode: keep `{ mode, solo: { firstName, lastName, email, countryCode, currency } }` the same way.
- PII note for `frontend.md`: the draft holds the owner's email and the studio's address in this tab only, until sign-up or the tab closes; nothing is sent anywhere.

**3.9 Autofill (WCAG 1.3.5), both modes:** solo first/last name `given-name` / `family-name`; emails `email`; passwords `new-password`; the studio fields as in 2.5.

**3.10 Words (S6).** Ship these. Put each new string in one place in the component (or a `registerCopy.ts` beside it) so Marketing's edit later is a one-file change:
| Where | Text |
|---|---|
| Progress | "Your account", "Your studio" (+ hidden "Step N of 2") |
| Under h1, studio | "14 days free", "No card needed" |
| Under h1, solo | "Free plan", "No card needed" |
| Mode legend + cards | "Who's signing up?"; "I run a studio": "14 days to try every feature"; "I'm an independent artist": "Start on the Free plan; add studio details later" |
| Email helper | "We'll send your receipts and trial reminder here." |
| Step 1 button | "Next: your studio" |
| Web address | label "Your studio's web address"; helper per 3.5 |
| Business details | heading "Business details"; line "Needed before your first invoice"; NIPT label "Tax ID (NIPT)" "(optional)"; helper per 3.5 |
| Final button + line | "Start your free trial"; "No card needed. We'll email you 2 days before your trial ends." |
| Map | "Pin the centre of the map"; hint per 3.7; error per 3.6 |
| Error summary | "Fix 1 thing to continue" / "Fix N things to continue" |
Copy the table into the handoff for Marketing (Desktop forwards it).

**3.11 Help sync (definition of done for this step).**
- **`frontend/public/user-manual/index.html`, section `#guest-register-studio`:**
  - the intro: "A two-step sign-up at `/register`. Step 1 creates the owner's login details (password, or Google, or Apple where configured); step 2 describes the studio. Nothing is created until you press 'Start your free trial'.";
  - the steps list rewritten in the new order, with: the web address preview; Country before the address; the map with "Pin the centre of the map" for keyboard users; the visible City; "Business details" with **NIPT optional** ("add it later in Studio Settings; Billing asks for a NIPT or personal number before your first payment"); currency; "If you refresh the page, what you typed is kept in this tab (not your password)."
  - the SVG mock's texts: "Step 1 of 2 — Studio details" and "URL slug" become the new labels ("Your account", "Your studio's web address").
  - the independent-artist paragraph (~line 2661) stays true; check it.
- **`helpContent.ts`:**
  - `owner-studio-profile`: step 3 (the NIPT step) gains "If you skipped it when you signed up, a banner here reminds you until you add it."; add a tip that the location map is moved with the arrow keys and pinned with "Pin the centre of the map", and that the mouse wheel scrolls the page, not the map;
  - `owner-billing` and the checkout article (~line 2070): check they still read true (NIPT or personal number before the first payment): no change expected; say so;
  - `owner-solo-studio`: no change expected (its NIPT lines stay true); say so.
  - Add keywords to `owner-studio-profile`: "skipped nipt", "add nipt later", "pin on map", "keyboard map".
- **Tours:** none covers `/register` (Desktop grepped `features/help/tours`): no change, because tours start after sign-in. Say so in the PR. If the owner tour has a step on the studio location map, check its selector still matches.
- `docs/user-manual.html`: do not touch (§4).

**3.12 Tests.**
- **Component (`RegisterStudioPage.test.tsx`), rewrite to the new order; keep every behaviour test that still applies, and add:**
  - step 1 shows email, password, confirm, OAuth; no studio fields; "Next: your studio";
  - **step 1 shows "Password must be at least 8 characters" and "Passwords do not match" with step 2 untouched** (§6 trap);
  - the OAuth path on step 1 skips the password rules and keeps the email read-only;
  - step 2 order: name, web address, country, street address, map, line 2 / postal, City, Business details;
  - the web address helper shows `<host>/s/<slug>` and follows the name until edited;
  - **NIPT empty: submit sends no `nipt`** and succeeds; NIPT typed wrong: the format message; typed right: sent uppercase;
  - City is a visible input, filled by geocoding, kept when the person typed it;
  - the error summary: appears with the right count and links, takes focus, a link focuses its field;
  - the draft: values survive an unmount/remount; the password does not; it's cleared after success; a throwing `sessionStorage` shows no error;
  - "Albanian lek — ALL" on the currency trigger (and in `CurrencySettingsCard`'s test);
  - the brand tests: exactly one logo on the page (the header's), no "Tattoo Studio Management";
  - the `submit` payload tests (timezone, street address, referral, NIPT) still pass in the new order, now against `registerStudioOwner`;
  - **one request:** a successful sign-up calls `registerStudioOwner` once and never `registerStudio`, `registerUser` or `oauthRegister`; an email-taken answer shows the summary with a link that returns to step 1's email field;
  - solo: autocomplete on names; the radio group; switching modes keeps values.
- **`location-picker` test:** "Pin the centre of the map" calls `onChange` with the map's centre; `scrollWheelZoom` is off.
- **e2e:**
  - `critical-path.spec.ts`: the new order (account, then studio), **without** a NIPT; mock `**/api/v1/auth/register/studio-owner` (the old two mocks go); assert one request whose `studio` has no `nipt`;
  - `accessibility.spec.ts`: `/register` moves into the `public-ink` pages list; axe on step 1, on step 2, and with the error summary open; keep `["/register", "Register your studio"]`;
  - `reflow-200-text.spec.ts`: the ready selector becomes the new fieldset (`fieldset:has(legend:text("Who's signing up?"))` or a `data-testid`); 320px / 200% text on both steps, no horizontal scroll;
  - **live smoke (new, `e2e/live-public/`):** `/register` answers 200; the `h1`; the two radio cards; "Next: your studio"; the footer's five links; the theme scope is `public-ink`. **It never types into or submits the form.**
- No assertion loosened, no test skipped, no `waitForTimeout` added. Mutation-check the new tests.

**3.13 Live check (§7.5 plus):** on both hosts, open `/register` (no typing): the new smoke passes; screenshot step 1 at 1440 and 390 wide into the evidence folder.

**3.14 Docs.** `architecture.md`: Feature Module Map row for sign-up updated (order, draft, NIPT optional, ink); Decisions Log: "2026-12-20 · Sign-up asks for the account first, studio second, one submit (Phi)". `frontend.md`: the `sessionStorage` draft rule and its PII note; the error-summary pattern (reuse it on other long forms).

**3.15 PR title:** `feat(signup): one request, account first, studio second; ink look, real web address, visible City, keyboard map pin, error summary, answers kept on refresh; NIPT optional`.

### Step 4: close

- **The handoff,** `claude-shared\handoffs\code-to-desktop-signup-fixes-2026-12-20.md`, with:
  - any stop or revert at the top;
  - per step (1–3): the PR, merge sha, CI/CD runs, live check output, mutation checks;
  - the NIPT search list (1.4);
  - the unique indexes Step 2 relies on (2.3), and the same save-failure gap in `RegisterSoloArtistHandler`;
  - §3's flags: what still calls each old owner route, the proposed removal PR, how to spot an orphaned studio;
  - the words table (3.10) for Marketing;
  - screenshots (3.13).
- **A session file for Desktop** with the board changes (SIGNUP-FIXES and SIGNUP-ORPHAN-STUDIO done or not, a new row for removing the old owner calls), Phi's queue, and README facts.
- **Evidence** in `claude-shared\handoffs\signup-fixes-evidence-2026-12-20\`.
- **`log.md`:** one line per merge, one per revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Error summary, input purpose, keyboard operation:** WCAG 2.2 AA (3.3.1, 3.3.3, 1.3.5, 2.1.1) and the GOV.UK Design System's error-summary pattern are the reference; the current page fails 1.3.5 on name and address fields and 2.1.1 for the pin when geocoding fails.
- **Keeping a long form's answers across a refresh** and **asking for the account before the business details** are common in SaaS sign-up flows. Not measured app by app against the benchmark set (Vagaro, Fresha, Boulevard, Mindbody, Zenoti, GlossGenius) in this run: Code may note in the PR what it can verify from their public sign-up pages without creating an account; if it can't verify, it says so and claims nothing.
- **Deliberate divergence:** NIPT optional at sign-up is a local (Albanian) choice the benchmark set has no equivalent of; it's Phi's call, recorded in the Decisions Log.
- **Account and tenant created together, or not at all:** the usual B2B SaaS standard for self-serve sign-up is that a failed sign-up leaves no half-made organisation behind. Step 2 follows the codebase's own precedent (`RegisterSoloArtistHandler`) and adds the delete on a failed save.
- **Platform admin:** the "New studio registered" email already prints "Not provided" for a missing NIPT; no admin screen changes.

## 10. Final self-check, then the deliverables

- [ ] Steps 1–3 merged in order (none left open), each: CI + CodeQL green, no `--admin`, CD green on both environments, live check passed.
- [ ] `git diff <base>..main --stat`: only the files §4 allows per step, their tests, Help, the manual, `architecture.md`, `frontend.md`, and `docs/claude/` (this prompt).
- [ ] No migration, package, `any`, `var` for non-obvious types or `console.log`. No new `IgnoreQueryFilters()`. The only new anonymous route is `/auth/register/studio-owner`, with the `auth` rate limit.
- [ ] Step 2: every refusal writes nothing; a failed save deletes the account; side effects only after the save; `RegisterStudioHandler` behaves as before.
- [ ] No NIPT, email, name or address in any log line, PR text, test name or handoff.
- [ ] The registration form was **never** submitted, and no sign-up endpoint called, on a hosted site.
- [ ] Step 1 tests include the independent-artist null-NIPT case; Step 3 tests include the password rules on step 1, the NIPT-less payload and the single request.
- [ ] No accessibility, reflow or behaviour assertion loosened; no test skipped; no `waitForTimeout` added. Every new test mutation-checked.
- [ ] Help sync as 3.11 says, with each "no change" reason in the PR.

**Deliverables:**
- **The three PRs, merged.**
- **This prompt**, committed in Step 1 as `docs/claude/overnight-prompt-signup-fixes-2026-12-20.md` (copy it from the shared folder into the worktree).
- **The handoff, the session file, the evidence folder.**
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi): one session, PAGES-ON-DEMAND then SIGNUP-FIXES

```
Run two prompts, one after the other, in this session. Work in a fresh worktree from origin/main for each step.

FIRST, PAGES-ON-DEMAND: read and follow claude-shared\handoffs\desktop-prompt-pages-on-demand-2026-12-20.md from §0 to
the end. Base a2ef8a42. My go: Step 1 (the Redis wait test on a stepping clock, test code only), Step 2 (an invalid
field's focus ring visible on dark pages, and the Studios tab showing studios while the location question is
unanswered), and Step 3 (pages load on demand, with a loading indicator and a once-only reload after a deploy), in that
order, each as its own PR. Write its handoff at the end, whatever happens.

THEN, SIGNUP-FIXES: read and follow claude-shared\handoffs\desktop-prompt-signup-fixes-2026-12-20.md from §0 to the end,
on main as PAGES-ON-DEMAND left it. Its §0 says when to start and when not to. My go: Step 1 (the API accepts a studio
registration without a NIPT; a NIPT that is sent is checked as before), Step 2 (a new endpoint creates the owner's
account first and the studio second in one request, so a failed sign-up leaves no studio behind), and Step 3 (the new
/register: account first, studio second, one request, the ink look, the real web address, "Albanian lek — ALL", a
visible City, a keyboard way to pin the map, no map scroll trap, autofill, an error summary, answers kept on refresh,
the legal footer, NIPT optional), in that order, each as its own PR. Write its handoff at the end, whatever happens.

For both, without asking me: every PR ends MERGED, not open. Merge each to main when CI and CodeQL are green, let CD
deploy it to production and staging, and run the live check on https://tattooos.co and https://app.tattooos.co
(public pages, read-only, no sign-in, never submit the sign-up form or call a sign-up endpoint). If a live check fails,
revert that merge (newest first), confirm the revert is live, and stop that prompt. Stop as well if a step stays red
after three fix rounds, a new code-scanning alert appears, any code path treats a studio's NIPT as required, or a
migration, new package, nginx, Dockerfile, k8s or workflow change turns out to be needed. Everything else in each
prompt's do-not-touch list and constraints still applies.
```
