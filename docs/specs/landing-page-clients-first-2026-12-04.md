# Overnight prompt: public landing page, clients first (LP1)

| | |
|---|---|
| Date | 2026-12-04, Claude Desktop (Engineering Consultation) |
| Requester | Phi |
| Origin | Kickoff brief `claude-shared\handoffs\desktop-kickoff-landing-page-2026-12-01.md` (§8 = 4 Dec answers); Phi's choice B (4 Dec); form `claude-shared\landing-page\forms\decisions-2026-12-04-landing.html`, submitted 4 Dec 16:16, all three as recommended |
| Board row | LP1, POK and Finance status |
| Mode | Fully autonomous, no user present. Frontend only. |
| Where it runs | A Claude Code session in the **main checkout** `Pena_e_Artë_AIO_Studio\Pena e Arte\`, **not** Code's worktree `wt-s3` (S3 and Disconnect POK are being built there in parallel) |
| Base | `origin/main` = `a4df2348` (re-check in Phase 0) |

## 0. Before starting

```bash
cd "Pena e Arte"                      # the main checkout
git fetch origin
git status --short                    # many untracked docs exist; leave them alone, do not add them
git switch -c feat/landing-page-2026-12-04 origin/main
```

- **Never commit to `main`.** The change ships as a PR.
- The Vite dev server on `:5173` (pid 6940) runs from this checkout and serves Phi's `test.tattooos.co` tunnel. Leave it running; it reloads on save.
- The local API (dotnet, pid 29384, `:5078`) also runs from here and locks the backend `bin/`. This change is frontend only, so no backend build is needed. If you think you need one, stop and report instead.
- If `origin/main` has moved past `a4df2348`, re-read every file quoted below before editing. If a quote no longer matches, follow the live source and note the difference in the PR description.

## 1. What is being built (decisions already made; do not re-open)

| # | Decision | Source |
|---|---|---|
| D1 | `/` is for **clients first**. Its one main action is **Discover studios** (`/discover`). | Phi, choice B, 4 Dec |
| D2 | It's the start of a site. The owner pages that already exist (`/features`, `/pricing`, `/faq`, `/use/*`, `/contact`, since `8fffaa03`, 26 Sep) are the "for studios" area. **No new owner pages.** | Phi, 4 Dec; kickoff §8.2 |
| D3 | **Look:** the public pages get their own treatment built from the brand basics (logo, fonts, colours, spacing). **Not** the After Hours theme. | Form Q1 |
| D4 | **Name once:** the logo in the header stays. The `<h1><Wordmark /></h1>` under it goes. The page's `<h1>` becomes a line for clients. | Form Q2 |
| D5 | **Owners' path:** a "For studios" link in the header of the public pages, plus one short band lower down on `/`. | Form Q3 |

### What the source says today (read at `a4df2348`)

- `frontend/src/features/public/components/HomePage.tsx` (50 lines) renders inside `PublicContentLayout`: `<h1 className="text-3xl"><Wordmark /></h1>`, one paragraph, two links with raw Tailwind violets ("Discover studios" → `/discover`, filled `bg-violet-600`; "Register your studio" → `/register`, outlined `border-violet-500`), and `<nav aria-label="Explore">` with Features / Pricing / FAQ links.
- **`/faq` is linked only from that Explore nav.** `FeaturesPage` links out only through `MarketingCtaRow` (pricing + register). The FAQ must stay one click from `/` (via the band) and should also be reachable from `/features`.
- `MarketingCtaRow.tsx` repeats the same raw violet classes in `PRIMARY_LINK` / `SECONDARY_LINK`.
- `PublicContentLayout.tsx` is the shell of Home, Features, Pricing, FAQ, Contact, the three use-case pages and the four policy pages: `<div className="flex min-h-screen flex-col bg-background">`, then `PublicPageHeader`, `<main className="mx-auto w-full max-w-3xl flex-1 px-4 py-10">`, then `SiteFooter`.
- **The brand colours don't exist outside After Hours.** In `frontend/src/index.css`, the root `@theme` palette is the neutral default (`--color-primary: hsl(240 5.9% 10%)`, near-black; `--color-background: hsl(0 0% 100%)`; dark `--color-background: hsl(240 10% 3.9%)`). Brand violet (`#751FFF` light / `#863BFF` dark), `--color-link`, `--color-ring` etc. are set only in the `[data-theme="after-hours"]` block. So `bg-primary` on a public page today is near-black, not violet.
- `PublicPageHeader` (signed out) nav: `Discover · Sign in · Sign up · [Register studio]`. The last is a bordered link with raw violets. `BrandMark fullFrom={416}`: the 416px swap point was measured for that nav (comment in `BRAND_SWAP`).
- `DiscoverPage.tsx` has its **own** header (signed out: `Map · Sign in · Sign up · [Register studio]`, line ~373) and its own footer with a plain "Register studio" link (~654).
- `Wordmark` (`frontend/src/shared/components/Wordmark.tsx`) is the only consumer of `font-wordmark`. `src/shared/__tests__/typography.test.tsx` pins that ("its token has exactly one consumer": `consumers` equals `["/src/shared/components/Wordmark.tsx"]`) and renders `<Wordmark>` directly. `HomePage` is the component's only product use. *(The kickoff brief called the test `wordmarkFont.test.ts`; the real file is `typography.test.tsx`.)*
- `IndexRedirect` in `frontend/src/app/router.tsx`: `if (!role) return <HomePage />;` Signed-in users never see `/`.
- In-app Help (`HelpMenu`) mounts only through `HeaderActions` in the signed-in layouts. Public pages have none.

## 2. Decisions to flag (do NOT decide; record them in the PR description)

| # | Question | What this prompt does meanwhile |
|---|---|---|
| F1 | **Copy.** The hero line, its sub-line and the band's heading/sentence are marketing's (Phi's marketing partners). None has been supplied. | Put every new string in one file, `frontend/src/features/public/homeCopy.ts`, as exported constants marked `// TODO(marketing): placeholder`. Use the plain placeholders in Phase 2. **Open the PR but do not merge it.** It merges only when Phi supplies the copy or says "ship the placeholders". This overrides the usual merge-on-green rule. |
| F2 | **Replace or add the header button.** Phi chose "a For studios link in the header". | **Replace** the bordered "Register studio" in `PublicPageHeader` and in `DiscoverPage`'s header with a bordered "For studios" link to `/features`. Three reasons: on a clients-first site the header's one owner button becomes the owner path; "For studios" is narrower, so the measured `BRAND_SWAP` points stay valid; and `/features` ends in "Register your studio" (`MarketingCtaRow`). Registration stays one click away in Discover's footer, on every owner page, and in the FAQ. If Phi wants both links, the swap points must be re-measured: say so in the PR. |
| F3 | **Public canvas colour.** The brand canvas is ivory `#F5F1E8`; the public pages are white / `#09090B`. | Keep the public canvas. Bring only the brand accent tokens (Phase 1). Changing the canvas is a brand decision; list it as a follow-up. |
| F4 | **`Wordmark` left with no product use.** | Do **not** delete it or its test. Record in the Decisions Log that it is unused in product after this change, and park "use it somewhere or retire it with the font" for the brand owner. |
| F5 | **Page title / meta description** (`SITE_TAGLINE`, `SITE_META_DESCRIPTION` in `shared/constants/legalEntity`) describe the product to both audiences. | Leave unchanged (copy/SEO = marketing). List as a follow-up. |

## 3. Do not touch (Code's open PRs, and things outside this change)

- **Code's S3 paths:** `Pena_e_Arte.Application/Billing/**`, `Pena_e_Arte.API/Middleware/TenantMiddleware.cs`, `Pena_e_Arte.API/Endpoints/BillingEndpoints.cs`, `PlatformEndpoints.cs`, `Pena_e_Arte.Infrastructure/Jobs/`, `ISubscriptionAccessService` / `SubscriptionAccessService`, `SubscriptionInvoicePayment`, any migration, `frontend/src/features/billing/**`, `frontend/src/shared/components/SuspensionBanner.tsx`, `features/platform/AdminStudioDetailPage.tsx`, `SubscriptionOversightPage.tsx`.
- **Code's Disconnect POK paths:** `Pena_e_Arte.Application/Payments/**`, `ISecretsProvider` and implementations, `PaymentEndpoints.cs`, `frontend/src/features/studios/components/PokSettingsCard.tsx`.
- **`frontend/src/features/public/planHighlights.ts`**: owned by W2 (plan catalogue). `/` shows no plans.
- **The `[data-theme="after-hours"]` blocks in `index.css`** and the four role layouts: the signed-in theme is unchanged.
- **`StudioMapPage`, `RegisterStudioPage` and the auth pages' headers**: not public marketing headers. Their tests assert no `.font-wordmark` and the lockup; leave them.
- **`helpContent.ts` sections** `owner-billing`, `owner-past-due`, `owner-subscribe`, `admin-subscriptions`, `owner-connect-pok`, and the same manual section ids: Code edits them. This change needs no `helpContent.ts` edit anyway (Phase 4).
- **Whole-file formatting** of any shared file (no Prettier over `index.css`, `helpContent.ts`, `user-manual/index.html`): git must be able to merge both PRs.
- Backend, CI, Docker, k8s: nothing.

## 4. Constraints (restated)

- No new npm or NuGet packages. A need for one is a stop-and-report.
- No `useEffect` for data fetching (approved exceptions: DOM/keyboard listeners, as in `AuthenticatedNav`). This change fetches nothing.
- TypeScript strict, no `any`, explicit types on exports.
- No business logic in endpoints; no endpoints are added. Every existing endpoint keeps `.RequireAuthorization()` with its policy; no new `AllowAnonymous`.
- Tenant isolation: untouched (no queries).
- Never log PII; structured logs only; no `console.log` left in.
- Styling through tokens (`bg-primary`, `text-link`, `ring-ring`, `buttonVariants`). **No raw `violet-*` classes** in the files this change touches.
- Accessibility: WCAG 2.1 AA, as `e2e/accessibility.spec.ts` (axe) enforces. One `<h1>` per page. 44px targets on the header link (follow the existing `min-h`/padding pattern). Visible focus. Reflow at 320px and 200% text (`e2e/reflow-200-text.spec.ts`).
- Tests ship with every phase.

## 5. Phases

### Phase 1: public brand accents (D3)

**Change:**
1. `frontend/src/index.css`: below the After Hours blocks, add a `[data-theme="public"]` block plus its `@media (prefers-color-scheme: dark)` twin. Use plain custom-property overrides on the attribute selector, **never a nested `@theme`** (the rule in the After Hours comment). Set **only** these tokens, copying the After Hours values and stating the ratios measured on the *public* backgrounds in a comment:

   | Token | Light | Dark | Measured (WCAG 2.1) |
   |---|---|---|---|
   | `--color-primary` | `#751FFF` | `#863BFF` | white text 6.18 (light), 5.14 (dark); fill vs page 6.18 / 3.87 (non-text ≥3) |
   | `--color-primary-foreground` | `#FFFFFF` | `#FFFFFF` | |
   | `--color-primary-hover` | `#7130DC` | `#7130DC` | white text 6.65 |
   | `--color-ring` | `#6430A8` | `#CBB6F3` | 8.30 on white; 10.92 on `#09090B` |
   | `--color-link` | `#6430A8` | `#CBB6F3` | 8.30 / 10.92 |
   | `--color-accent` | `#EEE7FA` | `#332A40` | |
   | `--color-accent-foreground` | `#19161D` | `#F5F1E8` | 14.86 / 12.05 |

   Background, foreground, card, muted, border and input stay the public palette (F3). Put a header comment on the block: why it exists (D3, the brand package keeps After Hours off public surfaces), that it is accents only, and the date.
2. `PublicContentLayout.tsx`: add `data-theme="public"` to the root `<div>`. One page in the scope uses a portal: `ContactPage` calls Sonner's `toast` (read 4 Dec), and the toaster mounts beside the router, outside the layout. Give the Phase 1 block the same third selector After Hours uses, `body:has([data-theme="public"]) [data-sonner-toaster]`, in both the light and dark blocks, so the toast's buttons and focus ring match. Then grep the other 12 pages for `Dialog`, `Sheet`, `Select`, `DropdownMenu`, `Popover`. None had them on 4 Dec. If any appears, add the `body:has([data-theme="public"]) > :not(#root)` selector too and say so in the PR.
3. `MarketingCtaRow.tsx`: replace `PRIMARY_LINK` / `SECONDARY_LINK` with `buttonVariants({ variant: "default" })` and `buttonVariants({ variant: "outline" })` from `@/shared/components/ui/button`, applied to the `<Link>`s (keep `Link`; don't nest a `<button>`). Behaviour and labels unchanged.

**Tests (Phase 1):**
- New `PublicContentLayout` test: the root element has `data-theme="public"`; header, `<main>` and footer render.
- `MarketingCtaRow` (new test, or extend the existing marketing-pages test): both links render with their hrefs; no class contains `violet-`.
- `typography.test.tsx` stays green, untouched.
- `e2e/accessibility.spec.ts`: on 4 Dec its public loop (~line 484) scans `/login`, `/features`, `/s/tinta-alma`, `/embed/tinta-alma`. Add `/`, `/pricing`, `/faq` and `/contact`, in both colour schemes as the existing scans do.

**Help (Phase 1):** no user-facing behaviour change, only colour. `helpContent.ts`: none (public pages have no in-app Help). Manual: none in this phase; the wireframes are greyscale. Tours: none (tours run only in signed-in layouts). Say so in the commit body.

**Benchmark note (Phase 1):** client-facing booking marketplaces keep one brand across the client site and the business site but style them differently. Fresha runs its business pages under `fresha.com/for-business/…`, and Booksy splits `booksy.com` (clients) from `biz.booksy.com` (businesses). A public look built from the brand tokens, separate from the signed-in theme, matches that.

### Phase 2: the home page (D1, D2, D4, D5 band)

**Change:**
1. New `frontend/src/features/public/homeCopy.ts`, all strings `// TODO(marketing): placeholder` (F1):
   ```ts
   export const HOME_HEADLINE: string = "Find a tattoo studio and book online";
   export const HOME_SUBLINE: string = "Browse portfolios from studios near you, then request a booking.";
   export const HOME_STUDIOS_HEADING: string = "For studios";
   export const HOME_STUDIOS_SENTENCE: string = "Booking, deposits, consent forms and design approvals for your studio.";
   ```
   (The last one reuses facts already on the page today. None of these is final copy.)
2. Rewrite `HomePage.tsx`, keeping `PublicContentLayout` and its `title` / `description` / `canonicalPath` props unchanged (F5):
   - **Hero:** `<h1>` = `HOME_HEADLINE` (no `Wordmark`, no import of it). A `<p>` with `HOME_SUBLINE`. **One** primary action: `<Link to="/discover">Discover studios</Link>` styled `buttonVariants({ variant: "default", size: "lg" })`. Keep the exact label "Discover studios": `router.test.tsx` (~line 392) asserts it and its `href`.
   - **No "Register your studio" button in the hero.**
   - **"For studios" band**, below the hero and visually separate (a top border or `bg-muted` panel, spacing from the existing scale): an `<h2>` = `HOME_STUDIOS_HEADING`, a sentence = `HOME_STUDIOS_SENTENCE`, one outline action `<Link to="/features">` styled `buttonVariants({ variant: "outline" })`, labelled "See how it works for studios" (placeholder, add to `homeCopy.ts`), and **moved into the band** the existing `nav` with Features / Pricing / FAQ, with its `aria-label` changed to `"For studios"`. Link classes: `text-link underline underline-offset-2`. This keeps `/faq` one click from `/`.
   - Keep the comment about policy links living in `SiteFooter`.
3. `FeaturesPage.tsx`: if it still has no link to `/faq`, add one small line before its `MarketingCtaRow` ("Questions? Read the FAQ", placeholder, `text-link`) so the owner area reaches the FAQ without `/`. **Only this line;** the rest of the page is untouched.

**Tests (Phase 2)** (in `src/features/public/__tests__/PublicContentPages.test.tsx` or a new `HomePage.test.tsx`):
- exactly one `h1`, with `HOME_HEADLINE`; `document.querySelector(".font-wordmark")` is `null`;
- one link named "Discover studios" with `href="/discover"`, and it is the only `buttonVariants` default-styled link on the page (assert no other link carries `bg-primary`);
- no link to `/register` on `/`;
- an `h2` "For studios"; a link to `/features`; a nav named "For studios" holding links to `/features`, `/pricing`, `/faq`;
- `router.test.tsx` passes unchanged (signed-out `/` renders Home with the Discover link; signed-in `/` still redirects to the role home);
- `FeaturesPage` has a link to `/faq` (if added);
- no class containing `violet-` in `HomePage`.
- Loading / error / empty states: **not applicable**. The page is static and fetches nothing. Say so in the test file header comment.

**Help (Phase 2): in this phase's definition of done**
- `frontend/public/user-manual/index.html`:
  - **New section `guest-home`**, placed directly before `<section id="guest-discover" data-role="guest">`, in the same shape as its neighbours (role badge "Guest", access table: Guest ✓; Client, Artist, Owner, Admin "✗ (redirected to their home screen)"). Text: *"The home page at `/`, the first screen for anyone not signed in. Its main button, **Discover studios**, opens the Discover feed. Lower down, the **For studios** panel leads studio owners to Features, Pricing and the FAQ. Signed-in users never see this page: visiting `/` takes them straight to their own home screen."* A greyscale wireframe in the existing `<figure class="wireframe">` SVG style: header with the logo and "Discover · Sign in · Sign up · For studios", a headline bar, one filled button, a bordered "For studios" panel with three small links.
  - Add `<li><a href="#guest-home" data-nav-link>Home page</a></li>` to the guest list in the sidebar, directly before the existing `#guest-discover` entry (~line 278).
  - In `guest-discover`, replace the opening *"The homepage for anyone browsing the platform, at `/discover`."* with *"The studio and portfolio feed at `/discover`, where the home page's main button leads."* Add `<a href="#guest-home">Home page</a>` to its "See also".
- `helpContent.ts`: **no change, and why:** in-app Help mounts only in the signed-in layouts (`HeaderActions`), and a signed-in user visiting `/` is redirected (`IndexRedirect`), so no Help reader can see this page. Before relying on this, re-check with a grep that `HelpMenu` is still only used via `HeaderActions`. If it now appears on a public page, add an article for `/` instead.
- Tours: **no change, and why:** all four tours (`clientTour`, `artistTour`, `ownerTour`, `adminTour`) run inside signed-in layouts, and none has a step that targets `/` or the public header.

**Benchmark note (Phase 2):** Booksy's client home page leads with finding and booking an appointment and keeps "Booksy for your business" as a secondary link. Fresha keeps its business pitch under `/for-business`. One client action on top, with the business path set apart, is the category pattern. **Deliberate divergence:** neither marketplace shows a business band on the client home page itself; D5 adds one on purpose because TattooOS has no separate business domain yet.

### Phase 3: "For studios" in the public headers (D5 header, F2)

**Change:**
1. `PublicPageHeader.tsx`, signed-out branch: replace the bordered `<Link to="/register">Register studio</Link>` with `<Link to="/features">For studios</Link>`. Keep the same 44px-safe padding and focus ring, but swap the raw violets for tokens: `border-2 border-primary text-link bg-accent/40 hover:bg-accent focus-visible:ring-2 focus-visible:ring-ring`. The signed-in branch (`AuthenticatedNav`) is unchanged: owners and clients who are signed in don't get the link.
2. `DiscoverPage.tsx`: the same swap in its own header's signed-out nav (~line 373). **Keep** the footer's "Register studio" link (~654) as it is.
3. Don't change `BRAND_SWAP` or the `fullFrom` values. "For studios" is narrower than "Register studio", so the measured minimum widths hold. **Verify** it at 386px (Discover) and 410px (portfolio header) in `e2e/reflow-200-text.spec.ts`; both must still show no sideways scroll.

   Note: `PublicPageHeader` renders outside the `data-theme="public"` scope on the portfolio pages (`/s/:slug`, `/artist/:slug`), and `DiscoverPage` has no scope. There, `border-primary` resolves to the neutral near-black, which is acceptable and AA-safe. **Do not** add the public scope to Discover or the portfolio pages in this change (they aren't marketing pages; flag that as a follow-up).

**Tests (Phase 3):**
- `PublicPageHeader.test.tsx`: signed out shows a link "For studios" → `/features` and **no** "Register studio"; signed in shows neither, plus the account menu.
- `DiscoverPage.test.tsx`: header (signed out) has "For studios" → `/features`; the footer still has "Register studio" → `/register`.
- `StudioPortfolioPage.test.tsx`, `ArtistPortfolioPage.test.tsx`: update any assertion that expects the header's "Register studio" to expect "For studios". **Change only those assertions.**
- `StudioMapPage.test.tsx` mentions "Register studio": check whether that refers to `StudioMapPage`'s own header (out of scope, stays) or to `PublicPageHeader`. Change it only in the second case.
- `e2e/reflow-200-text.spec.ts`: update the expected header text if it names "Register studio" for these two headers. The no-overflow assertions must pass unchanged.

**Help (Phase 3): in this phase's definition of done**
- Manual: in the `guest-discover` wireframe (~line 594), change `Map · Sign in · Sign up · Register studio` to `Map · Sign in · Sign up · For studios`. The `guest-map` wireframe (~line 644, `List view · Sign in · Register studio`) is the map's own header, which this change leaves alone, so keep it. In `guest-register-studio`, add one sentence after the first paragraph: *"Studio owners usually arrive here from **For studios** in the site header (Features → Register your studio), from the Discover page's footer, or from the FAQ."*
- `helpContent.ts`: none (same reason as Phase 2). Tours: none (no tour targets the public header).

**Benchmark note (Phase 3):** a business link in the client site's header is how both reference marketplaces route owners (Booksy: "Booksy for your business" on `booksy.com`; Fresha: business pages under `/for-business`).

### Phase 4: docs

- `docs/claude/architecture.md`:
  - **Decisions Log** entry, dated the day you write it: "Public landing page, clients first (LP1)". Cover D1–D5; the `[data-theme="public"]` accent scope with the ratio table; that `Wordmark` now has no product use (F4, parked for brand); the header button swap (F2) and why the swap widths still hold; the open follow-ups F1, F3, F5 plus "public scope on Discover and the portfolio pages".
  - **Feature Module Map**, public module: add `homeCopy.ts` and the `data-theme="public"` scope.
- Copy this file into the PR as `docs/specs/landing-page-clients-first-2026-12-04.md`, if it isn't already in the working tree.

## 6. Do not build blind (spec only)

| Item | Why not now | What it would need |
|---|---|---|
| A separate `/for-studios` landing route | D2: no new owner pages | Route, page, copy (marketing), header link retarget, manual section |
| Measuring discover clicks (Phi's success metric, kickoff §4 Q5) | No analytics tool decided; tracking on public pages raises consent and cookie questions (Legal) | Tool choice, consent banner decision, event naming, privacy policy update |
| Ivory canvas on public pages (F3) | Brand decision | Extend the `[data-theme="public"]` block with background/card/border values and re-measure every pair |
| Public scope on Discover and portfolio pages | Not marketing surfaces; affects booking UI | Its own audit of every component on those pages in both schemes |

## 7. Final self-check (run before declaring done)

- [ ] In `frontend/`: `npm run lint`, `npx tsc -b` (the type check `npm run build` runs), `npm test` (vitest run) and `npm run build` (includes `scripts/prerender-meta.ts`, which prerenders route metadata) all green.
- [ ] Playwright (`npm run test:e2e`): `e2e/accessibility.spec.ts` and `e2e/reflow-200-text.spec.ts` green, both colour schemes.
- [ ] `grep -n "violet-" HomePage.tsx MarketingCtaRow.tsx PublicPageHeader.tsx` shows no hit in the lines this change touched. (`AuthenticatedNav`'s avatar violets are outside scope; leave them and list them as a follow-up.)
- [ ] `typography.test.tsx` untouched and green; `Wordmark.tsx` untouched.
- [ ] `git diff --stat origin/main` shows **no** file from §3's list, no backend file, no `planHighlights.ts`, no lockfile change.
- [ ] `helpContent.ts` untouched (verdict in Phases 2–3 explains why); the manual has `guest-home`, the sidebar link, the rewritten `guest-discover` opening line, the updated Discover wireframe and the `guest-register-studio` sentence. Tours untouched, with the reason in the PR.
- [ ] No `console.log`, no PII, no secrets.
- [ ] Manual check on `http://localhost:5173/` signed out, at 320, 390 and 1280px, light and dark: one `h1`, one filled button, the band, "For studios" in the header, and keyboard focus visible on every link.
- [ ] Signed in as any role, `/` still redirects to the role home.

## 8. Deliverable

- Branch `feat/landing-page-2026-12-04`, one PR titled **"Public landing page, clients first (LP1)"**. The description lists D1–D5, the open F1–F5 and the Help verdicts.
- **Do not merge** until Phi supplies the copy or says "ship the placeholders" (F1). When it does merge: one merge at a time, after main's latest CI and CD runs have finished (`gh run list --branch main --limit 3`; `ci.yml` cancels in-progress runs). If Code's S3 or Disconnect POK lands first, rebase; the shared files are the manual and `index.css`, and you edited only your own sections.
- Commit messages (one per phase):
  - `feat(public): brand accent scope for public pages; tokenised marketing CTAs (LP1 phase 1)`
  - `feat(public): clients-first home page with For studios band (LP1 phase 2)`
  - `feat(public): For studios link in the public headers (LP1 phase 3)`
  - `docs: LP1 decisions log, module map and spec (LP1 phase 4)`
- Report back in `claude-shared\handoffs\code-report-landing-page-<date>.md`: PR number, the test runs, any quote that no longer matched, the F2 verification widths, and anything parked.
