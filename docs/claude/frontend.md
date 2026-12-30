# Frontend Instructions — React 19 + Redux Toolkit

> Load this file when working on anything inside `src/frontend/`.

---

## Project Layout

```
src/frontend/src/
├── app/
│   ├── store.ts                root Redux store
│   ├── router.tsx              React Router v7 setup + role guards
│   ├── lazyPage.tsx            a route whose page is fetched when it is opened (see "Pages load on demand")
│   ├── chunkReload.ts          the one automatic reload, when a deploy has replaced the page files
│   └── hooks.ts                typed useAppDispatch / useAppSelector
│
├── features/                   one folder per domain
│   ├── appointments/
│   │   ├── appointmentsApi.ts  RTK Query slice
│   │   ├── appointmentsSlice.ts local UI state if needed
│   │   ├── components/
│   │   └── index.ts            public exports only
│   ├── auth/
│   ├── clients/
│   ├── billing/
│   ├── designs/
│   └── notifications/
│
├── shared/
│   ├── components/             Button, Modal, Avatar, DataTable…
│   ├── hooks/                  useSignalR, useCurrentUser, usePermission
│   ├── utils/                  formatDate, formatCurrency, cn()
│   └── types/                  global TypeScript types
│
└── layouts/
    ├── ClientLayout.tsx
    ├── ArtistLayout.tsx
    ├── OwnerLayout.tsx
    └── AdminLayout.tsx
```

---

## Navigation (sidebar)

Every role layout (`Client`/`Artist`/`Owner`/`Admin`) renders the same vertical, Cloudflare-style
sidebar. Do not hand-roll a top nav in a layout, and do not add a flat `NavItem[]` — add entries to
the layout's `NavSection[]`.

```
shared/types/navItem.ts            NavItem (link) · NavGroup (expandable, has children) · NavSection (labelled block)
shared/components/SidebarNav.tsx   renders sections + groups; `collapsed` = icon rail, `touch` = 44px rows
shared/components/AppSidebar.tsx   desktop (lg+) sticky, scrollable aside; Collapse button + Ctrl/Cmd+B; persists "sidebar-collapsed"
shared/components/NavDrawer.tsx    below lg: hamburger + Sheet rendering the same SidebarNav
shared/hooks/useNavShell.ts        drawer open state + onboarding-tour reveal (pass to HeaderActions' help.onBeforeTourStep)
shared/utils/navSections.ts        withNavBadges / pruneNavSections / flattenNavItems / active-route helpers
layouts/artistNavSections.tsx      artist menu, shared by ArtistLayout and OwnerLayout's artist mode
```

Rules when adding a menu item:

- Put it in the category it belongs to (a `NavGroup` for 2+ related pages, a plain `NavItem` for a
  standalone destination) under a labelled `NavSection`. Keep the most-used destinations top-level.
- Layout header is a fixed `h-14`; `AppSidebar` sticks at `top-14` and is `100vh - 3.5rem` tall. Keep both in sync.
- A link that needs an onboarding-tour target keeps its `tourId` (`<role>-<thing>-nav`). The sidebar
  opens the group / expands the rail for that step automatically — the `-nav"]` selector suffix is
  what triggers it, so don't rename that convention.
- Live counts go through `withNavBadges(sections, { "<Item label>": count })`; a folded group shows
  the sum of its children.
- `end: true` on any item whose href is a prefix of a sibling's (e.g. `/clients/me` vs
  `/clients/me/payment-methods`), otherwise both highlight.

---

## Redux Store Structure

```typescript
// app/store.ts — actual slices as of 2026-06-11
export const store = configureStore({
  reducer: {
    auth:          authReducer,
    ui:            uiReducer,
    notifications: notificationsReducer,
    // RTK Query reducers (add new api slices here as features are built)
    [appointmentsApi.reducerPath]:  appointmentsApi.reducer,
    [clientsApi.reducerPath]:       clientsApi.reducer,
    [billingApi.reducerPath]:       billingApi.reducer,
    [studiosApi.reducerPath]:       studiosApi.reducer,
    [designsApi.reducerPath]:       designsApi.reducer,
    [authApi.reducerPath]:          authApi.reducer,
    [filesApi.reducerPath]:         filesApi.reducer,
    [intakeFormsApi.reducerPath]:   intakeFormsApi.reducer,
    [consentFormsApi.reducerPath]:  consentFormsApi.reducer,
    [depositRulesApi.reducerPath]:  depositRulesApi.reducer,
    [platformApi.reducerPath]:      platformApi.reducer,   // admin platform
  },
  middleware: (getDefault) =>
    getDefault()
      .concat(appointmentsApi.middleware)
      .concat(clientsApi.middleware)
      .concat(billingApi.middleware)
      .concat(studiosApi.middleware)
      .concat(designsApi.middleware)
      .concat(authApi.middleware)
      .concat(filesApi.middleware)
      .concat(intakeFormsApi.middleware)
      .concat(consentFormsApi.middleware)
      .concat(depositRulesApi.middleware)
      .concat(platformApi.middleware),
});

export type RootState   = ReturnType<typeof store.getState>;
export type AppDispatch = typeof store.dispatch;
```

Always use typed hooks from `app/hooks.ts`, never raw `useDispatch`/`useSelector`:
```typescript
export const useAppDispatch = () => useDispatch<AppDispatch>();
export const useAppSelector: TypedUseSelectorHook<RootState> = useSelector;
```

---

## RTK Query Pattern

One `createApi` call per domain. Keep in `features/<domain>/<domain>Api.ts`.

```typescript
// features/appointments/appointmentsApi.ts
export const appointmentsApi = createApi({
  reducerPath: "appointmentsApi",
  baseQuery: fetchBaseQuery({
    baseUrl: "/api/v1/",
    prepareHeaders: (headers, { getState }) => {
      const { token, tenantId } = (getState() as RootState).auth;
      if (token)    headers.set("Authorization", `Bearer ${token}`);
      if (tenantId) headers.set("X-Tenant-Id", tenantId);
      return headers;
    },
  }),
  tagTypes: ["Appointment"],
  endpoints: (builder) => ({
    getAppointments: builder.query<AppointmentResponse[], void>({
      query: () => "appointments",
      providesTags: ["Appointment"],
    }),
    createAppointment: builder.mutation<AppointmentResponse, CreateAppointmentRequest>({
      query: (body) => ({ url: "appointments", method: "POST", body }),
      invalidatesTags: ["Appointment"],
    }),
  }),
});

export const {
  useGetAppointmentsQuery,
  useCreateAppointmentMutation,
} = appointmentsApi;
```

---

## Auth Slice

```typescript
// features/auth/authSlice.ts
interface AuthState {
  user:     User | null;
  token:    string | null;
  tenantId: string | null;
  role:     Role | null;
}

const authSlice = createSlice({
  name: "auth",
  initialState: { user: null, token: null, tenantId: null, role: null } as AuthState,
  reducers: {
    setCredentials: (state, { payload }: PayloadAction<AuthPayload>) => {
      state.user     = payload.user;
      state.token    = payload.token;
      state.tenantId = payload.tenantId;
      state.role     = payload.role;
    },
    logout: () => ({ user: null, token: null, tenantId: null, role: null }),
  },
});
```

---

## Role-Based Route Guards

```typescript
// app/router.tsx
const router = createBrowserRouter([
  {
    path: "/",
    element: <RoleGuard allowedRoles={["client", "artist", "owner", "admin"]} />,
    children: [
      { path: "book",      element: <ClientLayout />,  ... },
      { path: "schedule",  element: <ArtistLayout />,  ... },
      { path: "dashboard", element: <OwnerLayout />,   ... },
      {
        path: "platform",
        element: <RoleGuard allowedRoles={["admin"]} />,
        children: [
          // Pages are always lazyPage, never element: see "Pages load on demand" below.
          { path: "studios", ...lazyPage(() => import("@/features/platform/components/AdminStudioListPage"), "AdminStudioListPage") },
        ],
      },
    ],
  },
  { path: "/login", ...lazyPage(() => import("@/features/auth/components/LoginPage"), "LoginPage", inInk) },
]);

// After login, redirect by role:
// client  → /book
// artist  → /schedule
// owner   → /dashboard
// admin   → /platform   ← NOT /dashboard

// shared/hooks/usePermission.ts — use this for conditional UI rendering
export function usePermission(requiredRole: Role): boolean {
  const role = useAppSelector((s) => s.auth.role);
  return hasPermission(role, requiredRole); // rank-based check
}
```

## Admin Feature Slice

All admin platform data lives in `features/platform/`.

```
features/platform/
├── platform.types.ts          PlatformStatsResponse, PlatformSubscriptionResponse,
│                              PlatformReferralCodeResponse, IndustryReportSummaryResponse
├── platformApi.ts             RTK Query slice (reducerPath: "platformApi")
├── index.ts                   public exports
└── components/
    ├── AdminDashboardPage.tsx     home screen (KPI cards, at-risk widget, quick nav)
    ├── AdminStudioListPage.tsx    all studios + suspend/unsuspend
    ├── PlanManagementPage.tsx     plan CRUD (incl. AllowBrandingRemoval toggle)
    ├── SubscriptionOversightPage.tsx  all subscriptions + trial extension
    ├── PlatformReferralPage.tsx   all referral codes + deactivate
    └── IndustryReportsPage.tsx    monthly report links
```

`platformApi` tag types: `PlatformStats`, `PlatformSubscription`, `PlatformReferral`, `IndustryReport`.

Do NOT add admin platform queries to `billingApi` or `studiosApi` — keep them in `platformApi`.

---

## SignalR Hook

```typescript
// shared/hooks/useSignalR.ts
export function useSignalR(studioId: string) {
  const token = useAppSelector((s) => s.auth.token);
  const dispatch = useAppDispatch();

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl("/hubs/schedule", { accessTokenFactory: () => token ?? "" })
      .withAutomaticReconnect()
      .build();

    connection.on("AppointmentCreated", (appt) => {
      dispatch(appointmentsApi.util.invalidateTags(["Appointment"]));
    });

    // A group belongs to the connection. After a reconnect the new connection is in no group:
    // join again, then refetch what the missed events would have refreshed.
    connection.onreconnected(() => {
      void connection.invoke("JoinStudio", studioId).catch(() => {}).then(() => {
        dispatch(appointmentsApi.util.invalidateTags(["Appointment"]));
      });
    });

    connection.start().then(() => connection.invoke("JoinStudio", studioId));
    return () => { connection.stop(); };
  }, [studioId, token]);
}
```

A handler never reads the event's payload: the server sends each role a different one (see "Who hears a studio's
events" in `architecture.md`). It invalidates tags, and the API read returns what that person may see.

---

## Payment UI Pattern

Client-facing deposit payments (Flow A) use `PaymentMethodSelector`
(`features/payments/components/PaymentMethodSelector.tsx`) — tabs for **Card** (labelled "New
card" when the client has saved cards), **Saved card** (only then) and **Cash**, plus the
gift-card redemption field while gift cards are sold online (`useGiftCardAndPackageSales`; off today). No PayPal, no wallet providers. Do not duplicate payment UI in other
components.

**Card tab:** POK's `GuestCheckoutForm` from `@nebula-ltd/pok-payments-js/react`, mounted with
the POK order id (the payment's `clientToken`) and `options.env` taken from
`GET /api/v1/payments/capabilities` → `pokEnvironment` — never guessed from the build mode. The
widget's `onSuccess` is UX only (ADR-0001): the page re-asks the API (`createDepositPayment` resume
/ `confirmCardPayment`), which re-reads the order from POK before anything is shown as authorised.
Deposits are authorised first (POK `autoCapture: false`; shown to owners as "On hold") and charged
on Capture deposit, Complete or No-show, and partly on a late cancellation. The standalone link
page `/pay/:paymentId` is `DepositCheckoutPage`. Verified against POK staging 2026-10-14
(`docs/payments/runbook-studio-currency-migration-2026-09-27.md`, "§3.1 result").

**Saved cards** (`Payments:SavedCardsEnabled`, C-9; on in production since 31 Oct 2026): the "Saved card" tab
pays with a stored card through `usePOK`, mounted only with the real order id; `/clients/me/payment-methods` saves one
with POK's `AddCardForm`.

**No POK form mounts without a click** (counsel 5.10): `PayByCardButton` shows `POK_CARD_FORM_NOTICE`, never reworded,
above "Pay by card" or "Add a card", and the same line stands above "Pay with this card".
`e2e/pok-card-form-on-click.spec.ts` proves that no request reaches POK's form hosts before the click.

**Cash tab:** informational panel; on confirm calls `declareCashDeposit` → `Payment { Status = CashPending }`.
If a card hold exists and is still unpaid, the API releases it at POK first.

**Environment variables (never hardcoded in source):**

```
VITE_CONTACT_EMAIL            — Platform contact email (SuspensionBanner, SubscribePage, BillingPage, CurrencySettingsCard)
(VITE_STRIPE_PUBLISHABLE_KEY was removed with W9-SEC, 9 Dec 2026: nothing read it. Flow B pays on POK's secure page;
 Flow A has no publishable key, POK's widget needs only the order id.)
```

Both go in `.env.local` (gitignored). A `.env.example` with placeholder values is committed.
Do NOT add `VITE_PAYPAL_CLIENT_ID` — PayPal is not used.

`APP_COMMIT_SHA` is not one of these: it is a build-only variable (a `frontend/Dockerfile` build arg set by
`cd.yml`), read by `vite.config.ts`, never by app code. See "New-version check" below.

**`CashDepositConfirmButton`** (`features/payments/components/CashDepositConfirmButton.tsx`)
is the owner/artist-facing button shown in the dashboard for `CashPending` payments.
Calls `confirmCashDeposit` mutation on approval.

---

## Currency (Studio Currency, 2026-09-27)

Every studio has its own `currency` (ISO 4217), exposed on `StudioResponse`/`PublicStudioResponse`
and on every money record's own response (`PaymentResponse`, `GiftCardResponse`,
`PackagePurchaseResponse`, `BoothRentChargeResponse`, `DesignCatalogItemResponse`).

- **All money goes through `formatCurrency`/`MoneyInput`/`currencyLabel`
  (`shared/utils/formatCurrency.ts`, `shared/components/ui/money-input.tsx`) — never hard-code a
  currency (`"EUR"`, `€`) or a locale (`"pt-PT"`) anywhere in a component.** `APP_LOCALE` in
  `formatCurrency.ts` is the one fixed exception, and it's fixed on purpose (see Decisions Log).
- Format a **record's own amount** (a payment, gift card, package purchase, booth-rent charge)
  with **that record's own `currency` field**, not the studio's current one — they can differ if
  the studio's currency changes after the record existed.
- Format a **price setting** (a service, deposit rule, promo code, package, artist hourly rate)
  with the studio's *current* currency, via the `useStudioCurrency()` hook
  (`shared/hooks/useStudioCurrency.ts`) for an authenticated owner/artist/client, or the
  `currency`/`countryCode` fields already present on a `PublicStudioResponse`/
  `PublicArtistResponse` prop for a guest/public page — never fetch the owner-only `studios/me`
  endpoint from a public component.
- A money **input** field uses `MoneyInput`, not a raw `<Input type="number">` — it renders the
  right currency adornment and `step` (1 for JPY, 0.01 for EUR/ALL, 0.001 for KWD) automatically.
  Pair it with `hasAtMostCurrencyMinorUnits`/`tooManyDecimalsMessage` (same file) for client-side
  decimal-precision validation matching the backend's own message.
- A currency **picker** (registration, Studio Settings) uses `CurrencySelect`
  (`shared/components/ui/currency-select.tsx`), which sources its option list from
  `shared/utils/currencies.ts` — never build a second country→currency or currency-list table on
  the frontend; the backend's `GET /public/countries/{code}/default-currency` endpoint is the only
  source of a country's default.
- Never render `<Select value={...} onValueChange={...}>` (Radix, incl. `CurrencySelect`'s own
  internals) with a field whose value starts **empty/falsy and later becomes non-empty** without
  guarding the `onValueChange` callback against an empty string first. Radix's hidden native-
  `<select>` autofill shim can fire a spurious `onValueChange("")` on that first uncontrolled→
  controlled transition, silently resetting the field — confirmed as a real bug in
  `RegisterStudioPage.tsx`'s currency picker, not just a test artifact. A country/currency field
  that's *never* empty at mount (has a real default from the first render) doesn't need the guard.

---

## Pages load on demand (PAGES-ON-DEMAND, 2026-12-20)

The first script carries the shell (the store, the four layouts, the guards, the update bar), the home page and
"Page not found". Every other page is fetched when its route is opened.

- **A new page is one line in `router.tsx`:** `{ path: "x", ...lazyPage(() => import("@/features/<f>/components/XPage"), "XPage") }`.
  `lazyPage` gives the page its own `ErrorBoundary`. A theme scope or `SupportViewWriteGuard` is the third argument
  (`inPublicTheme`, `inInk`, `inWriteGuard`).
- **Eager code never imports from a feature's `index.ts`.** That means `router.tsx`, `store.ts`, the layouts, Home and
  whatever they import. An index that exports pages brings every one of them into the first script. Import the hook's or
  the component's own file. `e2e/pages-on-demand.spec.ts` fails when any page but Home and "Page not found" is in the
  first script, or when `/` fetches more JS than its limit.
- **While a page is on its way:** from another page, that page stays and `NavigationProgress` shows a 3px bar after 150 ms
  and says "Loading page…". On a first load the guards and the layout show at once, with `PageFallback` ("Loading…" after
  300 ms) where the page will be.
- **Two pages are fetched ahead** (`prefetchPage`): Discover from the home page once the browser is idle, and the role's
  first page right after sign-in. A failed prefetch does nothing.
- **After a deploy the old page files are gone** (nginx answers 404 under `/assets/`). Vite then fires
  `vite:preloadError`; `main.tsx` hands it to `reloadForNewBuild`, which loads the app afresh on the page that was asked
  for, at most once a minute per tab, never offline and never for a prefetch. If the file still isn't there, `RouteError`
  says "A new version of TattooOS is out." with a Reload button. Don't retry the import: the browser keeps a failed
  module failed.
- **Since OLD-BUILD-FILES (2026-12-21) the old files mostly stay.** Each CD-built frontend image also holds the
  previous two builds' `assets/` files, copied from the image that was live when it was built
  (`scripts/find-previous-image.sh` reads the site's `/version.json`; `frontend/Dockerfile`'s `previous` stage,
  `scripts/merge-previous-assets.ts`); `/usr/share/nginx/asset-history.json` (outside the served folder) lists
  which build each file belongs to, newest last. A build with exactly the page files of an earlier one (an API-only
  deploy, a revert) takes that build's place, so it pushes nothing out (2026-12-23). A tab two deploys old still opens its pages; only an older one, or a
  build that found no previous image, reaches the reload above. Local and `ci.yml` builds carry nothing.
- **Testing:** Vite's dev server never fires `vite:preloadError` and has no chunks, so `e2e/pages-on-demand.spec.ts` builds the
  app and serves that. A vitest test that mounts `routes` waits for the page (`findBy…`).
- **Help text loads on demand too (HELP-TEXT-ON-DEMAND, 2026-12-21).** `helpContent.ts` (about 88 KB gzipped; generated from
  `support-kb/`, see `architecture.md`, "In-App Help Menu") is read
  through `features/help/loadHelpContent.ts`: `useHelpContent(wanted)` in a component, `loadHelpContent()` elsewhere. Never
  import `helpContent.ts` statically from eager code. Help starts the load when it opens, the quick search when its box
  first gets focus; meanwhile Help shows "Loading help…" (`role="status"`) and the quick search "Searching…", and a failed
  load gets the same "A new version…" / offline words as `RouteError`. `e2e/pages-on-demand.spec.ts` fails when two of the
  articles' titles are in the first script. Tests: `resetHelpContentForTests(load)` holds the load open or fails it.
- **Moving away, then signing out (LEAVE-LANDS-ON-DISCOVER, 2026-12-21).** Don't `dispatch(logout())` and then
  `navigate(...)` from a guarded page: the move waits for the next page's code, and React shows it in a transition, so the
  sign-out is drawn first, on the old page, whose `RoleGuard` sends the visitor to `/login?redirect=…`. Use
  `useLeaveThen()` (`shared/hooks/useLeaveThen.ts`): it moves, waits until the calling page is gone, then signs out.
  Deleting an account and leaving the active studio use it; leaving keeps the client signed in (`renewSessionNow`).

## New-version check (REL1, 2026-12-08)

`features/app-version/` tells an open tab that a newer build is live and offers a reload.

```
scripts/app-version-plugin.ts          Vite plugin: APP_COMMIT_SHA -> __APP_COMMIT__ in the bundle AND /version.json
features/app-version/buildCommit.ts    buildCommit(): the bundle's own commit, "" when there is none
features/app-version/appVersionApi.ts  RTK Query, own base query on the app's origin; getLiveVersion
features/app-version/appVersionSlice.ts  liveCommit + reloadRequiredByApi; selectUpdateAvailable
features/app-version/reloadRequired.ts   CLIENT_RELOAD_REQUIRED; withReloadPrompt(baseQuery)
features/app-version/components/AppUpdateBar.tsx  the bar; mounted once in main.tsx
```

Rules:

- **Never reload for the person.** The bar's Reload button reloads, and nothing else here does. No timer,
  no "the form looks empty" guess. The one automatic reload in the app is not this check's: it is "Pages load on
  demand" above, when the person opens a page whose file a deploy has removed.
- **Unknown is never "different".** No commit in the bundle (dev, tests), a failed check, a 404 or a body
  that is not a version file all mean "show nothing".
- **The check stays outside `shared/api/baseQuery`.** It must not send the session's headers, and a failure
  must never reach the sign-out or banner logic there.
- **A new base query wraps itself in `withReloadPrompt`** (as `publicApi` and `savedImagesApi` do), so an API
  answer with `code: "CLIENT_RELOAD_REQUIRED"` shows the bar from there too. `shared/api/baseQuery` does it inline.
- **`store.ts` carries `appVersion` and `appVersionApi` over its sign-out and studio-switch wipes.** Keep that
  if the wipes change: the bar never remounts, and RTK Query stops polling a query whose cache entry was wiped.
- **A new request field still starts optional** (architecture.md's checklist). The bar asks; it does not reload.
- In tests, stand in for a deployed build with `vi.mock("../buildCommit")`; jsdom's `location.reload` cannot be
  spied on, so stub `location` (`vi.stubGlobal`), as `AppUpdateBar.test.tsx` does.

---

## Typography, radius and breakpoints (After Hours slice 5, 2026-11-18)

**Fonts.** The body family is **DM Sans** (`--font-sans`, `font-sans`); the TattooOS wordmark is
**Bodoni Moda 700** through its own token `--font-wordmark` (`font-wordmark`), whose one consumer is
`shared/components/Wordmark.tsx`. Use `<Wordmark />` wherever the product name is a brand mark. Never put
Bodoni in `--font-sans` and never use `font-wordmark` anywhere else: docs/03 says ornamental lettering is
for the wordmark only, and `shared/__tests__/typography.test.tsx` fails on a second consumer. Fraunces is
gone entirely.

- **Only the faces the scale names load:** DM Sans 400/500/600 and Bodoni Moda 700, as self-hosted woff2
  in `public/fonts/` with their OFL licence files beside them (docs/11; see `public/fonts/README.md`).
  There is no 700 DM Sans face: `font-bold` resolves to the 600 face. If the scale ever names 700, add
  the face deliberately. There are no italic faces, so `italic` renders a synthesised oblique.
- **No third-party font origin** (Google Fonts was removed), so a future Content-Security-Policy needs no
  `font-src` exception.
- `index.html` preloads only `dm-sans-400.woff2`.

**Radius.** Every corner is **3px**, and **the app conforms to the design package** (corrected 24 Nov).
`docs/03`'s only radius line is "Radius baseline: 3px". The four-role prototype CSS, which gives 3px only
to buttons and inputs and leaves panels square, is the package's visual reference, not its specification,
so its square panels are not a requirement and 3px everywhere is not a divergence. Phi left the scale as is
on 24 Nov; don't reopen `--radius*` without a new decision. In
Tailwind v4, `--radius` only reaches the bare `rounded` utility and the toast variable.
`rounded-sm/-md/-lg/-xl` read Tailwind's own `--radius-*` scale, so those are set to 3px as well.
`rounded-xs` stays 2px, as the inner corner of a control nested in a 3px box. `rounded-full` is a shape
(pills, avatars, dots) and is unchanged.

**Breakpoints: two sets, each with its own job.**

| Variant | Width | Job |
|---|---|---|
| `sm:` / `md:` / `lg:` | 640 / 768 / 1024 | **The shared shell** (sidebar, header, drawer), unchanged. The JS in `shouldOpenNavDrawerForTourStep.ts` and `OnboardingTour.tsx` hard-codes 640 and 1024 to match. |
| `page-sm:` / `page-md:` / `page-lg:` | 420 / 800 / 1100 | **Page content** from the After Hours four-role CSS. The prototype writes them as max-width queries, so `max-page-md:` (below 800) is the direct translation of "below 800px it stacks". |

docs/03 says to keep the existing shared shell and use the four-role values as content-driven page
breakpoints, so `lg` still means 1024. **The token JSON's 720/1050 are legacy metadata: never use them.**

**Which set new code uses:** `page-*` for any page-level layout band (when a page's columns stack, where a
page's grid changes). `sm:` / `md:` / `lg:` only for the shell, or inside a component that has its own
reason to differ from the page, and say that reason in a comment.

**Slice 6c moved the authenticated pages** (the Decisions Log has the table). The rule it applied: a page's
columns stack below 800 (`sm:grid-cols-N` → `page-md:grid-cols-N`, and title/actions rows likewise); a side
column joins at 1100 (`lg:` → `page-lg:`), so **a 1024–1099px window gets the stacked layout**; a small control
pair goes side by side at 420 (`page-sm:`). Deliberately left on the shell scale: page header and scope-bar
gutters (`px-4 sm:px-6`, which must line up with the shell header's own gutter), anything inside a fixed-width
card (the booking form's date/length split sits in a `max-w-md` card, so the viewport is the wrong measure),
the artist profile's six-tab strip (needs ~600px), the schedule toolbar's label width, sheet widths (the sheet
primitive's own), and component-internal layout (`AppointmentCard`, `DataTable`'s card/table switch,
`ConnectionRow`).

**Slice 6e moved the public product pages by the same rule** (artist portfolio, studio portfolio, Discover,
the portfolio feed), so a client sees the same column count on an artist's work signed in or out. The artist
page's fixed "Book with …" bar and the padding that clears it (`page-lg:hidden` / `pb-20 page-lg:pb-8`) move
**with** its side column: the bar shows exactly while the column holding the booking button is stacked, so the
three change together or not at all. Left on the shell scale there: the two image lightboxes' split (`md:`,
sized to the dialog's own `max-w-3xl` = 768px, not to the page), the horizontal scrollers' gutter bleed
(`-mx-4 px-4 sm:mx-0 sm:px-0`, a gutter). Discover's location button sits beside the search from 800 and on its own
line below it, always with its words (DISCOVER-FIXES, 2026-12-19). **The marketing pages stay out**
(pricing, features, use cases, legal): handoff pack `docs/01:24` reserves those.

**Target sizes: 44px and 46px are project targets, not WCAG.** docs/03 sets frequent controls at a
46px minimum height, with 44px as a comfortable-target project goal. WCAG 2.2 AA (2.5.8) is **24x24 CSS px
with spacing exceptions** (docs/08). Never describe 44 or 46 as a WCAG or AA requirement in a comment, PR
or test name. Check width and spacing too, not height alone.

---

## Public ink scope and paper (REDESIGN-INK, 2026-12-18)

- **Two public palettes.** `data-theme="public"` (brand accents on the public palette) is every public page's scope,
  except Home, Discover, the six pages for studios (22 Dec 2026), the account pages (studio sign-up 20 Dec 2026, the others 23 Dec 2026), the studio and artist pages and the signed-out `/book` (23 Dec 2026), which are `data-theme="public-ink"`: the whole After Hours dark set on the `#120F15`
  ground, **dark in both colour schemes** (no `prefers-color-scheme` block). `PublicContentLayout` and
  `PublicThemeScope` take `theme?: "public" | "public-ink"` (default `"public"`); only `HomePage`, `StudioContentLayout` and the router's
  `inInk` routes (`/discover`, the seven account pages, `/s/:slug` and `/artist/:slug`) pass the ink value. Never add a page to the ink scope without the decision being made first.
- **Pages for studios** (`/features`, `/pricing`, `/faq`, `/use/*`) use `StudioContentLayout`, not `PublicContentLayout`: always ink, with
  `StudioPageHeader` (Features, Pricing, FAQ, Sign in, the trial; 44px links, one row from 320px, the logo on the h1's line through
  `CONTAINER`; the trial button from 700px) and `SiteFooter variant="studio"` ("Find a studio" first). **The trial button is filled and
  first; "See pricing" is outlined.** Their h1 is `STUDIO_H1`. Shared class strings live in `features/public/publicLayout.ts`, the only file
  allowed to name `font-brand-display`. Pages for clients and the legal pages keep `PublicContentLayout`.
- **Pictures of the app** on `/features` are files in `public/images/features/` (its README says what each shows). A change to one of those
  screens needs a new shot; the page's words are in `featuresCopy.ts`, each checked against the code before it goes in.
- **Reach.** Like the other scopes, the ink block also selects `body:has([data-theme="public-ink"]) > :not(#root)`
  (Radix portals) and `[data-sonner-toaster]`, plus `[data-cookie-banner]` (the banner is rendered by `main.tsx`
  beside the router, outside every page's wrapper). `html:has([data-theme="public-ink"])` paints the canvas only.
- **The logo.** On an ink page pass `surface="dark"` to `BrandMark` (`PublicPageHeader brandSurface`), so the on-dark
  files show whatever the device's scheme. A test fails if the ink header ever renders an `-on-light` file.
- **Paper.** `--color-paper`, `--color-paper-foreground` and `--color-paper-link` (`bg-paper`, `text-paper-foreground`,
  `text-paper-link`, `ring-paper-link`) are the ivory sections. Registered in `@theme` with neutral defaults (the
  unscoped light page); the ink scope sets `#F5F1E8` / `#19161D` / `#6430A8`. Focus on paper: `ring-paper-link`.
- **Home's art classes** live in `index.css` beside the scope (`.ink-hero`, `.ink-fields`, `.ink-cartridge`,
  `.ink-line`, `.ink-phone-rule`, `.ink-hero-caption`, `.ink-flash-tile`): the cartridge's needle tip (16.27 % /
  78.63 % of the image) lands on the search line from 900px and on a line across the page below it; a short viewport
  (400 % zoom) drops it; motion only under `prefers-reduced-motion: no-preference`.
- **Contrast** for every ink pair is recomputed from `index.css` by `features/public/__tests__/publicInkTheme.test.tsx`;
  axe checks `/` and `/discover` in both schemes (`accessibility.spec.ts`, "Ink pages").

## One-field public search (REDESIGN-INK P2, 2026-12-18)

- **Parse, don't ask.** `features/public/search/parseSearchQuery.ts` is pure (no network, no React): style, city and the other words from one string, English and Albanian (`searchVocabulary.ts`: forms per style and city, accents folded with `foldWord`). Add a style or a town there and nowhere else; the city's first form is the display name Discover's `?where=` geocodes.
- **The URL is the committed search.** Discover reads `?style=`, `?where=`, `?q=` with `partsFromParams` (an old link's style or city inside `?q=` becomes its own part); the field shows the live parse while the text differs from `joinSearchText(committed)`. Never search per keystroke: words commit on submit.
- **`SearchField` is the combobox** (ARIA 1.2: focus stays in the input, `aria-activedescendant`, the list's group headings are `role="presentation"`). Suggestions use RTK Query with `skip` and a 250 ms timer (a timer `useEffect` is allowed; a fetching one is not), `currentData` so stale artists never show for new text. Chips are real buttons named "Remove style: Blackwork"; the visible text keeps a space between kind and value so the name contains it (WCAG 2.5.3, axe `label-content-name-mismatch`).
- **Where the list goes: `listPlacement`.** `"overlay"` (default) floats the list under the input; use it where the form's button sits beside the field (Discover). `"inline"` puts it in the flow after the search line, so it pushes what follows down; use it whenever the form's own button is under the field (Home), and give that button `onMouseDown={(e) => e.preventDefault()}` so a click doesn't blur the field, close the list and move the button before the click lands. Test any such form by **clicking** its button with the list open, at desktop and 390px (REDESIGN-INK-RELAND: the 18 Dec live check failed on exactly that).
- **Empty search results** use `NoSearchResults` (paper, real-href links that also work with a plain click through `onSearch`); `PortfolioFeed` takes it as `noResults` and a controlled `style`.

## Discover (DISCOVER-FIXES, 2026-12-19)

- **The visible text is the name.** The location button has no `aria-label`; its text says the place and the distance. A control that carries state shows that state in words at every width.
- **Filter rows are `FilterChips`**: a visible label, `aria-pressed`, a check mark on the chosen one (never colour alone), wrapping instead of scrolling sideways. The artist page uses the same rows.
- **One empty state per cause** (`DiscoverStates.tsx`, strings in `discoverCopy.ts`): the heading names what was searched, the buttons change the search, and the error state is separate and has Try again.
- **Status regions stay mounted.** `WidenedNotice` keeps its `role="status"` box and changes only what is inside; a region added together with its text is often not read out.
- **The map is a view of the list, not another search** (`DiscoverMap`): it filters `useGetStudioMapQuery` to the list's studios, sits in an `isolate` box (Leaflet's z-indexes go to 1000), and its pins are repeated as links under it. Leaflet's stylesheet isn't layered, so a utility inside the map needs `!`.
- **Several URL params in one action go in one write** (`writeParams`): React Router's functional `setSearchParams` doesn't queue, so a second call in the same handler overwrites the first.

## Long forms: the error list and the kept answers (SIGNUP-FIXES, 2026-12-20)

`/register` is the model (`features/studios/components/register/`); reuse both on other long forms.

- **An error list at the top** (`RegisterErrorSummary`, the GOV.UK Design System's pattern): when a button finds errors, a
  `role="alert"` box says "Fix N things to continue", takes the focus, and has one link per error, in the order the
  fields stand on the page, that focuses the field. The messages under the fields stay, tied with `aria-describedby`.
  A server's refusal uses the same box; if it is about a field, with a link.
- **One schema per step.** A zod refinement over the whole object does not run while any other field of it is invalid
  (a map without a pin is `NaN`), so a rule about two fields of step 1 stays silent until step 2 is filled in.
- **Answers survive a refresh** (`registerDraft.ts`): `sessionStorage`, key `tattooos.register.draft.v1`, saved 500 ms after
  a change and at once on `pagehide`, read once, cleared after sign-up. **Never** the password, the provider or its token.
  Every read and write is in a `try/catch`: no storage means no draft, never an error on screen.
- **PII note:** that draft holds the owner's email, the studio's address and its NIPT in this tab only, until sign-up or
  until the tab closes. Nothing is sent anywhere, and it must never be logged.

## Border colours (DISCOVER-FIXES, 2026-12-19)

The default border colour (`--color-border` on every element) is in `@layer base` in `index.css`, so any
`border-<colour>` class wins over it. Never write it, or any rule that sets a property Tailwind has a utility for, outside
a layer: an unlayered rule beats every utility, whatever its specificity, and until 19 December 2026 no border-colour
class painted. An invalid field's border is `border-destructive-text`, not `border-destructive`: the second is a button
fill, 1.82:1 as a line in dark mode. Pinned by `e2e/border-colors.spec.ts` (jsdom can't see layers, axe doesn't check borders).

## Status shapes and the day timeline (REDESIGN-INK P3, 2026-12-18)

- **Status is a shape, and a word.** D13's five shapes live in `features/appointments/components/statusShape.ts` (`STATUS_WORD`, `statusShapeClass`, `statusTextClass`, `statusNameClass`) and `AppointmentStatusBlock.tsx` (`StatusWord`, `StatusShapeKey`). Use them wherever an appointment is drawn as a block; never colour alone. Pending is always said "Requested".
- **Dotwork** is `.status-dotwork` in `index.css` (its own block after the theme blocks): canvas ground, ink dots on light, ivory dots on dark, none in forced colours. Text on it sits on a canvas chip (`statusTextClass`).
- **Times on the studio's wall clock.** Position by `minutesIntoDay` / `studioWallClock` (S01), not by elapsed ms since midnight, so a clock-change day stays right. "Now" comes from `useMinuteClock` (one timer, on the minute); pass it down as a prop so tests can fix it.
- **Block names from content.** A block's name is its visible lines joined by screen-reader-only commas inside the line before plus a `{" "}` between lines: jsdom and Chrome then agree on "Client, Service, Status" (Chrome adds a space before the comma; e2e matches with `\s*,\s*`). Don't use `aria-label` on a block: WCAG 2.5.3.
- **Wide view vs list.** The timeline is `hidden page-md:block` in a focusable sideways-scrolling region (min 1000px); below 800px the list (`page-md:hidden`). Both are in the DOM; scope queries with `within(getByTestId("day-timeline"|"day-list"))`.

## The artist's Today: split at now, paper card (REDESIGN-INK P4, 2026-12-18)

- **The split is pure.** `features/today/todayOrder.ts` `splitAtNow(sessions, now)` gives `before`, `main` (the Pending or Confirmed session in progress, else the next one to start) and `after`; a Completed, Cancelled or No show session is never `main`. No main → the now-line goes after everything that has started. The page keeps its day from mount time (as before) and moves only the split and the line with `useMinuteClock`, so the list query's arguments never change on the minute.
- **Paper in both schemes.** `.paper-scope` (its own block at the end of `index.css`) re-declares the light After Hours palette and sets `--color-paper` as the ground, so every token inside the card (muted text, links, badges, the accordion) is a light-scheme pair on ivory even in dark mode. Use it for any future "printed card" surface inside the signed-in scope instead of per-element overrides.
- **Preparation segments** read `GET /appointments/{id}/preparation` (the same cache entry the disclosure uses), sorted by `ReadinessKey` order. While it loads or fails the card shows the count line only (from the list's `readiness`), never a guessed state; the itemised view and its retry stay in "Brief and preparation". Not done is `border-paper-link` dashed with the label in `text-paper-link` 600; each item also says ": done" / ": not done yet" to screen readers.
- RTK Query re-runs a failed query when a new subscriber mounts: a test that wants the disclosure's error must keep the handler failing until it clicks "Try again".

## Google's sign-in button (GOOGLE-BUTTON-INVISIBLE, 2026-12-21)

- **A container that must keep its place, hold no Tab stop and stay unseen while a third-party frame draws inside it
  uses `opacity-0` with `inert`, never `invisible`.** Google's FedCM button (real Chrome) doesn't draw in a
  `visibility: hidden` container: from 25 Nov to 21 Dec `GoogleSignInButton`'s loading state was `invisible`, and
  real Chrome visitors only ever saw the failure line while every automated check passed.
- **Its test stub must draw only when shown.** `e2e/google-signin-tab-stop.spec.ts` has a `"needs-visible"` mode
  that sizes the frame only if it is visible and in the layout; a stub that draws regardless hides this bug.
- **Playwright's Chromium is not a real Chrome for Google sign-in** (no FedCM button mode). A release check of
  Google's button is done in Phi's own Chrome through the Claude in Chrome extension, read-only.
- **A rejected RTK Query call isn't an `Error`** (OAUTH-ERROR-HIDDEN, 2026-12-21): read it with `apiErrorBody`
  (`shared/utils/apiError.ts`); never `err instanceof Error ? … : generic` for an API call. `OAuthButtons` maps a
  refused sign-in to words (server message; 429, 5xx, network and "no account" words of its own). It offers no way on
  itself: a page that has one checks `isNoAccount(err)` in its `onToken` before it rethrows (`/login` renames its two choices).
- **White bars on the ink page:** Chrome paints an opaque light backdrop beside a light-scheme frame on a
  `color-scheme: dark` page. The container gives Google's frame `color-scheme: light` in the ink scope only
  (`[[data-theme=public-ink]_&]:[&_iframe]:[color-scheme:light]`); other pages leave it alone.

## The pages a client books on (STUDIO-ARTIST-BOOK, 2026-12-23)

- **Shell:** `/s/:slug`, `/artist/:slug` and the signed-out `/book`, their loading and their error states use `features/public/components/ClientPageLayout.tsx`
  (skip link, `ClientPageHeader`, one `<main>`, `SiteFooter variant="account"`, then the Book bar). They don't show "Powered by TattooOS",
  whatever the studio's branding switch says: the header has the logo.
- **Large text is a container query.** The layout's root is a size container (`@container`), and the header, the Book bar and the button in
  the page ask it for its width in rem, so 200% text on a phone counts as a narrow page. Under 20rem the header and the bar let go
  together and the same button stands under the next open time: **exactly one Book button at every width and text size.**
- **The Book bar is `sticky`, the root's last child, not `fixed`:** inside a size container some browsers place a fixed element in the
  container instead of the window. Sticky, it also takes its own room at the end, so nothing has to repeat its height.
- **`data-client-page`** is on the root. A part that these pages share with others (reviews, the Verified badge) is bigger inside it through
  Tailwind's `in-data-client-page:` variant and unchanged elsewhere. A dialog renders outside it and keeps its own sizes.
- **`useNextOpenTime`** asks `booking/available-slots` for one day and reads only `nextAvailable`, the time the booking form offers first. The
  Book button never waits for it and never moves when it arrives; when it can't be read, the page says nothing about it.
- **Three endings, three pages:** a 404 is "We can’t find this studio" (or artist), anything else is "This page didn’t load" with Try again
  (`PublicPageProblem.tsx`); the embed has its own short words. Never say that a page doesn't exist because a request failed.
- **Two booking forms, one set of parts.** `/book` shows `GuestBookPage` signed out and `AuthenticatedBookPage` signed in. The parts they share
  (the fields in `shared/components/ui`, `BookingSections`, `SlotPicker`, `TattooIntakeFields`, `CategorizedImagesField`,
  `DesiredPlacementField`, `FormErrorSummary`) carry the bigger sizes as `in-data-client-page:` variants: labels, hints and fields 16px, fields and
  the main button 48px, everything else that is pressed at least 44px, no text under 14px. **Never copy a part to restyle it for guests**, and give a
  new control in one of them its client-page size in the same change. A Radix list is drawn on `<body>`, outside the attribute: it takes the prop
  `touchItems` instead.
- **One artist is not a question** (`appointments/onlyArtist.ts`, both forms): the form sets the artist without `shouldDirty`, so leaving an untouched
  form asks nothing, and hides the field and "Let the studio choose my artist". A link, a waitlist claim and a draft win over it. A test that needs
  the artist list has to serve two artists.
- **`BodyMap`'s `oneSide`** (booking forms only) lists the areas of the side that Front/Back shows, and names both sides under it. The profile
  and the client's page keep the full list.

## The account pages (ACCOUNT-PAGES, 2026-12-23)

- **Shell:** `/login`, `/client-register`, `/forgot-password`, `/reset-password`, `/verify-email` and `/confirm-change-email` use
  `features/auth/components/account/AccountPageLayout.tsx` (skip link, `GuestAuthHeader`, one `<main>`, the h1, a 400px form, a moth from 1000px,
  `SiteFooter variant="account"`). `/register` keeps its own column and shares the header, the footer and the message box.
- **The header is pinned only while it is one row.** The page root is a size container (`@container`) and the header unpins under 19rem of it,
  which is where large text wraps it. A page that uses `GuestAuthHeader` needs `@container` on its root.
- **The fields never move.** Whatever appears (a message, Google's button) comes below them or in room kept free for it.
  `e2e/account-pages.spec.ts` measures it.
- **One message box, `StatusMessage`** (`error`, `wait`, `info`, `success`): only `error` is an `alert`, the icon tells the kind as well as the
  colour, and a form moves the focus to it. What to say for a failed call comes from `accountError(error, wordsForARefusal)`.
- **A refused sign-in says the same words** for every reason. Never show the API's sentence there.
- **`?redirect=` goes through `safeRedirect`** (`shared/utils`), never straight to `navigate`. Why someone is here is the title: a row in
  `signInTitle` (`accountCopy.ts`).
- **A typed email travels in router state**, never in an address, a log line or storage.
- **Google for clients goes through `useClientOAuth`** (`signInOrSignUp` on `/client-register`, `signUp` behind sign-in's "Client account"). The Google
  token stays in component state: never in router state, storage, Redux or a log. Word a failure with `oauthFailure` (`shared/auth`); its `again` says
  whether the same press can work in a moment.
- **A busy button is `loading`, not `disabled`:** it keeps the focus, and a second press or Enter sends nothing.

## The owner's home and the shared header (OWNER-DASHBOARD, 2026-12-21)

- **Numbers come from their pages' sources.** `NumbersRow` reads Reports' revenue summary for the studio's day
  (`getRevenueSummaryForPeriod`, `from` = the studio's midnight in UTC, `to` = one ms before tomorrow's; the server's
  period is inclusive), Needs you's own `/dashboard/exceptions` response (deposits = `UnpaidDeposit`, requests =
  `Unassigned` + `AwaitingConfirmation`) and This week's appointments. Each tile is loading / error with retry / ready on
  its own; a response without the field it needs (`periodTotal`, `groups`) is an error, never 0. A tile's root element
  changes with its state (a link once ready): tests wait for `data-state`, then query.
- **Container queries for anything that must reflow at 200% text.** A media query's `rem` is always 16px; a container
  query's follows the root's computed size. The tiles use `@container` + `@min-[22rem]` / `@min-[44rem]`.
- **One empty-state pattern:** `features/dashboard/components/EmptyState.tsx` (icon in a muted circle, title, one line,
  optional secondary actions; stacks below `sm`). The page's one primary button is the header's.
- **Setup list:** `SetupChecklist` shows open steps in `ORDER` (what clients need first: Artists, Hours, Contact, then
  Services, PortfolioPhotos, CoverPhoto, Description, Logo, BookingPage, PayModel, DepositRules; 23 Dec 2026) whatever
  the server's order, folds done ones into one `<details>`, and hides per studio in
  `localStorage` (`tattooos.setupHidden.<studioId>`, try/catch; a refused write leaves it shown). The booking-page step
  marks itself with `POST /studios/me/booking-page-shared` after a copy, a QR download (`saveQrCode`, shared with
  `QrCodeSection`) or "Done". Unknown area keys are skipped. A step that clients are waiting for has a badge that says so
  (`todoBadge`, `review.badge`) instead of "To do" or "Review"; Artists with `detail: "NoWorkingHours"` asks for the
  artist's working hours instead of an artist.
- **The header gives the account menu its actions** through `AccountMenuActionsContext` (`openHelp`, `onFeedback`),
  provided by `HeaderActions` around the `userMenu` it is given, so the layouts pass `UserMenu` unchanged. `UserMenu` is a
  Radix `DropdownMenu` (role=menu, arrows, Escape returns focus); items are `DropdownMenuItem asChild` + `Link`, so in
  tests they are `menuitem`s, not links or buttons. Feedback is no longer a header icon: it is the help window's last item
  and an account-menu item.
- **The cookie bar** takes the After Hours palette inside the signed-in shell through the same selector lists as the
  toaster (`body:has([data-theme="after-hours"]) [data-cookie-banner]`). While it shows it publishes its measured height
  (a `ResizeObserver`) as `--cookie-bar-h` on `<html>`, and each signed-in layout's content area (`MAIN_CONTENT_ID`) has
  `pb-[var(--cookie-bar-h,0px)]`, so no page's end sits under it. Not on `<body>`: that sits outside the signed-in
  shell and gave every short page a scrollbar (`artist-profile-page.spec.ts`). The shell's `--page-min-h` subtracts the
  same height, so a short page stays exactly one window tall while the bar shows.
- **Banners on tokens:** `bannerConfig` uses `text-info-text` / `text-warning-text` / `text-destructive-text` with `/30`
  borders and `/10` grounds; `bannerConfig.test.tsx` checks 4.5:1 on the After Hours canvas in both schemes.

## The help button in the corner (SUPPORT-ASSISTANT 16.1, 2026-12-24)

- **It is `fixed`, bottom right, at `--help-bottom`** (`index.css`, on `body`): 16px + the safe area + `--cookie-bar-h` +
  `--page-bar-h`. **A new bar at the bottom of a page** publishes its height with
  `usePublishedHeight(ref, PAGE_BAR_HEIGHT_VAR, shown)`, as `QuickBookBar` and the plan editor do; hidden by a breakpoint it
  measures 0 by itself. Without it the button covers the bar's right end.
- **The end of a page leaves room for it:** the `help-room` utility on the signed-in content area, the site footers and the
  booking widget's footer. 72px, and only while the button is there (`body:has([data-help-button])`). `min-h-page` takes the
  same height off, so a short page still fits the window. A new public footer gets `help-room` too (`helpLayout.test.ts`).
- **z-index:** button and window `z-[19]`, under the header (z-20, whose notification panel opens over them), the cookie
  notice and dialogs (z-50) and the tour. Only the sheet is above all that: `z-[1150]`, still under the tour.
  The public pages' header is at `z-[100]`, over ordinary dialogs. A dialog as tall as the window needs its own layer
  there, like the picture editor (`z-[1200]`). axe doesn't see an overlap: `isOnTop` in `support-screenshots.spec.ts` does.
- **`help-sheet:`** is the variant for "over the whole screen": narrower than 40rem or lower than 30rem. The same query is
  `HELP_SHEET_QUERY` for the code (`inert` on `#root`, `aria-modal`, scroll lock); a test keeps the two the same.
- **Toasts** stand above the button: `--toast-bottom`, in `ui/sonner.tsx`.
- **In a test,** a page with the button has a dialog "Help" once it is open and a button "Open help" always. The window
  waits for its own code: `await screen.findByRole("dialog", { name: "Help" })`. `closeAssistant()` in `afterEach`, because
  its state is a module's. `asSheet(true)` makes it the phone's sheet.
- **With the chat (16.2)** the dialog is called "TattooOS assistant" while the chat is shown, "Help" over an article or the
  list. The window asks `support/config` first, so a test's store needs `supportApi` and `supportChat`, and msw an answer for
  it; `assistantEnabled: false` gives the articles.
- **The dot (17.1):** a signed-in page also asks `support/requests/new-answers`, so a test's store needs `feedbackApi` and msw
  an answer (`{ count: 0 }`). With an answer waiting, the button is called "Open help. You have an answer".
- **A request's text goes from the chat to the form** through `requestDraft()`: the last real question, never "yes" or "thanks".

## Scripts from other companies (META-PIXEL, 2026-12-24)

- **Never in `index.html`.** A script from another company loads through a module of ours, on the pages that need it and
  not before: `shared/auth/identityScripts.ts` (Google's and Apple's sign-in) and `shared/ads/metaPixel.ts`. The download
  alone tells that company about the visit.
- **One that isn't needed to run the service waits for a yes** (`shared/ads/adConsent.ts`), and stops at once, without a
  reload, when the visitor changes their mind in "Cookie settings". A new purpose needs its own question, Legal's words and
  a text in the Privacy Policy, in the same release.
- **Only `metaPixel.ts` talks to Meta**, through its `send()`. Don't call `fbq` anywhere else, pass no parameters, and add no
  page to `PAGES` without Phi: Meta's script reads the address bar and `document.referrer` by itself.
- `e2e/ad-cookies.spec.ts` runs on its own dev server (port 5174) with a made-up id; every other test runs without one.

## Light, dark and Device (OWNER-DASHBOARD Step 3, 2026-12-21)

- **The choice** lives in `shared/theme/colorScheme.ts`: `read()` / `write()` / `apply()` and `useColorScheme()`
  (`{ choice, effective, setChoice }`). Stored per browser in `localStorage["tattooos.colorScheme"]` ("light" | "dark";
  absent = Device); any storage failure reads as Device. `apply` sets `data-color-scheme` on `<html>` (removed for Device).
  The choice never sets `color-scheme`: Device is exactly today's behaviour (D6), and a dark `color-scheme` off the ink
  pages brings back the white bars beside Google's light sign-in frame (`google-signin-tab-stop.spec.ts`). `main.tsx`
  applies it before the first render (not an inline script in `index.html`, which would need a CSP allowance).
- **The switch** is the Theme radio group in the account menu (`UserMenu`, `menuitemradio`), for every role. It keeps the
  menu open after a pick so the change is seen.
- **The twin rule.** Every dark rule in `index.css` exists twice with identical declarations: inside
  `@media (prefers-color-scheme: dark)` as `:where(:root:not([data-color-scheme="light"])) <selector>` (`:root` itself:
  `:root:where(...)`), and right after the media block as `:where(:root[data-color-scheme="dark"]) <selector>`. **A new dark
  value goes in both blocks; `shared/theme/__tests__/darkTwins.test.ts` enforces it.** The `:where()` keeps each rule's
  old specificity, so which scope wins is unchanged. Tests that look up the device-dark blocks by header map them through
  `withoutSchemeChoice` (`src/test/contrast.ts`).
- **`dark:` utilities** follow the same rule through `@custom-variant dark` in `index.css` (media + "not light", or
  "dark"). Never add a `prefers-color-scheme` media query in a component; use `useColorScheme().effective`.
- **The logo** (`TattooOSLogo` surface "auto") picks its file from `effective` when a choice is set, and keeps
  `<source media>` on Device so the first paint matches the device.
- **`public-ink`** (Home, Discover, the account pages, the pages for studios, the studio and artist pages, the signed-out `/book`) is dark under every choice and has no twin.

## Component Rules

- One component per file. File name matches component name.
- No inline styles. Tailwind only.
- Use `shadcn/ui` primitives before writing a custom component.
- Never fetch data inside a component — use RTK Query hooks.
- Never access Redux state outside of components/hooks — no store imports in utilities.
- Export components as named exports, not default (easier refactoring).

### Component states (slice 6a)

The 8 states (default, hover, focus-visible, pressed/selected, disabled-with-explanation, loading, error, settled
success) live in the shared primitives, so use them rather than re-creating them:

- **A control that can't be used right now says why:** `<Button disabledReason="...">`. It stays focusable and the
  reason shows on hover and keyboard focus and is read as its description. A `title` is not a reason (no keyboard,
  no touch). If you can't give a reason, don't disable the control: leave it out, or let it refuse with a message.
- **A running action:** `<Button loading>`, not `disabled={isLoading}`. Disabling a focused button drops keyboard
  focus to the page; `loading` keeps it and refuses repeat clicks.
- **A field in error:** set `aria-invalid` on `Input`/`Textarea`/`SelectTrigger` and it looks invalid by itself.
- **Announcing a status:** `LiveAnnouncement` only, mounted before its text changes. Announce what the person caused,
  once, politely; never announce a ticking value on every tick (pass a message that changes only at thresholds).
  For a list's result count after a search or filter, use `useResultCountAnnouncement`.
- Selected state (`aria-pressed`/`aria-selected`) stays the caller's styling: several toggles switch variant on it.

### Focus that stays visible (forced colors, 2.4.11; 2026-11-25)

- **Never `outline-none` on a control; use `outline-hidden`.** Tailwind's `ring-*` is a box-shadow, and forced-colors
  mode (Windows contrast themes) removes box-shadows. `outline-none` plus a ring therefore shows no focus at all
  there. `outline-hidden` keeps a transparent 2px outline under `@media (forced-colors: active)`, which the browser
  paints in the system colour.
- **Why the swap at 69 sites in 48 files (#464) is safe:** it was checked in Tailwind's own source, not assumed.
  `tailwindcss/dist/lib.js` (4.3.5) defines `outline-hidden` as the same two declarations as `outline-none`
  (`--tw-outline-style: none; outline-style: none`) plus, only inside `@media (forced-colors: active)`,
  `outline: 2px solid transparent; outline-offset: 2px`. Outside forced colors it is exactly `outline-none`, so the
  change renders identically for everyone else. Re-check that file if
  Tailwind is upgraded before relying on this. Two deliberate carve-outs:
  - **Menu and select items** take `outline-none focus:outline-hidden`. A bare `outline-hidden` sets the transparent
    outline on every item at all times, and forced colors would paint all of them, not only the focused one.
  - **The four layouts' skip-link targets** (`tabIndex={-1}` content wrappers) keep `outline-none`. They are landing
    points, not keyboard-operable controls, so 2.4.7 does not reach them, and outlining the whole main region is
    heavy. Activating "Skip to content" is still visible without a ring there (checked in Chromium, 25 Nov, owner
    pages at 1280x800 and 320x256): the link closes, the content's top lands just under the shell header (from
    part-way down the page scrolls back up; from the top it is already there), and the next Tab's ring lands on the
    page's first control, in view.
- **A filled control needs `forced-colors:border`** (the filled `Button` variants have it), because forced colors
  replaces its background with the page's and it would read as loose text.
- **Pinned chrome and focus:** `PinnedChromeScrollPadding` (mounted in `main.tsx`) measures sticky/fixed chrome pinned
  to the top or bottom edge and sets `html`'s `scroll-padding`, so the browser scrolls a focused control clear of it
  (WCAG 2.4.11, technique C43). Do not remove it. Its rules (`pinnedExtents`) ignore narrow side columns, boxes not
  pinned near an edge (a centred dialog) and boxes taller than 75% of the viewport (overlays, drawers).
- **The padding has a floor, and it is structural.** On a page with the signed-in shell header (the four layouts'
  `h-14` header, marked `data-pinned-shell`), `index.css` sets the top padding to `max(measured, 3.5rem)`, so a
  measurement that finds nothing, finds too little or never runs (the hook threw, nothing laid out yet) cannot drop
  it to 0. The measurement has already failed silently once: an early version treated any box over half the viewport
  as an overlay and dropped the 137px Schedule header. **Do not replace this with a flat constant on every page:**
  a flat 56px floor over-padded the public pages, which have no top chrome at 400%, and pushed a 138px portfolio tile
  7px under the quick-book bar. A new signed-in layout must mark its shell header `data-pinned-shell`
  (`pinnedExtents.test.ts` checks the four; `e2e/pinned-chrome-floor.spec.ts` checks the floor in a real browser).
- **The floor rests on `:has()`, and that is inside our baseline.** `:has()` ships in Chrome/Edge 105, Safari 15.4
  and Firefox 121 (MDN browser-compat-data, `css/selectors/has.json`, read 25 Nov 2026: no flags, no partial
  implementation). The 25 Nov device pass
  (`claude-shared/handoffs/device-pass-result-2026-11-24.md`, a reported pass, not a captured one) ran Chrome and
  Edge 157, Safari 27.2 (marked inferred by the runner) and Firefox 160, so every browser tested is well past
  support. On a browser without `:has()` the selector is invalid, the whole rule is dropped, and the measured padding
  from `PinnedChromeScrollPadding` still applies: only the floor is lost. Recheck this line if the supported-browser
  floor ever drops below those versions.
- **The signed-in shell owns the window's height (MESSAGES-PAGE, 2026-12-22).** Inside the four layouts
  (`data-app-shell`) a page root is `min-h-page` and its pinned header is
  `sticky short-viewport:relative top-[var(--shell-top,0px)] z-10`. **Never `min-h-screen` or `top-0` inside the shell,
  and no page subtracts pixels itself**: both values come from one block in `index.css`, and outside the shell they fall
  back to `100vh` and `0`, so a page shown in both places (`/book`, "Page not found") is right in both. A page that
  scrolls inside itself puts `data-fill-viewport` on its root instead, and the shell gives it exactly the window that is
  left, whatever notices stand above it. A notice that stays for days ("Confirm your email") goes first in the content area,
  under the top bar, and publishes its height with `usePublishedHeight` as `--page-notice-h`, which `--page-min-h`
  subtracts as it does the cookie bar's. `PolicyNoticeBar` (PRIVACY-NOTICE) stands above the top bar and can show at the
  same time, so it has its own, `--policy-notice-h`, which the sidebar's height subtracts too; a third bar needs a third one. `src/app/__tests__/signedInPageHeight.test.ts` reads the page list from the
  router, so a new page is covered without being added anywhere; `e2e/signed-in-shell.spec.ts` measures the result.
- **A link that scrolls to a section on arrival can't rely on the measured scroll padding.** It is measured a frame after
  the page appears; the scroll runs before that and lands under the page's header. `SettingsGroup`'s `SCROLL_MARGIN`
  adds what `--pinned-top` doesn't cover yet.
- **Text boxes are at least 16px on touch screens** (`(pointer: coarse)` in `index.css`), because iPhones zoom the page
  into anything smaller. Keep writing `text-sm`; the rule raises it on touch only.
- **`useCoarsePointer()`** (`shared/hooks`) is the same test in code: true when the main pointer is a finger. For
  behaviour that depends on an on-screen keyboard (Return adds a line in Messages; a dialog doesn't start in its search
  field), never for layout, which follows the width.
- **"Read" in Messages means the message was on screen** (`ConversationThread`): the tab in front (`usePageVisible`) and
  the end of the conversation visible, by an `IntersectionObserver` against the window. Never mark something read because
  a component mounted. In tests, `src/test/intersection.ts` says what is on screen; without it nothing ever is.
- **Unsent messages live in the store, not in the page** (`outboxSlice`, MESSAGES-REST, 2026-12-22): they outlive a
  visit to another page, are never written to the device (`localStorage`, `sessionStorage`), and go at sign-out. While
  one waits, `beforeunload` asks before the tab closes. The browser makes the message's id once and sends it again with
  "Try again", so the server stores it once.
- **`useMediaQuery(query)`** (`shared/hooks`) is for the few cases where a width decides which component is on the page,
  not only how it looks: Messages shows the client panel beside the conversation from 80rem and as a `Sheet` below.
  Showing both and hiding one with CSS would ask the server twice and give screen readers two "About" regions. Anything
  CSS can do stays in CSS. In tests jsdom answers for a 1,024px window: stub `matchMedia` to choose.
- **A pinned header that wraps tall unpins on a SHORT viewport, by height** (`sticky short-viewport:relative`; the
  `short-viewport` variant is `@media (max-height: 30rem)` in `index.css`). At 400% zoom on 1280x1024 the viewport is
  320x256: Discover's header (234px), the wrapped Schedule header (137px) and the public page header with the
  quick-book bar (73 + 69px) left too little room for a focused control, whatever the padding. The failure is the
  viewport's height, so the rule is a height rule: it was first a width rule (`page-sm`), which unpinned a 390x844
  portrait phone for no benefit. 480px was checked against the measured headers (25 Nov): 400% zoom and landscape
  phones (390-430px tall) unpin, portrait phones (667px and up) stay pinned, and just above the threshold the
  tallest header, Discover at 320px wide, is 49% of the height. Use the same variant for any new header that wraps
  tall. **The quick-book bar is not under this rule**: it is the booking path, so a short window keeps it. Large text
  is another matter: there the bar and the header let go together and the button stands in the page ("The pages a client
  books on"). `e2e/public-page-breakpoints.spec.ts` pins the public headers at 256, 390, 479, 481 and 844px of height.
- **A pinned header also unpins where its row WRAPS (HEADER-PINNED-200, 2026-12-23), by the width in rem.** At 200% text
  on a 320x568 phone the wrapped public headers and the cookie notice covered the whole page, and a media query can't see
  the text size. So the page root is a size container (`@container`) and the header says `@max-[<width>rem]:relative`,
  with the width under which its own row no longer fits, measured in Chromium and written in the header's comment:
  `StudioPageHeader` 18rem, `PublicPageHeader` 22rem (signed in 14rem), Discover 20.5rem (12.5rem), a client's page in the
  app 26.5rem, Subscribe 20rem, the admin's Subscriptions 15rem. Without a container above it nothing says so: the header just stays pinned. So
  `src/app/__tests__/headerContainers.test.ts` finds every page that draws one of these headers and checks its root. A
  header pinned below the shell also needs `@max-[...]:top-0`: `relative` keeps `top`, and would move it down by the
  shell's 56px. `e2e/reflow-200-text.spec.ts` measures what is left of the page.
- **A box that scrolls sideways and holds an `sr-only` text needs `relative` (ADMIN-SUBSCRIPTIONS-320, 2026-12-26).**
  `sr-only` is `position: absolute`, so a box without `relative` doesn't clip it: it stands where the wide table would end
  and widens the whole page. "Invoices to issue" moved 468px sideways on a phone, and nothing on the screen showed why.
- **A dialog gives the keyboard its place back by itself (DIALOG-FOCUS, 2026-12-23).** `DialogContent`,
  `AlertDialogContent` and `SheetContent` use `useReturnFocus`: back to what had the focus on opening (for a menu's item,
  the menu's button), else to the page's heading. Radix alone does that only for a dialog with its own `Trigger`; one
  opened from state left the focus on `<body>`. Write `onCloseAutoFocus` with `event.preventDefault()` only where the
  focus belongs somewhere else (the message box after a saved reply, the photo that was open last).
- **Known engine difference, not fixed on purpose: Gecko leaves focus partly under pinned chrome at 320x256
  (2026-12-02).** The slice 9 Firefox capture (#514, build `477c46bd`, Playwright Firefox 159) found, at 400% zoom
  (320x256), three focused controls ending partly under pinned chrome: "Powered by TattooOS" on `/artist/{slug}`
  **15 of 16px** under the quick-book bar, two portfolio links on `/s/{slug}` **69 of 100px** under the bar, and 14
  Schedule card buttons (Confirm, Decline, Reschedule, Cancel, Mark no-show, Complete) **6 of 44px** under the 56px
  header on Shift+Tab. Chromium 159 on the same build shows 0 partly covered and 0 entirely hidden. `scroll-padding`
  computes the same in both engines (top 56px, bottom 69px), so the cause appears to be that Gecko does not apply
  `scroll-padding` in full when focus scrolls a control into view. **That cause is inferred, not verified.**
  - **It passes 2.4.11 Focus Not Obscured (Minimum, AA):** that criterion fails only a control that is *entirely*
    hidden, and nothing is. This project's earlier fails were scored the same way: the 25 Nov retest counted the 27
    entirely hidden Schedule stops as the fail and recorded the 38 partly covered beside them without counting them.
    It would fail 2.4.12 (Enhanced, AAA, fully visible focus), which this project does not target.
  - **Why it was not fixed** (so the next person does not build the handler before finding this): the pinned chrome
    is measured at runtime, not written down. `usePinnedChromeScrollPadding.ts` writes `--pinned-top` /
    `--pinned-bottom` and `index.css` turns them into `scroll-padding` on `html`, with the structural floor above.
    79 component files declare sticky chrome, from the 56px shell header to Discover's 234px at 400%. **`scroll-margin`**
    ("better supported in Gecko") belongs to the *target*, not the scroller: matching the measured mechanism would
    mean a measured, chrome-dependent `scroll-margin` on every focusable element in the app, which is a much larger
    change than the one that exists, not a smaller one. **A `focusin` handler** that scrolls again when the focused
    element overlaps the pinned chrome would add app-wide behaviour on every focus event in every engine to correct
    an AAA-level gap in one, and it would race the browser's own focus scroll. Neither is worth it. Revisit only if
    the project starts targeting 2.4.12, or if a Gecko release changes the behaviour (re-run the slice 9 400% probe
    in Firefox to check).

---

## Testing "X never appears before Y"

A test that asserts something is never shown before something else (a first paint, a flash of the wrong state) can use neither `findBy*` nor a plain assertion straight after `render()`. Both see the screen after effects have run: `findBy*` retries until it matches, and RTL wraps `render()` in `act()`, which flushes effects before it returns. Either would pass on a page that does flash. Record the first commit instead, from a `useLayoutEffect` in a probe component mounted after the component under test, and assert on what it captured (see `FirstCommitProbe` in `features/payments/__tests__/PaymentResultPage.test.tsx`). Prove the probe works with a mutation check: make the page show X on its first render only, and check the test fails.

---

## TypeScript Rules

- `strict: true` in `tsconfig.json` — no exceptions.
- No `any`. Use `unknown` and narrow.
- All API response shapes typed in `shared/types/` or co-located in the feature.
- Const objects + type aliases for roles and status values — never raw strings in logic.
- Do NOT use TypeScript `enum` — the project has `erasableSyntaxOnly: true` in tsconfig which disallows enums.

```typescript
// shared/types/roles.ts
export const Role = {
  Client: "client",
  Artist: "artist",
  Owner:  "owner",
  Admin:  "admin",
} as const;

export type Role = typeof Role[keyof typeof Role];
```
