# Overnight prompt: SIGNUP-CLEANUP, the old owner sign-up calls removed, the solo gap closed, the orphan check, and the small frontend fixes (21 Dec 2026)

| | |
|---|---|
| Date | 2026-12-20 (for 21 Dec), written by Claude Desktop |
| Requester | Phi. Form "After the sign-up run: 6 decisions, 20 Dec" (claude.ai artifact `5faab3c6`), saved 22:49 Paris: **old owner calls "Now"** · **solo "With 1"** · **orphans "Run it"** · old build files "Yes, own prompt" (a separate prompt: `desktop-prompt-old-build-files-2026-12-21.md`) · **Help "Ride along"** · **leave "Discover"**. Copy: `claude-shared\landing-page\forms\decisions-2026-12-20-after-signup-fixes.html` |
| Origin | `claude-shared\handoffs\code-to-desktop-session-full-2026-12-20.md` §4 and §8; `code-to-desktop-signup-fixes-2026-12-20.md` flags 2–8; `code-to-desktop-pages-on-demand-2026-12-20.md` flags 2 and 4 |
| Mode | **Fully autonomous, no user present.** A read-only production check, then two PRs in order, each **merged** to `main` when green, deployed, and checked live before the next (§7). **The run ends with every PR merged**, not open. |
| Base | **`main` after OAUTH-ERROR-HIDDEN** (`desktop-prompt-oauth-error-hidden-2026-12-21.md`, Phi 03:35: it runs first; GOOGLE-BUTTON-INVISIBLE is merged, #721 `e4bcea9d`). Desktop read the code at `6b060e88` and `e4bcea9d`. |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site, except the **Staging admin checks** workflow (§8 2.6), which signs in as the staging test admin by itself. Never submit a sign-up form or call a sign-up endpoint on a hosted site. The one production read is §8 Step 1, as written there. |

## 0. Before you start

```bash
git fetch origin
git log --oneline 6b060e88..origin/main   # expect #721 (GOOGLE-BUTTON-INVISIBLE) and OAUTH-ERROR-HIDDEN's merge. Anything touching a file named in §6:
                                          # re-read it on origin/main and follow the live code; say so in the PR.
```

- **Worktree:** a **fresh worktree from `origin/main`** for each step; read code with `git show origin/main:<path>`.
- Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.
- **OAUTH-ERROR-HIDDEN must have ended** (its handoff written; no PR of it open). If it ended with a revert, carry on: nothing here depends on it.
- **Step 1 needs kubectl:** Phi adds his current IP to the Hetzner firewall first (board HETZNER-FIREWALL-IP). If it still times out, §8 1.2 says what to do (write it down, go on).
- **Dependabot PRs #714–#719:** leave them alone.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | — | **ORPHAN-STUDIO-CHECK:** one read-only query on production: studios with no owner account | Phi, in the handoff |
| 2 | `fix/remove-old-owner-signup-2026-12-21` | **REMOVE-OLD-OWNER-CALLS + SOLO-SIGNUP-CLEANUP:** `POST /studios/register` removed; `/auth/register` and `/auth/oauth/register` accept `client` only; independent-artist sign-up deletes the account if its studio can't be saved; the staging admin test moved to the new endpoint; dead frontend calls removed | Nobody on screen. The API stops letting anyone create a studio without an account |
| 3 | `fix/small-fixes-21dec-2026-12-21` | **SMALL-FIXES-21DEC + HELP-TEXT-ON-DEMAND + LEAVE-LANDS-ON-DISCOVER:** the flaky narrow-screens test steadied; two stale comments; Help text loaded when Help opens; after deleting an account or leaving a studio, people land on Discover | Everyone's first download; clients who leave |
| 4 | — | Close: handoff, session file, log | — |

About 4 to 6 hours.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| C1 | **Remove the old owner path now**, not after a week. A tab still showing the pre-#720 page fails at its last step until it reloads; Phi accepted that. The update bar already offers the reload. | Form "Now" |
| C2 | **Clients keep signing up through `/auth/register` and `/auth/oauth/register`.** Only the `owner` role goes from both. | Code's plan (flag 2), form |
| C3 | **`RegisterStudioOwnerHandler` and its endpoint don't change.** `NewStudio` and `RegisterStudioRequestValidator` stay (the owner handler uses them). `RegisterStudioRequest` stays (it's inside `RegisterStudioOwnerRequest`). | Desktop |
| C4 | **No test coverage is lost.** Every rule the old `RegisterStudioHandler` tests checked (slug suffix, referral code, NIPT duplicate, web address, currency, timezone, hours, trial) must be checked against `RegisterStudioOwnerHandler` after the move; a rule already covered there is listed, not duplicated. | Desktop |
| C5 | **The solo fix copies the owner handler's delete-on-failure exactly**, including Code's addition: if the save reports a failure but the studio is in the database, the account is kept. | Form "With 1" |
| C6 | **The orphan check reads, counts and lists ids only.** No names, emails, slugs or addresses leave production. Nothing is deleted or changed; a clean-up would be a separate decision for Phi. | Form "Run it" |
| C7 | **After deleting an account or leaving a studio, people land on `/discover`.** | Form "Discover" |
| C8 | **Help text loads when Help is opened** (the Help menu, an article page, or quick search's first use), with a loading state; the Help *menu button* stays in the first script. | Form "Ride along" |

## 3. Decisions to flag, not make

- **If the orphan check finds studios** (§8 Step 1): report the count and ids; propose, don't run, what to do with each (they may be test sign-ups, or real owners who changed their email).
- **If Step 2 finds another caller of the old owner path** (a script, a doc, a seeder, a mobile client, a test outside the list in §6): stop Step 2 before merging and report it.
- **More prefetching** (flag 3 of the PAGES-ON-DEMAND handoff: the sign-up page from Pricing, the booking page from a studio's page) was not asked for. Leave it.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds:
  - the brand package, the `[data-theme]` blocks, the role layouts' look, `SiteFooter.tsx`;
  - booking, payments, POK, billing, migrations;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards and Vault.
- **This run's exceptions, each only in its own step:**
  - **Step 1:** no file in the repo. Its result goes to `claude-shared\handoffs\orphan-studio-check-2026-12-21.md`.
  - **Step 2:**
    - `Pena_e_Arte.API/Endpoints/StudioEndpoints.cs` (the `/register` route only);
    - `Pena_e_Arte.Application/Studios/Commands/RegisterStudioCommand.cs` and `Studios/Validators/RegisterStudioValidator.cs` (removed; keep what C3 names);
    - `Pena_e_Arte.Application/Auth/Validators/RegisterUserValidator.cs`, `RegisterOAuthUserValidator.cs`; `Auth/Commands/RegisterUserCommand.cs`, `RegisterOAuthUserCommand.cs` (the owner branches only);
    - `Pena_e_Arte.Application/Auth/Commands/RegisterSoloArtistCommand.cs` (the delete-on-failure only);
    - `frontend/src/features/studios/studiosApi.ts`, `features/studios/index.ts`, `features/auth/authApi.ts` (the unused calls only);
    - `frontend/e2e/staging-admin/admin-flows.spec.ts` (its sign-up only);
    - their tests; `architecture.md`, `backend.md`.
  - **Step 3:**
    - `frontend/e2e/narrow-screens.spec.ts` (line 112's test only);
    - the two comments in `frontend/src/index.css` (~line 354) and `features/public/components/PublicThemeScope.tsx`;
    - `frontend/src/features/help/**` and `features/search/components/QuickSearch.tsx` (how Help text is loaded, not its words);
    - `features/clients/components/DeleteAccountSection.tsx`, `features/auth/components/MyStudiosPage.tsx`, and whatever §8 3.5 shows sends them to sign-in;
    - their tests; `frontend.md`; Help and the manual (§8 3.6).
- **Not** `GoogleSignInButton.tsx` (GOOGLE-BUTTON-INVISIBLE's). **Not** `RegisterStudioOwnerCommand.cs`, `IdentityService.cs`, the JWT or session code, the sign-up page, `registerCopy.ts`, `index.css` beyond the comment.
- No migration, no new package. No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching (RTK Query owns requests; browser side effects are the approved exceptions). A dynamic `import()` of Help text is a code load, not a data fetch.
- **Types:** TypeScript strict, no `any`. Explicit C# types, no `var` for non-obvious types.
- **Backend:** no business logic in endpoints (MediatR + FluentValidation). Every remaining endpoint keeps `.RequireAuthorization()` or its documented `AllowAnonymous`; remove any `AllowAnonymous` Exceptions row that only existed for `/studios/register`.
- **Logging:** Serilog structured logs only; no `console.log`. **Never log PII.**
- **Tests** ship with every change; mutation-check each new test (it fails with the fix taken out), and say how in the PR.
- **WCAG 2.2 AA** for anything on screen (the Help loading state: a visible "Loading help…" with `role="status"`; reduced motion respected).

## 6. Read first (live source at `6b060e88`, verified by Desktop)

**Step 1.** Code's query (SIGNUP-FIXES handoff, flag 4):
```sql
SELECT s.Id, s.Slug, s.CreatedAt FROM studios s
WHERE NOT EXISTS (SELECT 1 FROM aspnetusers u WHERE u.Email = s.OwnerEmail);
```
Its weakness, noted by Code: an owner who changed their email later shows up too. §8 1.1 tightens it.
- **How production has been read before:** a throwaway pod in the namespace with the connection string from the secret (`secretKeyRef`), parsed inside the pod, `MYSQL_PWD` exported in the pod, only the result coming back through `kubectl logs`, the pod deleted after (the `sq.sh` pattern, 4 Nov; it was written for `tattooos-staging`). kubectl from Code's PC has been blocked by the firewall allowlist before when Phi's IP changed (11 Nov, 2 Dec).

**Step 2.**
- `StudioEndpoints.cs`: the `/register` route sends `RegisterStudioCommand` and answers `Results.Created($"/api/v1/studios/{result.Id}", result)`.
- `RegisterUserValidator`: role `Must(r => ValidRoles.Contains(r, …))` with "Role must be one of: client, owner."; `StudioId` required `When(Role == "owner")`.
- `RegisterOAuthUserValidator`: `AllowedRoles = ["client", "owner"]`, "Role must be 'owner' or 'client'."
- `RegisterUserHandler` and `RegisterOAuthUserHandler` each have an `if (… Role == "owner")` branch that checks the studio's `OwnerEmail` (with `IgnoreQueryFilters`, listed in the approved table).
- `RegisterSoloArtistHandler`: `CreateUserAsync(…)` first, then `db.Studios.Add`, `db.Subscriptions.Add`, hours, `await db.SaveChangesAsync(ct)`, with **no** delete if the save throws.
- **Callers of the old path** (Code's flag 2):

  | Old route | Still called by |
  |---|---|
  | `POST /studios/register` | Tabs still showing the old page. Code: the unused `registerStudio` in `studiosApi.ts` (exported in `studios/index.ts`), and the handler's, referral and web-address tests |
  | `POST /auth/register` with role `owner` | `e2e/staging-admin/admin-flows.spec.ts` (around line 72–85: `api.post` to `/api/v1/studios/register` with `nipt: NIPT`, then `/api/v1/auth/register`) |
  | `POST /auth/oauth/register` (owner) | No page. The unused `oauthRegister` in `authApi.ts` |

- `ClientRegisterPage.tsx` line ~90 calls `registerUser({ … role: "client" })`: keep working.
- `architecture.md` Feature Module Map row 53 and the Decisions Log entry of 2026-12-20 both say the old routes "stay … until a later PR removes the owner path": update both.

**Step 3.**
- **`narrow-screens.spec.ts`, the test at line 112** ("2.5.8: the Show archived switch answers a pointer…"): goes to `/clients` and measures the switch's box at once; since #711 the client list sometimes arrives after the measure and moves the switch 32 px. Wait for a client's name (a seeded client of that test's fixture) before measuring.
- **Comments:** `index.css` ~354 "Public ink: Home and Discover in the After Hours ink (REDESIGN-INK, 2026-12-18)"; `PublicThemeScope.tsx` says the same. The ink theme is now also on `/register` (#720).
- **Help text:** `helpContent.ts` exports `HELP_ARTICLES` and `FAQ_ITEMS`, imported statically by `help/components/HelpArticleView.tsx`, `help/components/HelpMenu.tsx` and `search/components/QuickSearch.tsx` (Code: about 280 KB raw in the first script). Tours (`help/tours/*.ts`) may import it too: check.
- **Leaving:** `DeleteAccountSection.tsx` line ~52 calls `navigate("/")` after deleting; `MyStudiosPage.tsx` line ~250 calls `navigate("/discover", { replace: true })` after leaving a studio. Both end on `/login?redirect=…` (Code compared old and new builds: unchanged by #711).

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
   - The live smoke on both hosts, every project: `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`. All pass (38 per host, or more if you add).
   - Plus each step's own checks (§8).
6. **Fail = revert and stop.**
   1. `revert/signup-cleanup-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert.
   3. **Stop the run.** Write the handoff with the failure and its evidence at the top.
   4. If the revert can't go green or deploy, say so at the top of the handoff and in `log.md`; try nothing else on production.
7. **Pass:** one `log.md` line per merge, then the next step.

## 8. Steps

### Step 1: ORPHAN-STUDIO-CHECK (production, read-only)

**1.1 The query.** A studio counts as orphaned when **no account holds its tenant claim** (that survives an owner's later email change, which the email join doesn't):
```sql
SELECT s.Id, s.CreatedAt, s.IsSolo, s.IsActive, s.IsPublished
FROM studios s
WHERE NOT EXISTS (
  SELECT 1 FROM aspnetuserclaims c
  WHERE c.ClaimType = 'tenant_id' AND c.ClaimValue = s.Id)
ORDER BY s.CreatedAt;
```
- **Check the table and column names** against the EF model snapshot before running (`AppDbContextModelSnapshot.cs`: the Identity claims table's name, the id column's type and format as stored). Adjust the SQL to the real names only; don't change what it selects.
- **Also run the count** of Code's email version (`SELECT COUNT(*) …` of the flag-4 query) and report both counts: the difference is owners whose email changed, or accounts whose claim is missing.
- **Never select** `Name`, `Slug`, `OwnerEmail`, `Nipt`, addresses or any user column.

**1.2 How.** The `sq.sh` pattern in §6, pointed at the **production** namespace, `SELECT` only, in a pod that is deleted after. Use a read-only database user if one exists; if not, say so in the result file.
- If kubectl can't reach the cluster (firewall allowlist) or no secret-in-pod route exists: **don't** look for another way. Write that in the result file, add a line to Phi's queue in the session file ("allow Code's IP for kubectl, or run the query yourself"), and go on to Step 2.

**1.3 Result** in `claude-shared\handoffs\orphan-studio-check-2026-12-21.md` (shared folder, not the repo): the two counts, then the ids with `CreatedAt`, `IsSolo`, `IsActive`, `IsPublished`, the pod name and when it was deleted, and a proposed next step per id. Ids stay out of the repo, PRs and `log.md` (the first 8 characters if one must be named there).

### Step 2: remove the old owner sign-up path, close the solo gap (backend + dead frontend calls)

**2.1 Remove `POST /studios/register`:** the route in `StudioEndpoints.cs`, `RegisterStudioCommand` and `RegisterStudioHandler`, `RegisterStudioValidator` (C3 keeps `NewStudio`, `RegisterStudioRequestValidator`, `RegisterStudioRequest`). Then `git grep -n "studios/register\|RegisterStudioCommand\|RegisterStudioHandler\|RegisterStudioValidator"` across the repo (code, tests, docs, scripts, `.http` files, Postman collections if any): every hit is gone or rewritten; list them in the PR. A hit outside §6's table: §3.

**2.2 `client` only on `/auth/register` and `/auth/oauth/register`:**
- `RegisterUserValidator`: role must be `client` ("Role must be 'client'. Studio owners sign up at /register."); the `StudioId`-for-owner rule goes.
- `RegisterOAuthUserValidator`: the same; `AllowedRoles = ["client"]`.
- Both handlers lose the owner branch. Any `IgnoreQueryFilters()` that served only that branch goes, **and its row in `architecture.md`'s IgnoreQueryFilters table goes too**.
- Tests: `role: "owner"` is refused (422) on both routes; `role: "client"` works as before (the existing client tests stay green unchanged).

**2.3 Solo delete-on-failure (C5)** in `RegisterSoloArtistHandler`: around `await db.SaveChangesAsync(ct)`, the same catch as `RegisterStudioOwnerHandler`: if the studio is not in the database, `DeleteUserAsync(userId, CancellationToken.None)` in its own `try/catch` (a failed delete: a warning with the user id and studio id only), then rethrow; if the studio is there, keep the account. If a small shared helper serves both handlers without changing the owner handler's behaviour, use it; otherwise copy, and say why.
- Tests: the save throws → the account is deleted, the exception comes out, no verification email; the save throws but the studio exists → the account is kept; the delete throws → the original exception still comes out. Mutation-check each.

**2.4 Move the old handler's tests (C4).** Make a table in the PR: each old test, and the owner-handler test that now covers its rule (existing or new). No rule left uncovered.

**2.5 Dead frontend calls:** `registerStudio` from `studiosApi.ts` and its export in `studios/index.ts`; `oauthRegister` / `useOauthRegisterMutation` from `authApi.ts`, if `git grep` shows no caller outside tests. `registerUser` stays (clients). Their tests go with them.

**2.6 The staging admin test** (`e2e/staging-admin/admin-flows.spec.ts`): create its studio and owner through `POST /api/v1/auth/register/studio-owner` (the same fixture values, `studio` and `password` in one body), then sign in as before. **After CD deploys Step 2, run the Staging admin checks** (`gh workflow run staging-admin-checks.yml --ref main`, "Staging admin checks") and put the run id and result in the handoff. It must pass.

**2.7 Live check, in addition to §7.5** (public, no sign-up): `POST https://app.tattooos.co/api/v1/studios/register` with an **empty JSON body** answers 404 (or 405), not 201/422. That's the only call this run makes to a sign-up route on a hosted site, and it can't create anything. Don't call `/auth/register`.

**2.8 Help (Step 2).** No user-visible change: the sign-up page already uses the new endpoint. Say so in the PR. No tour is affected.

**2.9 Docs.** `architecture.md`: row 53 and the 2026-12-20 Decisions Log entry say the owner path was removed on 21 Dec (with this PR's number); a Decisions Log line "2026-12-21 · Independent-artist sign-up deletes the account if its studio can't be saved (Phi)"; the AllowAnonymous and IgnoreQueryFilters tables lose any row that only served the removed code. `backend.md`: "Owners sign up only through `/auth/register/studio-owner`; `/auth/register` and `/auth/oauth/register` are for clients."

**2.10 PR title:** `fix(auth): remove the old owner sign-up path; clients only on /auth/register; solo sign-up leaves no account behind`.

### Step 3: SMALL-FIXES-21DEC, Help on demand, leaving lands on Discover (frontend)

**3.1 White bars beside Google's button:** moved to GOOGLE-BUTTON-INVISIBLE (§2 G4 there), which ran first. Nothing to do here; don't touch `GoogleSignInButton.tsx`.

**3.2 The flaky test.** Wait for a client's name before measuring (§6). Run the test 20 times locally (`--repeat-each=20`) before and after; report both counts.

**3.3 The two comments.** Say the ink theme covers Home, Discover and `/register` (and point at `PublicThemeScope` for the list, so the comment doesn't go stale again).

**3.4 Help on demand (C8).**
- Move `HELP_ARTICLES` and `FAQ_ITEMS` behind a dynamic `import()`: one small module (for example `help/loadHelpContent.ts`) that loads `helpContent.ts` once and caches the promise. `HelpMenu`, `HelpArticleView` and `QuickSearch` get the text through it; while it loads, they show "Loading help…" (`role="status"`), and on failure the same "A new version…/offline" handling the pages use (PAGES-ON-DEMAND's error screen or its words).
- **Quick search:** start the load when the search box first gets focus, so results are there by the first keystroke; until then, searches that need Help results wait for it, never show "no results" early.
- **Tours** that need the text load it the same way, or keep a static import if a tour runs before any user action and the gain would be lost: say which, and why.
- **Measure:** `pnpm build` before and after; the entry script's gzip size and the new Help chunk's, in the PR. `e2e/pages-on-demand.spec.ts` (or a new check beside it) fails if `helpContent` text gets back into the first script: pick two unique article strings.
- Tests: Help menu, an article page, and quick search each show the loading state, then the content; a failing import shows the error state; search typed before the load finishes still finds a Help article.

**3.5 Leaving lands on Discover (C7).**
- **Find the cause first:** why do `navigate("/")` (delete account) and `navigate("/discover", { replace: true })` (leave a studio) end on `/login?redirect=…`? Likely an auth guard or a 401 from a refetch racing the navigation, or credentials cleared after the navigate. Write the cause in the PR, with the file and line.
- **Delete account:** signed out, then on `/discover` (no redirect query).
- **Leave a studio:** the client stays signed in if they still have an account (they only left one studio), on `/discover`.
- Tests (component and one browser test with fake data): each flow ends on `/discover`, never on `/login`. Mutation-check against today's behaviour.

**3.6 Help sync (definition of done for this step).**
- `helpContent.ts`: find the articles on deleting your account and leaving a studio (`git grep -n -i "delete your account\|leave a studio\|leave the studio" frontend/src/features/help/helpContent.ts`); say you land on Discover. If an article says where you land and it's now wrong, fix it; if none says, add one sentence to each.
- The standalone manual (`frontend/public/user-manual/index.html`): the same sentences in the matching sections.
- Help loading: no article changes; the "Loading help…" state needs no Help article. Say so.
- Tours: if a tour step opens Help or search, check it still works with the loading state; otherwise "no tour change, because …" in the PR.

**3.7 Live check, in addition to §7.5:** on both hosts, the entry script no longer contains the two Help strings from 3.4 (fetch it and `grep -c`, expect 0).

**3.8 Docs.** `frontend.md`: Help text is loaded on demand through `loadHelpContent`; never import `helpContent.ts` statically from eager code. `architecture.md`'s "In-App Help Menu" section: the same, one line.

**3.9 PR title:** `fix(frontend): Help loads when opened; leaving lands on Discover; steadier narrow-screens test`.

### Step 4: close

- **The handoff,** `claude-shared\handoffs\code-to-desktop-signup-cleanup-2026-12-21.md`, with:
  - any stop or revert at the top;
  - Step 1's two counts (the ids stay in the result file);
  - per step (2–3): the PR, merge sha, CI/CD runs, live check output, mutation checks, the Staging admin checks run;
  - the tests-moved table (2.4), the removed-hits list (2.1);
  - the cause found in 3.5; the sizes from 3.4; the flaky test's before/after counts.
- **A session file for Desktop** with the board changes (ORPHAN-STUDIO-CHECK, REMOVE-OLD-OWNER-CALLS, SOLO-SIGNUP-CLEANUP, SMALL-FIXES-21DEC, HELP-TEXT-ON-DEMAND, LEAVE-LANDS-ON-SIGN-IN), Phi's queue, and README facts.
- **Evidence** in `claude-shared\handoffs\signup-cleanup-evidence-2026-12-21\`.
- **`log.md`:** one line per merge, one per revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **One sign-up path per kind of account.** A public API that can create a tenant with no owner is a known spam and data-integrity gap in self-serve B2B SaaS; removing it is the usual hygiene once the new path is live. Not compared product by product this run.
- **Help that loads on use** is the common pattern for in-app help widgets (they load their content when opened). An engineering norm; not measured against the benchmark set.
- **After leaving, the public discovery page** is a reasonable landing for a marketplace-style product (Phi's choice); landing on a sign-in form right after deleting an account reads as an error.
- **Platform admin:** the orphan check is a read-only admin data check; nothing changes for the admin screens.

## 10. Final self-check, then the deliverables

- [ ] Step 1 done or its blocker written down; nothing on production changed; no name, email, slug or address left production.
- [ ] Steps 2–3 merged in order (none left open), each: CI + CodeQL green, no `--admin`, CD green on both environments, live check passed; Staging admin checks passed after Step 2.
- [ ] `git diff 6b060e88..main --stat`: only the files §4 allows per step, their tests, Help, the manual, `architecture.md`, `backend.md`, `frontend.md`, and `docs/claude/` (this prompt).
- [ ] No migration, package, `any`, `var` for non-obvious types or `console.log`. No new `IgnoreQueryFilters()` or `AllowAnonymous`.
- [ ] Clients still sign up (the client tests unchanged and green).
- [ ] No accessibility, reflow or behaviour assertion loosened; no test skipped; no `waitForTimeout` added. Every new test mutation-checked.
- [ ] Help sync as 3.6 says, with each "no change" reason in the PR.

**Deliverables:**
- **The two PRs, merged**, and Step 1's result file.
- **This prompt**, committed in Step 2 as `docs/claude/overnight-prompt-signup-cleanup-2026-12-21.md` (copy it from the shared folder into the worktree).
- **The handoff, the session file, the evidence folder.**
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run SIGNUP-CLEANUP after OAUTH-ERROR-HIDDEN has finished: read and follow
claude-shared\handoffs\desktop-prompt-signup-cleanup-2026-12-21.md from §0 to the end. Base: main as
OAUTH-ERROR-HIDDEN left it. Work in a fresh worktree from origin/main for each step.

My go, for this run only: Step 1 (one read-only query on PRODUCTION, through a throwaway pod that is deleted after:
studios with no owner account, ids and counts only, nothing changed; if kubectl can't reach the cluster, write that down
and go on), Step 2 (remove POST /studios/register and the owner role on /auth/register and /auth/oauth/register,
clients keep signing up there; independent-artist sign-up deletes the account if its studio can't be saved; move the
staging admin test to the new endpoint and run Staging admin checks after the deploy), and Step 3 (the flaky narrow-screens test, two comments, Help text loaded when Help opens, and after deleting an
account or leaving a studio people land on Discover), in that order, Steps 2 and 3 each as its own PR, without asking
me. Every PR ends MERGED, not open: merge each to main when CI and CodeQL are green, let CD deploy it to production and
staging, and run the live check on https://tattooos.co and https://app.tattooos.co (public pages, read-only, no
sign-in, never submit a sign-up form; the one call allowed is Step 2's empty POST to the removed route). If a live check
fails, revert that merge, confirm the revert is live, and stop. Stop as well if a step stays red after three fix
rounds, a new code-scanning alert appears, another caller of the old owner path turns up, or a migration, new package,
or nginx, Dockerfile, k8s or workflow change turns out to be needed. Everything else in the prompt's do-not-touch list
and constraints still applies. Write the handoff at the end, whatever happens.
```
