# Overnight prompt: OWNER-DASHBOARD, the owner's home, header, sidebar and account menu, plus a light/dark switch (21 Dec 2026)

| | |
|---|---|
| Date | 2026-12-21, written by Claude Desktop |
| Requester | Phi. Form "Owner dashboard: 7 decisions, 21 Dec" (claude.ai artifact `77959da8`), saved 03:27 Paris: **numbers "Draft four"** · **share step "Add it"** · **cookie "Ask, restyle"** · **sidebar "Both"** · **menu "Plus theme"** · **when "After cleanup"** · **words "Ship now"**. Copy: `claude-shared\landing-page\forms\decisions-2026-12-21-owner-dashboard.html` |
| Origin | Desktop's UI/UX audit of `/dashboard` (21 Dec, 03:07) and its design draft, claude.ai artifact `21008580` "Owner dashboard, fixed: audit draft" (boards: before, a new studio, a busy day with sample data, the account menu, phone). Phi can open it; this prompt is complete without it, and **where the draft and this prompt differ, this prompt wins** (§2 D10). |
| Mode | **Fully autonomous, no user present.** Three PRs in order, each **merged** to `main` when green, deployed, and checked live before the next (§7). **The run ends with every PR merged**, not open. |
| Base | **`main` after SIGNUP-CLEANUP and OLD-BUILD-FILES** (Phi: "After cleanup"). Desktop read the code at `e4bcea9d`. |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on a hosted site. The signed-in screens are checked in the browser tests with fake data. |

## 0. Before you start

```bash
git fetch origin
git log --oneline e4bcea9d..origin/main   # expect SIGNUP-CLEANUP's and OLD-BUILD-FILES's merges. Anything touching a file in §6:
                                          # re-read it on origin/main and follow the live code; say so in the PR.
gh pr list --state open                   # no run's PR open on the files in §4
```

- **SIGNUP-CLEANUP and OLD-BUILD-FILES must have ended** (handoffs written, no PR of theirs open). If either ended with a revert that is live and green, carry on. If production is unhealthy, don't start: say so at the top of the handoff and stop.
- **Worktree:** a **fresh worktree from `origin/main`** for each step.
- Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.
- **Dependabot PRs:** leave them alone.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | `feat/dashboard-data-2026-12-21` | **Backend:** the revenue summary gives a period total and payment count; a new setup step, "Share your booking page", with its own state (one nullable column) | Nobody yet (Step 2 shows them) |
| 2 | `feat/owner-dashboard-2026-12-21` | **The owner's home and the signed-in shell:** a row of four numbers; the setup checklist redone (progress bar, To do / Review labels, default hours shown, finished steps folded, "Hide for now", the booking-page step); one empty-state style; copy and spacing fixes; header icons; Owner switch and avatar restyled; sidebar tidied; the account menu rebuilt; the cookie bar in the app's colours | Owners first; the header, avatar, account menu and cookie bar for every signed-in role |
| 3 | `feat/color-scheme-switch-2026-12-21` | **A light/dark switch:** "Device" (today's behaviour), "Light" or "Dark", in the account menu, remembered on this device | Everyone signed in; it also holds on public pages in that browser |
| 4 | — | Close: handoff, session file, log | — |

About 7 to 10 hours.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| D1 | **Four numbers at the top of the owner's home:** **Revenue today** (with the payment count), **Deposits due, next 7 days** (the existing unpaid-deposit count), **Requests waiting** (requests with no artist + bookings waiting for confirmation), **Booked this week**. Each tile links to its page. They use the studio's day and currency, the same rules as Reports, Needs you and This week, so no number can disagree with the page it links to. | Form "Draft four" |
| D2 | **A sixth setup step, "Share your booking page"**, second in the list (after "Add your services"): the page's address, **Copy link**, and **QR code** (the existing QR download from Studio Settings). It counts as done once the owner has copied the link, downloaded the QR code, or pressed "Done". | Form "Add it" |
| D3 | **The cookie bar is restyled in the app's own colours, with a quiet button; its words don't change.** Legal is asked whether it's needed after sign-in (Desktop's note, §3). | Form "Ask, restyle" |
| D4 | **Sidebar:** "Conduct Reports" becomes **"Client conduct"**, inside **Manage studio** (with Studio Settings and Billing), and its open-reports count stays visible on the group while the group is closed. The **"My artist profile"** group goes; the Owner/Artist switch at the top already opens the artist pages. | Form "Both" |
| D5 | **The account menu** (§8 2.8): your name and email; the studio, your role and the plan with an upgrade link (owner); Your profile, Studio settings, Billing and plan (owner only); Help and guides, Keyboard shortcuts, Send feedback; **Theme** (Step 3); Change password, Change email, Signed-in devices; Log out last. **No language item** (the app is English-only). Items link to pages that exist; an item whose page doesn't exist is **left out, not built**. | Form "Plus theme" |
| D6 | **Theme switch: Device / Light / Dark**, stored in this browser (`localStorage`), Device by default. "Device" is exactly today's behaviour. This settles H65's two questions as Desktop recommended on 18 Dec: **remembered in the browser only** (no column, no endpoint), and **Home, Discover and sign-up stay dark** whatever the choice (`public-ink`, Phi's 18 Dec form). | Form "Plus theme"; H65 |
| D7 | **Ship the engineering wording**; Marketing polishes later. | Form "Ship now" |
| D8 | **Keep what already works:** `DayTimeline` (lanes, status shapes, the needle), `OwnerExceptions` (Needs you's groups, order, counts, "Show more"), `ThisWeek`'s dots/bars chart, the subscription banner, `OwnerBookingCapCallout`. This run changes their **empty states, copy and spacing only**, not their behaviour. | Desktop |
| D9 | **Sidebar arrows stay as they are.** Right when a group is closed, down when it's open: the standard disclosure pattern (Desktop's audit wrongly flagged it). | Desktop |
| D10 | **Corrections to the draft:** the checklist already shows "2/5 complete" (hidden behind the open menu in Phi's screenshot); keep a count. The draft's "busy day" chips are illustrative: `DayTimeline` stays. The draft's header lost the existing "Book appointment" button beside the date: it stays (§8 2.3). | Desktop |

## 3. Decisions to flag, not make

- **The cookie bar's wording and whether it's needed after sign-in:** Legal's (Desktop's note `claude-shared\handoffs\desktop-to-legal-cookie-notice-2026-12-21.md`). Don't change its words or hide it.
- **A plan line for studios on Free or a paid plan:** the account menu's plan row reads the subscription the dashboard already loads. If the plan's name isn't in any response the frontend can read today, show the status only ("Free", "Active", "Trial: 9 days left") and flag it; don't add an endpoint for it.
- **Keyboard shortcuts:** if no shortcuts page or dialog exists, leave the item out (D5) and list the shortcuts that do exist (Ctrl K / ⌘K) in the handoff as a candidate.
- **Theme on the server:** storing the choice per account (so it follows the person across devices) would need an endpoint and a column. Not in this run: flag it.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds:
  - the brand package, `SiteFooter.tsx`;
  - booking, payments, POK, billing logic, auth;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards and Vault.
- **The `[data-theme]` blocks in `index.css`: Step 3 only, selectors only.** Never a colour value (D6, §8 3.2). Step 2 may add the cookie bar to the after-hours selector list (§8 2.9) and nothing else there.
- **This run's exceptions, each only in its own step:**
  - **Step 1:**
    - `Pena_e_Arte.Contracts/Responses/RevenueSummaryResponse.cs` (two fields added);
    - `Pena_e_Arte.Application/Reports/Queries/GetRevenueSummaryQuery.cs` (the total and count only);
    - `Pena_e_Arte.Domain/Entities/Studio.cs` (one property);
    - `StudioConfiguration.cs`;
    - one migration;
    - `Application/Studios/Queries/GetSetupReadinessQuery.cs`, `SetupReadiness`;
    - a new `MarkBookingPageSharedCommand` beside `ConfirmStudioHoursCommand`;
    - `API/Endpoints/StudioEndpoints.cs` (one route);
    - their tests; `architecture.md`, `backend.md`, `database.md`.
  - **Step 2:**
    - `features/dashboard/**`;
    - `shared/components/HeaderActions.tsx`, `UserMenu.tsx`, `UserChip.tsx`, `ArtistModeSwitcher.tsx`, `CookieConsentBanner.tsx`;
    - the Help menu component (to take "Send feedback");
    - `layouts/OwnerLayout.tsx` (sections only);
    - the Conduct Reports page's owner heading and document title;
    - `features/studios/studiosApi.ts` (the new mutation and area key);
    - `features/studios/components/QrCodeSection.tsx` (only to share its download with the dashboard, no visible change in Settings);
    - `index.css` (the cookie bar's selector only, D3);
    - their tests; the owner tour; Help; the manual; `frontend.md`.
  - **Step 3:**
    - `index.css` (selectors of the dark blocks, `color-scheme`, the `dark` variant);
    - `main.tsx` (applying the stored choice before the first render);
    - `shared/components/TattooOSLogo.tsx`;
    - a small `colorScheme` module and hook;
    - `UserMenu.tsx` (the Theme item);
    - their tests; `accessibility.spec.ts`; Help; the manual; `frontend.md`.
- **Not** `DayTimeline.tsx`'s logic, `OwnerExceptions.tsx`'s groups and counts, `ThisWeek.tsx`'s chart, the admin's Conduct Reports inbox (`/platform/conduct-reports`), the artist's "Reports About Me", `SidebarNav.tsx`'s arrows (D9), the `public-ink` palette.
- **No new package.** **One migration** (Step 1, an additive nullable column). No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** RTK Query only; no `useEffect` for data fetching (browser side effects such as `localStorage`, `matchMedia` listeners and the clipboard are the approved exceptions).
- **Types:** TypeScript strict, no `any`. Explicit C# types.
- **Backend:**
  - no business logic in endpoints (MediatR);
  - FluentValidation per the codebase's rule (the new command follows `ConfirmStudioHoursCommand`'s precedent exactly; if that one has a validator, so does this);
  - tenant isolation through the global query filters, no new `IgnoreQueryFilters()`;
  - every endpoint `.RequireAuthorization("OwnerOnly")` as its neighbours.
- **Migration:** additive and nullable; safe with the old code running; `Down` drops it.
- **Logging:** Serilog structured; no `console.log`; never log PII.
- **Tests** ship with every change; mutation-check each new test, and say how in the PR.
- **WCAG 2.2 AA:**
  - text 4.5:1, non-text 3:1, in **both** schemes and in each forced scheme (Step 3);
  - focus visible;
  - targets at least 24px everywhere and **40px for the dashboard's buttons**;
  - status never by colour or shape alone;
  - reflow at 320px / 200% text;
  - reduced motion respected.

## 6. Read first (live source at `e4bcea9d`, verified by Desktop)

**`features/dashboard/components/DashboardPage.tsx`:**
- `main.mx-auto.max-w-7xl.space-y-8`. The header has an `h1` (the date, `clamp(2.125rem,3.4vw,3rem)`) and `day-summary` (`daySummaryLine(todayAppts)`), with a **"Book appointment"** button beside them.
- Then a `space-y-4 empty:hidden` block: `SubscriptionBanner`, `OwnerBookingCapCallout`, `SetupChecklist`.
- Then "Today by artist": `TimelineSkeleton` / error with "Try again" / **`day-empty`**, a second "No appointments today." with a primary **"Book Appointment"** and a ghost "View this week →" / `DayTimeline`.
- Then a grid, side by side from `page-lg` (1100px): `OwnerExceptions` | `ThisWeek`.
- `depositsDue` = `OwnerExceptions` group `UnpaidDeposit`'s `total` (comment: E05a, the same number as "Deposits not paid", cash promises left out, window `exceptions.windowDays ?? 7`). It's passed to `ThisWeek`, which shows "Unpaid deposits, next 7 days" and the number (`ThisWeek.tsx` ~105–108).
- `bannerConfig` uses raw Tailwind colours (`border-blue-500/30 bg-blue-500/10 text-blue-700 dark:text-blue-300` …): out of the theme's tokens.

**`ThisWeek.tsx:94`:** ``{bars ? `${plural(total, "appointment", "appointments")}.` : `${plural(total, "appointment", "appointments")}. One dot each.`}``

**`SetupChecklist.tsx`:**
- `COPY: Record<SetupAreaKey, AreaCopy>` for `Artists`, `Services`, `DepositRules`, `Hours` (`unreviewed: { note: "We've set opening hours for you. Check they're right.", cta: "Check hours", canConfirm: true }`), `PayModel` (`canConfirm: false`).
- `StateIcon`: `Check` / `CircleDashed` (warning) / `Circle`, all `aria-hidden`, with an `sr-only` state.
- The heading is "Studio setup" (`text-sm`), with `{doneCount}/{areas.length} complete`.
- Reviewed rows get `line-through`.
- Buttons are `size="sm" className="h-6 text-xs px-2"`; "They're right" calls `useConfirmStudioHoursMutation`.
- It filters areas to known keys (a newer server's unknown area is skipped safely).
- It returns `null` when all are done.

**Backend setup state:**
- `GetSetupReadinessQuery` builds `Facts(AnyArtist, AnyActiveService, AnyDepositRule, AnyHours, HoursReviewedAt, PayModelReviewedAt)` and returns areas in the order Artists, Services, DepositRules, Hours, PayModel.
- `ConfirmStudioHoursCommand` sets `studio.HoursReviewedAt ??= time.GetUtcNow().UtcDateTime`.

**Revenue:**
- `GET /api/v1/reports/revenue-summary?from&to` (`ReportEndpoints.cs:14`, `OwnerOnly`) → `RevenueSummaryResponse(List<MonthlyRevenuePoint> MonthlyTrend, List<ArtistRevenuePoint> PerArtist, string Currency = "", int ExcludedOtherCurrencyCount = 0)`.
- **No period total.** The query uses `RetainedAmount` (a refunded payment counts only what was kept), the studio's currency, and counts payments in other currencies as excluded. Summing `PerArtist` on the client could miss payments with no artist: don't.

**Booking page:**
- `QrCodeSection.tsx` links to `` `${SITE_URL}/s/${studio.slug}` `` (`SITE_URL = "https://tattooos.co"`, `shared/seo/siteRoutes.ts`) and downloads `<slug>-qr.png` from a QR query (`format: "png"`).

**Header and menu:**
- `HeaderActions.tsx`: a "Send feedback" icon button (`MessageSquareMore`, `aria-label="Send feedback"`), `HelpMenu`, `MessagesNavBadge` (`MessageCircle`), `NotificationBell`. It folds into a "More" menu on narrow headers.
- `UserMenu.tsx` is **shared by every role**: a custom dropdown `w-56 … rounded-md border bg-background shadow-md`, items Change password, Change email, Signed-in devices, a rule, Log out (all `text-muted-foreground`).
- `UserChip.tsx:26`: the avatar `rounded-full bg-primary text-primary-foreground`.
- `ArtistModeSwitcher.tsx`: the active side `bg-primary text-primary-foreground`.

**Sidebar (`layouts/OwnerLayout.tsx`):**
- `OWNER_SECTIONS` …, `{ label: "Studio", items: [{ label: "Conduct Reports", href: "/conduct-reports", icon: ShieldAlert, tourId: "owner-conduct-reports-nav" }, { id: "manage-studio", label: "Manage studio", children: [Studio Settings, Billing] }] }`.
- `withNavBadges(…, { "Conduct Reports": openConductReportCount })`.
- When the owner has an artist profile, a `"My artist profile"` section with `My Portfolio` (`/artists/<id>`) and `My Earnings` (`/earnings`).
- `SidebarNav.tsx:146–147`: `ChevronDown` when open, `ChevronRight` when closed, and `showBadge` handling.
- The Conduct Reports page: `ConductReportsPage.tsx:187,196` (title and heading "Conduct Reports" for owners, "Reports About Me" for artists).

**Cookie bar (`CookieConsentBanner.tsx`):**
- `role="region" aria-label="Cookie consent"`, `data-cookie-banner=""`, `fixed bottom-0 inset-x-0 z-50 border-t bg-background/95 backdrop-blur`.
- Rendered by `main.tsx` **beside the router, outside every theme wrapper**, so in the signed-in shell it gets the default palette, not After Hours.
- Its button is `<Button size="sm">` (default variant: the scope's primary, white in the default dark palette).
- `index.css` already gives it the ink palette on the ink pages through the `data-cookie-banner` hook.

**Themes (`index.css`):**
- Default tokens on `:root`, with dark values in plain `@media (prefers-color-scheme: dark) { :root { … } }` blocks (~159, ~189; the comment at ~147 explains why never a nested `@theme`).
- `[data-theme="after-hours"], body:has([data-theme="after-hours"]) > :not(#root), body:has([data-theme="after-hours"]) [data-sonner-toaster]` with its light set (~223), and the dark set in `@media (prefers-color-scheme: dark)` (~262).
- `[data-theme="public"]` (~318, dark ~340), `[data-theme="public-ink"]` (~377, dark in both schemes).
- Leaflet's dark rules follow `prefers-color-scheme`.
- **No theme switch exists:** no `ThemeToggle`, no `setTheme`.
- `TattooOSLogo.tsx:13,47`: "auto" follows `prefers-color-scheme` through a `<picture><source media="(prefers-color-scheme: dark)" …>`.
- Tailwind v4's `dark:` variant follows the media query by default (used by `bannerConfig` and others: `git grep -n "dark:" frontend/src`).

**Help:**
- `helpContent.ts`:
  - `owner-dashboard` (~1038), whose steps name "Studio setup", Today by artist, Needs you and This week, including "Under it, \"Unpaid deposits…\"";
  - the owner artist-mode article (~1174: "…My Earnings, and Conduct Reports…");
  - `owner-qr-code` (~1866);
  - `owner-conduct-reports` (~2812: "Open Conduct Reports from the nav.").
- The manual: `#owner-dashboard` (~2552), `#owner-setup-checklist` (~2629), `#owner-conduct-reports` (~4414).
- **The owner tour** (`help/tours/ownerTour.ts`):
  - a step on `[data-tour="owner-conduct-reports-nav"]` (~135);
  - `owner-dashboard-nav`, `owner-help-button`;
  - `owner-artist-mode-switch`, `owner-become-artist-cta`;
  - `owner-billing-nav` (already inside Manage studio, so the tour can open a group).

## 7. How each step ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, `pnpm test --coverage`, `pnpm test:e2e`) and CodeQL green.
   - Fix a red check, up to three rounds.
   - Still red after three rounds, or a new code-scanning alert: stop the run (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CD: production first, then staging; `gh run watch` both.
   - CD's guard job or a checkout failing to reach GitHub (connect error, 503) before any deploy step: re-run the failed jobs.
   - A failure in or after a deploy step (the migrate Job included): stop (7.6) without reverting by hand; report.
5. **Live check (public, read-only, no sign-in)**, within 15 minutes of CD finishing:
   - `/version.json` on `https://app.tattooos.co`, `https://tattooos.co` and `https://staging.tattooos.co` shows the merge commit; `/health` "Healthy".
   - The live smoke on both hosts, every project. All pass.
   - Plus each step's own checks (§8).
6. **Fail = revert and stop.**
   1. `revert/owner-dashboard-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD. Step 1's column stays after a revert (nullable, unused); don't write a down-migration by hand.
   2. Confirm `/version.json` shows the revert.
   3. **Stop the run.** Write the handoff with the failure and its evidence at the top.
   4. If the revert can't go green or deploy, say so at the top of the handoff and in `log.md`; try nothing else on production.
   - **Revert newest first.**
7. **Pass:** one `log.md` line per merge, then the next step.

## 8. Steps

### Step 1: the data (backend)

**1.1 Revenue total.**
- `RevenueSummaryResponse` gains `decimal PeriodTotal = 0` and `int PeriodPaymentCount = 0`, **at the end** (positional record; old callers keep compiling).
- `GetRevenueSummaryQuery` fills them for the **same `from`/`to` period and the same rules** as `PerArtist`: `RetainedAmount`, the studio's currency only, payments with no artist included.
- **A test proves `PeriodTotal` equals `PerArtist`'s sum plus the no-artist payments** for the same period, including a partly refunded payment and one in another currency (excluded, counted in `ExcludedOtherCurrencyCount` as today).
- The external API endpoint (`ExternalApiEndpoints.cs:53`) returns the same record: the two new fields appear there too. Say so in the PR; it's additive.

**1.2 The booking-page step (D2).**
- `Studio.BookingPageSharedAt` (`DateTime?`), configured in `StudioConfiguration`, plus a migration (`AddStudioBookingPageSharedAt`): additive, nullable.
- `MarkBookingPageSharedCommand` (no input), copying `ConfirmStudioHoursCommand`: the caller's studio through the tenant, `studio.BookingPageSharedAt ??= now`, idempotent.
- `POST /api/v1/studios/me/booking-page-shared`, `OwnerOnly`, 204. Its validator per §5.
- `GetSetupReadinessQuery`:
  - `Facts` gains `BookingPageSharedAt`;
  - a new area **`"BookingPage"`**, second in the list (after `Services`), state `Reviewed` when `BookingPageSharedAt` has a value, else `NotConfigured`;
  - its `ReviewedAt` field is `BookingPageSharedAt`.
- An open tab on the old frontend skips the unknown area (SetupChecklist's key filter), so Step 1 can deploy alone.
- Tests:
  - the command sets the date once (idempotent);
  - another studio's owner can't touch it (tenant);
  - readiness lists `BookingPage` second, with the right state before and after;
  - the endpoint answers 401/403 to a non-owner.
- Mutation-check each.

**1.3 Help (Step 1).** No user-visible change yet. Say so in the PR.

**1.4 Docs.**
- `database.md`: the column.
- `architecture.md`:
  - Feature Module Map: the setup-readiness row gains BookingPage; the reports row gains the totals;
  - Decisions Log: "2026-12-21 · Setup gains 'Share your booking page', done when the owner copies the link, downloads the QR code or presses Done (`BookingPageSharedAt`) (Phi)."
- `backend.md`: nothing unless a convention changes.

**1.5 Live check.** §7 only (public; the new routes need a signed-in owner).

**1.6 PR title:** `feat(dashboard-data): revenue summary gives a period total and count; setup gains a booking-page step`.

### Step 2: the owner's home and the signed-in shell (frontend)

**2.1 Page rhythm.**
- One gap between sections: **40px**.
- One gap from a section heading to its content: **12px**.
- All section headings the same size (`text-2xl font-semibold`), the setup card's heading included.
- The date `h1` drops to `clamp(1.75rem, 2.6vw, 2.25rem)` so it stops dominating.
- Measure the gaps in the PR (a browser test reading `getBoundingClientRect` between sections is enough).

**2.2 The numbers row (D1)**, right under the header, before the banners block. Four tiles in a `grid` (four columns from about 900px, two below, one at 320px / 200% text). Each tile is a link, with a label, the number and a short line under it:

| Label | Number | Line under it | Links to |
|---|---|---|---|
| Revenue today | `PeriodTotal`, formatted in the studio's currency | "N payments" / "No payments yet" | `/reports` |
| Deposits due | the existing `depositsDue` | "Next 7 days" (from `depositWindowDays`) | `/payments` (or where "Deposits not paid" leads today) |
| Requests waiting | `Unassigned.total + AwaitingConfirmation.total` from the exceptions response | "New requests show here" at 0, else "Oldest: …" if the response has it, else nothing | the Needs you section (`#needs-you`) |
| Booked this week | the week's count, by the same rule as `ThisWeek`'s total (no cancelled, no no-shows) | "Mon 21 – Sun 27" (studio days) | `/schedule` |

- "Revenue today" calls `revenue-summary` with the studio's today (the `ranges` the page already computes); add the RTK hook beside Reports' own.
- **Each tile has its own loading (a skeleton the size of the tile) and error state** ("Couldn't load" with a retry), never a 0 for a number that couldn't be read.
- **Move "Unpaid deposits, next N days" out of `ThisWeek`** (it's now a tile); `ThisWeek` keeps its chart.

**2.3 The header of the page.**
- Keep the date and the `day-summary` line, and keep **one** primary button beside them, renamed **"Book an appointment"** (sentence case).
- With no appointments today, the summary line reads "Nothing booked today." and the "Today by artist" empty state (2.5) **doesn't** repeat it or show a second primary button.

**2.4 The setup checklist (`SetupChecklist.tsx`).**
- **Heading** "Finish setting up" (`h2`, the section size), the line "**N of M done.**" plus a short reason ("Clients can book once your services are in." when Services isn't done), a **progress bar** (`role="progressbar"`, `aria-valuenow/min/max`), and a **"Hide for now"** button.
- "Hide for now" stores the choice per studio in `localStorage` (key with the studio id). While hidden, a one-line link "Show setup (N left)" takes its place. Wrap storage in `try/catch`; on failure it stays shown.
- **Open steps first**, in this order: Services, **BookingPage**, Hours, PayModel, Artists, DepositRules (whichever are open). **Finished steps fold** into one `<details>` line: "N done: Add your first artist, Set a deposit rule". No strike-through.
- **Each open step:**
  - a number in a circle;
  - the title;
  - **a text badge**: "To do" (`NotConfigured`) or "Review" (`DefaultUnreviewed`);
  - its note;
  - its buttons at **40px** high (`min-h-10`), wrapping under the text on narrow widths.

  The `StateIcon`s go (the badge says the state in words). Keep the `sr-only` state text in sync with the badge, or drop it if the badge is read.
- **Hours** (`DefaultUnreviewed`): the note shows the hours themselves, e.g. "We set these for you: **Mon–Fri, 09:00–18:00**. Weekends closed."
  - Read them from the studio hours the app already loads (find the query Studio Settings' hours card uses); format the days as ranges.
  - If they can't be read, keep today's note.
  - Buttons: **"Keep these hours"** (today's confirm mutation, its toasts) and **"Change hours"** (today's link).
- **PayModel:** note "Artists can't see their earnings until you set their rate."; button "Set pay model" (no confirm, as today).
- **BookingPage (D2):**
  - note "Put this link in your Instagram bio and messages so clients can book you.";
  - the address `tattooos.co/s/<slug>` in a read-only text field (selectable, with an `aria-label`);
  - **"Copy link"**: the clipboard, then the toast "Link copied" and `MarkBookingPageShared`; if the clipboard is refused, select the text and say "Press Ctrl C to copy";
  - **"QR code"**: the same download as `QrCodeSection`, then `MarkBookingPageShared`; share its logic, don't copy it;
  - a small **"Done"** link button: `MarkBookingPageShared` only.
- **The error state** keeps "We couldn't check your studio setup just now." with a 40px "Try again".
- Tests:
  - order;
  - badges;
  - fold;
  - hide/show and its storage failure;
  - hours shown and their fallback;
  - copy success and refusal;
  - the QR download marks it done;
  - unknown area keys still skipped;
  - the checklist disappears when all are done.

**2.5 One empty-state pattern** (a small `EmptyState` component in `features/dashboard`: icon in a circle, a bold line, a muted line, optional actions; left-aligned; a dashed 1px `--color-rule` border):
- **Today by artist:** "No appointments today" / "Book one yourself, or share your booking page so clients can." / "View this week" (secondary). The page's single primary button stays in the header (2.3).
- **Needs you** (`OwnerExceptions`' "Nothing needs you right now"): same pattern, left-aligned, same words.
- **This week at 0:** the line reads **"No appointments this week yet."** (no "One dot each."); the empty chart still shows the seven days.
- **This week above 0:** keep the count. Replace "One dot each." with a legend beside the chart that shows a dot and says "one appointment" (and for bars, "bars show the number"), linked to the chart by `aria-describedby`.

**2.6 Header icons (`HeaderActions.tsx`).**
- **"Send feedback" moves into the Help menu** as its last item (same `onFeedback`).
- The header keeps Help, Messages (with its unread count) and Notifications.
- The "More" fold for narrow headers keeps working.
- The owner tour's `owner-help-button` step still points at Help; if its text mentions feedback, keep it true.

**2.7 Owner/Artist switch and avatar.**
- `ArtistModeSwitcher`'s active side: **outlined** (`border border-primary bg-accent text-foreground`), not a filled primary.
- `UserChip`'s avatar: **neutral** (`bg-muted text-foreground`).
- Both for every role that shows them. Check contrast in both schemes.

**2.8 The account menu (`UserMenu.tsx`, every role; D5).**
- **Look:**
  - `bg-popover` (After Hours' surface), a stronger shadow that shows on dark (`shadow-xl` or a token), `rounded-md`, `w-72`;
  - items `text-foreground`, 40px high, icons 18px;
  - proper menu semantics (`role="menu"`/`menuitem`, arrow keys, Escape, focus return), or a Radix `DropdownMenu` if the codebase uses it elsewhere for menus.
- **Content, top to bottom:**
  1. the person's name and email;
  2. **owner:** a box with "<Studio> · Owner" and the plan (§3), with **Upgrade** when on Free or trialing (link `/billing/subscribe`). Other roles: their role and studio, as today's `context`;
  3. Your profile (if a profile page exists for that role; else leave out);
  4. **owner only:** Studio settings (`/studios/me`), Billing and plan (`/billing`);
  5. Help and guides (opens the Help menu or `/help`, whichever exists);
  6. Keyboard shortcuts (§3);
  7. Send feedback (same `onFeedback`; it may live both here and in Help);
  8. **Theme** (Step 3; not in this PR);
  9. Change password, Change email, Signed-in devices (as today);
  10. Log out, last, after a rule.
- An item whose page doesn't exist is left out (D5). List what you left out in the PR.
- Tests:
  - per role, the right items;
  - keyboard operation;
  - Escape returns focus to the chip.

**2.9 The cookie bar (D3).**
- In the signed-in shell it takes the After Hours palette: add `body:has([data-theme="after-hours"]) [data-cookie-banner]` to the after-hours selector lists in `index.css` (both the light and the dark block), exactly as `[data-sonner-toaster]` is. **Only that selector.**
- Its button becomes `variant="outline"`.
- **Words unchanged.**
- The bar must not cover content: give the signed-in shell's main area a bottom padding equal to the bar's height while it shows (a CSS variable set by the bar, or `scroll-padding`), so the end of every page can be scrolled into view.
- Tests:
  - the bar's background in the shell is the After Hours surface/background in both schemes;
  - the last section of the dashboard is visible above it at 1280×800 and 390×844.

**2.10 Sidebar (D4, `OwnerLayout.tsx`).**
- "Conduct Reports" moves into **Manage studio** as **"Client conduct"** (same href, same `tourId` `owner-conduct-reports-nav`), and the "Studio" section's direct entry goes.
- **Its open count:** the `withNavBadges` key becomes "Client conduct", and **the closed "Manage studio" group shows the count** (use `SidebarNav`'s `showBadge` for groups if it supports it; if not, add that in the smallest way). Test: an open report shows a count on the closed group and on the item when open.
- The owner's Conduct Reports page title and heading become "Client conduct" (the artist's "Reports About Me" and the admin's inbox stay).
- The **"My artist profile"** section goes. Its pages stay reachable through the Owner/Artist switch (Artist mode has My Portfolio and My Earnings: check `buildArtistSections`). Owners without an artist profile see no change.
- Tests: the owner nav order; no "My artist profile"; the artist mode still lists both pages.

**2.11 Sentence case** on every button and link this step touches ("Book an appointment", "View this week", "Keep these hours", "Change hours", "Hide for now", "Copy link", "QR code", "Set pay model").

**2.12 Banners on theme tokens.** `bannerConfig`'s raw colours become the theme's text tokens (`text-info-text`, `text-warning-text`, `text-destructive-text`, with a matching translucent border/background from the same tokens). A test checks their contrast in both schemes.

**2.13 Help sync (definition of done for this step).**
- **`helpContent.ts`:**
  - `owner-dashboard`:
    - the numbers row (what each counts, the window, where it links);
    - "Finish setting up" (the order, To do / Review, Hide for now and Show setup, the folded done steps);
    - the booking-page step (Copy link, QR code, Done);
    - the new empty states;
    - remove "Under it, \"Unpaid deposits…\"" (it's a tile now);
    - keywords: "revenue today", "deposits due", "requests waiting", "booked this week", "setup", "booking page", "share link", "qr".
  - `owner-qr-code`: one line, "The dashboard's setup also offers it while you're getting started."
  - `owner-conduct-reports`: "Open **Manage studio → Client conduct**"; the page is called Client conduct; the count shows on Manage studio.
  - The artist-mode article (~1174): drop "My artist profile" if it's mentioned; say My Portfolio and My Earnings are in Artist mode.
  - An article on the account menu (find the one on signed-in devices or password; add one sentence listing what the menu holds), for every role it applies to.
  - Where Help mentions "Send feedback" as a header icon, say it's in the Help menu and the account menu.
- **The manual** (`frontend/public/user-manual/index.html`): `#owner-dashboard`, `#owner-setup-checklist`, `#owner-conduct-reports` with the same changes; any SVG mock text that names "Studio setup", "Conduct Reports" or "My artist profile".
- **The owner tour** (`ownerTour.ts`):
  - the `owner-conduct-reports-nav` step now targets an item inside Manage studio; check the tour opens the group as it does for `owner-billing-nav`, and change its text to "Client conduct";
  - the dashboard step's text if it names "Studio setup";
  - any step about the feedback icon.
- **`frontend.md`:** the `EmptyState` pattern; the dashboard's numbers come from the pages they link to.

**2.14 Tests (in addition to those above).**
- Component tests for each tile's loading / error / zero / value.
- A browser test of the owner's home with fake data at 1440, 1024, 390 and 320 / 200%:
  - no horizontal scroll;
  - the 40/12 spacing;
  - the cookie bar not covering the last section;
  - axe clean in both schemes.

**2.15 Live check (in addition to §7.5):** public only. The new screens are signed-in; the browser tests are their proof.

**2.16 PR title:** `feat(owner-dashboard): numbers row; setup with a booking-page step; one empty state; header, switch, avatar, sidebar and account menu tidied; cookie bar in the app's colours`.

### Step 3: the light/dark switch (D6)

**3.1 The choice.**
- `localStorage` key `tattooos.colorScheme`: `"light"` | `"dark"`, absent = **Device**.
- A small module (`shared/theme/colorScheme.ts`):
  - `read()`, `write(choice)`, `apply(choice)`, which sets or removes `data-color-scheme` on `<html>` and `document.documentElement.style.colorScheme`;
  - a hook `useColorScheme()` returning `{ choice, effective }` (effective = light or dark, following `matchMedia('(prefers-color-scheme: dark)')` when the choice is Device, with a `change` listener).
- **`main.tsx` applies the stored choice before the first render.** Inline script in `index.html` only if the CSP allows it; otherwise `main.tsx`; say which.
- Every storage access in `try/catch`; failure = Device.

**3.2 CSS: the same values, new selectors** (`index.css`).
- Each dark set in a `@media (prefers-color-scheme: dark)` block must apply when **(device dark and no choice)** or **(choice dark)**, and must not apply when **(choice light)**:
  ```css
  @media (prefers-color-scheme: dark) { :root:not([data-color-scheme="light"]) <selector> { …dark values… } }
  :root[data-color-scheme="dark"] <selector> { …the same dark values… }
  ```
  For `:root` itself: `:root:not([data-color-scheme="light"])` and `:root[data-color-scheme="dark"]`. For the after-hours list, prefix each selector in the list.
- **No colour value may change.** **A unit test** parses `index.css` and checks that every forced-dark block's declarations equal its media twin's, one for one.
- **The light sets** (outside the media blocks) need no change: with `data-color-scheme="light"` the dark sets simply don't apply.
- **Tailwind's `dark:` variant:** redefine it so it follows the same rule (`@custom-variant dark` with the media query and the attribute, as in Tailwind v4's docs for manual dark mode). Every `dark:` utility then follows the switch.
- **Leaflet's dark rules** (`.leaflet-*` in the media block): the same treatment.
- **`public-ink`:** dark in both schemes already. Leave its values; it must look the same whatever the choice.
- `color-scheme` on `<html>`: `light`, `dark` or `light dark` (Device), so form controls and scrollbars follow.

**3.3 The logo.** `TattooOSLogo` "auto": its `<picture>`'s `media` can't see the attribute. Use `useColorScheme().effective` to pick the source when a choice is set, and keep the `<source media>` for Device (so first paint still matches the device). Tests for the three cases.

**3.4 The Theme item** in the account menu (D5), every role:
- "Theme", with a three-way choice **Device · Light · Dark**: a radio group inside the menu (`role="menuitemradio"`), or a small submenu;
- the current choice is checked;
- picking applies at once and is remembered;
- keyboard operable.

**3.5 Tests.**
- Unit:
  - the module (read/write/apply, storage failure);
  - the hook (Device follows `matchMedia` changes);
  - the CSS twin test (3.2);
  - the logo.
- **Browser (`accessibility.spec.ts`): four combinations:**
  - device light + choice dark;
  - device dark + choice light;
  - device dark + Device;
  - device light + Device.

  On the owner's home (fake data), one client page and `/login`: axe clean, the background and text tokens as expected (read `getComputedStyle(document.body).backgroundColor`), and the choice surviving a reload.
- A test that `public-ink` pages look the same under all three choices (same computed background).

**3.6 Help sync.**
- **`helpContent.ts`:** a new article for every signed-in role, "Choose light or dark":
  - where (account menu → Theme);
  - the three choices;
  - that it's remembered on this device and browser only;
  - that Device follows your phone or computer's setting;
  - that the public dark pages (Home, Discover, sign-up) stay dark.

  Keywords: "dark mode", "light mode", "theme", "appearance", "night".
- **The manual:** the same, in the section that covers the account menu (or a new short section linked from each role's).
- **Tours:** none; say why.

**3.7 Live check (in addition to §7.5):** on both hosts, `/login` (public, default scope) with `localStorage['tattooos.colorScheme']` set to `"dark"`, then `"light"`, in Playwright's browser (no sign-in): the page's background follows the choice. Screenshots into the evidence folder.

**3.8 Docs.**
- `frontend.md`: the switch, the attribute, the twin rule ("a new dark value goes in both blocks; the test enforces it").
- `architecture.md` Decisions Log: "2026-12-21 · Light/dark switch (Device/Light/Dark, per browser); dark sets now apply by media query or by `data-color-scheme`, values unchanged (Phi)."

**3.9 PR title:** `feat(theme): Device / Light / Dark switch in the account menu; dark palettes follow it, values unchanged`.

### Step 4: close

- **The handoff,** `claude-shared\handoffs\code-to-desktop-owner-dashboard-2026-12-21.md`, with:
  - any stop or revert at the top;
  - per step: the PR, merge sha, CI/CD runs, live check output, mutation checks;
  - the menu items left out (2.8) and why;
  - the plan-line flag (§3);
  - spacing measurements;
  - screenshots of the owner's home at 1440 and 390 in light and dark from the browser tests;
  - **the words for Marketing:** every new or changed string, in a table.
- **A session file for Desktop** with the board changes, Phi's queue, and README facts.
- **Evidence** in `claude-shared\handoffs\owner-dashboard-evidence-2026-12-21\`.
- **`log.md`:** one line per merge, one per revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Business numbers on the owner's home:**
  - Vagaro's Home can show today's and this month's revenue, with a projected total, beside the day's appointments and booking requests (vagaro.com, "Vagaro Home").
  - Fresha's performance panel shows sales, appointments, occupancy and client trends (Fresha help centre, "Access your Performance insights").
  - D1 brings the owner's home to that baseline with data the app already keeps. Not added: occupancy and projections (no data for them yet).
- **A setup checklist that reaches online booking:** Square's dashboard checklist walks a new business through hours, services and setting up online booking (fitsmallbusiness.com, "How to Set Up Square Appointments"; Square's guide). D2 adds the equivalent step.
- **A user-selectable theme** with a "follow the device" default is common in B2B SaaS. Measured against nothing here: Phi's choice.
- **Platform admin:** the shared header, avatar, account menu and theme apply to the admin layout too. Check `/platform` at 1440 in both schemes in the browser tests; no admin feature changes.

## 10. Final self-check, then the deliverables

- [ ] Steps 1–3 merged in order (none left open), each: CI + CodeQL green, no `--admin`, CD green on both environments (the migrate Job included), live check passed.
- [ ] `git diff <base>..main --stat`: only the files §4 allows per step, their tests, Help, the manual, the owner tour, the docs, and `docs/claude/` (this prompt).
- [ ] One migration (additive, nullable). No package, `any`, `console.log`, new `IgnoreQueryFilters()` or `AllowAnonymous`.
- [ ] No colour value changed in `index.css` (the twin test, plus `git diff` of the values).
- [ ] `DayTimeline`, `OwnerExceptions`' groups and `ThisWeek`'s chart behave as before (their existing tests unchanged and green).
- [ ] The numbers equal what their linked pages show (a test per tile).
- [ ] No accessibility, reflow or behaviour assertion loosened; no test skipped; no `waitForTimeout` added. Every new test mutation-checked.
- [ ] Help sync as 2.13 and 3.6 say, with each "no change" reason in the PR.

**Deliverables:**
- **The three PRs, merged.**
- **This prompt**, committed in Step 1 as `docs/claude/overnight-prompt-owner-dashboard-2026-12-21.md` (copy it from the shared folder into the worktree).
- **The handoff, the session file, the evidence folder.**
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run OWNER-DASHBOARD after SIGNUP-CLEANUP and OLD-BUILD-FILES have finished: read and follow
claude-shared\handoffs\desktop-prompt-owner-dashboard-2026-12-21.md from §0 to the end. Base: main as those two runs left
it. Work in a fresh worktree from origin/main for each step.

My go, for this run only: Step 1 (the revenue summary gives a period total and count; a "Share your booking page" setup
step with one additive nullable column, BookingPageSharedAt, and its owner-only endpoint), Step 2 (the owner's home: four
numbers, the setup checklist redone with the booking-page step, one empty-state style, the copy and spacing fixes; Send
feedback into the Help menu; the Owner switch outlined and the avatar neutral; Conduct Reports renamed Client conduct
under Manage studio with its count on the group, and the My artist profile group removed; the account menu rebuilt;
the cookie bar in the app's colours with its words unchanged), and Step 3 (a Device / Light / Dark switch in the account
menu, remembered in the browser; the dark palettes follow it with every colour value unchanged), in that order, each as
its own PR, without asking me. Every PR ends MERGED, not open: merge each to main when CI and CodeQL are green, let CD
deploy it to production and staging, and run the live check on https://tattooos.co and https://app.tattooos.co
(public pages, read-only, no sign-in). If a live check fails, revert that merge (newest first), confirm the revert is
live, and stop. Stop as well if a step stays red after three fix rounds, a new code-scanning alert appears, or it turns
out to need a new package, a second migration, a new anonymous endpoint, a colour value change, or an nginx,
Dockerfile, k8s or workflow change. Everything else in the prompt's do-not-touch list and constraints still applies.
Write the handoff at the end, whatever happens.
```
