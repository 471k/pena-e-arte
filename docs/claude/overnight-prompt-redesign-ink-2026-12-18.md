# Overnight prompt: REDESIGN-INK, the new look on Home, Discover, the owner dashboard and Today (18 Dec 2026)

| | |
|---|---|
| Date | 2026-12-18, written by Claude Desktop |
| Requester | Phi (decision form "TattooOS design draft: 11 decisions, 18 Dec", saved 13:28 Paris, all 11 answered; plus three answers in chat 14:30–14:40) |
| Origin | Design canvas "TattooOS next: futuristic design draft" (claude.ai artifact `ca14bceb`); its screens and every asset are in `claude-shared\handoffs\redesign-ink-2026-12-18\` |
| Mode | **Fully autonomous, no user present, non-stop.** Phi's go covers building, merging to `main` and the deploy that follows, phase after phase, under the merge and revert rule in §7. |
| Base | `b1515c59` (main = production = staging, 18 Dec 05:20) |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site in this run. |

## 0. Before you start

```bash
git checkout main && git pull --ff-only
git log -1 --format=%h        # expect b1515c59 or a descendant; if main moved, read what moved (git log b1515c59..main) before continuing
git status                    # clean; if not: git commit -am "chore: checkpoint before REDESIGN-INK"
```

Each phase starts from a fresh `main` on its own branch: `feat/redesign-ink-p<N>-<slug>-2026-12-18`. Work in a worktree
if another session is using the main checkout. Read §1 to §6 once, then run the phases in order without stopping, except
where §7 says stop.

Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test (Docker Hub,
packages.microsoft.com, Playwright browsers) are reruns, not code failures.

## 1. Goal

Ship the new design in four phases, each merged and live before the next starts:

| Phase | What ships | Who sees it |
|---|---|---|
| P1 | The **ink theme** for public pages, the new **Home** page and **Discover** in the ink theme, with the new art | Every visitor |
| P2 | **One-field search** on Home and Discover: understands style, artist and city in English and Albanian, shows what it understood as removable chips, suggests while typing, and a "no results" state with ways forward | Every visitor |
| P3 | The **owner dashboard**: today as one lane per artist with five shaped statuses and a now-needle, "Needs you" and "This week" side by side, a list layout on phones | Owners |
| P4 | The artist's **Today**: a now-line with the needle, the current session as the main card, past and later sessions compact | Artists (and owners in artist mode) |

The design reference is the nine HTML screens in `claude-shared\handoffs\redesign-ink-2026-12-18\screens\` (open them in
a browser; `README.md` there explains each file). **They are pictures, not code to copy:** build with the app's own
components, tokens and Tailwind classes. Where a screen and this prompt disagree, this prompt wins.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| D1 | **Brand decision D3 is reversed for Home and Discover only.** They get the After Hours ink, ivory and violet look. Every other public page (Features, Pricing, FAQ, Contact, legal pages, use-case pages, studio and artist portfolios, sign-in, sign-up, payment result, guest booking, 404) keeps today's `data-theme="public"` look in this run. | Form Q1 + chat |
| D2 | **Home and Discover are always dark**, also for visitors whose device is set to light. | Form Q2 |
| D3 | **The new art enters the repo as product images**, kept apart from the brand package: flash plates, the cut-out cartridge, the three moths, the dotwork texture. Brand master 1.0.0 stays uncommissioned (27 Nov D1 stands); no file under `frontend/public/brand/` changes. | Form Q3 |
| D4 | **Home keeps the 10 Dec "Before the ink" decisions:** the h1 in Bodoni through `--font-brand-display` (still one consumer, `HomePage.tsx`), and Marketing's confirmed lines: `HOME_EYEBROW` ("From idea to appointment") above the h1, `HOME_STUDIOS_DISPLAY` ("Before the ink.") and `HOME_STUDIOS_TAGLINE` in the For studios band, and `HOME_PLATE_CAPTION` ("The drawing is yours.") as a caption beside the cartridge from 900px. `HOME_PLATE_LABEL` and `HOME_PLATE_SERIES` (the plate's decorative strip) are retired with the framed plate. | Chat 14:40 |
| D5 | **"Studios near Tirana" and "Latest work" stay, with today's rules unchanged:** `HOME_NEARBY_MIN` 3, `HOME_NEARBY_MAX` 6, `HOME_LATEST_MIN` 12, radius constants in `homePage.ts`. Below the studio threshold, today's one-line invitation (`HOME_FIRST_STUDIOS_SENTENCE` + link to `/register`) stays. | Form Q7 |
| D6 | **The For studios band has one main button,** "Register your studio" → `/register`. "See how it works" (`/features`), "See pricing" (`/pricing`) and "FAQ" (`/faq`) become plain links in the same row. The separate "Features · Pricing · FAQ" nav under it is removed (it duplicated the links). | Form Q8 |
| D7 | **Build order:** Home first (P1), then search (P2), then the dashboard (P3), then Today (P4). | Form Q4 + chat |
| D8 | **Search understands Albanian** style and city words (e.g. "tatuazh japonez në Elbasan"), before the app is translated. The app's language stays English. | Form Q6 |
| D9 | **Ship engineering's wording now.** Every new string goes live as written here. Code writes a copy sheet for Marketing (§10) listing each new or changed string and the Albanian word list; Marketing corrects later in a copy-only PR. | Chat 14:30 |
| D10 | **Merge each phase when green, check production, revert and stop on a failed live check** (§7). | Chat 14:30 |
| D11 | **One-tap actions in "Needs you" are out of scope** (backlog). Keep today's Assign / Review / Open / cash-confirm actions exactly. | Form Q9 |
| D12 | **Timeline hours:** the studio has no opening hours in the model (`Pena_e_Arte.Domain` has none). The day view runs from the earlier of 10:00 and the hour of the day's first start, to the later of 20:00 and the hour after the day's last end, in the studio's zone (`useStudioZone`). | Desktop, recorded on the canvas |
| D13 | **Status shapes (P3, P4), the same everywhere:** Requested (`Pending`) = 2px dashed outline in the link colour, transparent fill; Confirmed = solid fill in the foreground colour with background-coloured text; Completed = 1px border-colour outline over the dotwork texture, name on a small background-coloured label; Cancelled = 1px dashed border-colour outline, name struck through, text "Cancelled" in muted; No show = 2px solid outline in `--color-warning-text`, a small "circle with a slash" icon and "No show" in the same colour. **Every block says its status in words** (visible text, or `aria-label` plus visible text in forced-colors mode). The word for `Pending` stays "Requested" (as `AppointmentStatusBadge` already says). | Canvas |

## 3. Decisions to flag, not make

- **The other public pages** in the ink theme (Features, Pricing, FAQ, legal, portfolios). Not in this run (D1). Note in
  the handoff anything that looked broken next to the new Home, for example the header switching look between pages.
- **The logo link target.** `BrandMark` links to `/discover`; the 10 Dec audit recommended `/`. Leave it; list it.
- **Marketing's wording** (D9): the sheet, not a decision.
- **A dashboard with more than 6 artists:** lanes stack; if it gets hard to use, propose a filter in the handoff. Don't build one.
- **The search suggestions endpoint is a new anonymous endpoint (§P2.3).** It's built with the mitigations in §P2.3. If
  CodeQL or a reviewer flags it, that's a §7 stop for that phase.

## 4. Do not touch

- `frontend/public/brand/**`, `TattooOSLogo.tsx`, `tattooOSLogoVariants.ts`, `TattooOSLogo.css` (brand package files; D3). Use the logo's existing `surface` prop only.
- The `[data-theme="public"]` and `[data-theme="after-hours"]` blocks in `frontend/src/index.css` (add a new block beside them; never edit theirs), and the four role layouts (`frontend/src/layouts/*Layout.tsx`): the signed-in shell, sidebar and header stay as they are.
- Every public page other than Home and Discover (D1), `PublicThemeScope.tsx` behaviour for those pages, `SiteFooter.tsx` links.
- Booking, payments, deposits, POK, billing, invoices, plans, subscriptions, auth, migrations. **This run needs no migration;** if you think it does, stop that phase.
- `OwnerExceptions` data rules: grouping, order, counts, `VISIBLE_PER_GROUP`, `CASH_PROMISE_AGED_DAYS`, the actions. P3 restyles and moves it; it doesn't change what it shows.
- `GetPortfolioFeedQuery`, `GetNearbyStudiosQuery` behaviour (P2 reuses them as they are).
- Legal texts. Vault, DigitalOcean, Hetzner, POK, Stripe, Cloudflare dashboards. No `--admin` merge. No code-scanning dismissal.
- `docs/user-manual.html` (the old copy; the served manual is `frontend/public/user-manual/index.html`).

## 5. Constraints (every run)

No new npm or NuGet packages (if one seems needed, stop that phase and flag it). No `useEffect` for data fetching: RTK
Query owns requests; the approved exceptions are browser side effects and debounce timers, as Discover's existing
keyword debounce. TypeScript strict, no `any`. Explicit C# types, no `var` for non-obvious types. No business logic in
endpoints: MediatR handler + FluentValidation validator for every new endpoint. Tenant isolation through EF Core global
query filters; the only `IgnoreQueryFilters()` allowed is the same cross-tenant public-read pattern
`GetPortfolioFeedQuery` already uses, and a new usage gets its row in architecture.md's IgnoreQueryFilters table. Every
endpoint has `.RequireAuthorization()` with the right policy, or `AllowAnonymous()` plus its row in the AllowAnonymous
Exceptions table in the same PR. Never log PII (tenant_id, user_id, request_id only; never a search text, name, email
or phone). Serilog structured logs only, no `console.log` in production paths. Tests ship with every change. WCAG 2.2
AA: text 4.5:1 (3:1 at 24px+), non-text 3:1, 44px targets on frequent controls (a project goal; the AA minimum is
24px with spacing, never call 44 a WCAG requirement), visible focus, 400% reflow / 320px with no sideways scroll,
`prefers-reduced-motion` respected, forced colors usable. Tokens, not raw hex in components: new colours go in the new
`index.css` block.

## 6. Read first (live source at the base, not from memory)

- `frontend/src/features/public/components/HomePage.tsx` (243 lines), `homeCopy.ts`, `homePage.ts`
  (`discoverSearchPath`), `PublicContentLayout.tsx` (sets `data-theme="public"`), `PublicPageHeader.tsx` (`BrandMark`
  renders `<TattooOSLogo variant="small" decorative />` with the default `surface="auto"`, which follows
  `prefers-color-scheme`), `StudioCard.tsx`, `PublicThemeScope.tsx`.
- `frontend/src/features/public/components/DiscoverPage.tsx` (598 lines): the URL params `q` / `where` / `style` / `tab`
  (`writeParams`, replace), the "What" input (Portfolio tab only, 400 ms debounce into `keyword`), the "Where" input
  with `handleLocationSearch` (Nominatim geocode), `ActiveTab` "portfolio" | "studios".
- `frontend/src/app/router.tsx` line ~188: `/discover` is wrapped in `<PublicThemeScope>`.
- `frontend/src/main.tsx` line 29: `<CookieConsentBanner />` renders beside the router, outside every page's theme wrapper.
- `frontend/src/index.css`: `@font-face` faces (DM Sans 400/500/600, Bodoni Moda 700), `--font-brand-display`
  (pinned by `shared/__tests__/typography.test.tsx`), the `[data-theme="after-hours"]` light/dark blocks (the exact
  palette values to reuse), the `[data-theme="public"]` block with `--home-plate-*`, the Sonner variables.
- `frontend/src/features/dashboard/components/DashboardPage.tsx` (395 lines: `SubscriptionBanner`,
  `OwnerBookingCapCallout`, `SetupChecklist`, `OwnerExceptions`, three `StatCard`s, `TodaySection`; the two appointment
  queries for today and the 7-day window; `useStudioZone`, `studioRanges`), `OwnerExceptions.tsx` (308 lines).
- `frontend/src/features/today/components/TodayPage.tsx` (130), `TodaySessionCard.tsx` (133), `SessionPreparation.tsx`.
- `frontend/src/features/appointments/appointment.types.ts` (`AppointmentStatus`: Pending, Confirmed, Cancelled,
  Completed, NoShow; `AppointmentResponse`: `artistId`, `date`, `endDate`, `status`, `clientName?`, `serviceName?`,
  `tattooDescription?`, `depositStatus`, `readiness`), `AppointmentStatusBadge.tsx` (Pending → "Requested").
- `Pena_e_Arte.Domain/Services/AppointmentReadiness.cs`: the four requirements, in order `DepositPaid`, `IntakeForm`,
  `ConsentForm`, `ReferenceImage`.
- `Pena_e_Arte.Application/Public/Queries/GetPortfolioFeedQuery.cs` (the public cross-tenant read pattern, the
  `ListedOnDiscover` exclusion, the `Search` match on style, artist first/last name and specializations),
  `GetNearbyStudiosQuery.cs` (`s.IsActive && s.IsPublished && s.ListedOnDiscover`),
  `Pena_e_Arte.API/Endpoints/PublicEndpoints.cs` (`AllowAnonymous().RequireRateLimiting("public-read")`).
- `frontend/src/shared/constants/tattooStyles.ts` (`TATTOO_STYLE_OPTIONS`, mirrored from the domain's `TattooStyle.All`).
- Tests that pin today's behaviour: `features/public/__tests__/HomePage.test.tsx`, `DiscoverPage.test.tsx`,
  `PublicThemeScope.test.tsx`, `features/dashboard/__tests__/DashboardPage.test.tsx`, `OwnerExceptions.test.tsx`,
  `features/today/__tests__/TodayPage.test.tsx`, `shared/__tests__/typography.test.tsx`,
  `layouts/__tests__/afterHoursTheme.test.ts`, `e2e/accessibility.spec.ts`, `e2e/public-pages-reflow.spec.ts`,
  `e2e/public-page-breakpoints.spec.ts`, `e2e/narrow-screens.spec.ts`, `e2e/brand-master.spec.ts`. Update what a phase
  changes on purpose; never weaken an accessibility assertion to make it pass.
- Help: `frontend/src/features/help/helpContent.ts` articles `owner-dashboard`, `artist-today`, `owner-discover-listing`,
  `faq-not-on-discover`, `legal-documents`; manual `frontend/public/user-manual/index.html` sections `guest-home`,
  `guest-discover`, `guest-portfolio-feed`, `owner-dashboard`, `artist-today`; tours `ownerTour.ts` step 1 (body
  "Starts with what needs you… Then today's and this week's appointments."), `artistTour.ts` step 1.

## 7. How every phase ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend: lint, `pnpm build`, `pnpm test --coverage`, `pnpm test:e2e`) and CodeQL
   green. A red check you can fix: fix it (up to three rounds). A download failure: rerun. Still red after three rounds,
   or a new code-scanning alert (even a false positive): **stop the run** (§7.6).
2. **Up to date.** If `main` moved since the branch started, merge `main` in and wait for green again. Never rebase a
   pushed branch.
3. **Merge.** `gh pr merge <n> --merge --delete-branch` (merge commit, as every PR in this repo). Never `--admin`.
4. **Deploy.** CI on `main` triggers CD, which deploys **production first, then staging**. `gh run watch` both. CD red: stop (§7.6) without reverting by hand: report.
5. **Live check (public, read-only, no sign-in)**, within 15 minutes of CD finishing:
   - `curl -s https://app.tattooos.co/version.json` shows the merge commit (and the same for `https://tattooos.co/version.json` if it serves one).
   - Fetch `/` on both hosts and the single `/assets/index-*.js` and `/assets/index-*.css` they reference; the phase's
     marker strings (listed per phase) are in the bundle.
   - **P1 and P2 only:** run the live smoke suite (`frontend/e2e/live-public/`, created in P1, §P1.6) against both hosts:
     `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`.
   - **P3 and P4:** bundle markers only (signed-in pages; no sign-in on hosted sites in this run).
6. **Fail = revert and stop.** If any step of 5 fails: open `revert/redesign-ink-p<N>` with `git revert -m 1 <merge sha>`,
   PR, wait for green, merge, watch CD, confirm `/version.json` shows the revert and `/` is the previous page. Then
   **stop the whole run**: don't start the next phase. Write the handoff (§10) with the failure, its evidence and the
   revert's PR. If the revert itself can't go green or deploy, stop and say so at the top of the handoff and in
   `log.md`; don't try anything else on production.
7. **Pass = log and continue.** One `log.md` line per merge, then the next phase from a fresh `main`.

## 8. Phases

### P1: the ink theme, Home and Discover (one PR)

**P1.1 Assets.** Copy from `claude-shared\handoffs\redesign-ink-2026-12-18\assets\` into the repo:
`home/flash/*` → `frontend/public/images/home/flash/`, `home/cartridge-cutout-{800,1254}.webp` →
`frontend/public/images/home/`, `home/how/*` → `frontend/public/images/home/how/`, `ui/dotwork-{ivory,ink}.webp` →
`frontend/public/images/ui/`. Don't copy `brand-and-fonts/` (already in the repo) or `source/`. Keep
`engraved-plate-*.webp` (still referenced by the manual's history; remove only if nothing references them, and say so).
Add a short `frontend/public/images/home/README.md`: what each file is, that they're product images (not brand package),
drawn 18 Dec 2026 by Claude Desktop for TattooOS, and the needle-tip position of the cut-out (x 16.27 %, y 78.63 %).

**P1.2 The ink scope** in `frontend/src/index.css`, a new block after the public one, never editing the others:
`[data-theme="public-ink"]`, plus `body:has([data-theme="public-ink"]) > :not(#root)` and
`body:has([data-theme="public-ink"]) [data-sonner-toaster]`, exactly as the existing scopes reach overlays. Values: the
After Hours **dark** set, with the page background `#120F15` (the plate ground), surface `#211D26`, foreground
`#F5F1E8`, muted foreground `#BBB3C4`, border/input `#877A93`, rule `#514758`, primary `#863BFF` (hover `#7130DC`,
foreground `#FFFFFF`), ring and link `#CBB6F3`, accent `#332A40`, and a paper pair for the ivory sections:
`--color-paper: #F5F1E8`, `--color-paper-foreground: #19161D`, `--color-paper-link: #6430A8` (register the two new
names in `@theme` with neutral defaults so utilities exist). Set `color-scheme: dark` and `color` on the scope. **No
`prefers-color-scheme` block for this scope (D2).** Measure every pair you use with the WCAG formula and write the
ratios in a comment, as the other blocks do; `afterHoursTheme.test.ts`'s pattern gives the test.

**P1.3 Scope wiring.** `PublicContentLayout` gets a prop `theme?: "public" | "public-ink"` (default `"public"`); Home
passes `"public-ink"`. `PublicThemeScope` gets the same optional prop; `router.tsx` passes `"public-ink"` for
`/discover` only. The cookie banner (rendered from `main.tsx`, outside both) must take the ink colours whenever a
`public-ink` page is mounted: extend the new block's selector to reach it (give its root a stable
`data-cookie-banner` attribute if it has none) and test it. **The logo:** inside `public-ink`, `BrandMark` must render
the lockup with `surface="dark"` in both colour schemes; add a `surface` prop to `BrandMark` (default `"auto"`) and pass
it from the header when the page is ink. A test fails if the ink header ever renders the `-on-light` file.

**P1.4 Home** (`HomePage.tsx`, `homeCopy.ts`), following `screens/Main.html` and `screens/HomePhone.html`:
- Hero on the ink ground, full width inside the wide container: `HOME_EYEBROW` (13px, 500, uppercase, tracking
  0.15em, muted), the h1 in `font-brand-display` 700 at `clamp(2.875rem, 6vw, 5.5rem)`, line-height 1.02, tracking
  -0.02em, `text-wrap: balance`, max about 7.4em wide; `HOME_SUBLINE` muted, 17–20px; the search form; the submit
  button (primary, min-height 60px). **The search form in P1 keeps today's two fields** ("Style or artist", "City",
  same names `q` and `where`, same `discoverSearchPath`) restyled as two borderless inputs over one 2px foreground rule
  (`screens/Search.html` shows the rule). P2 replaces them with one field.
- **The cartridge:** `cartridge-cutout-{800,1254}.webp` (`srcset`, `sizes`), `alt=""`, decorative, positioned so the
  needle tip lands on the right end of the search rule. From 900px: image size `clamp(620px, 65vw, 936px)`, its left
  edge at `100% - 16.27 %` of its width from the rule's right end and its top at `-78.63 %` of its height from the
  rule (the screen's CSS: `.cart`, `.cart img`). Below 900px: the image (404px) sits above the h1 with the tip on a 2px
  rule across the page, as `HomePhone.html`. One entrance: the image slides in from the left over 1.5 s while the rule
  draws from 70 % to full width (`ride` and `draw` keyframes); none under `prefers-reduced-motion`. The image never
  covers text or the header (`pointer-events: none`, below the form in z-order); at 400 % zoom it hides if it would.
  `HOME_PLATE_CAPTION` as a Bodoni 23px caption at the hero's bottom right from 900px, hidden below.
- **Browse by style** on the paper ground: the h2, an "All styles" link (`/discover`), then a grid of eight tiles (4
  columns from 900px, 2 below), separated by 1px ink lines, each a link to `/discover?style=<value>` holding the flash
  image (`flash/<value>-{480,900}.webp`, `alt=""`) and the style label (17–22px, 600). A tile's hover/focus shows a 10px
  violet bar sliding in along its top edge (`transform`, none under reduced motion); focus ring inset `#6430A8`.
- **Studios near Tirana** and **Latest work**: same queries, thresholds and fallbacks (D5), restyled on the ink ground
  (`screens/Main.html`): h2 + "See all studios" / "See more work" links right-aligned; `StudioCard` restyled for ink
  (cover on paper, name 20px 600, city · distance, artists, rating or "No reviews yet"); photos in a grid on paper
  tiles. `StudioSkeleton` kept for loading.
- **How booking works:** three steps, each the moth (`how/stencil|line|shade-{640,1280}.webp`, `alt=""`), then
  "1. Find a studio" etc. as h3 and the line under it. Split `HOME_HOW_STEPS` into a heading and a line per step
  (new constants `HOME_HOW_STEP_TITLES` and `HOME_HOW_STEP_LINES`, same meaning as today: "Find a studio" / "Browse
  portfolios and styles near you."; "Send a booking request" / "Choose an artist and a time, and describe your idea.";
  "The studio confirms within 24 hours" / "If it takes deposits, you can pay yours as soon as you send the request.").
  The images are at most 220px wide below 900px.
- **For studios band** on the primary violet `#751FFF` (white text: 6.18:1): h2 = eyebrow "For studios" + Bodoni
  `HOME_STUDIOS_DISPLAY`; `HOME_STUDIOS_TAGLINE`; `HOME_STUDIOS_SENTENCE`; the three `HOME_STUDIOS_BULLETS` with a check
  icon; one ink button "Register your studio" (new constant `HOME_STUDIOS_REGISTER_ACTION`) → `/register`, then links
  `HOME_STUDIOS_ACTION` → `/features`, `HOME_STUDIOS_PRICING_ACTION` → `/pricing`, "FAQ" → `/faq` (D6). Focus ring
  white inside the band. The old `nav aria-label="For studios"` row goes.
- The footer and the cookie banner on the ink ground. The page has one h1; every section keeps its `aria-labelledby`.

**P1.5 Discover in ink.** Only the theme and the art change in P1: Discover renders inside `public-ink` (P1.3); every
raw colour class still in the page that breaks on a dark ground is moved to tokens (list them in the PR). The header,
tabs, feed cards, map and empty states must all pass contrast on the ink ground; the Leaflet dark rules in `index.css`
key on `prefers-color-scheme`, so inside `public-ink` apply the same tile filter regardless of scheme (new selector in
the new block).

**P1.6 The live smoke suite** (new): `frontend/playwright.live.config.ts` (no `webServer`, `baseURL` from
`PLAYWRIGHT_BASE_URL`, trace/video off, screenshots on failure only, `colorScheme` run twice: light and dark) and
`frontend/e2e/live-public/home-discover.spec.ts`; `playwright.config.ts` adds `**/live-public/**` to `testIgnore`
(next to `**/staging-admin/**`). Specs: Home returns 200 with one h1 containing "Find the right studio"; the header
logo `src` ends `-on-dark.svg`; no console error; axe (the same rules as `accessibility.spec.ts`) has no violations on
`/` and `/discover`; no sideways scroll at 320px; submitting the search navigates to `/discover` with the right
params (P1: `q` and `where`; P2: per §P2.5); "Register your studio" points at `/register`. Read-only: no sign-up, no
booking, no form that writes.

**P1 tests (local, in CI):** HomePage (eyebrow, Bodoni class on the h1, one main button in the band, the three links,
no "For studios" nav, rows still gated by D5, flash tiles link to `?style=`, images decorative), PublicThemeScope
(`public-ink` variant), the ink block's contrast pairs, BrandMark `surface` on ink, cookie banner colour on ink, the
updated e2e (`accessibility`, `public-pages-reflow`, `public-page-breakpoints`, `narrow-screens`) for `/` and
`/discover` in both colour schemes, `typography.test.tsx` still green (Bodoni still has exactly its two scopes).

**P1 live markers:** `public-ink`, `cartridge-cutout`, `Register your studio`.

**P1 Help sync (definition of done):**
- `helpContent.ts`: the Help menu is for signed-in users and has no Home or Discover article; `legal-documents` says
  the footer is on "a public page such as the home page": still true, no change. State this in the PR.
- Manual `guest-home`: rewrite the paragraph and the wireframe for the new page: always dark; eyebrow and Bodoni
  headline; the cartridge whose needle draws the search line; Browse by style as eight drawn tiles; Studios near Tirana
  and Latest work (unchanged rules); How booking works with its three drawings; the For studios band with one main
  button ("Register your studio") and the links See how it works, See pricing, FAQ. `guest-discover`: one sentence that
  Discover now uses the same dark look. Nothing else in the manual changes in P1.
- Tours: none run on public pages; no change. Say so.

### P2: one-field search (one PR; backend and frontend)

**P2.1 The parser** (frontend, pure, no network): `frontend/src/features/public/search/parseSearchQuery.ts` and
`searchVocabulary.ts`. `parseSearchQuery(text: string): ParsedSearch` with
`ParsedSearch = { style: string | null; city: string | null; rest: string; tokens: ParsedToken[] }`.
- Normalise: lower case, strip diacritics for matching only (keep the original text for display), collapse spaces.
- **Styles:** each `TATTOO_STYLE_OPTIONS` value with its English label, plural and common spellings, and Albanian
  forms (Code drafts them; they go on Marketing's sheet, D9). At least: blackwork (Albanian speakers use the English
  word), realism / realistic / "realist", "realizëm"; traditional / "old school" / "tradicional";
  geometric / "gjeometrik"; fineline / "fine line" / "linjë e hollë"; watercolor / watercolour / "akuarel"; neo
  traditional / neo-traditional; japanese / "japonez" / "japoneze" / irezumi. Longest match wins.
- **Cities:** a static list of Albanian towns with their indefinite and definite forms and the ASCII spelling, at least
  Tiranë/Tirana, Durrës/Durrësi, Vlorë/Vlora, Shkodër/Shkodra, Elbasan/Elbasani, Korçë/Korça, Fier/Fieri, Berat/Berati,
  Lushnjë/Lushnja, Kavajë/Kavaja, Pogradec/Pogradeci, Gjirokastër/Gjirokastra, Sarandë/Saranda, Lezhë/Lezha,
  Kukës/Kuksi, Kamëz/Kamza, Krujë/Kruja, Laç/Laçi, Peshkopi/Peshkopia, Kuçovë/Kuçova, Ksamil/Ksamili, plus Prishtinë/
  Prishtina. The parser returns the **display name** used today by Discover's "Where" field (e.g. "Durrës").
- **Connector and filler words** are dropped from `rest`: English near, in, at, around, artist(s), studio(s),
  tattoo(s); Albanian në, ne, afër, afer, pranë, prane, rreth, te, tek, tatuazh, tatuazhe, artist, artiste, studio,
  studioja.
- What remains is `rest` (e.g. an artist's name, "sleeve").
- Unit tests: at least 25 cases, English and Albanian, diacritics and none, upper case, a city at the start or end,
  two styles (first wins, the second stays in `rest`), a city that's also a word inside a name (no match unless a
  whole token), empty input, 200-character input.

**P2.2 The field** (Home and Discover): one input, label "Search styles, artists or cities", placeholder "Fineline in
Tirana", hint under it (`aria-describedby`): "Type it the way you'd say it, like \"Japanese sleeve artist\" or
\"blackwork near Durrës\"." It's an ARIA 1.2 **combobox** (`role="combobox"`, `aria-expanded`, `aria-controls`,
`aria-activedescendant`, `aria-autocomplete="list"`) with a `listbox` of suggestions: ↑/↓ move, Enter picks (or
submits the text if none is active), Esc closes, Tab leaves. Under the rule, while the text parses to at least one
part, **chips** read back what it understood: "Understood as" then one removable chip per part ("Style **Blackwork**",
"City **Durrës**", "Words **sleeve**"), each a real `<button>` named "Remove style: Blackwork"; removing one removes
it from the text and the search. `screens/Search.html`, `Results.html`, `NoResults.html` show the states.

**P2.3 Suggestions** (backend): `GET /api/v1/public/search/suggestions?q=` →
`GetSearchSuggestionsQuery(string Q) : IRequest<SearchSuggestionsResponse>` with
`SearchSuggestionsResponse { List<ArtistSuggestion> Artists }`, `ArtistSuggestion { string Name, string Slug, string
StudioName, string City, List<string> Specializations }`, at most 5. Validator: `Q` required, trimmed length 2–60.
Matches the `rest` words against artist first/last name and specializations, same rules as the feed's `Search` (copy
its shape, including the `ListedOnDiscover` exclusion and the studio `IsActive && IsPublished` rule of
`GetNearbyStudiosQuery`); artists with a slug and not deleted only. `AllowAnonymous().RequireRateLimiting("public-read")`,
new row in architecture.md's AllowAnonymous Exceptions table: what it returns (public profile fields only, the same
the public artist page shows), why anonymous (search before sign-up), mitigations (rate limit, 5 results, 60 characters,
listed studios only, no search text in logs). If you add an `IgnoreQueryFilters()` site, its row in that table too.
Tests: unit (validator), integration (returns a listed artist; excludes an unlisted studio's artist, an unpublished
studio's, a deleted artist; caps at 5; no tenant leak beyond public fields), and an architecture test that the endpoint
is in the table. Frontend: an RTK Query endpoint with `skip` until the `rest` text has 2+ characters, the request after
a 250 ms debounce timer (the approved pattern).
The suggestion list shows, in order: the full search ("Blackwork in Durrës", "Search with both"); up to 3 artists
("Name", "Styles · Studio, City"); then the parsed style alone ("Every city") and the city alone ("Every style"). An
artist opens `/artist/<slug>`.

**P2.4 Discover.** The two inputs in the bottom row become the one field (P2.2), full width below 800px. On submit:
`style` → `?style=` (the existing style filter), `city` → `?where=` (the existing geocode path, unchanged), `rest` →
`?q=` (the existing keyword search). **The URL keeps its three params**: old links like `?q=fineline&where=Tirana`
still work, and on load the field shows the params joined back as text ("fineline in Tirana"), with chips. The page h1
reads the search when there is one ("Blackwork in Durrës"; "Japanese"; "Studios in Elbasan") and today's h1 otherwise.
The keyword now applies on both tabs (today it's Portfolio only); if the Studios tab's query can't take it, the Studios
tab ignores `q` and says so in a line ("Showing every studio in Durrës. Words apply to the Portfolio tab.").

**P2.5 Home.** The two P1 fields become the one field; submit goes to `/discover` with `style`, `where`, `q` from the
parser (`discoverSearchPath` gains a `style` argument). Update the live smoke spec: "blackwork near Durrës" lands on
`/discover?style=blackwork&where=Durr%C3%ABs`.

**P2.6 No results.** When the active tab is empty after loading and the search has a style and/or city, Discover shows
(`NoResults.html`): the Japanese flash drawing (decorative) on paper, an h2 "No studios in Elbasan do Japanese yet"
(variants: "No studios in Elbasan yet", "No studios do Japanese yet"), the line "TattooOS is new, so studios are still
joining. Try one of these instead.", and up to three links: "<Style> in every city" (removes the city), "Every studio
in <City>" (removes the style), "Browse all studios" (clears both). **No "nearest city with studios" link** (the canvas
shows one; there's no data for it: deviation, note it in the PR). No email capture (still Legal's open question).

**P2 tests:** parser (P2.1), the combobox (keyboard, ARIA, screen reader names), chips (remove each part), Discover
reading old URLs, Home submit, suggestions (RTK mock), no-results variants, the backend tests (P2.3), e2e
`accessibility` and reflow for the open listbox and the chips at 320px and 400 %.

**P2 live markers:** `Understood as`, `Search styles, artists or cities`; and
`GET https://app.tattooos.co/api/v1/public/search/suggestions?q=tirana` answers 200 with an `artists` array (empty is
fine), `?q=t` answers 400.

**P2 Help sync (definition of done):**
- `helpContent.ts`: **new article** `client-find-a-studio` (roles `[Client]`, route `/discover`, title "Find a studio or
  an artist", keywords "search", "find", "style", "city", "Albanian", "kërko", "japonez", "near me"): one field,
  type it the way you'd say it, English or Albanian; what the chips mean and how to remove one; suggestions; what
  happens when nothing matches. Link it from `client-my-studios` and `client-book-appointment` via
  `relatedArticleIds`. `owner-discover-listing`: add to the summary and one tip that an unlisted studio's artists don't
  appear in search suggestions either. `faq-not-on-discover`: the same one line.
- Manual `guest-home` (search step) and `guest-discover` (the field, chips, suggestions, no results, Albanian words):
  rewrite those steps and wireframes; `guest-portfolio-feed` if it describes the old "What" input.
- Tours: none on public pages; the client tour has no Discover step. No change; say why.

### P3: the owner dashboard (one PR)

Follow `screens/Owner.html` (dark), `OwnerLight.html` (light) and `OwnerPhone.html` (phone). The page stays inside the
signed-in shell and its After Hours scope (light and dark follow the device, as today).

- **Header:** h1 the studio's date ("Wednesday 16 December", studio zone, `formatStudioTime`) at
  `clamp(2.125rem, 3.4vw, 3rem)`, 600; a line under it: "<n> appointments today, <m> not confirmed yet" (n excludes
  Cancelled and NoShow; m = Pending today; "No appointments today" when 0); "Book appointment" primary button (same
  target as today's "+ Book Appointment").
- Kept, in this order, above the timeline: `SubscriptionBanner`, `OwnerBookingCapCallout`, `SetupChecklist`. Unchanged.
- **Today by artist** (new component `DayTimeline`, from today's appointment query; no new endpoint): one lane per
  active artist who has an appointment today, in the artists' list order, then a "No artist yet" lane (link colour)
  when any appointment has `artistId === null`. Hour scale per D12 (labels every 2 hours), hairline hour rules, blocks
  positioned by start and length, each a link to `/appointments/<id>` named "<client>, <service or brief>, <status>".
  Shapes per D13; a Confirmed block that has started shows a 14px dotwork strip along its bottom up to now. **The
  needle:** a vertical line in the primary colour at now (studio zone), with the brand cartridge drawn needle-down above
  it and the time ("14:20") beside it; it moves once a minute (one timer, cleared on unmount; no animation under
  reduced motion). Hide it when now is outside the day's range. A key under the timeline names the five shapes.
  Timeline min width 1000px inside a horizontal scroll box **from 800px up**; **below 800px** (`max-page-md:`) it's
  replaced by a list: the needle line with the time, then per artist an h3 and their appointments as rows (time span
  on the left, the shaped block on the right, "In progress" on the one happening now). Loading: skeleton lanes. Error:
  today's message and "Try again" (keep `useSuspensionAwareError`). Empty day: "No appointments today." with the two
  buttons today's empty state has.
  - The cartridge: draw it as inline SVG from the paths of
    `frontend/public/brand/after-hours/1.0.0/marks/cartridge-compact-on-dark.svg` without its 45° rotation (`viewBox="42
    4 44 120"`), filled with the foreground colour and the band in the primary colour; `aria-hidden`. This reads the
    brand file's geometry, it doesn't change or copy the file (D3).
- **Needs you** (`OwnerExceptions`) on the left, **This week** on the right, side by side from 1100px
  (`page-lg`), stacked below. `OwnerExceptions` keeps its data and actions; its rows get the two-column group layout
  of the screen (group title left, items right, action buttons 44px).
- **This week** replaces the "Today" and "This Week" stat cards: one column per day of the studio's next 7 days, one
  dot per appointment (filled = Confirmed or Completed, dashed ring = Requested; Cancelled and NoShow not counted), the
  day's total above, today underlined in primary; a visually hidden "<n> appointments, <m> waiting" per day. **Any day
  with more than 12:** that week switches to bars with the number (no dots). Under it, "Unpaid deposits (7 days)" with
  the same number and meaning as today's third stat card (`exceptions.windowDays`).
- Remove `StatCard` and `TodaySection` only if nothing else imports them.
- Status shapes are shared: put them in `frontend/src/features/appointments/components/AppointmentStatusBlock.tsx`
  (or a small set of classes in the new CSS) so P4 reuses them. The dotwork texture is a CSS background
  (`/images/ui/dotwork-ivory.webp` on dark, `dotwork-ink.webp` on light, 500×80 CSS px); in forced colors it's
  dropped and the word shows.

**P3 tests:** DayTimeline (lanes, unassigned lane, positions, D12 range, each status's shape and accessible name,
needle placement and hiding, phone list below 800px), the header line's counts (Cancelled/NoShow excluded), This week
(dots vs bars at 13), Unpaid deposits unchanged, OwnerExceptions unchanged (its tests stay green as they are), loading/
error/empty, e2e: a mocked owner day at 1440, 1024, 800, 390 and 320 px, 400 % reflow, forced colors, axe in both
schemes.

**P3 live markers:** `Today by artist`, `No artist yet`, `This week`.

**P3 Help sync (definition of done):**
- `helpContent.ts` `owner-dashboard`: rewrite the steps and tips: the date and the summary line; Today by artist
  (lanes, the needle shows now, the five shapes and what each means, "No artist yet", the hours rule D12, the list on
  phones); Needs you (unchanged meaning); This week (one dot per appointment, rings are requests, bars on busy weeks);
  Unpaid deposits (same meaning). Add keywords "timeline", "by artist", "no show", "cancelled", "this week". Remove the
  "stat boxes" step.
- Manual `owner-dashboard`: the same, with a new wireframe.
- Tour `ownerTour.ts` step 1 body: "Starts with what needs you, then today by artist and this week. The needle shows
  the time now." (no selector change: `owner-dashboard-nav` is the sidebar link).

### P4: the artist's Today (one PR)

Follow `screens/ArtistPhone.html`. Same data and queries as today; every piece of information `TodaySessionCard`
shows today stays (span, client, service, brief teaser, placement, reference count, deposit, readiness, "Brief and
preparation" accordion, "Open appointment", the message box).

- Header: "Today" h1 (`clamp(2.5rem, 6vw, 3.25rem)`, 600), the date under it, "Open schedule" link.
- Sessions in time order, split at now: finished ones compact (time span + Completed / Cancelled / No show shape,
  D13); then **the now-line** (time, a primary rule, the needle drawn horizontally: the P3 SVG rotated 90°, decorative);
  then the session in progress or the next one as **the main card** on paper (`--color-paper` /
  `--color-paper-foreground`, works in both schemes): span, Confirmed status, the client's name at 44px/600, service,
  brief teaser, reference images (2-up, decorative alt where the gallery has none today: use the gallery's own alts),
  placement and deposit as a two-column list, **preparation as segments** (one per required item in
  `ReadinessRequirement` order, filled when done, dashed in `#6430A8` with the label in `#6430A8` 600 when not, label
  under each) with "Preparation: x of y done", and a full-width primary "Open appointment" (56px). Later sessions
  compact after it (Requested = dashed). "All finished" and empty states as today.
- Phone first; from 800px the column is max 48rem, centred.

**P4 tests:** order and split at now, the main card's choice (in progress, else next), preparation segments (done/not
done/none required → no segments, as today), every existing TodaySessionCard assertion still true, the compact shapes,
loading/error/empty, e2e at 390 and 320 px, 400 %, axe both schemes.

**P4 live markers:** `Preparation:` stays; add a stable `data-testid="today-now-line"` and look for `today-now-line`.

**P4 Help sync (definition of done):**
- `helpContent.ts` `artist-today`: steps for the now-line, the main card (in progress or next), compact finished and
  later sessions, the preparation segments; keep every existing tip that's still true.
- Manual `artist-today`: the same, with a new wireframe.
- Tour `artistTour.ts` step 1 body ("Today shows the sessions assigned to you today, with the brief, the references
  and how much of each session's preparation the client has done."): still true, **no change**. Say so in the PR.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Search.** Fresha's search box suggests treatments, venues and individual professionals for a partial query, and
  since April 2026 it lets clients search by professional, not only venue. P2 matches that: suggestions mix the full
  search, artists, styles and cities. **Deliberate divergence:** Fresha and Booksy keep "what" and "where" as two
  boxes; this run merges them into one field and reads it back as chips, plus Albanian words, which none of the
  benchmark set offers. Record this in the Decisions Log entry.
- **Owner day view.** Day calendars with one column per staff member side by side are the category standard (Square
  Appointments' "side-by-side" view, Endear's day view with a column per staff member). P3 gives the owner's home that
  view for today, laid out as lanes, with status carried by shape as well as colour; Square also lets owners choose to
  show cancelled appointments, which P3 always shows, struck through.
- **Platform admin:** not touched by this run.

## 10. Final self-check, then the deliverables

Before writing the handoff:
- [ ] Each merged phase: CI + CodeQL green, merged without `--admin`, CD green on both environments, live check passed (§7.5).
- [ ] No file in §4 changed (check `git diff --stat b1515c59..main` per path).
- [ ] No migration. No new package. No `any`. No PII or search text in logs.
- [ ] Contrast ratios in comments for every new pair; axe clean on `/`, `/discover`, the dashboard and Today in both schemes.
- [ ] Help sync done for each phase exactly as its section says, or the reason for "no change" written in the PR.
- [ ] Every new string is on the Marketing sheet.

Deliverables:
- PRs: P1 `feat(public): ink theme, the new home page and Discover in ink (REDESIGN-INK P1)`; P2 `feat(search): one
  field for style, artist and city, with Albanian words and read-back chips (REDESIGN-INK P2)`; P3 `feat(dashboard):
  today by artist, five status shapes and this week (REDESIGN-INK P3)`; P4 `feat(today): now-line and the current
  session first (REDESIGN-INK P4)`.
- `docs/claude/architecture.md`: one Decisions Log entry "REDESIGN-INK (Phi, 18 Dec)" with D1–D13 in short, the
  divergence in §9, and the Feature Module Map lines for public, search, dashboard and today; the AllowAnonymous row
  (P2). `docs/claude/frontend.md`: the `public-ink` scope, the paper tokens, the status shapes and where they live.
- This prompt, committed in P1 as `docs/claude/overnight-prompt-redesign-ink-2026-12-18.md`.
- `claude-shared\handoffs\code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md`: every new or changed string by
  file and constant, and the full Albanian style and city word lists, for Marketing to correct (D9).
- `claude-shared\handoffs\code-to-desktop-redesign-ink-2026-12-18.md`: per phase, PR, merge sha, CD run ids, live-check
  result with the smoke run's output; any stop or revert at the top; the §3 flags; screenshots of `/` and `/discover`
  live (both hosts, light and dark device setting) in `claude-shared\code-session-scratch-2026-12-18-redesign-ink\`.
- One `log.md` line per merge, one per revert if any, one for the close:
  `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run REDESIGN-INK: read and follow claude-shared\handoffs\desktop-prompt-redesign-ink-2026-12-18.md from §0 to the end,
with the design files in claude-shared\handoffs\redesign-ink-2026-12-18\. Base b1515c59.

My go, for this run only: build all four phases in order without stopping and without asking me. Merge each phase to
main when CI and CodeQL are green, let CD deploy it to production and staging, and run the live check on
https://tattooos.co and https://app.tattooos.co (public pages, read-only, no sign-in). If a live check fails, revert
that merge, confirm the revert is live, and stop the run. Stop as well if a phase stays red after three fix rounds, a
new code-scanning alert appears, or a migration or new package turns out to be needed. Everything else in the prompt's
do-not-touch list and constraints still applies. Write the handoff and the Marketing copy sheet at the end, whatever
happens.
```
