# STUDIO-ARTIST-BOOK: the studio, artist and booking pages in Home's look, and no Book button where nobody can be booked

- **Date:** 2026-12-23, 17:51 Europe/Paris; changed 19:15 after Code read it against the code and measured the pinned header (`code-to-desktop-session-full-2026-12-23.md` §2)
- **Requester:** Phi ("yes go ahead", 17:40), after the third audit of a studio's page (17:17) and the draft (17:25)
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Checked against:** `origin/main` `d1adf24b` (#755, merged 23 Dec 17:49). If a quoted line has moved since, follow the code and say so.
- **Draft:** canvas "Studio, artist and booking pages, fixed: audit draft" (https://claude.ai/artifact/Jd1c8kJwR78TFz6zk4fYDg). Code can't open it, so every board is in the assets folder as a page and a picture. Where a board and this file differ, this file wins; §8 lists the differences.
- **Copy in the repository:** §3 and §12 are shortened here.
- **Files for this run:** `claude-shared\handoffs\studio-artist-book-assets-2026-12-23\` (its `README.md` says which board is which)
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it.

## 0. Before you start

1. Run 10 is finished (#755 live and checked 23 Dec 18:35, handoff written). No other run is open.
2. `/version.json` on tattooos.co, app.tattooos.co and staging.tattooos.co names the same commit as `origin/main`; production and staging are healthy.
3. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

```bash
git fetch origin
git worktree add ../wt-studio-artist-book-1 origin/main -b feat/bookable-studios-<date>
```

Three steps, three PRs, one deploy at a time. Each step starts in a fresh worktree from `origin/main` once the one before is live: `feat/bookable-studios-<date>`, `feat/studio-artist-pages-ink-<date>`, `feat/guest-booking-ink-<date>`. First commit of Step 1: this prompt, copied to `docs/claude/overnight-prompt-studio-artist-book-pages-2026-12-23.md`. Never commit to `main` directly.

**The repo is public.** Don't name a real studio, artist or client in it: not in a test, a comment, a commit or a PR. "A studio with no artist" is enough. The slugs for the live checks are in Phi's paste only.

## 1. What's wrong today

| # | Fault | Cause |
|---|---|---|
| C1 | A studio with no artist shows "Book an appointment", and "Book" on every service. The form then has no artist to choose, no open time, and the server refuses every request. | `ShowBookingCta: true` is written into `GetPublicStudioQuery.cs` and `GetPublicArtistQuery.cs` |
| C2 | The same happens with an artist who has no working hours. **Every new artist starts that way**: nothing creates `ArtistSchedule` rows when an artist is added, and no rows means "not available" on every day. Nothing tells the owner. | `CreateArtistCommand`, `CreateOwnArtistProfileCommand`, `AcceptStudioJoinInviteCommand`; `ArtistAvailabilityExtensions.ArtistScheduleRefusal` |
| C3 | Any failure (429, 500, no connection) says "Studio not found." or "Artist not found.", with no way to try again. | `if (isError \|\| !studio)` in `StudioPortfolioPage`, `if (isError \|\| !artist)` in `ArtistPortfolioPage` |
| C4 | "Mon–Fri 09:00–18:00" is shown to clients and to Google as the studio's own hours when nobody at the studio has looked at them. | Registration seeds them; the page never reads `Studio.HoursReviewedAt` |
| Q1 | From Home, Discover and sign-in (dark ink) a client lands on a light page, then on a third look in the form. | `inPublicTheme` on both routes; `PublicThemeScope` without `theme` in `BookPage` |
| Q2 | On the studio page the booking steps come before the artist, the address stands twice, and the steps say "The studio confirms by email" (it can also decline). With one artist they still say "Choose an artist". | Page order; `StudioContact`; `HowBookingWorks` |
| Q3 | On the artist page visitors see an empty "Portfolio" box above real Instagram photos, five empty stars, the studio named twice, initials nobody can read (white at 25%), and none of the legal links. | `PortfolioGrid`, `RatingSummary`, the "Studio" box, `ArtistAvatar`, a private footer |
| Q4 | The form doesn't say which studio or artist it books, and offers a choice of artist when there is one. Its labels are 12px, some text 10 and 11px. The body list shows 42 areas at once, and the figure says "L.Forarm". | `GuestBookPage`, `GuestBookAppointmentForm`, `BodyMap` |
| Q5 | Footer links are 16px high; the pinned Book bar has an `aria-label` on a plain `div`; the page has no `<main>` and no skip link. | `SiteFooter` default variant; `QuickBookBar`; both pages |
| Q6 | "Clients can book once your services are in." isn't true. Without a service, clients choose a session length; without an artist nobody can book, and that step is the ninth of ten. | `SetupChecklist` |
| Q7 | At 200% text on a small phone the pinned header and the pinned Book bar cover the studio page: 6px are left at 320 × 568, none with the cookie notice open (Code, production, 23 Dec 19:03). | Both stay pinned while they wrap |
| Q8 | Signed out, "Book this design" loses the design: the guest form never reads it, and nothing says so. Signed in, the form knows the design but doesn't choose its artist. | `flashDesign` is read by `BookAppointmentForm` only, and switches the booking link off there |

## 2. Decisions already made (don't re-open)

| # | Decision |
|---|---|
| S1 | **Hours stay off the public pages until the owner keeps them or saves them.** Booking goes on using them either way. |
| S2 | **A studio with no artist leaves Discover, the Studio Map and the sitemap** until it has one. Its page still opens by link. The owner's own switch (`ListedOnDiscover`) isn't touched. |
| S3 | **"Powered by TattooOS" goes from the studio and artist pages.** Replaces part 2 of the decision of 14 Nov 2026. The embed, emails, PDFs, receipts and the signed-in `/book` keep following the studio's switch, and the public response still carries only the resolved yes or no. |
| S4 | **On phones "Sign up" leaves the header of these pages.** The sign-in page leads to it. |
| S5 | The studio page, the artist page and the signed-out `/book` are `data-theme="public-ink"`: dark on every device, like Home. The signed-in `/book` keeps the app's look and gets the words and the one-artist rule. |
| S6 | A Book button shows only where someone can be booked: an artist who is active, not deleted, and has at least one working day. Desktop's reading of Phi's approved draft, extended to C2. |
| S7 | With one artist the form chooses that artist and doesn't ask. With two or more it asks, or lets the studio choose. |
| S8 | New words are marked `TODO(marketing)` and ship. The handoff lists them. |

## 3. Flag, don't build

- **Instagram photos, or an artist's Instagram link, on the studio's page.** The draft shows them. The Privacy Policy, §3, says that we use this data "only to show those photos on the artist's public portfolio" and for the Verified badge, and Meta's App Review is open on that description. It waits for Legal (`handoffs\desktop-to-legal-instagram-on-studio-page-2026-12-23.md`). The artist's own page may show them, as it does today.
- **Giving a new artist the studio's opening hours as working hours** (what Fresha does, §7). It decides when a person can be booked, so Phi decides, with one line in his paste: with "New artists start with the studio's opening hours" build §5.2a, without it build nothing of it. The owner is told either way.
- Cancellation terms on these pages (Legal), changing a studio's address, other languages, the page's text in the first HTML.
- The pinned headers of Home, Discover and the six studio pages, which have fault Q7 too: their own small run (HEADER-PINNED-200).
- The look of Discover, `/map`, the embed, `/share/*`, gift cards, `/waitlist/claim`, `/booking-drafts/resume`, `/email-preferences`, contact and the legal pages.
- `AdminStudioDetailPage` says "Listed" for a studio that S2 keeps off Discover. Leave it; name it in the handoff.
- Any change to how people sign in.

## 4. Constraints for all three steps

- No migration, no new NuGet or npm package, no change in `k8s/**`, nginx, Dockerfiles, workflows or any setting. TypeScript strict, no `any`. Explicit C# types. No business logic in endpoints. No `useEffect` for fetching data. No `console.log`. Tokens only, no raw colours, on the pages you touch.
- Tenant isolation: a public read skips the tenant filter only with an explicit `StudioId` and `DeletedAt == null`, and only where `architecture.md`'s table allows it. This prompt adds one entry to that table and widens two.
- No client or artist name, email, phone number or handle in a log line.
- **Don't touch:** how slots are found, checked or booked (`AvailableSlots`, `CheckArtistScheduleAsync`, `CreateAppointmentCommand`, `CreateGuestAppointmentCommand`); deposits and payments; the consent words **"Sign up for news and updates"** (its control may change, its words, its default "off" and its meaning may not); the "Check your email" text after a guest books (it hides whether an account exists); zone ids in `BodyMap` (stored data); `index.css` colour values.
- Shared parts change for every page that uses them. `PublicPageHeader`, `ReviewSection`, `BodyMap`, `SlotPicker`, `BookingSections`, `TattooIntakeFields`, `CategorizedImagesField` and `FieldLabel` have users outside this run: their look there stays as it is (§5.4, §6.4).

## 5. Steps 1 and 2: who can be booked, and the two public pages

### 5.1 Step 1, server: `feat(studios): a studio is bookable and on Discover once it has an artist`

**One rule for "can be booked"**, next to the availability chain in `ArtistAvailabilityExtensions.cs`:

```csharp
/// <summary>Whether a client can book anyone here at all: an active artist with at least one working day. One artist
/// when <paramref name="artistId"/> is given. It says nothing about a free time.</summary>
public static Task<bool> CanBeBookedAsync(
    this IAppDbContext db, Guid studioId, Guid? artistId, CancellationToken ct) =>
    db.ArtistSchedules.IgnoreQueryFilters().AnyAsync(
        s => s.StudioId == studioId && s.DeletedAt == null && s.IsAvailable
             && (artistId == null || s.ArtistId == artistId)
             && db.Artists.IgnoreQueryFilters().Any(
                 a => a.Id == s.ArtistId && a.StudioId == studioId && a.IsActive && a.DeletedAt == null), ct);
```

- `GetPublicStudioHandler`: `ShowBookingCta: await db.CanBeBookedAsync(studio.Id, null, ct)` instead of `true`. `GetPublicArtistHandler`: the same with `artist.Id`. Their `IHoldsOneConnection` comments count the queries ("seven", "four"): correct both.
- **Hours (S1):** `GetPublicStudioHandler` sends `[]` when `studio.HoursReviewedAt is null`, without the query. `SeoShellHtmlWriter` then leaves `openingHoursSpecification` out by itself. Closures are the owner's own entries: they are always sent.
- `PublicArtistResponse` gets `string StudioCity = ""` and `string StudioTimezone = ""` at its end. Step 2 needs both.
- **Discover (S2):** three handlers repeat `s.IsActive && s.IsPublished && s.ListedOnDiscover`: `GetNearbyStudiosQuery`, `GetStudioMapQuery`, `GetSitemapUrlsQuery` (the studio addresses). Give them one source in `PublicStudioLookupExtensions`:

```csharp
/// <summary>Studios shown to someone who is browsing: Discover, the Studio Map and the sitemap. A studio with no
/// artist has nothing to book and no work to show, so it isn't there (Phi, 23 Dec 2026).</summary>
public static IQueryable<Studio> StudiosForBrowsing(this IAppDbContext db) =>
    db.Studios.IgnoreQueryFilters().Where(s =>
        s.IsActive && s.IsPublished && s.ListedOnDiscover
        && db.Artists.IgnoreQueryFilters().Any(
            a => a.StudioId == s.Id && a.IsActive && a.DeletedAt == null && a.Slug != null));
```

`GetPortfolioFeedQuery` and `GetSearchSuggestionsQuery` need an artist already: check, and change nothing there. No page changes its `noindex`.

**The owner's checklist.** `SetupAreaResponse(string Area, string State, DateTime? ReviewedAt, string? Detail = null)`:

- `Artists` is `Reviewed` once an active artist has a working day, else `NotConfigured`. When there is an artist but no working day, `Detail` is `"NoWorkingHours"`.
- New area `Contact`: `Reviewed` when the studio has a phone number (not empty) or a `SocialAccountLink` of its own, else `NotConfigured`. An open tab on the older frontend skips a key it doesn't know.
- Both as facts in the existing single statement of `GetSetupReadinessHandler`, tenant filters on.

### 5.2 Step 1, frontend

`SetupChecklist.tsx` (board `OwnerSteps`). New order: **Artists, Hours, Contact**, Services, PortfolioPhotos, CoverPhoto, Description, Logo, BookingPage, PayModel, DepositRules. Eleven steps.

| Step | Title | Badge | Text | Button |
|---|---|---|---|---|
| Artists, none | Add your first artist | Clients can't book yet | Your page has no Book button until you do. If you tattoo yourself, add yourself. | Add artist → `/artists`, which holds both "New Artist" and the card that turns on the owner's own artist profile |
| Artists, `NoWorkingHours` | Set your artist's working hours | Clients can't book yet | Clients only see times inside an artist's working hours, and none are set. | Set working hours → that artist's page with `?tab=availability` when there is one artist, else `/artists` |
| Hours, seeded | Check your hours | Not on your page yet | We set these for you: **Mon–Fri 09:00–18:00**. Clients see them once you keep or change them. | Keep these hours · Change hours |
| Contact | Let clients ask a question | To do | Add a phone number or your Instagram. Your page has neither. | Add contact → `settingsSectionHref("profile")` |

- The two "Clients can't book yet" badges and "Not on your page yet" use the warning style `StateBadge` already has for "Review". Other steps keep "To do" and "Review".
- The line under the heading is only "{done} of {all} done.": the sentence about services goes (Q6).
- `DiscoverListingCard`: when `listed && studio.isPublished` and the `Artists` area is open without a `Detail`, say "Your studio isn't on Discover or the Map yet: it has no artist. Add one and it appears." (the setup-readiness query is already used by the same role). Its first line starts "On: once your studio has an artist, it and its artists show on Discover, …".

**The page between Step 1 and Step 2** is today's page without Book buttons where nobody can be booked. That's fine.

### 5.2a Only if Phi's paste says "New artists start with the studio's opening hours"

An `Artist` is created in three places: `CreateArtistHandler`, `CreateOwnArtistProfileHandler` and `AcceptStudioJoinInviteHandler`. Each calls one new method beside `CanBeBookedAsync`, after `db.Artists.Add(artist)` and before its own `SaveChangesAsync`, so both are saved together:

```csharp
/// <summary>A new artist can be booked on the studio's open days until someone changes it (Phi, 23 Dec 2026).
/// By the artist's own StudioId: someone who accepts an invitation still carries the old studio's token.</summary>
public static async Task AddStudioHoursAsScheduleAsync(this IAppDbContext db, Artist artist, CancellationToken ct)
{
    List<StudioHours> openDays = await db.StudioHours.IgnoreQueryFilters().AsNoTracking()
        .Where(h => h.StudioId == artist.StudioId && h.DeletedAt == null && h.IsOpen)
        .ToListAsync(ct);

    db.ArtistSchedules.AddRange(openDays.Select(h => new ArtistSchedule
    {
        ArtistId = artist.Id, StudioId = artist.StudioId, DayOfWeek = h.DayOfWeek,
        StartTime = h.StartTime, EndTime = h.EndTime, IsAvailable = true,
    }));
}
```

- A copy at that moment. Changing the studio's hours later doesn't change the artist's. Artists who exist already aren't touched: no backfill.
- The checklist's `NoWorkingHours` step stays, for artists without any working day.
- Where the owner adds an artist, and where they turn on their own profile, one line: "They start with the studio's opening hours. Change them under Availability." (own profile: "You start with …").
- Tests: the three handlers; closed days aren't copied; a studio with no open day copies nothing; another studio's hours never; an accepted invitation gets the new studio's hours. In §5.3's integration test `showBookingCta` is then true as soon as the artist is added.
- Help `owner-artists-add` and the tour's "Add your artists" say this instead of "set their working hours" and "once an artist has working hours". `architecture.md`: entry 51 also names this method; the Decisions Log row says that Phi chose it.

### 5.3 Step 1: tests, Help, docs, live check

- **Unit:** `CanBeBookedAsync` (no artist; an artist without rows; rows all `IsAvailable = false`; a working day; an inactive or deleted artist; another studio's artist; one artist of two); hours sent, and not sent, by `HoursReviewedAt`, closures always; `StudiosForBrowsing` through each of the three handlers, with the owner's switch off and on; `SetupReadinessTests` for both areas and the `Detail`. The fixtures in `StudioDiscoverListingTests.cs` (235, 248) and `PublicPortfolioIntegrationTests.cs` (99) expect `ShowBookingCta` to be true: give them a working artist, don't loosen the assertion.
- **Integration, on MySQL and over HTTP:** a new studio isn't in `/public/studios/nearby`, `/studios/map` or `/sitemap.xml`; add an artist, it is; `showBookingCta` is still false; save working hours, it is true. A second tenant's artist never makes the first one bookable. `StudioDiscoverListingEndpointTests` stays green.
- **Frontend:** `SetupChecklist.test.tsx` for the order, both artist states and the new words; `DiscoverListingCard` with and without an artist.
- **Dev data:** `DataSeeder` already gives its artists schedules (`EnsureArtistSchedulesAsync`). Its studios' hours need `HoursReviewedAt`, or the demo pages lose theirs.
- **Help:** `owner-studio-setup` (new order, the two new steps, "Not on your page yet"; the line that says the first artist is "done as soon as you add one" is no longer true); `owner-artists-add` (a last step: set their working hours under Availability, or clients see no times); `owner-studio-profile` (hours show on the page once kept or saved); `owner-discover-listing` and `faq-not-on-discover` (a third reason: no artist). **Manual:** `#owner-setup-checklist` with its wireframe, `#owner-discover-listing`, and the hours and add-an-artist passages. **Tours:** the owner's "Add your artists" step says "Clients can book once an artist has working hours."; "Set your hours" adds "Clients see them on your page once you keep or save them." No other step.
- **Docs, `architecture.md`:** the `IgnoreQueryFilters` table (entry 2: `ArtistSchedule` through `CanBeBookedAsync`; entry 51: the new method; a new entry for `StudiosForBrowsing`, used by the map, which skipped no filter before); "IsActive vs IsPublished" (around 1214 to 1260) with the artist condition; the Feature Module Map rows of the Studio Map, public pages, owner home; one Decisions Log row (S1, S2, S6).
- **Live check, read-only:** `/version.json`; the public JSON of the studios named in the paste: `showBookingCta` and `hours` as the paste says; `/discover?tab=studios`, `/map` and `/sitemap.xml` without the studio that has no artist, each with its normal empty state if nothing is left; `/` unchanged; no error in the logs for 15 minutes.

### 5.4 Step 2: `feat(public): the studio and artist pages in the ink look` (frontend and docs only)

**Shell, both pages.** In `router.tsx` `/s/:slug` and `/artist/:slug` move from `inPublicTheme` to `inInk`. Skip link, header, one `<main id={MAIN_CONTENT_ID}>`, `SiteFooter variant="account"`. Everything stands on `CONTAINER`'s line (h1 and logo at the same x), radii from the tokens, body text 16px, nothing under 14px.

**New `ClientPageHeader`** beside `StudioPageHeader`: 44px links, 16px, may wrap for 200% text, **pinned only while it is one row** (below): Discover, Sign in, Sign up (from 640px, S4), and "For studios" outlined → `/features`. Signed in: Discover and `AuthenticatedNav`. `BrandMark surface="dark"`; measure where the micro mark takes over, so that the row stays one line from 320px. Used by the studio page, the artist page and the signed-out `/book`. `PublicPageHeader` stays as it is for its other users.

**What stays pinned, and when.** Take `GuestAuthHeader.tsx` as the model, not `StudioPageHeader`: the page's root is a size container (`@container`), and the header is `sticky short-viewport:relative @max-[19rem]:relative`. 19rem is that header's width; measure this one's, signed out and signed in, so that it lets go exactly where it wraps. A media query can't see a larger text size, a container query in `rem` can.

`QuickBookBar` follows the same rule. It is `fixed` today, and in some browsers a `fixed` element inside a size container is placed in the container, not in the window. So it becomes **`sticky`**, as the last child of the page's root:

```tsx
<div role="region" aria-label="Quick book bar"
     className={cn(BAR, "sticky bottom-[var(--cookie-bar-h,0px)] z-[90] @max-[19rem]:hidden")}>
```

- Its invisible twin goes: a sticky bar takes its own place at the end of the page, so the footer ends above it. The page's root gets `pb-[var(--cookie-bar-h,0px)]`, so the end of the page also clears the cookie notice when no bar is there.
- Where the bar is hidden for large text, the box with the next open time (artist page: the card with it) shows the same Book button, `hidden @max-[19rem]:inline-flex`. There is always exactly one of the two on a phone.
- Desktop tried this in a private copy of `d1adf24b` (Chromium): §10 has the numbers. Safari wasn't tried by either of us. `sticky` isn't affected by the container, which is why it's chosen over keeping a `fixed` bar outside it.
- `CookieConsentBanner.test.tsx` (87) pins which files sit on top of the notice, and `public-page-breakpoints.spec.ts` (75 to 80) measures the twin: change both with it.

**Studio page** (boards `Main`, `StudioNow`, `StudioFull`, `StudioPhone`, `NoArtist`, `NoArtistPhone`):

1. Back link as today. Top: tile 88px (phone 56px), h1 40px (phone 28px), rating link when there are reviews, the address **once** with "Get directions" beside it, Share. With a cover, the photo stays behind the name on its flat 65% black.
2. Left column: About, Portfolio, Services (each only if filled in, as today), then the artist or artists, then "How booking works", then Reviews and "Report this studio". Section headings 24px without icons.
3. **One artist:** the section is headed by the artist: avatar, name (h2), styles, "View {first name}'s profile". No card, no second Book button. **Two or more:** "Artists" with today's cards: 4 photos, "Book with {first name}" (only if bookable at all), "View profile".
4. Right column from `page-lg`, 320px, pinned: "Next open time" and the time (§5.5), "Book an appointment", Hours, "Questions?". One card, thin rules between the parts.
5. Hours: heading with the status at its right in `text-success-text` with a dot when open ("Open until 18:00"; closed texts stay as they are in `studioOpenStatus.ts`), the week with today in bold, the closure lines. **No confirmed hours but a closure in the next 30 days:** heading "Hours" and the closure line alone. Neither: no part.
6. "Questions?": the studio's phone ("Call {number}") and social links with the Verified badge. Neither: no part. This replaces "Contact and location".
7. **Phone and tablet** (below `page-lg`): Directions and Share as two buttons (Call too, with a phone number), one box with the next open time and the folded hours, then the content, then "Questions?". `QuickBookBar` on the ink ground, pinned as described above.
8. **Nobody can be booked** (`showBookingCta` false): no Book button anywhere, no "How booking works", no `QuickBookBar`. First in the right column (and above the content on a phone): **"No online booking yet"** / "This studio doesn't take bookings on TattooOS yet. Ask them directly." with the phone and social links as buttons. Without any contact, only the first sentence. Under it "See other studios" → `/discover?tab=studios`. Services keep their prices.

**"How booking works"**, three steps with a heading (h3) and a line:

| | One artist, no services | Otherwise |
|---|---|---|
| 1 | **Choose a time** · Describe your idea. Have a photo of the area and a reference image ready. | **Choose a service and a time** (no services: "Choose an artist and a time") · With more than one artist: "Pick an artist, or let the studio choose." Then: "Have a photo of the area and a reference image ready." |
| 2 | **Send your request** · You pay nothing when you send it. | the same |
| 3 | **The studio replies within 24 hours** · You get the answer by email. | the same; when a deposit can apply: "By email. If there's a deposit, you pay it separately." |

"Replies", never "confirms": Marketing's rule R1 of 19 Dec, as on Home.

**Artist page** (boards `ArtistDesktop`, `ArtistPhone`):

1. Left column (320px, pinned from `page-lg`): avatar 96px with readable initials (`bg-accent text-accent-foreground`), h1, "at {studio}, {city}" with the studio as a link, rating **only with reviews**, bio, styles as chips, "From {rate}/hr" if set, social links with the Verified badge, then a card with the next open time and "Book with {first name}". The second "Studio" box goes.
2. Right column: the portfolio with its filters, or, **for a visitor when there is none**, nothing in its place. The Instagram photos follow: heading "Work" and "From {first name}'s Instagram" when there is no portfolio, else "Instagram" as today, `aria-label`s and the hiding of failed pictures unchanged. The artist who looks at their own page keeps the empty box, the completion card and the Discover note. Neither portfolio nor photos: "{First name} hasn't added any work yet." for visitors.
3. Flash and its "Book this design" only when `showBookingCta`. Reviews, "Report this artist", the site footer.
4. The lightbox and the review forms work and read as today; check their colours on ink.

**Errors, both pages** (boards `NotLoaded`, `NotFound`). A 404 is the only "not found":

| | Heading (h1) | Text | Buttons |
|---|---|---|---|
| 404, studio | We can't find this studio | The link may have a typing mistake, or the studio has closed its page. | Find a studio → `/discover?tab=studios` |
| 404, artist | We can't find this artist | The link may have a typing mistake, or the artist has left TattooOS. | Find an artist → `/discover` |
| anything else | This page didn't load | Something went wrong on our side, or your connection dropped. | Try again (refetch) · Go to Discover |

Each sets its own page title. `role="alert"`; "Try again" shows that it's working and keeps the focus. `EmbedPage` has the same fault: a 404 keeps "Studio not found.", anything else says "This didn't load." with "Try again", in the embed's own look.

### 5.5 The next open time

`GET /api/v1/public/studios/{slug}/booking/available-slots` exists and is anonymous (`public-read`, 120 a minute per address). Its `nextAvailable` is the first start at or after `from` within 60 days. Use `useGetPublicAvailableSlotsQuery` with `from` = `to` = today **in the studio's zone**, `durationMinutes` = the shortest active service or 60, `artistId` on the artist page, `cardDepositExpected: true` when `depositCanApply(services, rule)`. Skip it when nobody can be booked, and until the studio and its services have answered.

- Show it with `formatStudioTime(iso, DAY_TIME, zone)` as in `SlotPicker` ("Thu 24 Dec, 09:00"), and `visitorOnAnotherClock` → "Times are the studio's local time.", once in the card.
- Its space is kept from the start: the button under it doesn't move. While it loads: a skeleton line. `null`: "None in the next 60 days". A failed request: the two lines go, the button stays. It never blocks or hides the Book button.
- It shows even when the hours aren't confirmed: it's what the form will offer.

### 5.6 Step 2: tests, Help, docs, pictures, live check

- **vitest:** `StudioPortfolioPage`, `ArtistPortfolioPage`, `EmbedPage`, `PublicThemeScope`, `studioOpenStatus` ("Open now · closes 18:00" → "Open until 18:00", twelve lines in three files) name old words and places: go through them one by one and change a test only when what it protects still holds. The test that pins "Powered by TattooOS" on the studio page is replaced by one that pins its absence on both pages with the switch on and off (S3). New: 404, 429, 500 and offline per page; retry; no artist, one, two; with and without services, contact, hours, closures; the next open time in its four states and with a visitor on another clock; no Instagram photo or link of an artist on a studio's page.
- **Playwright:** `studio-page`, `public-page-breakpoints`, `public-pages-reflow`, `reflow-200-text`, `brand-master`, `accessibility`, `artist-portfolio-photo`, `pages-on-demand`, `narrow-screens` and `helpers.ts` use these pages; several fixtures have `artists: []` with `showBookingCta: true`, which can't happen any more: correct them. New: both pages on light and dark devices at 1440, 1100, 1099, 768, 390, 320: ink, no sideways scroll, h1 and logo on one line, every link and button at least 44px high except links inside a sentence, axe clean (WCAG 2.2 A and AA, best practice) in every state of the boards; 200% text at 320 and 360; and `reflow-200-text` and `public-page-breakpoints` with the cookie notice **open and closed** (most tests there close it first, which hid Q7). Scrolled into the page, between what is pinned at the top and what stands at the bottom, both pages keep at least:

| Window | 100% text, notice open | 200% text, notice open | 200% text, notice closed |
|---|---|---|---|
| 320 × 568 | 280px | 100px | the whole window: nothing is pinned |
| 390 × 664 | 380px | 250px | the whole window |

"Got it" can be pressed in all of them, and at the end of the page the footer ends above whatever stands at the bottom. `public-page-breakpoints.spec.ts` (192) scrolls once while the page is still growing and failed once on main: let it scroll until the height stands still (closes BREAKPOINTS-TEST-SCROLL).
- **Pictures:** `/features` shows this page (`public/images/features/studio-page-1600.webp`, `studio-page-phone-780.webp`; its README asks for new shots after a change). Take both again with invented data, same sizes, about the same weight (`handoffs\studio-pages-assets-2026-12-22\make-pictures.py` shows how; its answers need `nextAvailable` now), and check their texts in `featuresCopy.ts`.
- **Help:** `client-studio-page` (order, next open time, "Questions?", what a page without booking means), `owner-public-page`, `owner-branding` and `faq-branding-removal` (S3: both say the two pages "always show" the line), `owner-embed` (its Book button opens a page that no longer credits TattooOS). **Manual:** `#guest-studio-portfolio` and `#guest-artist-portfolio` with their wireframes, `#owner-branding`, `#owner-embed`, `#owner-public-page`. **Tours:** no selector is on these pages; no change, say so in the PR.
- **Docs:** `frontend.md` (the ink pages, around 213, 385, 520 to 536 and 691; a line on `ClientPageHeader`), the comments in `PublicThemeScope.tsx`, `index.css`, `EmbedPage.tsx` and `PublicStudioResponse.cs` (its `ShowPlatformBranding` text says the two pages "always show the line"), `architecture.md` (StudioPortfolioPage, ArtistPortfolioPage, a note at the entry of 14 Nov 2026 that S3 replaces its part 2, one Decisions Log row).
- **Live check, read-only, signed out:** `/version.json`; both pages of the studio in the paste at 1440 and 390 on production; the page of the studio with no artist; a made-up address → "We can't find this studio"; `/`, `/discover`, `/login`, `/features` as before; the embed as before. Don't send a request, don't open a sign-in.

## 6. Step 3: `feat(booking): the guest booking form in the ink look, with one artist already chosen`

Frontend and docs only. Boards `BookDesktop`, `BookPhone`.

### 6.1 The page (signed out, `/book?studio=…`)

- `GuestBookPage` and `NoStudioBookPage`: `PublicThemeScope theme="public-ink"`, `ClientPageHeader` on an `@container` root (§5.4), `<main>`, `SiteFooter variant="account"`, skip link. The route keeps its `inWriteGuard`.
- Link back to the studio (its name). h1 "Book an appointment", 40px (phone 28px), then "With {artist} at {studio}, {city}. Send a request, and the studio replies within 24 hours."; without a chosen artist "At {studio}, {city}. …". The page title names the studio.
- The form is up to 760px wide, without a card around it. Beside it from `page-lg` (320px, pinned), above it on a phone: the studio's tile, name and address (computer only), and **"Have these ready"**: a photo of the area ("So your artist sees the skin, the size and the place"), a reference image ("The style or idea you have in mind"), your phone number ("So the studio can reach you").
- Studio 404 and other failures: §5.4's texts. `showBookingCta` false: "No online booking yet" with §5.4's text and links instead of the form, also for a signed-in client.

### 6.2 One artist (both forms)

When the offered list has exactly one artist and neither `artistId` nor `bookAnyArtist` is set: `setValue("artistId", id)` **without** `shouldDirty`, so leaving an untouched form asks nothing. The artist field and "Let the studio choose my artist" aren't shown; the review still names the artist. A link's `?artist=`, a waitlist claim, a restored draft and a resumed one win over it. Open times then load at once.

**A flash design (Q8, closes FLASH-BOOKING-PRESELECT).** Its link carries the artist already.

- Signed in: only the artist part of `useApplyBookingLink` also runs with a flash design; service and length stay the person's choice, as today. The rest of the flash booking doesn't change.
- Signed out: the form reads the same `location.state` and shows the line `BookAppointmentForm` shows ("Booking flash design: …" with its picture), and "What would you like done?" starts with `Flash design: "{title}".`, editable, without `shouldDirty`. The request keeps its fields and its endpoint. A real flash booking for guests (`RequestCatalogDesignCommand` needs an account) isn't part of this run; name it in the handoff.

### 6.3 Words (both forms, through the shared parts)

| Today | New |
|---|---|
| Select an artist, date, and appointment duration. Your booking is a request — the studio will confirm within 24 hours. | (signed in) Send a request, and the studio replies within 24 hours. |
| * Required | Fields marked * are needed. |
| Who, what and when. | One artist and no services: When, and for how long. |
| Date & Time (studio time, {zone}) | Date and time · under it: Times are the studio's, in {city}. Another start time? Type it here. (`StudioDateTimeNote` stays for a visitor on another clock) |
| the bare number under a day, "–" | "9 open", "None" |
| Idea & references · What you'd like done, where, and photos that show it. | Idea and photos · What you'd like, where, and photos that show it. |
| What are you looking to get done? · its placeholder | What would you like done? · as a line under the label: Style, size, and anything the design should include. |
| Select a style · How did you hear about us? · Select an option | Choose a style · How did you hear about the studio? (optional) · Choose one |
| Anything else I should know? · its placeholder | Anything your artist should know? (optional) · as a line under the label: Medical conditions, allergies, medicines or skin concerns. |
| Desired placement · Left and right mean your own left and right. Choose as many … | Where on your body? · Choose as many areas as you need, on the figure or in the list. ("Your left" and "Your right" stand under the figure) |
| Area photo · Click to add a photo of the area — JPEG, … | Photo of the area · button "Add photos" · JPEG, PNG or WebP, 25 MB each, up to 6 |
| Reference images · Click to add photos — JPEG, … | Reference images · the same button and line |
| Review your request · Check the details before you send them. … | Check and send · Changing one part keeps everything else you've entered. |
| A request, not a confirmed appointment, until it's confirmed. We'll email you the next steps. | This is a request, not a confirmed appointment. The studio replies by email. (studio chooses: "… The studio picks an artist and replies by email.") |
| Request Appointment · Booking… | Send request · Sending… |
| Your artist will confirm availability within 24 hours. | (signed in) The studio replies within 24 hours. |
| No account needed — we'll set one up … | No account needed. We'll set one up for you and email you a link to manage this booking. |

"Anything else I should know?", "Area photo", "Desired placement" and "Date & Time" are named elsewhere: the notes hint in `BookAppointmentForm`, `DraftRestoreNotice`, `bookingDraft.ts`'s comment, the error summaries, `AppointmentDetailPage` (344), Help 93, 137 and 142. Every place that sends a client to a field uses the field's new name. Staff screens may keep "Area photo".

The deposit lines (`DepositReviewValue`), the 50-day note, the slot-taken message and the checks before sending stay word for word.

### 6.4 Size and layout (signed out only)

- Labels, hints and fields 16px; fields and the main button 48px; every other control at least 44px (day and time buttons, week arrows, Front/Back, Change, checkboxes with their labels). Hints may be 14px, nothing smaller. Two columns for first and last name, email and phone, date and length, and the two photo fields, one column on a phone. "Date and time" and "Session length" stand level.
- **One mechanism, not a second copy of the parts:** for example a data attribute on the guest form's root and Tailwind's `in-data-*` variants in the shared parts. The signed-in form must come out pixel for pixel as today, apart from §6.2 and §6.3. Radix menus render outside the root: give their items 44px through the same switch passed as a prop.
- **`BodyMap`** gets one optional prop, passed only by `DesiredPlacementField`: the list shows the side that Front/Back has chosen (20 or 22 areas), and the figure has no text inside it. The two buttons then belong to the control, so they say "Front of the body" and "Back of the body" to a screen reader. "Chosen: Right forearm, front" lists both sides. A keyboard reaches every area; choosing one never moves the focus. `MyProfilePage` and `ClientDetailPage` keep the full list. In the labels they still show, "L.Forarm" and "R.Forarm" become "L.Forearm" and "R.Forearm" (four places).
- "Sign up for news and updates" becomes a checkbox; it stays off until the client ticks it.
- In the review, what is still missing reads in `text-warning-text`.
- `bg-green-500` and other raw colours in the guest form become tokens.
- `ClientDetailPage.tsx` (236): `role="status"` on the loading state whose `aria-label` stands on a plain `div`. It ends the flaky `messages-client.spec.ts:163` (closes CLIENT-PAGE-LOADING-ROLE). Nothing else on that page changes, except the two labels above.

### 6.5 Tests, Help, docs, live check

- **vitest:** `GuestBookAppointmentForm`, `BookPage`, `BookingDraftResumePage`, `CategorizedImagesField`, `DesiredPlacementField`, `TattooIntakeFields`, `SlotPicker`, `BodyMap`, `FormErrorSummary` name old words. New: one artist (chosen, no field, not dirty, slots asked for at once; two artists; a link, a claim and a draft win); no bookable artist; a flash design signed in and signed out; the four failure kinds; the body list per side with the keyboard; the consent box is off, and its words are exactly "Sign up for news and updates"; the request sent is the same as before, field by field.
- **Playwright:** `critical-path` and `critical-paths-additional` (the guest booking), `accessibility`, `client-surfaces`, `reflow-200-text`, plus the guest form at 1440, 1100, 768, 390 and 320, light and dark: axe clean empty, filled in, with every error, and after sending; no sideways scroll, also at 200% text; §5.6's table of free space holds here too; targets of §6.4; the signed-in form compared with a picture from before.
- **Help:** `client-book-appointment` (almost every step names a field), `guest-booking-account-setup`, `client-booking-draft`; search for the old words of §6.3 in all of `helpContent.ts`. **Manual:** `#client-book` with its wireframe, `#client-booking-draft`, and every other hit. **Tours:** the client's "Book an appointment" step says "pick an artist (or let the studio choose)": add "if there's more than one".
- **Docs:** `frontend.md` (the guest form's sizes and the mechanism), `architecture.md` (guest checkout, one Decisions Log row for S5, S7).
- **Live check, read-only:** `/version.json`; the form of the studio in the paste at 1440 and 390, signed out: one artist, times shown at once; the form of the studio with no artist shows "No online booking yet"; `/book` without a studio. **Don't upload a photo, don't type a name, don't send a request on any hosted site.**

## 7. Benchmark (checked 23 Dec)

- Fresha: opening hours show on the profile once published, clients can only book inside a team member's shifts, and a new team member's availability follows the opening hours until shifts are set (fresha.com/help-center, "Update your business opening hours", "Manage scheduled shifts for team members"). C2 and §3's second point come from there.
- Booksy puts the work, services, prices, open times and reviews on one page and lets a business bring in Instagram photos; tattoo tools such as inkpoke and Porter combine work, open times and a form with photo upload (the audit of 23 Dec). §3's first point keeps us behind Booksy until Legal has answered.
- Hiding a studio's unconfirmed hours is our own choice; none of them does it.

## 8. Where this differs from the boards

- No Instagram photos or link on the studio page (§3). `StudioNow` and `StudioNowPhone` show the result for a studio that has filled in nothing else; `Main` and `StudioPhone` show the draft Phi saw.
- "Set your artist's working hours" isn't drawn. It takes the place of the first step.
- The step reads "a reference image", and the field stays "Reference images", because the client's appointment page and Help use that word. "Anything your artist should know?" stands for the drawn question with the artist's first name.
- "Another start time? Type it here." stands for "Another time? Type it here to ask.": a time outside the working hours is refused.
- The boards' two columns start at 1000px; the pages keep `page-lg` (1100px).
- "Example Tattoo", its services, prices and artists are invented.

## 9. Stop rules

- A live check fails → revert that merge, confirm the revert is live, write the handoff, end. A step whose predecessor was reverted doesn't start.
- A step stays red after three fix rounds, a new code-scanning alert appears, or a step needs something §3 or §4 forbids → end with the handoff.
- Never create an account, sign in, book, upload or send anything on a hosted site.

## 10. What Desktop measured

- Read on `d1adf24b`: every file and line named here. On production, read-only: a studio with no artist answers `nextAvailable: null` and an empty list of artists while its page offers "Book".
- The boards: axe found nothing on the page boards except best-practice regions around the pinned bar and the cover; no sideways scroll from 320 to 1920px; every control at least 44px high except links inside a sentence.
- **The pinned parts,** tried on today's studio page in a private copy (Chromium, `@container` root, header and bar as in §5.4). Free space at 100% text with the notice open: 233px at 320 × 568 with today's two-row header, about 297px with a one-row one; 417px at 390 × 664. At 150% and 200% text neither is pinned: 291 and 103px free at 320 × 568 with the notice open, 435 and 263px at 390 × 664, the whole window once it's closed. The footer ends above the bar or the notice every time.
- **Not built, not measured:** nothing here comes as a patch. Playwright's own specs, a real phone and a screen reader weren't used.

## 11. Final self-check

- [ ] Three PRs merged and live, CI and CodeQL green. No migration. Steps 2 and 3 changed only `frontend/` and `docs/` (and one doc comment in `Pena_e_Arte.Contracts`).
- [ ] No page offers "Book" where nobody can be booked: studio page, artist page, services, artist cards, flash, pinned bar, embed, form.
- [ ] §5.2a was built if Phi's paste has its line, and not otherwise.
- [ ] Hours nobody confirmed appear on no page and in no structured data. Booking still works with them.
- [ ] No Instagram photo or link of an artist on a studio's page.
- [ ] §5.6's table of free space holds on the studio, artist and booking pages, with the cookie notice open and closed. On a phone there is exactly one main Book button: the bar, or at large text the one in the box.
- [ ] Only a 404 says "We can't find".
- [ ] The signed-in form, `PublicPageHeader`'s other users, `MyProfilePage` and `ClientDetailPage` look as before.
- [ ] A guest's request carries the same fields as before; the consent words are unchanged.
- [ ] Every updated test still protects what it protected. The PR says why for each file.
- [ ] Help, manual and tours done or judged, in each PR. No old field name is left in them.
- [ ] No real studio, artist or client is named in the repo, a commit or a PR.

## 12. Deliverables

`claude-shared\handoffs\code-to-desktop-studio-artist-book-<date>.md`: the three PRs; the final words for Marketing; before and after pictures at 1440 and 390px; what you left out and why; the board changes. One `log.md` line per change in the shared folder.

**Phi's checks** (signed-out ones in a private window): (1) Dashboard → "Keep these hours", then your page shows them; (2) your studio's page and your artist page, on the computer and on the iPhone; (3) "Book an appointment": you're already chosen and times show at once, don't send it; (4) Dashboard: the first steps are the ones clients need; (5) signed in as a client, `/book` looks as before.
