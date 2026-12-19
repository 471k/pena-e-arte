# Overnight prompt: DISCOVER-FIXES, SMALL-FIXES-19DEC plus the border-colour bug and the Discover redesign (19 Dec 2026)

| | |
|---|---|
| Date | 2026-12-19, written by Claude Desktop |
| Requester | Phi, three decisions:<br>1. Form "Three small decisions, 19 Dec afternoon" (`a1ba9148`, 17:16): go for SMALL-FIXES-19DEC.<br>2. The Discover audit (chat, 17:41) and the design canvas **"Discover, fixed: audit draft"** (claude.ai artifact `d6382394`, https://claude.ai/artifact/TTFvTUvicjwxiCfFbH26S9).<br>3. Form **"Discover fixes: 8 decisions, 19 Dec"** (`b51111b3`, 17:58), answers: Combined · border first, alone · widen at 0 · picker · count **and** sort · map **now** · shared footer · ship engineering's words.<br>Copies: `claude-shared\landing-page\forms\decisions-2026-12-19-afternoon.html`, `…-discover-fixes.html` |
| Replaces | Pasting `desktop-prompt-small-fixes-2026-12-19.md` on its own. Its Steps 1 and 2 are Steps 1 and 2 here, with one change (D1). **Don't run both.** |
| Mode | **Fully autonomous, no user present.** Six PRs in order, each **merged** to `main` when green, deployed, and checked live before the next starts (§7). **The run ends with every step merged**, not with open PRs. |
| Base | `bdad9dd7` (main = production = staging, 19 Dec 16:50) |
| Hosts | Live checks read **public pages and public API endpoints only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site. |

## 0. Before you start

```bash
git fetch origin
git log -1 --format=%H origin/main   # expect bdad9dd7…. If main moved: read git log bdad9dd7..origin/main; anything touching a
                                     # file named in §6 or .github/workflows/clock-sweep.yml: stop and report.
```

- **Worktree:** work in a **fresh worktree from `origin/main`** for each step. Read code with `git show origin/main:<path>`. The main checkout is at `6a3c24ce` (6 Dec), and its `git pull` stops on untracked prompt copies in `docs/claude/`.
- **Read in full first:**
  - `claude-shared\handoffs\desktop-prompt-small-fixes-2026-12-19.md` (§6 and §8 are Steps 1–2's source);
  - the design canvas (open its link; its boards are pictures, not code to copy: build with the app's components, tokens and Tailwind classes, and where a board and this prompt disagree, this prompt wins).
- Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | `fix/public-200-text-leftovers-2026-12-19` | **SMALL-FIXES Step 1, minus Discover (D1):** the FAQ heading and sign-in's "Forgot password?" fit a 320/360px phone at 200% text | Large-text users on phones |
| 2 | `fix/clock-sweep-pok-test-2026-12-19` | **SMALL-FIXES Step 2 exactly:** the nightly clock test's cause found and fixed in test code, proved by a hand-started sweep | Nobody (test code) |
| 3 | `fix/border-color-layer-2026-12-19` | **The border-colour bug:** the global `* { border-color }` rule moves into the base layer, so border-colour classes finally apply (D2) | Everyone, every screen: active tabs, status outlines, dividers |
| 4 | `feat/portfolio-feed-total-sort-2026-12-19` | **The public feed returns a total and can sort** (newest, nearest); inactive studios are filtered before paging. Backend only, body unchanged | Nobody yet (the API) |
| 5 | `feat/discover-redesign-2026-12-19` | **Discover, redesigned** after the canvas:<br>- one container and a visible heading;<br>- the location button and picker in place of "Near me";<br>- tabs above the results;<br>- labelled filters;<br>- the automatic widening when nothing is near;<br>- count and sort;<br>- new empty states;<br>- the shared site footer | Every visitor |
| 6 | `feat/discover-map-view-2026-12-19` | **A List / Map switch on Discover** (D7) | Every visitor |
| 7 | — | Close: handoff, session file, Marketing copy sheet, log | — |

Each step is its own branch from a fresh `origin/main`, started only after the previous step passed its live check. About 9 to 12 hours.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| D1 | **SMALL-FIXES runs first, without its Discover part.** Its §8 Step 1 (a), Discover's intro row, is **dropped**: Step 5 removes that intro (the pending-location hero) and replaces it with the visible heading and the location button. Step 1 does (b) the FAQ heading and (c) the sign-in row, with their tests. Step 2 is SMALL-FIXES Step 2 as written, including its §3 stops. | Form Q1 "Combined" |
| D2 | **The border fix ships first and alone** (Step 3), with before/after screenshots of every main screen. | Form Q2 |
| D3 | **Widen automatically when nearby has 0 results**, on both tabs, but only when the visitor applied no filter: no style, category or words, and a location that came from the browser or the default, not a city they typed or picked. A notice says so and offers to go back. With a filter, no automatic widening: the empty state offers it as a button. | Form Q3 "Widen at 0" |
| D4 | **"Near me" becomes a location button plus picker**, on both tabs and on phones. It covers the city, "Use my location" and the distance (10, 25, 50, 100 km, Anywhere). The Studios tab's own radius select goes. The default distance stays **50 km** (today's `radiusKm` default; the canvas shows 25). | Form Q4 |
| D5 | **"All of Albania" is labelled "Anywhere".** The search vocabulary has Prishtina (`searchVocabulary.ts`) and the feed isn't limited to one country, so "All of Albania" would be untrue. "Anywhere" is `ANYWHERE_KM = 20000` with the visitor's lat/lng kept, so "Nearest" still sorts. The canvas board says "All of Albania"; this prompt wins. | Desktop |
| D6 | **A count and a sort menu (Newest, Nearest) on the Tattoo work tab.**<br>- **Count:** the API returns the total as an `X-Total-Count` header; the JSON body stays a list, so Home and every other caller are untouched.<br>- **"Newest"** is strictly `CreatedAt` descending: the in-page re-sort by score is dropped. With no reviews live, that score is mostly view counts, and a list labelled Newest must be newest.<br>- **"Nearest"** orders by studio distance, then newest.<br>- **No "Top rated"** until ratings are live. | Form Q5 "Both"; Desktop for the details |
| D7 | **The List / Map switch, in this run** (Step 6). `/map` stays as it is. | Form Q6 "Now" |
| D8 | **Discover uses the shared `SiteFooter`** (Privacy Policy, Studio Terms, Client Terms, Refund Policy, Contact). Discover's own footer goes. Map and the studio link stay in the header. | Form Q7 |
| D9 | **Ship engineering's words now**, with every new or changed string on a Marketing sheet (Step 7). | Form Q8 |
| D10 | **Filter chips wrap on phones; they don't scroll sideways** (the canvas's phone board scrolls them). Wrapping keeps the 320px / 200% reflow tests honest, because a chip past the screen edge inside a scroller fails them. | Desktop |
| D11 | **Studio sign-up leaves the empty states.** "Run a tattoo studio? Start your free trial" becomes one quiet line at the end of the results, always shown when signed out. Client next steps come first. | Audit; canvas |

## 3. Decisions to flag, not make

- **Step 2's cause in app code, or no cause found:** as SMALL-FIXES §3 says. Diagnose only, and leave app code alone.
- **The location's reverse geocode** sends the visitor's coordinates from the browser to `nominatim.openstreetmap.org` (`DiscoverPage.tsx`, `reverseGeocode`). That's a privacy-disclosure question for Legal (is it in the privacy policy?), not something to change here. List it in the handoff.
- **"Nearest" at scale.** Step 4 sorts the filtered set in memory (§8 4.3). Fine at today's size. Name the threshold in a code comment and in the handoff (for example, past 5,000 matching images it needs a spatial index).
- **A screen that looks wrong after Step 3** because it relied on the bug. That's a class that asks for a colour it shouldn't. Fix it in Step 3 only if the fix is the class the design intended; otherwise list it.
- **The category labels** (D9) are shared with the artist portfolio page (`ArtistPortfolioPage.tsx`) and the cards' category badge. Change them there too, so the same thing has one name, and list it for Marketing.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds:
  - the brand package, the `[data-theme]` blocks in `index.css`, the role layouts, `SiteFooter.tsx`'s links;
  - booking, payments, POK, billing, auth logic, migrations;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards.
- **This run's exceptions, each only in its own step:**
  - Step 1: `FaqPage.tsx` heading, `LoginPage.tsx` remember/forgot row.
  - Step 2: test code and test setup.
  - Step 3: the one rule in `index.css` (and any component class §3 allows).
  - Step 4: `GetPortfolioFeedQuery.cs`, its validator, `PublicEndpoints.cs` feed mapping, their tests, the architecture rows.
  - Step 5: `DiscoverPage.tsx`, `PortfolioFeed.tsx`, `CategoryTabs.tsx`, `categoryConstants.ts`, `publicApi.ts` (feed args and total), `search/searchCopy.ts` placeholder, new Discover components, their tests.
  - Step 6: new map components, `DiscoverPage.tsx`, tests.
- **No migration, no new package.** `leaflet` / `react-leaflet` are already dependencies. `.github/workflows/*`: no change.
- **The feed's JSON body shape** stays a list (Home and the artist pages read it).
- No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching. RTK Query owns requests; the approved exceptions are browser side effects (geolocation, as today) and debounce timers.
- **Types:** TypeScript strict, no `any`. Explicit C# types.
- **Endpoints:** no business logic in endpoints: MediatR handler plus FluentValidation validator. The endpoint may map the handler's result to a header and a body.
- **Tenant isolation:** the feed's `IgnoreQueryFilters()` uses are approved (public cross-tenant read); no new one.
- **Authorization:** every endpoint keeps its authorization; the feed stays `AllowAnonymous().RequireRateLimiting("public-read")`, and its row in the security table (architecture.md line ~1438) is updated.
- **Logging:** never log PII or a search text. Serilog only, no `console.log`.
- **Tests** ship with every change; mutation-check every new test (it fails with the fix taken out), and say how in the PR.
- **WCAG 2.2 AA:**
  - contrast 4.5:1 / 3:1;
  - 320px / 400% reflow;
  - 200% text;
  - visible focus;
  - 2.5.3 label in name;
  - forced colors;
  - reduced motion.

  The shared button is 40px; frequent controls aim at 44px (a project goal, not the AA minimum).
- **Tokens, not hex,** in components.

## 6. Read first (live source at `bdad9dd7`, verified by Desktop)

**Steps 1–2:** `desktop-prompt-small-fixes-2026-12-19.md` §6, which quotes the FAQ heading (`FaqPage.tsx:91`), the sign-in row (`LoginPage.tsx:217–235`), the clock sweep workflow and the failing test (`SubscriptionConsequenceReviews.test.tsx:224`).

**Step 3, `frontend/src/index.css`.** Line 634 is a top-level rule, outside every `@layer`:
```css
* {
  border-color: var(--color-border);
}
```
Line 547 says other rules here sit in `@layer base` on purpose; lines 550 and 577 open `@layer base` blocks. Tailwind v4 puts its utilities in `@layer utilities`, and unlayered styles beat every layer, so `border-primary`, `border-transparent`, `border-border/40`, `border-rule`, `border-link`, `border-warning-text` and the rest all lose.

Evidence from Phi's screenshot of `/discover` (1322px):
- the active tab (`border-primary`) and the inactive tab (`border-transparent`) both draw `rgb(135,122,147)` = `--color-border` `#877A93`;
- the `border-border/40` dividers draw at full strength.

The comment at lines 91–93 already says `--color-rule` is for dividers "never a control boundary".

**Step 4, `Pena_e_Arte.Application/Public/Queries/GetPortfolioFeedQuery.cs`:**
```csharp
public record GetPortfolioFeedQuery(
    double? Lat,
    double? Lng,
    double RadiusKm,
    int Page,
    int PageSize = 24,
    string? Style = null,
    string? Category = null,
    string? Search = null) : IRequest<List<PortfolioImageResponse>>;
```
- **Step 1 in the handler:** loads all active studios' coordinates and keeps those within `RadiusKm` (Haversine, in memory).
- **Step 2:** builds `imageQuery` (artist not deleted and has a slug; studio `ListedOnDiscover`; studio in radius; style; category; search), then `.OrderByDescending(p => p.CreatedAt).Skip(...).Take(PageSize)`.
- **Steps 3–6:** load review aggregates, Redis view counts, and the page's studios **filtered to `s.IsActive` after paging**, so a page can come back short.
- **Step 7:** re-sorts the page by a score (Bayesian rating blend plus log views) and projects `PortfolioImageResponse`, with `DistanceKm`.
- **The endpoint:** `PublicEndpoints.cs:65`, `group.MapGet("/portfolio/feed", GetPortfolioFeed).AllowAnonymous().RequireRateLimiting("public-read")`.
- **The frontend:** `publicApi.ts` `portfolioFeedUrl` sends `radiusKm, page, pageSize[, lat, lng, style, category, search]`; `PORTFOLIO_FEED_PAGE_SIZE = 24`. Home also reads this feed (12, no location).

**Step 5, `frontend/src/features/public/components/DiscoverPage.tsx` (613 lines).**
- **URL params:** `?style ?where ?q ?tab` (`partsFromParams`, `writeParams` with replace); `activeTab` is `"portfolio" | "studios"` from `?tab`.
- **Location state:**
  - `lat`, `lng`, `locationName` (start `""` while pending, else `DEFAULT_CITY`);
  - `isGeoLocating`;
  - `radiusKm` (`RADII = [10, 25, 50, 100]`, default 50);
  - `nearOnly` (default `true`);
  - `locationSource` (`"geo" | "default" | "search"`).
- **Location behaviour:**
  - geolocation on mount (line ~160, 15 s timeout);
  - `reverseGeocode` (Nominatim);
  - `handleGeoFailure` (default city, `nearOnly` off);
  - `handleLocationSearch` (Nominatim geocode).
- **Layout today, top to bottom:**
  - the sticky header (line 280);
  - the logged-out value-prop strip (lines 323–330, "Discover tattoo artists and studios near you. Browse portfolios, read reviews, and book your next session.");
  - the search row (form at 337, `SearchField` with the Search button as `decoration`);
  - the tablist (lines 365–390, `text-xs`, `border-b-2 border-primary` when active);
  - the location state (lines 393–440: the "Near me" toggle with `aria-label` "Location filter active — click to show all" / "Filter to near me", and `<span … hidden sm:block aria-label="Current location: …">`);
  - `<main className="flex-1 px-4 py-5 max-w-6xl mx-auto w-full">` (446);
  - the `title` h1 or an `sr-only` h1 (453–459);
  - the pending-location hero (462–490);
  - the Portfolio tab (`PortfolioFeed`, 502);
  - the Studios tab with its own radius `<select>` (525–580, "within {radiusKm} km");
  - Discover's own footer (589–611: ©, Map, Sign up, Start free trial).
- **`useGetNearbyStudiosQuery({ lat, lng, radiusKm })`** returns `NearbyStudioResponse` (`studioId, name, slug, city, coverImageUrl, distanceKm, artistCount, averageRating, reviewCount`), with no coordinates.

**`PortfolioFeed.tsx`:**
- `CategoryTabs` (`./CategoryTabs`) and `StyleChips` (`TATTOO_STYLE_OPTIONS`, with "All").
- `PortfolioSkeleton`.
- **The error state:** "Could not load portfolio" / "The server returned an error. Please try again in a moment." / a "Retry" link-styled button.
- **The empty state:** "No portfolio work yet" or `styleEmptyHeading(style)`. Its body, by case:
  - a keyword;
  - `nearOnly`: "No artists with portfolio images found nearby. Try a larger radius or turn off the location filter.";
  - style or category;
  - none: "Be among the first artists to show your work here.".

  Then a "Show all styles" button (with a style), and a "Start your free trial →" link to `/register`.
- **`categoryConstants.ts`:**
  ```ts
  export const CATEGORIES = [
    { value: "", label: "All" }, { value: "fresh", label: "Fresh Tattoos" },
    { value: "healed", label: "Healed Tattoos" }, { value: "design", label: "Designs" },
  ];
  ```
  Also used by `ArtistPortfolioPage.tsx:41,489,531` and the card badge (`PortfolioFeed.tsx:242`).
- **`search/searchCopy.ts:10`:** `SEARCH_FIELD_PLACEHOLDER = "Fineline in Tirana"` (Home and Discover).
- **`shared/components/SiteFooter.tsx`:** `aria-label="Site footer"`, the policy links nav, "© {year} TattooOS".
- **UI parts available:** `shared/components/ui/` has `dialog.tsx`, `sheet.tsx`, `select.tsx`, `tabs.tsx`, `location-picker.tsx` (read it: reuse what fits, don't fork it), `button.tsx`.

**Step 6:**
- **`features/map/components/StudioMapPage.tsx`:**
  - `react-leaflet` `MapContainer` / `TileLayer` (OSM) / `Marker` with a `divIcon` pin;
  - the data comes from `useGetStudioMapQuery()` (`features/studios`, `GET studios/map`);
  - `GetStudioMapQuery` returns studios `IsActive && IsPublished && ListedOnDiscover`, with `latitude, longitude, name, city, slug`;
  - popups with "View studio →" and "Get directions →".
- **Dark tiles:** `index.css` already styles Leaflet inside `public-ink` (the "Leaflet dark rules" block).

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
   - The live smoke on both hosts, every project (desktop and phone): `PLAYWRIGHT_BASE_URL=<host> pnpm exec playwright test -c playwright.live.config.ts`. All pass.
   - Plus each step's own checks (§8).
6. **Fail = revert and stop.**
   1. `revert/discover-fixes-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert.
   3. **Stop the run.** Write the handoff with the failure and its evidence at the top.
   4. If the revert can't go green or deploy, say so at the top of the handoff and in `log.md`; try nothing else on production.
7. **Pass:** one `log.md` line per merge, then the next step.

## 8. Steps

### Step 1: the FAQ heading and the sign-in row (SMALL-FIXES Step 1, b and c)

- **The fixes:** SMALL-FIXES §8 1.1 (b) and (c), exactly.
- **Tests:** SMALL-FIXES 1.2, **without** the `/discover` intro tests (D1): `/faq` in the public-content loop, and the `/login` test. Mutation-check both.
- **Help:** SMALL-FIXES 1.3 for FAQ and sign-in (no change expected; say why in the PR).
- **Live check:** at 320px and 200% text on `https://tattooos.co`, `/faq` and `/login` don't scroll sideways. Save `step1-live-{faq,login}-320.png`.
- **PR title:** `fix(public): the FAQ heading and sign-in's "Forgot password?" fit a 320px phone at 200% text`.

### Step 2: the nightly clock test (SMALL-FIXES Step 2)

SMALL-FIXES §8 Step 2, every sub-step (2.1 facts, 2.2 reproduce and hypotheses, 2.3 fix, 2.4 prove with a hand-started sweep on the branch and again on `main`, 2.5 Help: none, 2.6 PR), and its §3 stops.

### Step 3: the border-colour bug (alone, D2)

**3.1 Before you change anything,** take "before" screenshots with a local build of `bdad9dd7` (`pnpm preview` plus mocked APIs, as the e2e suite does), at 1440 and 390px, in light and dark where the screen follows the scheme:
- `/`, `/discover`, `/pricing`, `/faq`, `/login`;
- the owner dashboard with a day that has all five statuses (the P3 e2e fixtures);
- artist Today;
- one settings page with tabs;
- the billing page.

Save them to `claude-shared\handoffs\discover-fixes-evidence-2026-12-19\border-before\`.

**3.2 The fix.** Move the rule into the base layer, and cover pseudo-elements:
```css
@layer base {
  *, ::before, ::after, ::backdrop, ::file-selector-button {
    border-color: var(--color-border);
  }
}
```
- Delete the unlayered rule at line 634.
- Put the new block right after the existing `@layer base` blocks (around line 577).
- Update the comment at lines 91–93 to say the rule is in `@layer base`, so border-colour classes win.
- Change nothing else in `index.css`.

**3.3 Find every place this changes.**
- `git grep -nE "border-(primary|transparent|link|rule|ring|input|destructive|warning|success|info|muted|accent|foreground|background|white|black|current|\\[)" frontend/src`, plus `/[0-9]+` opacity forms. List each hit with its file and the screen it's on.
- Take "after" screenshots of the same screens into `border-after\`, and compare each pair.
- Expected changes include, without being limited to:
  - active tabs show their violet bar;
  - inactive tabs lose their line;
  - `/40` dividers get lighter;
  - status shapes take their colours ("Requested" in the link colour, "No show" in the warning colour);
  - `border-rule` dividers use `--color-rule`.
- For every change that isn't one of those, decide whether it's the class's intended look (keep) or the class was wrong all along (§3: fix only when the intended class is obvious, else list it).

**3.4 Tests.**
- **A new vitest-free e2e test** (`frontend/e2e/border-colors.spec.ts`), with computed styles:
  - on `/discover`, the selected tab's `border-bottom-color` is `--color-primary`'s rgb and the unselected one's is `rgba(0, 0, 0, 0)`;
  - on the owner dashboard fixture, a Requested block's border colour is the link token's, and a No show block's is the warning-text token's;
  - an element with `border-rule` has `--color-rule`'s rgb.
- **Mutation check:** put the unlayered rule back; every assertion fails.
- **Live smoke:** add the `/discover` tab check (`@phone` too).
- **Keep every existing e2e and accessibility test green.** If a contrast check now fails because a border shows a colour it didn't before, the border is a non-text boundary: fix the class to one that passes 3:1. Don't weaken the test.

**3.5 Help sync.** No Help text describes border colours as grey. The status shapes are described by shape and word in `owner-dashboard`, `artist-today` and the manual. Check each quoted colour word ("dashed outline in the link colour" and so on) now matches what's drawn. If one doesn't, fix the words. Otherwise: no change, and say so in the PR. Tours: none affected; say why.

**3.6 Live check:** the smoke's tab-colour test passes on both hosts; save `border-live-discover-1440.png`.

**3.7 PR title:** `fix(css): border colours apply again (the global border-color rule moves into @layer base)`. The body has the hit list, the before/after pairs (paths), and any §3 item.

### Step 4: the feed returns a total and can sort (backend only)

**4.1 The query.**
- Add `string? Sort = null` after `Search` (values `"newest"`, `"nearest"`; null means newest).
- Change the result to a new record `PortfolioFeedPage(List<PortfolioImageResponse> Items, int Total)` in the same namespace as `PortfolioImageResponse`.

**4.2 The handler.**
- **(a) Inactive studios, before paging and counting:** add `.Where(p => db.Studios.Any(s => s.Id == p.StudioId && s.IsActive))` to `imageQuery`. Keep the later `studiosById.ContainsKey` guard as a safety net, with a comment that it should now drop nothing.
- **(b) The total:** `int total = await imageQuery.CountAsync(ct);` after every filter, before paging.
- **(c) Newest:** today's `OrderByDescending(p => p.CreatedAt).Skip.Take`, and **no** re-sort by score in step 7 (D6). Keep the score code only if another caller needs it (none does today; delete it if unused) and keep `DistanceKm`.
- **(d) Nearest** (requires `Lat` and `Lng`):
  1. From step 1's studio list, build `Dictionary<Guid, double> studioDistance` for the studios in radius.
  2. Materialize `await imageQuery.Select(p => new { p.Id, p.StudioId, p.CreatedAt }).ToListAsync(ct)`.
  3. Order in memory by `studioDistance[StudioId]`, then `CreatedAt` descending; take the page's ids.
  4. Load those images with `Include(Artist)`, and keep that order through the projection.
  5. Add a comment naming the scale limit (§3).
- **(e) Return** `new PortfolioFeedPage(items, total)`. With no images on the page, return `([], total)`, since the total can be non-zero on a page past the end.

**4.3 The validator** (new `GetPortfolioFeedQueryValidator` if none exists; else extend it):
- `Sort` is null, "newest" or "nearest";
- "nearest" requires `Lat` and `Lng`;
- keep any existing rules.

Failures answer **422** (README fact).

**4.4 The endpoint.**
- `GetPortfolioFeed` sends the handler's `Items` as the JSON body (unchanged shape) and sets `X-Total-Count: <Total>`.
- Read `sort` from the query string.
- If a CORS policy lists exposed headers for the API, add `X-Total-Count` (the app calls the API on the same origin; check `Program.cs` and say what you found).

**4.5 Tests** (unit and integration, as the existing feed tests do):
- the total with each filter;
- page 2's total equals page 1's;
- an inactive studio's images are in neither items nor total;
- a full page is never short because of one;
- newest is strictly by `CreatedAt`;
- nearest orders by studio distance, then newest;
- `sort=nearest` without lat/lng gives 422; `sort=sideways` gives 422;
- the header is present;
- the body is still a JSON array.

Mutation-check the inactive-studio and nearest tests.

**4.6 Docs.**
- `architecture.md`:
  - the security table row for `GET /api/v1/public/portfolio/feed` (line ~1438): add "returns `X-Total-Count`; `sort=newest|nearest`";
  - the API line at ~1279: add `[&sort]`;
  - a Decisions Log line "DISCOVER-FIXES D6: feed total and sort".
- `backend.md`: if it has a section on paged public reads, one line on the header pattern.

**4.7 Help sync.** None: no user-visible change in this step. Say so in the PR. Tours: none.

**4.8 Live check** (public API, read-only):
- `curl -sD - -o /dev/null "https://app.tattooos.co/api/v1/public/portfolio/feed?radiusKm=50&page=1&pageSize=1"` shows `X-Total-Count:`;
- `…&sort=nearest` without lat/lng gives 422; `…&sort=nearest&lat=41.33&lng=19.82` gives 200;
- `/` on both hosts still shows "Latest work" behaving as before (the smoke passes).

**4.9 PR title:** `feat(api): the public portfolio feed returns its total and sorts by newest or nearest`.

### Step 5: Discover, redesigned

Build after the canvas's boards **"After: first visit"**, **"After: phone"**, **"After: a filter with no results"** and **"After: location picker"**, with D3–D11.

**5.1 One container.** Header, search, tabs, filters, results and footer share `max-w-6xl mx-auto px-4` (Discover's existing `main` container), so every block has one left edge at every width.

**5.2 Header.**
- Remove the logged-out value-prop strip (lines 323–330).
- The nav keeps Map, Sign in, Sign up and "For studios". "For studios" becomes a plain outline (it's no longer violet: one filled violet per screen, the Search button).

**5.3 Heading.**
- The `<h1>` is always visible: the search title when there is one (today's `title`), else **"Find tattoo work"** (Tattoo work tab) or **"Find a studio"** (Studios tab). Size `text-3xl page-md:text-4xl font-semibold`.
- Remove the `sr-only` h1 and the pending-location hero section (lines 462–490, D1).

**5.4 The search row.**
- `SearchField` is unchanged in behaviour.
- `SEARCH_FIELD_PLACEHOLDER` becomes `"e.g. fineline in Tirana"` (Home shows it too; Marketing kept the old one on 19 Dec; D9 lists it for them).
- The hint stays at 13–14px, never larger than the label.

**5.5 The location button and picker (D4, D5).** A new `DiscoverLocation.tsx`.
- **The button:** sits beside the search field from `page-md`, and full width under it on phones.
  - Its visible text is "Near {city} · {km} km", or "{city} · Anywhere", or "Finding your location…" while geolocation runs.
  - A map-pin icon, `aria-haspopup="dialog"`, **its accessible name is its visible text** (no `aria-label`, WCAG 2.5.3).
  - 44px tall.
- **The picker:** the shared `Dialog` (a `Sheet` from the bottom on phones, if `sheet.tsx` fits).
  - Title "Where should we look?"
  - "City or town" input (prefilled; submit runs today's `handleLocationSearch`).
  - "Use my location" (today's geolocation path; hidden when `!hasGeo`).
  - A `radiogroup` "How far" with 10 km, 25 km, 50 km, 100 km, Anywhere.
  - "Cancel" and "Show results".
  - Escape closes; focus returns to the button.
- **State and URL:**
  - `radiusKm` gains `"anywhere"` (`ANYWHERE_KM = 20000`, a comment saying why, D5);
  - `nearOnly` is replaced by the radius;
  - the radius goes in the URL as `km` (`10|25|50|100|anywhere`, absent = 50), added to `DiscoverParam`, so a shared link reproduces it.
- **Both tabs** use this one location; delete the Studios tab's radius `<select>` and its "within {n} km" sentence (the button says it).

**5.6 Automatic widening (D3).**
- **When:** on either tab, the first page for the current location answers total 0, and the visitor has no style, category or words and didn't type or pick a city (`locationSource` is `"geo"` or `"default"`).
- **Then:** switch to Anywhere for this view only, and show a `role="status"` notice above the results:
  - the text "Nothing near {city} yet, so you're seeing work from everywhere." (Studios tab: "…seeing studios from everywhere.");
  - a link-styled button "Only near {city}", which restores the previous distance and stops widening for this visit (a session flag in state; nothing stored).
- **Not when:** a filter or a typed or picked city is set. The empty state offers the wider search as a button (5.9).
- **The request:** one extra feed request, only in this case. Read the total from the first page's header (5.8).

**5.7 Tabs.**
- Move the tablist under the location row and above the filters.
- The labels are "Tattoo work" and "Studios"; the `?tab` values stay `portfolio` / `studios`.
- `text-base font-medium`, 48px tall, the selected one `font-semibold` with its `border-b-2 border-primary` (visible since Step 3).
- Keep `role="tablist"` / `tab` / `aria-controls`. Add arrow-key movement between the two tabs if it isn't there (the APG tabs pattern); test it.

**5.8 Filters, count and sort.**
- **`categoryConstants.ts` labels** (§3: everywhere): "All work", "Fresh", "Healed", "Flash & designs". The `value`s are unchanged. The style row's first chip is "All styles".
- **The two rows:**
  - labelled "Show" and "Style" (visible text; each row a `role="group"` named by its label);
  - every chip a `<button aria-pressed>`, `min-h-11`, rounded-full;
  - unselected: `border` outline;
  - selected: `bg-foreground text-background font-semibold` with a check icon (selection isn't shown by colour alone);
  - rows wrap on every width (D10). One shape for both rows; `CategoryTabs` becomes chips.
- **The result bar** above the grid:
  - "{n} works in {place}" or "{n} studios in {place}", with `place` = the city, or "everywhere" for Anywhere;
  - the count comes from `X-Total-Count` (5.8.1);
  - on the Tattoo work tab, a native `<select>` "Sort" with "Newest" / "Nearest", in the URL as `sort` (absent = newest).
- **5.8.1 `publicApi.ts`:**
  - the feed's infinite query gains `sort`;
  - `transformResponse: (items, meta) => ({ items, total: Number(meta?.response?.headers.get("X-Total-Count") ?? NaN) })` (typed, no `any`);
  - every reader of the feed (Home's "Latest work", the artist pages) reads `.items`;
  - a missing header gives `total: NaN`, and the bar then shows no number rather than a wrong one.

**5.9 Empty and error states** (`PortfolioFeed.tsx`, and the Studios tab).
- **The heading names the search:** "No {style} work in {city} yet", "No work in {city} yet", "No {style} work yet", "No studios in {city} yet".
- **Body:** "TattooOS is new, so studios are still joining. Try one of these:".
- **Then buttons**, the ones that fit the case:
  - "{Style} anywhere" (with a location), sets Anywhere;
  - "Every style in {city}" (with a style);
  - "All work" (with a category);
  - "Browse studios" (Tattoo work tab) or "See tattoo work" (Studios tab).

  The first is the filled ivory button; the rest are outlines. All are 48px.
- **Remove** "Be among the first artists…" and the "Start your free trial →" link from the empty state (D11).
- **P2's `NoSearchResults`** (a search with words, style or city typed) keeps its behaviour; align its look with these buttons.
- **The error state:** "Couldn't load tattoo work. Check your connection and try again.", with a real "Try again" button (`refetch`), a 44px outline.
- **The studio line (D11):** after the results on both tabs, signed out: "Run a tattoo studio? Start your free trial" (link to `/register`, `href` checked in tests).

**5.10 Footer (D8).** Delete Discover's own footer (lines 589–611) and render `<SiteFooter />`.

**5.11 Tests.**
- **vitest (`DiscoverPage.test.tsx`, `PortfolioFeed.test.tsx`, new `DiscoverLocation.test.tsx`):**
  - the visible h1 per tab and with a search;
  - the location button's name equals its visible text, and it's visible at 390;
  - the picker: open, pick 25 km, Show results gives `km=25` in the URL and the feed request carries `radiusKm=25`; Anywhere gives `radiusKm=20000`; Escape returns focus;
  - widening: the first response with total 0 and no filters leads to a second request with Anywhere and the notice; "Only near {city}" goes back and doesn't widen again; with a style set, no widening and the empty-state buttons appear;
  - the count text from the header, and none when the header is missing;
  - sort gives `sort=nearest` in the request and the URL;
  - the chips' `aria-pressed` and the check icon;
  - tabs move with the arrow keys;
  - the footer has "Privacy Policy" (`href="/privacy"`);
  - the empty state has no `/register` link; the studio line has one.
- **Update every existing assertion** that names an old string ("Portfolio", "Near me", "Fresh Tattoos", the old empty texts, the old footer links, the value-prop line). `git grep` the old strings and short patterns (`/near me/i`, `/portfolio/i`, `/register/i`) across `frontend/src`, `frontend/e2e` and the manual, and **check every negative assertion** (README facts).
- **e2e:**
  - `reflow-200-text.spec.ts`: `/discover` content at 320 and 360px, 200% text, with geolocation **pending** (the stub from SMALL-FIXES 1.2) and with it **answered**. Nothing past the screen; the location button is fully visible.
  - `accessibility.spec.ts`: `/discover` and the open picker, light and dark, axe clean.
  - The live smoke's Discover test: the h1 "Find tattoo work", the location button visible (`@phone`), the shared footer's Privacy link, the tab colour (from Step 3).
- **Mutation checks:**
  - remove the widen rule's "no filter" condition: the style test fails;
  - give the location button an `aria-label`: the label-in-name test fails;
  - drop the `km` URL write: the link test fails.

**5.12 Help sync (definition of done).**
- **`helpContent.ts`:**
  - `client-find-a-studio`: rewrite the steps for
    - the location button and picker (city, Use my location, distance, Anywhere);
    - the "Tattoo work" and "Studios" tabs;
    - the Show and Style filters;
    - the count and the Newest / Nearest sort;
    - the automatic widening and "Only near {city}";
    - the empty-state buttons.

    Keep the search and suggestions text that's still true. Add keywords "location", "distance", "anywhere", "sort", "nearest", "map".
  - `owner-discover-listing` and `faq-not-on-discover`: keep their meaning; fix any word that names "Near me" or "Portfolio" tab.
- **Manual `frontend/public/user-manual/index.html`:**
  - `guest-discover`: the same rewrite, with a new wireframe of the desktop layout.
  - `guest-portfolio-feed`: the category names.
  - `guest-home`: the placeholder, if quoted.
  - The tip at line ~781 about the Studios tab's radius selector: rewrite it, since the radius is now in the location picker.
- **Tours:** the client tour has no Discover step, and no tour runs on public pages. No change; say why in the PR.

**5.13 Live check.**
- **On both hosts:**
  - the smoke passes (including the new Discover checks, desktop and phone);
  - `/discover` at 320px and 200% text doesn't scroll sideways;
  - the bundle has `Find tattoo work`, `Where should we look?` and `Only near` (≥1 each) and no `Filter to near me`.
- **Screenshots:**
  - `step5-live-<host>-discover-{1440,390}.png`;
  - the picker open at 1440 and 390;
  - one widened view if production has nothing near Tirana (it shows the notice live).

**5.14 PR title:** `feat(discover): one layout, a location picker, labelled filters, count and sort, and no dead ends (DISCOVER-FIXES)`.

### Step 6: the List / Map switch (D7)

**6.1 The switch.**
- A `role="group"` "View" with two `aria-pressed` buttons, "List" and "Map", beside the tabs (on phones, on the result bar's row).
- Saved in the URL as `view=map` (absent = list).

**6.2 The map** (new `DiscoverMap.tsx`, loaded with `React.lazy` so Leaflet stays out of Discover's first bundle):
- **Data:** `useGetStudioMapQuery()` (all listed studios with coordinates), filtered:
  - **Studios tab:** to the studio ids of the current nearby result (`NearbyStudioResponse.studioId`), so the map and the list show the same studios;
  - **Tattoo work tab:** to the studio slugs of the works loaded so far (`PortfolioImageResponse.studioSlug`), with a line above the map: "Pins show the studios behind the work in the list."
- **Viewport:** centred on the location; zoomed to fit the radius, or the pins when Anywhere.
- **Pins and popups:** as `StudioMapPage` has them (name, city, "View studio →", "Get directions →").
- **Size:** `h-[60vh] min-h-[360px]` on phones, `h-[640px]` from `page-md`.
- **Accessibility:**
  - the map is a `role="region"` named "Map of studios";
  - the list of the same studios stays reachable by keyboard right after it: render a visually compact list of the pinned studios under the map ("{n} studios on the map").
- **Empty:** "No studios to show on the map here yet.", with the same buttons as 5.9's Studios case.

**6.3 Tests.**
- **vitest:** the switch writes `view=map`, and the map component loads (mock `react-leaflet` as `StudioMapPage.test.tsx` does); the pins equal the filtered studios on each tab; the region name; the empty case.
- **e2e:** switch to Map on `/discover` with mocked studios, see the markers' count, open a popup, axe clean in both schemes; 320px / 200% text doesn't scroll sideways.
- **Mutation check:** remove the tab filter; the pin-count test fails.

**6.4 Help sync.**
- `client-find-a-studio`: a step for List / Map and what the pins mean.
- Manual `guest-discover`: the same, with a small wireframe; `guest-map` (if present) says the full map page still exists.
- Tours: none. Say why.

**6.5 Live check.**
- **On both hosts:** the smoke passes;
- **A new live test** (`@phone` too): Map view opens, and the region "Map of studios" is visible;
- **The bundle:** a separate chunk holds Leaflet (Discover's main chunk doesn't grow by Leaflet's size: compare chunk sizes before and after, in the PR).

**6.6 PR title:** `feat(discover): a List / Map switch (DISCOVER-FIXES)`.

### Step 7: close

- **The Marketing sheet,** `claude-shared\handoffs\code-to-marketing-discover-copy-sheet-2026-12-19.md`: every new or changed string from Steps 1–6, by file and constant, live or not. It includes:
  - the placeholder;
  - the category labels (shared with the artist page);
  - "Anywhere" (D5).

  Open questions for Marketing:
  - the category label "Flash & designs";
  - "Find tattoo work" / "Find a studio";
  - the widening notice.
- **The handoff,** `claude-shared\handoffs\code-to-desktop-discover-fixes-2026-12-19.md`, with:
  - any stop or revert at the top;
  - per step: the PR, merge sha, CI/CD runs, live check output, mutation checks;
  - Step 2's cause;
  - Step 3's hit list and before/after paths;
  - the §3 flags (Nominatim, the nearest-sort threshold).

  Plus a session file for Desktop with the board changes, Phi's queue, and README facts.
- **`log.md`:** one line per merge, one per revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Discovery with sort, count and a map.** Fresha's booker help describes sorting marketplace results by location, price, rating and who they cater to, and a map view of providers in the area (fresha.com/contact-us/for-bookers). Marketplace guidance describes location search that returns nearby results, not only exact matches, ordered by proximity, with a radius and a map (sharetribe.com/academy, "how to help your customers find the right product or service"). Steps 4–6 bring Discover to that: count, newest/nearest, a distance picker, a map.
- **Deliberate divergence:** no "Top rated" sort until ratings are live (D6).
- **One footer with the legal links on every public page** is the norm; Discover was the exception (D8).
- **Accessibility** (2.5.3 label in name, 1.4.10 reflow, non-colour selection cues): WCAG 2.2 AA.
- **Platform admin:** not touched (Step 2 tests an admin screen only).

## 10. Final self-check, then the deliverables

- [ ] Steps 1–6 merged in order (none left open), each: CI + CodeQL green, no `--admin`, CD green on both environments, live check passed.
- [ ] `git diff bdad9dd7..main --stat`: only the files §4 allows per step, their tests, the manual and Help, `architecture.md` / `backend.md` / `frontend.md`, and `docs/claude/` (this prompt).
- [ ] No migration, package, `any` or `console.log`. No PII or search text in logs. The feed's JSON body is still a list.
- [ ] No accessibility, reflow or behaviour assertion loosened; no test skipped. Every new test mutation-checked.
- [ ] Help sync exactly as each step says, with each "no change" reason in its PR.
- [ ] Every new string on the Marketing sheet.

**Deliverables:**
- **The six PRs, merged.**
- **This prompt**, committed in Step 1 as `docs/claude/overnight-prompt-discover-fixes-2026-12-19.md` (copy it from the shared folder into the worktree). Also commit `desktop-prompt-small-fixes-2026-12-19.md` as `docs/claude/overnight-prompt-small-fixes-2026-12-19.md`, since Steps 1–2 refer to it.
- **`architecture.md`:** the Decisions Log entry "DISCOVER-FIXES (Phi, 19 Dec)" with D1–D11 in a line each, and the Feature Module Map row 43's Discover sentence updated (location picker, map, `km` / `sort` / `view` params). **`frontend.md`:** a line on `DiscoverLocation`, the feed total, and the border layer.
- **The evidence folder** `claude-shared\handoffs\discover-fixes-evidence-2026-12-19\`, the Marketing sheet, the handoff, the session file.
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run DISCOVER-FIXES: read and follow claude-shared\handoffs\desktop-prompt-discover-fixes-2026-12-19.md from §0 to the
end. Base bdad9dd7. Work in a fresh worktree from origin/main. It includes SMALL-FIXES-19DEC
(claude-shared\handoffs\desktop-prompt-small-fixes-2026-12-19.md) as its Steps 1 and 2; don't run that prompt separately.

My go, for this run only: Step 1 (the overflows at 200% text on the FAQ heading and sign-in's "Forgot password?"; the
Discover intro is left to Step 5), Step 2 (find the cause of the failing nightly clock test, fix it in test code, prove
it with a hand-started sweep), Step 3 (the border-colour fix, alone, with before/after screenshots), Step 4 (the
portfolio feed's total and sort), Step 5 (the Discover redesign) and Step 6 (the List / Map switch), in that order, each
as its own PR, without asking me. The run ends with every PR MERGED, not open: merge each to main when CI and CodeQL are
green, let CD deploy it to production and staging, and run the live check on https://tattooos.co and
https://app.tattooos.co (public pages and public API endpoints, read-only, no sign-in). If a live check fails, revert
that merge, confirm the revert is live, and stop. Stop as well if a step stays red after three fix rounds, a new
code-scanning alert appears, or a migration or new package turns out to be needed. If the clock test's cause is in app
code, or no cause is found, write the diagnosis and don't change app code. Everything else in the prompt's do-not-touch
list and constraints still applies. Write the handoff and the Marketing copy sheet at the end, whatever happens.
```
