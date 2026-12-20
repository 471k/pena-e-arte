# Overnight prompt: PAGES-ON-DEMAND, code splitting, with the Redis wait test and two Discover leftovers (20 Dec 2026)

| | |
|---|---|
| Date | 2026-12-20, written by Claude Desktop |
| Requester | Phi. Form "After DISCOVER-FIXES: 3 decisions, 20 Dec" (claude.ai artifact `a26b9672`), saved 12:46 Paris: **pages "Go, next"** (before OLD-KEY-DELETION) · **Redis "Step 1"** · **leftovers "Visible two"**. Copy: `claude-shared\landing-page\forms\decisions-2026-12-20-after-discover-fixes.html` |
| Origin | `claude-shared\handoffs\code-to-desktop-session-discover-fixes-2026-12-20.md` §4 items 1–2 and §7 (leftovers 1 and 2), and the run handoff `code-to-desktop-discover-fixes-2026-12-19.md` (its items 11 and 12) |
| Mode | **Fully autonomous, no user present.** Three PRs in order, each **merged** to `main` when green, deployed, and checked live before the next (§7). **The run ends with every step merged**, not with open PRs. |
| Base | `a2ef8a42` (main = production = staging, 20 Dec 11:37) |
| Hosts | Live checks read **public pages only** on `https://tattooos.co` and `https://app.tattooos.co`. No sign-in on any hosted site. |

## 0. Before you start

```bash
git fetch origin
git log -1 --format=%H origin/main   # expect a2ef8a42…. If main moved: read git log a2ef8a42..origin/main; anything touching a file
                                     # named in §6: stop and report.
```

- **Worktree:** a **fresh worktree from `origin/main`** for each step; read code with `git show origin/main:<path>`. The main checkout is far behind and its pull stops on untracked prompt copies.
- Not in the Tuesday 04:00–08:00 window. CI/CD download failures before any build or test are reruns.
- **Measure first (Step 3 depends on it):** in the Step 3 worktree, before any change, run `pnpm build` and record:
  - every file in `dist/assets/` with its size and gzip size (`gzip -c f | wc -c`);
  - the entry script's name (from `dist/index.html`).

  Code's session file says the app is one 3.2 MB script; confirm that number.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | `fix/redis-wait-test-2026-12-20` | **REDIS-WAIT-TEST:** `WaitsUntilTheConnectionComesUp` stops depending on a slow runner | Nobody (test code); CI stops failing on it at random |
| 2 | `fix/discover-leftovers-2026-12-20` | **Two leftovers:**<br>- an invalid field's focus ring is visible on dark pages;<br>- the Studios tab shows studios (not only loading cards) while the browser's location question is unanswered | Keyboard users; visitors who haven't answered the location question |
| 3 | `feat/pages-on-demand-2026-12-20` | **PAGES-ON-DEMAND:** each page's code loads when the page is opened, with a loading indicator between pages and a safe recovery when a deploy has replaced the files an open tab expects | Every visitor: a faster first visit |
| 4 | — | Close: handoff, session file, log | — |

About 4 to 6 hours.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| P1 | **The order:** the Redis test, then the leftovers, then code splitting, the riskiest last, so a revert of Step 3 leaves 1 and 2 live. | Form; Desktop for the order |
| P2 | **Split by route, with React Router's route `lazy`.** The app already uses `createBrowserRouter` (a data router), which supports a `lazy` function per route that resolves the route's component, so the router itself waits for the code before rendering ("Lazy Route Modules", React Router 6.9 and later; this repo is on `react-router-dom` ^7.18). Not `React.lazy` plus `Suspense` around routes. | Desktop |
| P3 | **What stays in the first script:**<br>- the app shell (`main.tsx`, the store, the router definition, `ErrorBoundary`, the four role layouts, the guards, the toaster, `AppUpdateBar`, the cookie banner);<br>- **the home page `/`**, the first screen of every new visitor, so it paints without a second request;<br>- `NotFoundPage`.<br>**Everything else is lazy:** every other public page, auth pages, every role's pages, every admin page. | Desktop |
| P4 | **After a deploy, an open tab recovers by reloading once.** The old build's chunks disappear with each deploy (nginx's `/assets/` answers 404, never HTML: `nginx.conf.template` line 45, `try_files $uri =404`). Handle Vite's `vite:preloadError` with a once-per-build reload guard in `sessionStorage`. If it still fails, the route's error screen says a new version is out and offers "Reload". | Desktop (Vite's troubleshooting guide: reload the page when chunks are missing) |
| P5 | **The two leftovers are the visible ones only.** The 40-studio cap, the in-memory "Nearest" sort and the 201 click-after-find tests stay on the backlog. | Form "Visible two" |
| P6 | **No new package.** No bundle-analysis plugin; measure with `pnpm build`'s own output and `gzip`. | Constraints |

## 3. Decisions to flag, not make

- **Keeping the previous build's chunks on the server** (so open tabs never miss a file) is the other half of the deploy-skew fix. It needs a CD or image change (copy the previous `assets/` into the new image, or serve assets from object storage). Not in this run: flag it in the handoff with a short design.
- **Prefetching likely next pages** (for example Discover's code while on Home, or the role home after sign-in) is an optimisation. Add it only for the two cases named in §8 3.4; anything else goes in the handoff as a suggestion.
- **A page whose code turns out to be shared and heavy** (for example Leaflet, used by `/map`, Discover's map view, the studio location picker and Live Traffic) gets its own chunk naturally once every user of it is lazy. Don't hand-tune `manualChunks` unless a measurement in the PR shows a clear win. If you do, explain it.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds:
  - the brand package, the `[data-theme]` blocks, the role layouts' look, `SiteFooter.tsx`;
  - booking, payments, POK, billing, auth logic, migrations;
  - legal texts, `docs/user-manual.html`;
  - all provider dashboards.
- **This run's exceptions, each only in its own step:**
  - Step 1: `tests/Pena_e_Arte.UnitTests/Services/RedisConnectionWaitTests.cs` only.
  - Step 2: the `aria-invalid` ring classes in `shared/components/ui/input.tsx`, `textarea.tsx`, `select.tsx`; `features/public/components/DiscoverStudios.tsx`; their tests.
  - Step 3:
    - `frontend/src/app/router.tsx`;
    - a new `frontend/src/app/lazyPage.tsx` (or similar);
    - `frontend/src/main.tsx` (the `vite:preloadError` handler);
    - a route-level loading indicator;
    - feature `index.ts` barrels, **only** to stop the router or another eager module from importing pages through them;
    - `frontend/vite.config.ts` **only** if §3's `manualChunks` case is proven;
    - tests.
- **No change** to `nginx.conf.template`, the Dockerfile, k8s or workflows (§3 flags the server-side half).
- No migration, no new package. No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages:** no new npm or NuGet packages.
- **Data fetching:** no `useEffect` for data fetching (RTK Query owns requests; browser side effects and debounce timers are the approved exceptions).
- **Types:** TypeScript strict, no `any`. Explicit C# types.
- **Logging:** no `console.log` in production paths (the preload handler may use the app's existing error reporting, if any, else nothing). Never log PII.
- **Tests** ship with every change; mutation-check each new test (it fails with the fix taken out), and say how in the PR.
- **WCAG 2.2 AA:**
  - focus visible;
  - non-text contrast 3:1;
  - reflow at 320px / 200% text;
  - reduced motion respected (the loading indicator).

## 6. Read first (live source at `a2ef8a42`, verified by Desktop)

**Step 1, `tests/Pena_e_Arte.UnitTests/Services/RedisConnectionWaitTests.cs`:**
```csharp
    [Fact]
    public async Task WaitsUntilTheConnectionComesUp()
    {
        IConnectionMultiplexer connection = Substitute.For<IConnectionMultiplexer>();
        connection.IsConnected.Returns(false, false, false, true);

        await RedisConnectionWait.WaitUntilConnectedAsync(connection, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(10));

        _ = connection.Received(4).IsConnected;
    }
```
- Its neighbour `GivesUpAfterTheMaximum_WhenRedisStaysDown` uses `SteppingMonotonicClock clock = new(stepPerRead: TimeSpan.FromMilliseconds(20));`, passes it as the last argument (`…, CancellationToken.None, clock)`), and guards with `.WaitAsync(TimeSpan.FromSeconds(10))`.
- **The failure:** clock-sweep run 50269590959 (18 Dec), two backend legs, "3 checks instead of 4"; the test ran 5 to 6 real seconds against its 5 s maximum.

**Step 2:**
- `shared/components/ui/input.tsx:11` ends with `aria-invalid:border-destructive-text aria-invalid:focus-visible:ring-destructive`;
- `textarea.tsx:16` has `aria-invalid:border-destructive-text aria-invalid:focus-visible:ring-destructive`;
- `select.tsx:20` has `aria-invalid:border-destructive-text aria-invalid:focus:ring-destructive`.
- **The tokens** (`index.css`): `--color-destructive` is the destructive **fill** (dark mode `hsl(0 62.8% 30.6%)`, too dark for a ring on a dark canvas). `--color-destructive-text` is the readable red in every theme: `hsl(0 74% 42%)` light, `hsl(0 90% 65%)` dark, After Hours `#A22434` / `#FFB7BD` (the comments give 6.56 and 10.87 against the canvas), `public-ink` `#FFB7BD`.
- **`features/public/components/DiscoverStudios.tsx`, lines 48–60:**
  ```tsx
  const near = useGetNearbyStudiosQuery({ lat: lat ?? 0, lng: lng ?? 0, radiusKm: radiusInKm(radius) }, { skip: !located });
  const leftOut: boolean = search.style !== null || search.rest.trim() !== "";
  // D3, the same rule as the work feed's (PortfolioFeed.tsx).
  const mayWiden: boolean = near.currentData?.length === 0 && radius !== "anywhere" && locationSource !== "search"
    && !stayNear && !leftOut;
  const wide = useGetNearbyStudiosQuery({ lat: lat ?? 0, lng: lng ?? 0, radiusKm: radiusInKm("anywhere") }, { skip: !mayWiden });
  ```
  While `located` is false (the location question unanswered), `near` is skipped and the tab shows only loading cards. The Tattoo work tab shows everyone's work meanwhile (run handoff item 12). `discoverLocation.ts` has `ANYWHERE_KM = 20_000` and `radiusInKm`; `defaultLocation.ts` has `DEFAULT_LAT`, `DEFAULT_LNG`, `DEFAULT_CITY`.

**Step 3:**
- **`frontend/src/app/router.tsx` (648 lines)** imports every page eagerly, mostly through feature barrels:
  ```ts
  import { LoginPage, ForgotPasswordPage, … } from "@/features/auth";
  import { RegisterStudioPage, StudioProfilePage } from "@/features/studios";
  import { BillingPage, PokReturnPage, SubscribePage } from "@/features/billing";
  …
  import { AdminDashboardPage, AdminStudioListPage, … PlatformHealthPage } from "@/features/platform";
  import { PublicThemeScope, StudioPortfolioPage, … DiscoverPage, HomePage, … FaqPage } from "@/features/public";
  ```
  - It uses `createBrowserRouter`; routes wrap pages as `element: <ErrorBoundary><Page /></ErrorBoundary>` (for example `{ index: true, element: <ErrorBoundary><MyStudiosPage /></ErrorBoundary> }`).
  - `IndexRedirect` renders `<HomePage />` when signed out.
- **No `lazy(` anywhere in `frontend/src`** (Desktop checked).
- **Barrels re-export more than pages:** for example `features/public/index.ts` exports `publicApi` and its hooks, and `features/studios` exports `useGetStudioMapQuery`. Importing a barrel from an eager module pulls every page it re-exports into the first script. Eager code must import hooks and slices from their own files, not from a barrel that also exports pages. Find each such import with `git grep -n "from \"@/features/[a-z-]*\";" frontend/src` and check what each barrel re-exports.
- **`frontend/vite.config.ts`:** plugins `react()`, `tailwindcss()`, `appVersionPlugin(...)`; no `build` options.
- **`frontend/nginx.conf.template`:**
  - `location /assets/` sends `Cache-Control: public, max-age=31536000, immutable` and `try_files $uri =404` (a missing chunk is a real 404, not HTML);
  - `/version.json` is `no-store`.
- **`features/app-version/components/AppUpdateBar.tsx`** polls `/version.json` every 5 minutes and on focus, and offers a reload when a newer build is live. Reuse its words for the chunk-failure screen if they fit.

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
   - Plus each step's own checks (§8).

   Production has no published studio or work: anything needing them is checked with fake data in the browser tests, not live (README fact).
6. **Fail = revert and stop.**
   1. `revert/pages-on-demand-step<N>`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD.
   2. Confirm `/version.json` shows the revert.
   3. **Stop the run.** Write the handoff with the failure and its evidence at the top.
   4. If the revert can't go green or deploy, say so at the top of the handoff and in `log.md`; try nothing else on production.
7. **Pass:** one `log.md` line per merge, then the next step.

## 8. Steps

### Step 1: REDIS-WAIT-TEST (test code only)

**1.1** Give `WaitsUntilTheConnectionComesUp` the stepping clock, as its neighbour does:
```csharp
    [Fact]
    public async Task WaitsUntilTheConnectionComesUp()
    {
        IConnectionMultiplexer connection = Substitute.For<IConnectionMultiplexer>();
        connection.IsConnected.Returns(false, false, false, true);
        SteppingMonotonicClock clock = new(stepPerRead: TimeSpan.FromMilliseconds(10));

        await RedisConnectionWait.WaitUntilConnectedAsync(
                connection, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(1), CancellationToken.None, clock)
            .WaitAsync(TimeSpan.FromSeconds(10));

        _ = connection.Received(4).IsConnected;
    }
```
- Add a short doc comment: the clock steps per read, so the 5 s maximum is never reached on any runner, and the count proves it waited for the fourth check.
- Adjust the step and poll values only if `RedisConnectionWait`'s signature or reads differ from what this assumes. Read it first and say what you found.

**1.2 Mutation check:** make `WaitUntilConnectedAsync` return after the first poll; the test must fail (fewer than 4 checks). Restore.

**1.3 Prove it:**
- run the test 50 times in a loop locally (`dotnet test --filter …`, all pass);
- start the clock sweep by hand on the branch (`gh workflow run clock-sweep.yml --ref fix/redis-wait-test-2026-12-20`); every backend leg passes this test;
- after the merge, start it once more on `main`; record both run ids.

**1.4 Help:** none (test code). Say so in the PR. Tours: none.

**1.5 Live check:** §7.5 basics (no user-visible change).

**1.6 PR title:** `test(infra): the Redis wait test counts checks on a stepping clock, not real seconds`.

### Step 2: the two visible leftovers

**2.1 The focus ring of an invalid field.** In `input.tsx`, `textarea.tsx` and `select.tsx`, replace `ring-destructive` in the `aria-invalid` focus classes with `ring-destructive-text`:
- input and textarea: `aria-invalid:focus-visible:ring-destructive-text`;
- select: `aria-invalid:focus:ring-destructive-text`.

Nothing else in those class strings changes. In the PR, give the ring's contrast against the canvas in each theme (light, dark, After Hours light/dark, `public-ink`) from the token values in §6. All must be ≥ 3:1 (non-text contrast).

**2.2 The Studios tab while the location is pending.** In `DiscoverStudios.tsx`, while `located` is false, list studios from everywhere, as the Tattoo work tab shows everyone's work:
- query `useGetNearbyStudiosQuery({ lat: DEFAULT_LAT, lng: DEFAULT_LNG, radiusKm: ANYWHERE_KM })`;
- show a `role="status"` line above the list. Use the Tattoo work tab's own pending-state words if it has a line; else "Finding your location… Meanwhile, here are studios from everywhere.";
- switch to the located query as soon as `located` turns true. The widening rule (D3) applies only to the located query;
- reuse `discoverCopy.ts` for the new string, and list it for Marketing.

**2.3 Tests.**
- **vitest:**
  - **inputs:** each of the three components with `aria-invalid="true"` carries `ring-destructive-text` and not `ring-destructive` in its focus classes;
  - **`DiscoverStudios`:** with `located` false, one request with `radiusKm=20000` and the default point, the status line, studio cards (not only skeletons); when located, the located request and no status line.
- **e2e:**
  - in `accessibility.spec.ts`, on a dark page (`/login` in dark, or the sign-up page), submit an empty required field and Tab back to it: the focused invalid field's `box-shadow` (Tailwind's ring) colour is the destructive-text token's rgb, and axe stays clean;
  - on `/discover?tab=studios` with geolocation held pending (the stub from DISCOVER-FIXES' reflow test), studio cards are visible.
- **Mutation checks:** put `ring-destructive` back (the ring test fails); restore `skip: !located` alone (the pending test fails).

**2.4 Help sync.**
- `helpContent.ts`: the `client-find-a-studio` article's Studios step gains one sentence: while your location is being found, the Studios tab shows studios from everywhere, then switches to the ones near you.
- Manual `guest-discover`: the same sentence.
- The focus ring: no Help text describes it; no change. Say so in the PR.
- Tours: none on public pages. Say why.

**2.5 Live check:** §7.5. Then, at 1440 in dark on `https://tattooos.co/login`, submit empty and Tab to the field; the ring is visibly red. Save `step2-live-login-invalid-focus.png`.

**2.6 PR title:** `fix(ui): an invalid field's focus ring is visible on dark pages; the Studios tab shows studios while the location is pending`.

### Step 3: PAGES-ON-DEMAND

**3.1 A small helper,** `frontend/src/app/lazyPage.tsx`, so every route stays one line and keeps its `ErrorBoundary`:
```tsx
import type { ComponentType } from "react";
import { ErrorBoundary } from "@/shared/components/ErrorBoundary";

/** A route's `lazy`: loads the page's module when the route is first matched, and wraps the page as every route did. */
export function lazyPage<M extends Record<string, unknown>, K extends keyof M & string>(
  load: () => Promise<M>, exportName: K,
): () => Promise<{ Component: ComponentType }> {
  return async () => {
    const module: M = await load();
    const Page = module[exportName] as ComponentType;
    return { Component: () => <ErrorBoundary><Page /></ErrorBoundary> };
  };
}
```
Type it without `any`. If `ComponentType` needs props for some pages, wrap those few by hand. Name the inner component for React DevTools if the linter asks.

**3.2 The router.**
- **Every route except P3's eager ones** changes from `element: <ErrorBoundary><XPage /></ErrorBoundary>` to `lazy: lazyPage(() => import("@/features/<feature>/components/XPage"), "XPage")`. Import from the **component file**, never from the feature barrel; a barrel import makes every page in that barrel one chunk with the first one opened.
- **Routes that wrap a page in something else** (for example `/discover` in `<PublicThemeScope>`, `SupportViewWriteGuard`) keep that wrapper: lazy-load only the page inside it, or give the helper an optional wrapper. Read each route and keep its exact tree.
- **The eager imports** (P3) come from component files too. `IndexRedirect` keeps `HomePage` eager.
- **Layouts and guards** stay `element`s, eager.
- **Remove every now-unused barrel import** from `router.tsx`.

**3.3 Nothing eager may pull pages back in.**
- After 3.2, build and check the entry script:
  - it must not contain strings unique to lazy pages: pick five, one each from an admin page, the owner dashboard, billing, the booking flow and Discover (for example a heading constant), and `grep -c` them in the entry file (expect 0 each), and in some other chunk (expect ≥1);
  - it must contain Home's (`Find the right studio`) and the update bar's words.
- Where a page's string shows up in the entry, follow the import chain (`vite build --debug` or reading imports) and fix the eager import: point it at the hook's own file instead of the barrel.

**3.4 Between pages and on first load.**
- **(a) A route-level loading indicator.** In the root route's layout, when `useNavigation().state === "loading"` for more than 150 ms:
  - show a 3px bar at the top in `--color-primary`, a CSS animation that stops under `prefers-reduced-motion` (a static bar);
  - plus a visually hidden `role="status"` "Loading page…";
  - the current page stays visible until the next one's code arrives (the router does this with `lazy`).
- **(b) First load of a lazy route** (a deep link such as `/discover` or `/dashboard`): give the root route a `HydrateFallback` (React Router's fallback while initial lazy routes load). It shows the page background and, after 300 ms, a centred spinner with "Loading…" (not a blank white page). Check it in both themes and in `public-ink`.
- **(c) Prefetch, two cases only** (§3):
  - on `/`, after the page is idle (`requestIdleCallback`, with a `setTimeout` fallback), import Discover's page module;
  - after sign-in succeeds, import the signed-in role's home page module before navigating.

  Both are fire-and-forget; failures are ignored.

**3.5 Deploy skew (P4).** In `main.tsx`, before the router mounts:
```ts
// After a deploy the previous build's chunks are gone (nginx /assets/ answers 404). A tab opened before the deploy
// fails its next lazy import; reload once to fetch the new build. The guard stops a reload loop.
window.addEventListener("vite:preloadError", (event: Event) => {
  const key = "tattooos:chunk-reload";
  let last = 0;
  try { last = Number(sessionStorage.getItem(key) ?? 0); } catch { return; }
  if (Date.now() - last < 60_000) return;          // reloaded a minute ago: let the route's error screen show
  try { sessionStorage.setItem(key, String(Date.now())); } catch { return; }
  event.preventDefault();
  window.location.reload();
});
```
- Type the event properly; Vite's type is `VitePreloadErrorEvent`, if available, without `any`.
- **On the route side:** when a `lazy` import still fails, the route's error element shows "A new version of TattooOS is out." with a "Reload" button. Reuse `AppUpdateBar`'s words if they fit. It must not be the generic error page.
- Don't retry the import itself (a failed dynamic import can't be retried in browsers).

**3.6 Tests.**
- **vitest:**
  - `lazyPage` returns a `Component` wrapped in `ErrorBoundary` (render it with a test module);
  - the preload handler reloads once and not twice within 60 s (mock `location.reload`, `sessionStorage`);
  - the chunk-failure error element shows the reload message.
- **e2e (new `frontend/e2e/pages-on-demand.spec.ts`):**
  - **`/` signed out:** record script requests (`page.on("request")`). No request for a chunk whose name contains `Admin`, `Platform`, `Dashboard`, `Billing` or `Schedule`, and the total JS transferred is below the threshold of 3.7.
  - **Navigation:** from `/` to `/discover` (signed out), and from sign-in to the owner dashboard (mocked, as the existing e2e signs in). Each loads its page, and the status text "Loading page…" appears and disappears when the network is throttled (CDP `Network.emulateNetworkConditions`).
  - **Deep link:** `/pricing` and `/dashboard` (signed in, mocked) render with no console error.
  - **Deploy skew:** load `/`, then make the Discover chunk's request answer 404 (`page.route`) and navigate to `/discover`. The page reloads once. With the 404 kept, the reload message shows and there's no reload loop (count navigations).
- **The full regression must stay green:** every e2e spec, including accessibility and the reflow specs. Pages now load asynchronously, so some existing tests may need to wait for a heading before asserting. Fix such waits properly (`findBy…`, `expect(...).toBeVisible()`); don't add sleeps.
- **Mutation checks:**
  - import one admin page eagerly again: the `/` request test fails;
  - remove the reload guard: the loop test fails.

**3.7 The numbers (definition of done).** In the PR, a before/after table from §0 and the new build:

| | Before | After |
|---|---|---|
| Entry script | raw / gzip | raw / gzip |
| JS fetched by `/` | | |
| JS fetched by `/discover` | | |
| Chunk count | | |

- **Target:** the entry script's gzip size **at most half** of before.
- If that isn't met, find what keeps it large (the biggest eager modules), fix the eager imports within §4, and if still not met, say why in the PR and the handoff. Don't force it with `manualChunks` hacks.
- Set 3.6's "JS fetched by `/`" threshold to the measured after-value plus 10%.

**3.8 Help sync.**
- **No Help text describes how pages load.** The loading bar and the "new version" screen are new visible states. Add one FAQ-style line to `helpContent.ts`'s general troubleshooting article (find the article that covers "page won't load" or the update bar; quote its id in the PR): "After an update, an open page may reload itself once to fetch the new version." Add the same to the manual's troubleshooting section.
- Tours: none affected (the tours' selectors are on pages that still render the same elements; run the tour e2e to prove it). Say so.

**3.9 Live check.**
- **On both hosts:** the smoke passes (it opens `/`, `/discover`, `/pricing` and more on fresh loads).
- **Fetch `/`,** read the entry script's URL from the HTML, and download it. Its size matches the PR's "after" (±2%), and the five lazy-page strings of 3.3 are absent from it.
- **Open `/discover` in a fresh browser** and confirm one or more additional `/assets/*.js` requests (the lazy chunk); save the request list to the evidence folder.
- **Deep link** `https://tattooos.co/pricing` in a fresh browser renders (no blank page); screenshot.

**3.10 Docs.**
- `architecture.md`:
  - a Decisions Log entry "PAGES-ON-DEMAND (Phi, 20 Dec)" with P1–P6;
  - a line in the frontend section: routes load lazily through `lazyPage`; eager = shell, Home, NotFound; never import pages from barrels in eager code.
- `frontend.md`: the same rule, plus the `vite:preloadError` handler and why.
- README facts are Desktop's (§10).

**3.11 PR title:** `perf(app): pages load on demand; the first script carries only the shell and the home page`.

### Step 4: close

- **The handoff,** `claude-shared\handoffs\code-to-desktop-pages-on-demand-2026-12-20.md`, with:
  - any stop or revert at the top;
  - per step: the PR, merge sha, CI/CD runs, live check output, mutation checks;
  - the Redis sweep run ids;
  - Step 3's before/after table and the chunk list;
  - the §3 flags (keeping the previous build's assets, with a short design; prefetch suggestions);
  - the string for Marketing (2.2).
- **A session file for Desktop** with the board changes (REDIS-WAIT-TEST, the two leftovers, PAGES-ON-DEMAND done or not), Phi's queue, and README facts.
- **Evidence** in `claude-shared\handoffs\pages-on-demand-evidence-2026-12-20\`.
- **`log.md`:** one line per merge, one per revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Route-level code splitting** is the documented norm for single-page apps of this size. React Router added `lazy` route modules so a data router can keep bundles small and split by route, and both Vite's and React Router's docs describe it. A 3.2 MB single script for a visitor who opens one studio link is well behind that norm. (Not measured app by app against the benchmark set this run: it's an engineering standard, not a feature choice.)
- **Deploy skew:** Vite's troubleshooting guide names version skew after a deploy as the usual cause of failed dynamic imports, and recommends reloading the page when chunks are missing. P4 follows that; §3 flags the server-side half (keeping old chunks).
- **Platform admin:** admin pages become lazy like the rest; no admin behaviour changes.

## 10. Final self-check, then the deliverables

- [ ] Steps 1–3 merged in order (none left open), each: CI + CodeQL green, no `--admin`, CD green on both environments, live check passed.
- [ ] `git diff a2ef8a42..main --stat`: only the files §4 allows per step, their tests, Help and the manual, `architecture.md`, `frontend.md`, and `docs/claude/` (this prompt).
- [ ] No migration, package, `any` or `console.log`. No workflow, nginx, Dockerfile or k8s change.
- [ ] No accessibility, reflow or behaviour assertion loosened; no test skipped; no `waitForTimeout` added. Every new test mutation-checked.
- [ ] Step 3's table in the PR; the entry script at most half its gzip size before, or the reason written down.
- [ ] Help sync as each step says, with each "no change" reason in its PR.

**Deliverables:**
- **The three PRs, merged.**
- **This prompt**, committed in Step 1 as `docs/claude/overnight-prompt-pages-on-demand-2026-12-20.md` (copy it from the shared folder into the worktree).
- **The handoff, the session file, the evidence folder.**
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run PAGES-ON-DEMAND: read and follow claude-shared\handoffs\desktop-prompt-pages-on-demand-2026-12-20.md from §0 to the
end. Base a2ef8a42. Work in a fresh worktree from origin/main.

My go, for this run only: Step 1 (the Redis wait test on a stepping clock, test code only), Step 2 (an invalid field's
focus ring visible on dark pages, and the Studios tab showing studios while the location question is unanswered), and
Step 3 (pages load on demand, with a loading indicator and a once-only reload after a deploy), in that order, each as
its own PR, without asking me. The run ends with every PR MERGED, not open: merge each to main when CI and CodeQL are
green, let CD deploy it to production and staging, and run the live check on https://tattooos.co and
https://app.tattooos.co (public pages, read-only, no sign-in). If a live check fails, revert that merge, confirm the
revert is live, and stop. Stop as well if a step stays red after three fix rounds, a new code-scanning alert appears,
or a migration, new package, or nginx, Dockerfile, k8s or workflow change turns out to be needed. Everything else in the
prompt's do-not-touch list and constraints still applies. Write the handoff at the end, whatever happens.
```
