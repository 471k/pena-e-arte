# STUDIO-PAGE: the public studio page, fixed (second draft, 22 Dec 2026)

- **Date:** 2026-12-22, 01:20 Europe/Paris; updated 01:45 (gift cards and packages now belong to GIFT-PACKAGE-HIDE, cancellation terms to Legal)
- **Requester:** Phi ("audit and re draft it", 00:55)
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Replaces:** `desktop-prompt-studio-page-2026-12-21.md`. Never run that one: it linked to a gift-card purchase that can't be paid, and it missed the list that protects uploaded files from the clean-up job.
- **Origin:** the 21 Dec audit of tattooos.co/s/ali-kreku, Phi's form (`landing-page\forms\decisions-2026-12-21-studio-page.html`, answered 22:29), and a second check of every claim against `origin/main` at `adb73dbf` and the live page on 22 Dec
- **Draft:** canvas "Studio page, fixed: audit draft" (second draft). Where the canvas and this file differ, this file wins.
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it.

## 0. Before you start

**Start rule.** Start only when all of these are true; otherwise write down which one failed and end:

1. `origin/main` contains `adb73dbf`, and `https://tattooos.co/version.json` shows the same commit as `origin/main`.
2. **COLOR-SCHEME-NATIVE is finished.** Branch `fix/color-scheme-native-2026-12-22` existed on Phi's machine at 00:58 and touches `index.css` and `helpContent.ts`. It must be merged and live, or closed. Don't run beside it.
3. Production and staging are healthy.
4. It isn't Tuesday 04:00–08:00 Paris. No merge and no deploy in that window; wait it out.

```bash
cd "<repo>"
git fetch origin
git worktree add ../wt-studio-page-1 origin/main -b feat/studio-page-data-2026-12-22
```

One worktree and one branch per step (`feat/studio-page-data-…`, `feat/studio-page-public-…`, `feat/studio-page-owner-…`), each from `origin/main` after the previous step's merge is live. First commit of Step 1: this prompt, copied to `docs/claude/overnight-prompt-studio-page-2026-12-22.md`. Never commit to `main` directly.

## 1. Decisions already made (don't re-open)

| # | Decision | Source |
|---|---|---|
| S1 | **Services on the page:** name, description, length, deposit, price; each row starts a booking with that service chosen. Prices read **"From"**: `Service.Price` is the owner's "Starting price" field. Price 0 → "Free". No price → "Price on request". | Q1 |
| S2 | **No "Buy a gift card" link.** Phi chose the link on 21 Dec, on wrong information from Desktop. `PurchaseGiftCardCommand` creates a `Pending` card and a POK order and returns a `clientToken` that `PurchaseGiftCardPage` never uses; nothing emails the buyer, though the page says "check your email to complete payment". Nobody can pay, so the card never becomes `Active`. Phi decided on 22 Dec to hide gift cards and packages until they can be paid (**C-3 (a)**): that is GIFT-PACKAGE-HIDE, which runs before this one and corrects Help. | Q2, corrected |
| S3 | **Top of page:** no cover → a short band with a square tile (logo, else readable initials), name, address, Share. Cover → the photo behind the name. The name sits on the content edge in both. **New:** `Studio.LogoUrl`, and an owner "Public page" settings group for logo, cover photo and description. Nothing in the app writes `CoverImageUrl` or `Description` today. | Q3 |
| S4 | **Artist cards:** up to three styles (the page shows only the first today), "Book with {first name}", "View profile". Up to 4 photos on each card **only when the studio has two or more artists**: with one artist, Portfolio already shows the same photos. "Next opening" is not in this run (a slot search per artist on every page view). | Q4 |
| S5 | **"How booking works"**, three steps, in the main column under Services. Not in the side panel: with it the panel is about 780px tall, and a sticky panel taller than a laptop screen hides its own end. | Q5 |
| S6 | **Footer:** `SiteFooter`, with "Powered by TattooOS" kept above it. | Q6 |
| S7 | **Checklist:** four new areas, `PortfolioPhotos`, `CoverPhoto`, `Description`, `Logo`, before `BookingPage`. A studio that had finished setup sees the list again with these four. Intended. | Q7 |
| S8 | **Studio address:** spec only. Don't touch slug handling. | Q8 |
| S9 | Cookie bar under the Book bar: already fixed (#730). | Q9 |
| S10 | Ship the wording below; Desktop sends the list to Marketing. | Q10 |
| S11 | The booking forms read `?artist=` (slug) and `?service=` (id). `ArtistPortfolioPage` has sent `&artist=` for a while and nothing reads it. | Desktop |
| S12 | Section order: **About, Portfolio, Services, How booking works, Artists, Reviews.** Empty sections are hidden, except Reviews. | Canvas |
| S13 | **Closures are shown**, dates only. Without them the page would say "Open now" on a holiday. `StudioClosure.Reason` is free text and never leaves the server. | Desktop |
| S14 | **Portfolio cap:** today at most 3 photos per artist, 9 in all, so a one-artist studio can never show more than 3. New rule: up to 9 per artist, 9 in all, same round-robin. Sketches keep today's rule: they only fill up to 3 when an artist has fewer than 3 photos. | Desktop |
| S15 | Colours, 3px corners and type stay the app's own. Every change must hold in **light and dark**: this page follows the visitor's setting. Use the theme's tokens only, never a fixed colour: the public pages move to the ink theme later (board INK-OTHER-PUBLIC-PAGES). | Desktop |

## 2. Flag, don't guess

- **Cancellation terms.** Phi said yes on 22 Dec, once Legal has approved the words (L36, `desktop-spec-cancellation-terms-2026-12-22.md`). **Not in this run**: it's a statement about money. Keep "How booking works" as its own component, so the terms can go under it later.
- **Gift cards and packages (C-3).** Done by GIFT-PACKAGE-HIDE. Don't change either purchase page, their routes, the menus or their Help here.
- If anything seems to need a second migration, a new anonymous route or a payment change, stop that step and write it down.

## 3. Constraints

- No new npm or NuGet packages.
- No `useEffect` for data fetching; RTK Query for every read. Timers and DOM events are the approved exception (`docs/claude/frontend.md`).
- TypeScript strict, no `any`. Explicit C# types where not obvious.
- No business logic in endpoints: MediatR handler plus FluentValidation validator for each new endpoint.
- Tenant isolation through the global query filters. The one new bypass is `StudioClosures` inside `GetPublicStudioQuery`, under approved entry 2 (public portfolio handlers), with an explicit `StudioId` and `DeletedAt == null`. Name it in the table.
- New endpoints: `.RequireAuthorization("OwnerOnly")`. **No new anonymous endpoint.**
- Never log PII. Never log the description or a file address.
- Structured logs only. Tests ship with every change. Help ships with every user-visible change.
- One migration in the whole run: `AddStudioLogoUrl`.
- Any new dark rule in `index.css` must be written both ways (`darkTwins.test.ts`). Prefer the existing tokens, so none is needed.
- The new frontend must work against the old API and the other way round while a deploy rolls out: every new response field is optional in TypeScript.

## 4. Do not touch

| Path | Why |
|---|---|
| `frontend/src/features/gift-cards/**`, `frontend/src/features/session-packages/**`, `Pena_e_Arte.Application/GiftCards/**`, `Packages/**`, `Payments/**` | S2: GIFT-PACKAGE-HIDE's work, done before this run |
| `UpdateStudioSlugCommand.cs`, `RegisterSoloArtistCommand.cs` | S8 |
| `Pena_e_Arte.Application/Files/StorageFolders.cs`, `StorageReferenceRules.cs`, `R2Service.cs`, `R2Options.cs`, `OrphanedObjectSweepJob.cs` | Used as they are |
| `QuickBookBar.tsx`, `CookieConsentBanner.tsx` | #730; Legal's note is open |
| `index.css` colour values | S15 |
| `SetupChecklist`'s existing six steps, their order and words | S7 only adds |
| `.github/**`, `k8s/**`, nginx, Dockerfiles | Not this run |

## 5. Step 1: data (one PR)

### 5.1 `Studio.LogoUrl`

- `Studio.cs`: `public string? LogoUrl { get; set; }` after `CoverImageUrl`, with a doc comment.
- `StudioConfiguration.cs`: `HasMaxLength(500)`, like `builder.Property(s => s.CoverImageUrl).HasMaxLength(500);`.
- Migration `AddStudioLogoUrl`: one nullable column; `Down` drops it.

**Protect the files. Missing this loses pictures.** `OrphanedObjectSweepJob` treats any stored file that no row names as an orphan after 7 days, and in quarantine mode moves it away. Its list is `Pena_e_Arte.Infrastructure/Services/StoredObjectReferenceReader.cs`, whose own comment says a new column "MUST be added here". Today it ends:

```csharp
        // 11. Studio.CoverImageUrl — never written today; Studio has no tenant filter.
        values.AddRange((await db.Studios
            .Where(s => s.CoverImageUrl != null).Select(s => s.CoverImageUrl).ToListAsync(ct))!);
```

- Add source **13. `Studio.LogoUrl`** the same way, and correct source 11's comment (owners write it from this run on).
- Update the class comment's count of sources and the "12 sources" remark in `PersonalFileDeletion.KeysNamedElsewhereAsync`.
- `StoredFileRows.ReadPublicPageValuesAsync` (Application/Platform/Storage): add `LogoUrl` beside `CoverImageUrl`. No `StoredFileColumn` member: those are private-file columns.
- A replaced logo or cover becomes unreferenced and the sweep deals with it. Build no deleter.

### 5.2 Owner endpoints

In `StudioEndpoints.cs`, next to `/me/discover-listing`, both `OwnerOnly`:

| Route | Body | Answer |
|---|---|---|
| `GET /api/v1/studios/me/public-page` | – | `StudioPublicPageResponse(string Slug, string? Description, string? CoverImageUrl, string? LogoUrl)` |
| `PUT /api/v1/studios/me/public-page` | `UpdateStudioPublicPageRequest(string? Description, string? CoverImageUrl, string? LogoUrl)` | same |

- `UpdateStudioPublicPageCommand` implements `IAuditableCommand` like `UpdateStudioDiscoverListingCommand`, with a new `AuditActions.StudioPublicPageChanged = "Studio.PublicPageChanged"`. The studio is always `tenant.StudioId`, never from the body.
- Description: trimmed; empty → null; at most 1000 characters (the column's length).
- Each address: null or empty clears it. Otherwise at most 500 characters and **both** `r2.IsStudioReference(value, tenant.StudioId)` and `r2.IsPubliclyServable(value)`. `IsStudioReference` is what the other validators use (`UploadDesignRevisionValidator`); the second check is needed because these files are opened by everyone. Message: "Upload the picture again." A value equal to the one already stored is accepted unchanged.
- No write when nothing changed.

### 5.3 Public answer

`PublicStudioResponse` ends with `bool ListedOnDiscover = true);`. Append:

```csharp
    string? LogoUrl = null,
    // Dates only. StudioClosure.Reason is the owner's free text and never goes on a public endpoint.
    IReadOnlyList<PublicStudioClosureResponse>? UpcomingClosures = null
```

with `public record PublicStudioClosureResponse(DateOnly StartDate, DateOnly EndDate);`. `PublicArtistSummary` ends with `int ReviewCount);`; append `IReadOnlyList<string>? PreviewImages = null`.

In `GetPublicStudioQuery`:

- **Keep the constructor `GetPublicStudioHandler(IAppDbContext db)`.** About ten tests build it that way, and the query is marked `IHoldsOneConnection`, so it may only read the database.
- Closures: `StudioId == studio.Id && DeletedAt == null && EndDate >= DateTime.UtcNow.Date.AddDays(-1) && StartDate <= DateTime.UtcNow.Date.AddDays(60)`, ordered by `StartDate`, `Take(5)`. Dates are inclusive studio-local days (`AddStudioClosureCommand` stores `.Date`; `AvailableSlots` reads `EndDate >= day`). The page decides what "today" is.
- Gallery (S14): per artist, up to 9 photos that aren't sketches, newest first; if fewer than 3, top up to 3 with sketches. Then the same round-robin to 9 (`i < 3` becomes `i < 9`).
- `PreviewImages`: the first 4 of that same per-artist list. Compute the list once.
- `ThePublicResponse_CarriesNoPlanOrEntitlementFields` must stay green, unchanged.

Docs to keep true: the comment above the query ("six read-only queries" → seven), and in `docs/claude/architecture.md` its row under "One database connection per marked handler", entry 2 of the `IgnoreQueryFilters` table (add `StudioClosure`), and the StudioPortfolioPage block ("max 3 per artist").

`publicApi.ts`: `logoUrl?: string | null; upcomingClosures?: { startDate: string; endDate: string }[] | null;` and `previewImages?: string[] | null;`.

### 5.4 Setup areas

`GetSetupReadinessQuery`'s single statement gains: cover set, description set, logo set, and the number of portfolio photos belonging to artists with a public page (`Slug != null`), through the tenant filters. Four areas with `SetupReadiness.OwnerCreated(...)`, inserted before `BookingPage`: `PortfolioPhotos` (done at 6 or more), `CoverPhoto`, `Description`, `Logo`. An older frontend skips keys it doesn't know (`SetupChecklist`'s filter).

### 5.5 Tests

- `StoredObjectReferenceReaderTests`: one test for the logo source, like the cover's.
- `GetPublicStudioHandlerTests`: logo passes through; a closure inside the window appears with dates only, one that ended two days ago and a deleted one don't; one artist with 12 photos → 9; two artists with 12 each → 9, alternating; `PreviewImages` at most 4, photos before sketches. `PrefersNonDesignOverDesignImages` stays green unchanged.
- `SetupReadinessTests`: the four areas and their place; 5 photos not done, 6 done; a deleted artist's photos don't count.
- Validator: 1001 characters refused; another studio's file refused; a private file refused; an outside address refused; empty clears; unchanged accepted.
- Integration: owner PUT then GET; artist 403; studio A can't change studio B; an audit row is written; the public answer never contains a closure's reason.

### 5.6 Help

Nothing a person can see changes yet, except that a studio with few artists shows more of its photos. Say so in the PR. `architecture.md`: Decisions Log entry "STUDIO-PAGE (22 Dec 2026)" and the Feature Module Map.

**Live check:** `GET https://tattooos.co/api/v1/public/studios/ali-kreku` answers 200 with `logoUrl`, `upcomingClosures` and `previewImages`.

## 6. Step 2: the public page (one PR)

### 6.1 Top

- **Back link** in its own slim row under the header, above the band or cover. Visible words: "Back" when there's in-app history, else "All studios". Remove its `aria-label`: today it shows "Browse studios" and is announced "Back to studio discovery" (WCAG 2.5.3).
- Content of the band or cover sits in the same `max-w-6xl mx-auto w-full px-4` as the page. Today the name is outside it, 78px left at 1311px wide.
- **No cover:** band on `bg-muted/40` with a rule above and below; 72px tile; `h1`; address line; Share (outline, 44px). Remove the ghost initials and the empty 288px block, which is near-black even in light mode.
- **Tile:** logo as `object-contain` on **white** in both modes with a border (a black logo with a transparent background vanishes on dark), `alt=""`. Without a logo: up to two initials on `bg-accent text-accent-foreground`, `aria-hidden`.
- **Cover:** photo behind, name in white over a scrim that is at least 60% black across the whole height of the text, so white text passes 4.5:1 even on a white photo. Today's `via-black/20` doesn't.
- Under the name: rating with a link to `#reviews` when there are reviews, then the address.
- **Share:** `navigator.share({ title, url })` where it exists, a dismissed sheet is not an error; otherwise copy `${SITE_URL}/s/${slug}` with `useCopyToClipboard` and say "Link copied".
- The loading skeleton follows the new layout, so nothing jumps.

### 6.2 Main column, in the order of S12

- **About:** the description, `whitespace-pre-line`, `max-w-prose`.
- **Portfolio:** as today (grid and lightbox), without the count.
- **Services** from `useGetPublicServicesQuery`. Hidden when empty; on an error hidden too, since booking still works. Row: name, description, `formatSessionLength(durationMinutes)` and deposit, price through `Money` with the studio's country and currency (so EUR studios in Albania show lek). With `showBookingCta` the row is one link to `/book?studio={slug}&service={id}` showing "Book"; its accessible name is its own text, no `aria-label`. More than 8 services: the first 8 and "Show all {n} services".
  - **Deposit: reuse `estimateDeposit`** with the service's deposit and `useGetPublicDepositRuleQuery`, no artist chosen: an amount → "Deposit {Money}"; `awaiting-artist` → "Deposit depends on the artist"; none → nothing. A service without its own deposit still follows the studio's rule, so leaving the line out would mislead.
  - Under the list, only if a "From" price shows: "“From” prices depend on size and detail. The studio confirms the final price."
- **How booking works.** Checked in the code: a request is saved as `Pending`; nothing is charged; staff confirm it by hand and the client gets an email; the deposit is a separate payment and **doesn't hold or secure the time**. Never write that it does.
  1. "Choose a service, an artist and a time, and describe your idea." (Without services: "Choose an artist and a time, and describe your idea.")
  2. "Send your request. Nothing is charged when you send it."
  3. "The studio confirms by email." plus, when a deposit can apply (a service has one, or the studio has a rule): "If there’s a deposit, you pay it separately, after sending your request."
  Replaces "Booking requests go directly to the studio." Shown only with `showBookingCta`.
- **Artists** ("Artist" when there is one), full width when there is one, two columns from `page-md` otherwise. Card: avatar (readable initials, not 25% white), name, up to three style labels then "+N", rating when there are reviews, today's bio rule, photos per S4 (`loading="lazy"`, `decoding="async"`, `alt="Tattoo by {name}"`), "Book with {first name}" to `/book?studio={slug}&artist={artistSlug}` when `showBookingCta`, and "View profile" with a visually hidden "of {name}". The card is no longer one big link.
- **Reviews** (`ReviewSection`, also used by the artist page and the photo lightbox): heading `text-lg` with a 20px icon, like every other section on both pages. Empty: no stars; for a studio or artist "No reviews yet. Reviews come from clients after a completed appointment."; for a tattoo photo only "No reviews yet.", because photo reviews need no appointment. Signed out, instead of the bordered box and filled button, one line: studio or artist "Had a session here? Sign in to leave a review"; photo "Sign in to review this tattoo". Same `/login?redirect=…`. One separator, not a line plus a box.
- "Report this studio" stays where it is, for clients only.

### 6.3 Side panel

In this order: Book, Hours, Contact and location. One panel, one surface, `page-lg:sticky` as today.

- **Hours:** "Hours"; the status line; all seven days Monday first, a day with no row or `isOpen: false` reads "Closed", today in bold; closures starting within 30 days as "Closed 24–26 Dec". No open day at all: hide the block, as today.
- **Status**, in a pure function (`studioOpenStatus.ts`) on the studio's own clock with the helpers in `shared/utils/studioDay.ts` (`studioWallClock`, `studioWallDate`, `addWallDays`):
  - open → "Open now · closes 18:00"
  - today is in a closure → "Closed today · opens {next}"
  - otherwise → "Closed now · opens {next}"; `{next}` is "09:00" later today, "Tue 09:00" within six days, "Mon 4 Jan, 09:00" beyond; closures and closed days are skipped; nothing in 14 days → no "opens".
  - no usable time zone → hours without a status.
  - Recalculate every minute and when the tab becomes visible. Words carry the meaning, never colour alone.
- "Times are the studio’s local time." only when the visitor's current offset differs from the studio's.
- **Contact and location** ("Location" when there is nothing else): the address once; "Get directions" with an external-link icon and a visually hidden "(opens Google Maps)"; phone; social links. Social links lose their `aria-label` ("{studio} on Instagram" isn't what the link shows) and gain a visually hidden "(opens in a new tab)".

### 6.4 Phone, header, footer, button words

- **Below `page-lg`:** under the top, up to three equal buttons of at least 44px: Call (with a phone number), Directions (with a pin), Share; then the hours as a `<details>` whose summary is the status line. The panel's Book, Hours and Directions don't repeat lower down; the contact links do. `QuickBookBar` stays.
- **Header** (`PublicPageHeader.tsx`): give "For studios" the plain outline Discover already uses since DISCOVER-FIXES 5.2 (`border border-border … text-foreground … hover:bg-accent`) in place of `border-2 border-primary text-link bg-accent/40`. Keep 44px targets and the 57px header (`public-pages-reflow.spec.ts`) and the measured widths (`reflow-200-text.spec.ts`).
- **Footer:** the "Powered by TattooOS" line, then `SiteFooter`. Exactly one `<footer>`: `public-page-breakpoints.spec.ts` measures the first.
- **"Book an Appointment" → "Book an appointment"** on all public surfaces, so they match: `StudioPortfolioPage` (two places), `ArtistPortfolioPage` (line 660), `EmbedPage` (line 111), with their tests, `public-page-breakpoints.spec.ts:170`, Help and the manual.

### 6.5 Booking forms read the link (S11)

`GuestBookAppointmentForm.tsx` and `BookAppointmentForm.tsx`:

- `artist`: find the slug in the public studio's `artists`, take its `artistId`, and set `artistId` once the form's own artist list contains it. Both forms already load the public studio (`publicStudio`; `targetStudio` in the signed-in form).
- `service`: set `serviceId` once `services` contains it, and `setCustomLength(false)`. The length follows through the existing effect.
- In the signed-in form wait for `studioReady`: before that the lists may belong to the studio the session was on.
- **Without `shouldDirty`**, so opening the page doesn't count as typing: `hasEntered` drives the leave warning and the draft autosave.
- Once per visit; never over a waitlist claim, a flash design or a resumed draft; a later change by the person sticks. An unknown artist or service is ignored silently.

### 6.6 Tests

- `studioOpenStatus`: open, before opening, after closing, weekend, inside a closure, closure followed by a weekend, nothing in 14 days, bad time zone, a visitor in another zone, both clock changes. **Pin the clock** in every test that shows a status, a weekday or a closure date (`vi.useFakeTimers({ toFake: ["Date"] })` with `setSystemTime`; Playwright `page.clock.setFixedTime`): a dashboard test from #727 passed only on Mondays.
- `StudioPortfolioPage.test.tsx`: update the pinned cases (hours for open days only, "Get Directions" name, chevron, "Browse studios", the Book label). Add: name in the content container; band, logo and initials; seven days; closure line; services ("From", "Free", "Price on request", the three deposit cases, hidden when empty, over 8); steps with and without services and deposit; one artist → no card photos, two → photos; three styles; reviews as text; one `<footer>`; "Powered by TattooOS" kept; an old API answer without the new fields still renders.
- `ReviewSection`: the three targets' words.
- Both booking forms: preselect by slug and id, unknown ignored, waitlist claim wins, resumed draft wins, `isDirty` stays false, and the signed-in form waits for `studioReady`.
- Playwright: axe on `/s/tinta-alma` in light **and** dark (add `services`, `upcomingClosures`, `previewImages` and a cover to the fixtures); no sideways scroll at 320, 390, 1099, 1100 and 1440px and at 200% text; `#730`'s cookie test and the footer-above-bar test still pass; at 1366×768 the side panel ends inside the window with seven days and one closure.

### 6.7 Help, part of done

`helpContent.ts`:

- `client-book-appointment`, step 1: "You don't need an account first. Open a studio's page and click \"Book an appointment\". \"Book\" next to a service, or \"Book with …\" on an artist, opens the form with it already chosen."
- New `client-studio-page` ("What's on a studio's page"): services and what "From" means, deposits, artists, hours in the studio's time and closures, directions, Share, how booking works. Related: `client-book-appointment`, `client-leave-review`.
- `client-leave-review`: signed out, the section says "Had a session here? Sign in to leave a review".
- **Gift cards and packages:** GIFT-PACKAGE-HIDE has rewritten the four articles and manual sections; leave them alone. Only if that run didn't merge (`GiftCardAndPackageSalesGuard.cs` doesn't exist): in `client-gift-cards`, remove the two buying steps, which promise a button that has never existed, and add the tip "Gift cards can't be bought online yet."
- The embed article (line 1886) and any other "Book an Appointment".

Manual (`frontend/public/user-manual/index.html`): rewrite the existing **`#guest-studio-portfolio`** section (text, wireframe, steps, tips) rather than adding one; `#client-book`; the button's words in `#guest-artist-portfolio` and the widget section.

Tours: no step targets the public page; the client tour runs in the signed-in app. No change, and say so in the PR.

**Live check**, read-only, no sign-in, light and dark, 1440 and 390px: `https://tattooos.co/s/ali-kreku` shows the band with KS, the name on the content edge, "Artist" with three styles, seven days with a status, no Services and no Portfolio section (this studio has none), the footer links, and "Got it" reachable on the phone. `https://tattooos.co/artist/ali-kreku` still renders and its Book button opens the form with the artist chosen (open the form only; send nothing). Screenshots to `claude-shared\handoffs\studio-page-evidence-2026-12-22\`.

## 7. Step 3: the owner's side (one PR)

### 7.1 Studio Settings, "Public page"

`settingsGroups.ts`, right after `profile`:

```ts
  { id: "public-page", title: "Public page", summary: "Your logo, cover photo and description, as clients see them" },
```

One card, `PublicPageCard`, in `StudioSettingsSections`' `content`. "The other seven groups start closed" in that file becomes eight.

- **Logo** and **Cover photo:** Upload, Replace, Remove. JPEG, PNG or WebP (`ACCEPTED_IMAGE_TYPES`). Choosing a file shows a preview; it uploads when the owner clicks Save, so a changed mind leaves nothing behind.
- **Shrink before upload.** Files can be 25 MB and would be served as they are to every visitor. A small helper (`shared/uploads/prepareImage.ts`; `createImageBitmap` with `imageOrientation: "from-image"`, then a canvas; no package): logo at most 512px on its longest side, keeping PNG or WebP so transparency survives; cover at most 2000px, JPEG or WebP at 0.85. Redrawing also removes the photo's hidden details, such as where it was taken. A file that can't be read: "We couldn’t read this picture. Try a JPEG, PNG or WebP."
- Upload with `usePresignedUpload`, object keys `portfolio/studio/logo` and `portfolio/studio/cover`. The server keeps the folder, names the file itself and puts it under `{studioId}/portfolio/`, the one public folder.
- `usePresignedUpload` hides why the server refused ("Failed to get upload URL."). Use `extractErrorMessage(result.error, "Failed to get upload URL.")`, so an owner at the storage limit is told. Same fallback for every other caller.
- **Description:** textarea with a label, the helper "Your style, how you handle custom pieces and walk-ins, the languages you speak.", and "{n} of 1,000 characters".
- **Save** → `PUT`; "Saved"; a 422's message at its field; the button disabled while saving. "View your page" opens `/s/{slug}` in a new tab. Skeleton, and an error with Try again.
- Tell the owner where the cover shows: "It also shows on your Discover card, your booking widget and shared links." It does already (`StudioCard`, `EmbedPage`, the link preview); check those three with a cover set.

### 7.2 Checklist

`SetupAreaKey` gains the four keys. `COPY`:

| Key | Title | Link | Button | Note |
|---|---|---|---|---|
| `PortfolioPhotos` | Add at least 6 photos of your work | `/artists` | Add photos | Clients choose an artist by their work; your artists’ photos show on your page. |
| `CoverPhoto` | Add a cover photo | `settingsSectionHref("public-page")` | Add photo | The first thing clients see on your page. |
| `Description` | Write a short description | same | Write it | Your style, walk-ins and languages, in a few lines. |
| `Logo` | Add your logo | same | Add logo | Shown next to your studio’s name. |

`ORDER`: `["Services", "PortfolioPhotos", "CoverPhoto", "Description", "Logo", "BookingPage", "Hours", "PayModel", "Artists", "DepositRules"]`.

### 7.3 Tests

- `SetupChecklist.test.tsx`: order, links, notes, "of 10", an answer without the new areas still shows 6.
- `PublicPageCard`: load, preview, upload then save, remove, counter, 422, storage-limit message, unreadable file, skeleton, error.
- `prepareImage`: sizes, orientation option passed, type kept for PNG and WebP, failure.
- `StudioSettingsSections.test.tsx`, `studio-settings-mobile.spec.ts`: the ninth group.

### 7.4 Help, part of done

- `owner-studio-setup`: summary, steps and keywords for the four steps, before "Share your booking page".
- `owner-studio-profile`: it says the description is edited under Business details, which was never true. Move it to a step about "Public page"; add the group to the list of groups in its first step.
- New `owner-public-page` ("Make your studio page ready"): the three settings, where the cover shows, which photos appear (up to 9 in Portfolio; up to 4 on each artist's card with two or more artists), that prices read "From", that closures show as dates without the reason. Related: `owner-studio-setup`, `owner-artist-portfolio`, `owner-studio-profile`.
- Manual: `#owner-setup-checklist`; `#owner-studio-profile` and its table of groups; a new `#owner-public-page` with its sidebar link.
- **Tour: one step changes.** `ownerTour.ts`, "Your studio profile", lists every group by name; add "Public page" after "Business details". No new step: the checklist links straight to the group.

**Live check:** the public page still renders. The owner's screens need a sign-in: Phi checks them (§9).

## 8. Stop rules

- A live check fails → revert that merge, confirm the revert is live, write the handoff, end.
- A step stays red after three fix rounds, a new code-scanning alert appears, or a step needs something §3 or §4 forbids → end with the handoff.
- Never send a booking, a review, a sign-in or an upload on a hosted site.

## 9. Final self-check

- [ ] Three PRs merged and live; CI and CodeQL green; one migration, additive, `Down` works.
- [ ] `StoredObjectReferenceReader` names `LogoUrl`, with its test.
- [ ] Nothing in §4 changed. No new anonymous endpoint. Both new endpoints are `OwnerOnly`, validated and audited.
- [ ] No closure reason, description or file address in a public answer or a log where it doesn't belong.
- [ ] No page, Help or manual text offers to sell a gift card online, or says a deposit holds the time.
- [ ] Light and dark both checked on the studio page, the artist page and the photo lightbox.
- [ ] Help, manual and the tour text done as listed; `architecture.md` updated (Decisions Log, Feature Module Map, `IgnoreQueryFilters` entry 2, the marked-handler row, Settings groups, StudioPortfolioPage block).
- [ ] The handoff lists the final words for Marketing and Phi's checks: in Studio Settings → Public page add a logo, a cover and a description; see them on the page, the Discover card (if listed) and a shared link; the four steps tick off.

## 10. Deliverables

- PR titles: `feat(studio-page): logo, public page settings, closures and photos in the public answer` / `feat(studio-page): the public page, and booking links that choose the artist and service` / `feat(studio-page): owner's Public page settings and checklist steps`.
- Handoff `claude-shared\handoffs\code-to-desktop-studio-page-2026-12-22.md`, evidence folder, one `log.md` line per change in the shared folder.

**Benchmark.** Booksy's tattoo listings show services with length and price, client reviews, staff and business hours; Vagaro's listing page shows photos, hours and the cancellation policy. After this run the gaps left are cancellation terms (§2), online gift cards (C-3) and next openings (S4). Showing "From" on every price is stricter than Booksy, on purpose, because the field is a starting price.

**Known, not in this run:** portfolio photos are uploaded and served at full size with their original hidden details; the page's structured data has the city but no street, phone or logo.

## Paste block

> **Phi: use `paste-six-runs-2026-12-22.md` instead.** It includes this run. This block is for running STUDIO-PAGE alone.

```
Run STUDIO-PAGE: claude-shared\handoffs\desktop-prompt-studio-page-2026-12-22.md, from its §0 to its end, with its own
handoff. It replaces the 21 Dec version; don't run that one. Base: origin/main, after COLOR-SCHEME-NATIVE is merged
and live or closed.

My go, for this run only, without asking me:
- Step 1: one additive nullable column, Studio.LogoUrl (migration AddStudioLogoUrl), added to the stored-file
  reference list so the clean-up job keeps logos; owner-only GET and PUT /api/v1/studios/me/public-page for the logo,
  cover photo and description; the public studio answer gains the logo, upcoming closure dates (never the reason) and
  up to 4 photos per artist, and its gallery shows up to 9 photos for a one-artist studio; four new setup areas.
- Step 2: the public studio page as in the prompt, in light and dark; the booking forms open with the artist or
  service from the link already chosen; "For studios" gets Discover's plain outline; "Book an appointment" in the same
  words on the studio page, the artist page and the widget. No gift-card link: Help stops promising one.
- Step 3: a "Public page" group in Studio Settings, with pictures made smaller in the browser before upload, and the
  four new checklist steps.
Help, the manual and the tour text ship in each step as the prompt lists.

Every PR ends MERGED: merge each to main when CI and CodeQL are green, let CD deploy it to production and staging, and
run the live check on https://tattooos.co and https://app.tattooos.co (public pages and the public studio answer only,
read-only: no sign-in, no booking sent, no upload). No merge and no deploy between Tuesday 04:00 and 08:00 Paris. If a
live check fails, revert that merge, confirm the revert is live, and stop. Stop as well if a step stays red after
three fix rounds, a new code-scanning alert appears, or a step needs something the prompt doesn't allow. Write the
handoff whatever happens, with the final words for Marketing and my sign-in checks.
```
