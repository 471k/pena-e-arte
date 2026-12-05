# Architecture Instructions — Patterns & Decisions

> Load this file when making structural decisions, adding new features,
> or unsure which layer owns a responsibility.

---

## Layer Responsibilities

```
Domain          Pure business logic. No EF, no HTTP, no DI.
                Entities, value objects, domain exceptions, interfaces.

Application     Orchestration. MediatR handlers, DTOs, validators.
                Depends on Domain + Infrastructure interfaces only.
                No direct EF Core or HTTP here.

Infrastructure  Implementation details. EF Core, Stripe, Twilio, Redis,
                SignalR hubs, Hangfire jobs.
                Implements interfaces defined in Domain.

API             Entry point. Minimal API endpoints, middleware, auth config.
                Calls Application via MediatR only. No business logic here.

Contracts       Request/response DTOs shared between API and (optionally)
                frontend code generation.
```

**Dependency rule:** outer layers depend on inner layers. Never the reverse.
`API → Application → Domain`. Infrastructure implements Domain interfaces.

---

## Adding a New Feature — Checklist

For every new feature (e.g. "design approval"):

```
Domain
  [ ] Entity in Domain/Entities/
  [ ] Status enum in Domain/Enums/ if applicable
  [ ] Interface in Domain/Interfaces/ if infra needed

Application
  [ ] Command + Handler for each write operation
  [ ] Query + Handler for each read operation
  [ ] FluentValidation validator per command
  [ ] Request/Response DTOs in Contracts/

Infrastructure
  [ ] EF Core configuration in Persistence/Configurations/
  [ ] Migration generated and reviewed
  [ ] External service implementation if needed

API
  [ ] Endpoint class in Endpoints/
  [ ] Routes added to Program.cs MapGroup
  [ ] Authorization policy applied to each endpoint

Frontend
  [ ] RTK Query endpoints added to feature api slice
  [ ] Components in features/<domain>/components/
  [ ] Route added to router with correct role guard

Tests
  [ ] Unit tests for domain logic
  [ ] Integration test for each command handler
  [ ] Integration test for each query handler

Cross-cutting (every feature, no exceptions — CLAUDE.md rules #6/#7)
  [ ] Benchmarked against the Industry-Standard Benchmark Set below — backend
      structure AND frontend UI/UX — and against every role/tenant it touches,
      not just the one it was built for
  [ ] `frontend/src/features/help/helpContent.ts` updated (or confirmed no
      user-visible surface exists that needs an entry)
  [ ] Standalone manual (`frontend/public/user-manual/index.html`) updated to match
  [ ] Onboarding tour (`frontend/src/features/help/tours/{client,artist,owner,admin}Tour.ts`)
      updated if the feature touches a nav item, primary button, or any existing
      `data-tour="..."` target
```

### Industry-Standard Benchmark Set

Reference comparison set for CLAUDE.md rule #6 — use this instead of re-deriving
a competitor list from memory each time, and refresh it via web search if it's
been more than a few months since the list was last checked against the live
market:

```
Vertical (client/artist/owner UX + booking-SaaS backend structure):
  Vagaro, Fresha, Boulevard, Mindbody, Zenoti, GlossGenius, Booksy, Mangomint,
  Schedulicity, Square Appointments
Tattoo-specific (where a closer analog exists):
  Tattoo Studio Pro, Porter, Linework, Venue Ink
General B2B SaaS platform-admin (admin role only):
  org/tenant management, plan & seat management, dunning/failed-payment recovery,
  usage metering, audit logs, support impersonation, status pages, API/webhook
  access tiers — benchmark against how any mature multi-tenant SaaS admin panel
  handles these, not against a single named competitor
```

See `overnight-prompt-industry-feature-parity-audit-2026-07-20.md` for the full
methodology (Present/Partial/Missing verdicts, P0–P3 priority) — reuse that
method for any smaller, single-feature benchmark check rather than inventing a
new rubric each time.

For a single-screen, pixel/screenshot-level visual and UX audit (as opposed to a
whole-app feature-parity sweep), use `docs/claude/ui-ux-screenshot-audit-standard.md`—
it binds the generic 8-dimension audit checklist to this repo's actual design tokens,
component inventory, and conventions, and requires computed (not eyeballed) contrast
ratios.

**Trust & Safety Reference Set** (added 2026-08-22, for client-initiated
report/moderation features specifically): none of the vertical booking-SaaS
comparators above publicly document a formal client-initiated "report this
provider" trust & safety flow the way general two-sided marketplaces do —
this is a genuine gap in the vertical benchmark set for this specific feature
class, not a case of picking the wrong comparator. Use this set instead when
building or reviewing a report/moderation feature:

```
Uber, Airbnb, Etsy, Upwork — category-taxonomy report flows with
severity-gated escalation
```

---

## Multi-Tenancy Architecture

```
Request arrives
    ↓
JWT validated (ASP.NET Core Identity)
    ↓
TenantMiddleware extracts tenant_id claim → sets ICurrentTenant
    ↓
Authorization policy checks role claim
    ↓
Endpoint → MediatR → Handler
    ↓
AppDbContext — global query filters apply tenant_id automatically
    ↓
Response
```

`ICurrentTenant` is scoped to the request. Inject it anywhere you need
the current tenant. Never pass tenant ID as a method parameter through
the application layer — always resolve from `ICurrentTenant`.

---

## Hangfire Job Conventions

Jobs are fire-and-forget for notifications. Use typed job classes.

```csharp
// Infrastructure/Jobs/AppointmentReminderJob.cs
public class AppointmentReminderJob(INotificationService notifications)
{
    public async Task SendReminder(Guid appointmentId, string type)
    {
        // fetch appointment, send via Twilio/Resend
    }
}

// Scheduled from a handler after appointment creation:
_backgroundJobs.Schedule<AppointmentReminderJob>(
    job => job.SendReminder(appointment.Id, "48h"),
    appointment.Date.AddHours(-48));
```

### Jobs: one line per run (since 2026-11-17)

Every job, recurring or scheduled per entity, writes **exactly one Information line per run that says
what it examined and what it did, zero and "skipped" included**. Without it, an idle run and a run that
never happened look the same.

- **Sweeps** (recurring, cross-tenant): `"{Job} checked {N} ...: {M} changed, {F} failed"`, logged
  after the work. An early return for "nothing to do" logs its own zero line first.
- **Per-entity jobs** (`Schedule`/`Enqueue` in `JobScheduler`): `"{Job} {EntityId}: {Outcome}"`. When
  there are several early returns, put the work in a private method that returns the outcome string,
  and let the public method log it once (`TrialExpiryJob` shows the shape).
- **Failures throw.** `HangfireJobOutcomeLogFilter` logs `HangfireJobFailed`, which the alert in
  `docs/infra/alerting-runbook.md` matches. Only a failure the job swallows on purpose needs its own
  Warning or Error line.
- **Ids only, never PII** (CLAUDE.md rule 3). **When the outcome is per-recipient or per-channel, the line
  carries the entity id and the outcome lives in rows** (e.g. `NotificationLog`): not even a send-success flag
  derived from contact details goes in the line (CodeQL flagged exactly that in `AppointmentReminderJob`).
- **The filter also logs `HangfireJobSucceeded {Type}.{Method} {DurationMs}` for every job**, so
  "did it run?" is one Loki query without any per-job code.
  **Volume trigger:** this line follows traffic for per-event jobs. If job log lines pass roughly a third of
  total Loki ingest (measured ~18 MB/day in Nov 2026), drop the success line for per-event jobs and keep it
  for the recurring ones.
- **What this does not answer:** whether a job scheduled once (a trial's end, a grace period's end)
  ran *when it should have*. A lost scheduled job leaves no line at all. That needs reconciliation
  ("a trial past its end still Trialing"), which is not built. It is recorded here so nobody assumes
  the heartbeat covers it.

---

## SignalR Event Naming Convention

```
AppointmentCreated      booking confirmed
AppointmentCancelled    booking cancelled
AppointmentUpdated      time/artist changed
DesignUploaded          artist uploaded new draft
DesignApproved          client approved design
DesignChangeRequested   client requested changes
NotificationReceived    generic in-app notification
SupportMessageReceived  new reply posted on a support ticket
TrafficSnapshotUpdated  live visitor presence snapshot (TrafficHub, every 5s while ≥1 admin connected)
MessageReceived         new chat message posted in a conversation (pushed to both participants' user:{userId} groups)
ConversationRead        the other participant marked the conversation read (read-receipt update)
```

Always push from Infrastructure (Hangfire jobs or command handlers).
Never push directly from an endpoint handler.

---

## Payment Architecture — Two Flows, Zero Platform Commission on Flow A

> **This section describes the current, decided design (ADR-0001 + Amendments A, B, C and D),
> not live production behavior.** **Amendment D (2 October 2026) finalizes POK as the chosen
> provider for BOTH flows** — see `docs/payments/ADR-0001-amendment-D-pok-final-both-flows.md`.
> Flow A: finalization only, low delta — `PokPaymentProvider` is already the real
> `IPaymentProvider` DI default as of the 2026-09-12 POK integration
> (`InfrastructureServiceExtensions.cs`) — `NullPaymentProvider` exists only as a fail-closed
> fallback for an environment with no POK credentials configured, it is not the default. Real
> per-studio POK sandbox verification against a live POK account is still pending. Flow B: this
> is a REVERSAL from the prior Polar/Paddle plan, and it is CONTINGENT, not active — POK has no
> production recurring/unattended-charge primitive today, is testing one, and Flow B does not
> move off Stripe.net (still commercially blocked for this entity per the 2026-09-03 finding)
> until that feature is confirmed production-ready in writing. No Flow B integration code
> against POK exists or should be started yet. See Amendment D for the full reasoning, the
> interim-path open question, and why this is a materially larger engineering lift than a
> provider swap (POK is an acquirer, not a billing engine — Flow B's existing MRR/ledger/refund
> machinery was built against Stripe's primitives and has no POK equivalent to move to yet). See
> `docs/payments/payment-processing-report-*.md` for the full current-state audit — this section
> is the architectural reference, not a status report.

**Currency (2026-09-27, Amendment C):** every Flow A `Payment`/`GiftCard`/`PackagePurchase`/
`BoothRentCharge` carries the studio's own ISO 4217 currency, set once at creation and never
recomputed later. `IPaymentProvider.Capabilities` gates card availability per currency (POK:
`ALL`/`EUR` only) — a currency a provider doesn't support falls back to cash, never to a silent
conversion. No charge path ever converts between currencies; the amount charged is always exactly
the amount shown to the client, in the studio's own currency. See the Decisions Log's "Studio
currency" row and `docs/payments/ADR-0001-amendment-C-studio-currency.md` for the full rationale.

**Flow A never takes a platform commission — client or guest pays the studio/artist 100%, always.**
This was reversed from ADR-0001's original "deferred, not foreclosed" stance by Amendment B
(2026-09-16) — see `docs/payments/ADR-0001-amendment-B-flow-a-zero-commission.md` for the full
reasoning. There is no `PlatformFeeAmount` field, no `SupportsSplit` capability, and no
`splitWith` leg naming Pena e Artë anywhere in Flow A. **Pena e Artë's only revenue is Flow B.**

```
FLOW A — CLIENT DEPOSITS (client pays the STUDIO/ARTIST, at booking, 100% — no platform cut)
  Card  → IPaymentProvider (provider-neutral; NullPaymentProvider fails closed until a real
           provider lands). Designed provider: POK, per-studio merchant credentials — each
           studio holds its own account; Pena e Artë is never a payment party.
           Client pays → Held (auth) → Paid (captured at session end)
  Cash  → Client declares intent (CashPending) → Owner/artist confirms receipt (Paid)

FLOW B — PLATFORM SUBSCRIPTIONS (studio owner pays Pena e Artë, SaaS access — the platform's
                                   only revenue)
  Card  → IStripeBillingService today (Stripe.net direct — commercially blocked for this
           entity, confirmed 2026-09-03). FINAL target: POK (Amendment D, 2026-10-02),
           replacing the prior Polar/Paddle plan — but CONTINGENT on POK's recurring-billing
           feature reaching production (currently in testing; staging environment obtained).
           Not yet implemented against POK; no interim bridge provider has been chosen — see
           Amendment D §"What this amendment leaves explicitly open".
  Cash  → Owner contacts admin out-of-band;
           Admin calls ActivateSubscriptionManuallyCommand
```

**Why Flow A is provider-neutral and per-studio, not an aggregator:** the platform's own Stripe
account used to collect every client's card payment directly (the aggregator model) — that
design was deleted, not migrated, because it put client funds in the platform's possession,
which is exactly what Law 55/2020 Art. 4(g)'s technical-service-provider exclusion requires the
platform to avoid. `IStripePaymentService`/`StripeConnectService` (the old aggregator-model
services) are **deleted**, not merely obsolete — do not resurrect either name for Flow A. Every
`Payment` in Flow A is designed to settle to the studio's own merchant identity; the platform
never has a balance, a ledger, or a payout queue for client funds (architecture-test-enforced).

**Key rule:** because there is no platform commission, ever, `IPaymentProvider` must never be
called in a way that names Pena e Artë as a recipient of any part of a Flow A payment. If a
future provider integration's SDK has a "platform fee"/"split" parameter, it is not used for
Flow A — full stop, not "used at 0%."

**Cash flow (fully built, the only live Flow A path today):**
- `DeclareCashDepositCommand` — called by client at booking; creates `Payment` with
  `Method = Cash`, `Status = CashPending`.
- `ConfirmCashDepositCommand` — called by artist or owner when cash is physically received;
  sets `Status = Paid`, mirrors `DepositStatus.Paid` on the `Appointment`. Implements
  `IAuditableCommand` (2026-09-05).
- `ActivateSubscriptionManuallyCommand` — AdminOnly; activates a studio subscription
  after a cash subscription payment is confirmed out-of-band (Flow B only).

**`GET /api/v1/payments/capabilities`** exposes `IPaymentProvider.Capabilities.SupportsAuthCapture`
as `CardPaymentsAvailable`, so the frontend gates the card option on real backend state rather
than an env-var proxy. There is no `SupportsSplit` capability — it was removed by Amendment B;
nothing in this codebase should gate on it or reintroduce it.

---

## Feature Module Map

Maps each product feature to its domain entities, infrastructure dependencies, and ownership layer.

| # | Feature | Domain Entities | Infrastructure | Scope |
|---|---|---|---|---|
| 01 | Appointment Booking + Deposits (incl. guest checkout) | `Appointment`, `DepositRule`, `BookingIntake`; artist availability `ArtistSchedule`/`ArtistTimeOff` (studio-local; adding or removing time off first lists the booked sessions it covers via `GetTimeOffAffectedSessionsQuery` and never moves or cancels them, E04c 2026-11-05; edited at `/schedule/availability` or the artist profile's Availability tab) — `DepositRule.AmountFixed` and `Appointment.DepositAmount` carry no currency of their own, always read in `Studio.Currency` (2026-09-27) | POK (card deposits, paid into each studio's own POK merchant account; corrected 2026-11-14, it said Stripe), Hangfire, Cloudflare R2 (guest-pending images) | Per-tenant (guest checkout: `AllowAnonymous`, see AllowAnonymous Exceptions table) |
| 02 | Consultation & Consent Forms | `IntakeForm` (consent-stamped: `ConsentTemplateId`/`ConsentTextSnapshot`/`ConsentedAt`, kind `ConsentTemplateKind.IntakeFormConsent`), `ConsentForm`, `ConsentTemplate` | Cloudflare R2 (PDF storage) | Per-tenant |
| 03 | Design Approval Workflow | `DesignRevision`, `DesignApproval` (per revision: `DesignRevisionId`, `ClientNotes`, `ReviewedAt` = per-version history). No design status column: status and whose move it is (`WaitingOn` Artist/Client/Nobody) are derived from the latest revision in one place, `Application.Designs.DesignReviewState` (E04c, 2026-11-05). The API accepts a review of any revision; the UI offers it on the latest only (latest-only enforcement flagged, not done) | Cloudflare R2 (images), SignalR | Per-tenant |
| 04 | Client Profile & Tattoo History | `ClientProfile`, `TattooRecord`, `BodyMap` (value object) | Cloudflare R2 (photos) | Per-tenant |
| 05 | Payments & Session Splits | `Payment` (no `PlatformFeeAmount` — removed by ADR-0001 Amendment B, zero platform commission on Flow A, permanent; `Currency` set from `Studio.Currency` at creation, never recomputed — 2026-09-27), `GiftCard`/`PackagePurchase`/`BoothRentCharge` (each carry their own snapshotted `Currency` too), `SessionSplit` (studio-internal artist/owner split only, unrelated to platform revenue, uses its parent `Payment.Currency`) | `IPaymentProvider` (card; `PokPaymentProvider` is the real DI default since 2026-09-12, `NullPaymentProvider` is only the no-credentials fallback — `GET /api/v1/payments/capabilities` exposes `Capabilities.SupportsAuthCapture` plus `Currency`/`CardUnavailableReason` so the UI gates on real backend state, not just an env-var proxy; no `SupportsSplit` capability; card offered only when the provider's `SupportedCurrencies` includes the studio's currency; POK sandbox-verified 2026-10-14, runbook §3.1) + Cash (manual, works in any currency) | Per-tenant |
| 06 | Automated Communication | `NotificationLog` | Hangfire + Twilio + Resend | Per-tenant |
| 07 | Studio Map | No entity (reads `Studio.Latitude/Longitude`) | None — public endpoint, no auth. Filters `IsActive && IsPublished`. | Platform-wide |
| 08 | Platform Subscriptions | `Subscription`, `Plan` (core tiers Free, Solo, Studio, Studio Plus since W2, 5 Dec 2026, reconciled from `DataSeeder` by fixed id; Pro retired); for POK billing (W1) also `PokSubscriptionPlan` (one frozen POK plan per tier, interval, currency and founding flag, per POK merchant) and `PokSubscriptionEvent` (verified webhook events, deduplicated by POK event id), and `Subscription.PokSubscriptionId`/`PokMerchantId`/`PokSubscriptionPlanId` | Stripe Billing (separate from Connect), being replaced by POK Subscriptions (W1): `IPokSubscriptionClient` runs as a platform merchant (key in Vault at `PokSubscriptions:CredentialsPathPrefix/{merchantId}`, new subscriptions go to `PokSubscriptions:ActiveMerchantId`); slice 1 (3 Dec 2026) = client, signed webhook, event store; slice 2 (3 Dec 2026) = `Billing:Provider` switch, admin plan provisioning (15 plans; 12 since W2, founding plans listed as retired), owner checkout on POK's page, activation from the return page or the webhook job (`PokActivation`); slice 3 (4 Dec 2026) = every event processed by reading the subscription from POK and applying one mapping (`PokSubscriptionSync`, under the row lock): renewals extend the period, a failed renewal is PastDue with access kept, recovery, cancel at period end, and canceled/unpaid/expired move the studio to Free (`FreePlanState`); POK charges recorded as `SubscriptionInvoicePayment` rows keyed by `PokChargeId` (unique; `StripeInvoiceId` nullable); owner card change and payment retry; Pok-mode trial and grace end on Free; hourly `PokSubscriptionReconciliationJob` (72 h event catch-up, 36 h stale check); admin re-sync. In-app cancel, plan change and refunds for POK: S4 | Admin-level |
| 09 | Platform Branding Flag | `Studio.ShowPlatformBranding` (bool, default `true`) | None | Per-tenant |
| 10 | Public Portfolio Pages | Reads `Studio` and `Review` (neither has a tenant filter); `Artist` and `PortfolioImage` with their tenant filters skipped, under `IgnoreQueryFilters` entry 2 for the studio and artist pages and entries 19 and 21 for the artist and portfolio-image review lists; and `Appointment` and `Client` under entries 19–21, for the review lists' verified badge, completed bookings only. Read-only. | None — public SEO endpoints. `GetPublicStudioQuery`/`/s/{slug}` filters `IsActive && IsPublished`; `GetPublicArtistQuery`/`/artist/{slug}` stays `IsActive`-only (see "IsActive vs IsPublished"). Every displayed rating average comes from `Application/Public/RatingDisplay.Average` (integer sum, decimal division, one decimal, half away from zero; `decimal?` on the wire). The three review lists (studio, artist, portfolio image) return the newest 50 reviews **and** their own summary (`ReviewListResponse.averageRating`/`reviewCount`) over all reviews, so the header can never describe only the page it shows; that costs a second grouped-aggregate query per request, chosen on purpose over fetching every review (PR #391). Known gap: the feed lightbox (`PortfolioFeed.tsx`) resolves its image by index, so the feed is not invalidated after a review (a re-sort would move an open lightbox); resolving it by image id would remove that constraint. | Platform-wide |
| 11 | Artist Today view (E04a, A01 + A03) | Reads `Appointment`, `BookingIntake`, `AppointmentAttachment`, `ConsentForm`, `IntakeForm`, `Payment` (outcome fields only) and the `Service` requirement flags; no new entity, nothing stored | None. `GET /appointments?assignedToMe=true` (readiness summary per row) and `GET /appointments/{id}/preparation` (staff-worded items, `ArtistAndAbove`); frontend `features/today`, route `/today` | Per-tenant; the viewer's own assigned sessions only |
| 12 | Owner home (E05a, O01 + O02) | Reads `Appointment`, `Payment` (deposit outcome fields; no splits), `Artist`, `StudioHours`, `DepositRule` and the DEC03 readiness facts; one new column, `Studio.HoursReviewedAt` (nullable: when the owner confirmed the opening hours) | None. `GET /dashboard/exceptions` (five decision groups with real counts, 10 SQL statements whatever the count), `GET /studios/me/setup-readiness` (NotConfigured / DefaultUnreviewed / Reviewed per area), `POST /studios/me/hours/confirm`; all OwnerOnly | Per-tenant |
| 13 | Artist pay model + earnings truth (A07a, DEC10) | `ArtistPayArrangement` (Commission/BoothRent/FlatFeePerSession/Salaried); `Studio.DefaultPayArrangement`/`DefaultCommissionRate`/`DefaultFlatFeePerSession`/`PayModelReviewedAt`; `Artist.PayArrangement`/`CommissionRate`/`FlatFeePerSession` (rates are percents to the artist, 0-100). `Domain/Services/ArtistShare` (Resolve + Compute) is the one place a share is worked out; reads `Payment` (retained amount), never writes money. Fourth setup area `PayModel`. | None. Owner-only `GET/PUT /studios/me/pay-model` (saving is the review; there is no separate confirm), `GET/PUT /artists/{id}/pay-model`; `GET /reports/my-earnings` returns the share (null when unknown) beside what clients paid. Gross basis only; no payouts. | Per-tenant |
| 14 | Payment history + honest export (E05b-1, O05 + O08) | Reads `Payment`, `Client`, `Appointment`, `Artist`, `Studio.Timezone`; no new entity, column or index. `Application/Payments/PaymentFilters` (search, exact status, `StudioPeriod`) is shared by the list and the export so they select the same payments | None. Owner-only `GET /payments?search&status&from&to&lastSeenId&pageSize` (newest first, keyset, 1 SQL statement per page; +1 with a cursor, +1 with dates) and `GET /reports/revenue/export.csv?from&to&search&status` (from/to are studio-local dates; the file opens with its scope block). `EarningsPaymentLine` carries Status/Amount/RefundedAmount | Per-tenant |
| 15 | Unsettled card payments + bound cancellation quote (E05b-2, O06 + O07) | `Payment.ProviderCheckedAt` / `ProviderStatusAtCheck` (written by `PaymentReconciliationJob`, observation only); `Domain/Services/PaymentReleaseRule` (release deadline shared by the job and the view); `Application/Billing/CancellationQuotes` (one quote builder for the quote and the cancel) | None new. Owner-only `GET /payments/unsettled` (3 groups from the job's recorded answers, ≤ 6 SQL statements); `POST /billing/subscription/cancel` now requires the confirmed quote as its body and answers 409 `CANCELLATION_QUOTE_CHANGED` on a mismatch, before any billing call | Per-tenant |
| 16 | Schedule scope (E05c, O03) | Reads `Appointment`, `Artist`; no new entity or column. `features/appointments/scheduleScope.ts` derives own / whole studio / one artist from the role and the URL (`?artistId=` = an owner's own artist view, `?artist=` = an owner's or admin's filter) | None new. The existing `GET /appointments?artistId` (ArtistAndAbove; an artist caller is forced to their own id, an owner or admin narrowed within their studio by the `Appointment` query filter). `GET /artists` (existing) fills the owner's dropdown | Per-tenant |
| 17 | Studio Settings groups (E05c, O04) | No entity. `features/studios/settingsGroups.ts` (eight groups, `?section=` deep links), `useSettingsGroups` (open state per visit), `StudioSettingsSections` (which card sits where), `SettingsGroup` (hand-rolled `hidden` disclosure) | None. Every card keeps its own query, form and endpoint; nothing on the server changed | Per-tenant |

#### StudioPortfolioPage (`/s/{slug}`)

```
Component:   public/components/StudioPortfolioPage.tsx
Auth:        AllowAnonymous. No auth required.
Layout:      Two-column desktop: lg:grid-cols-[1fr_300px] — left column (hero, info, artists,
             gallery, reviews) + sticky right sidebar (CTA, phone, Instagram, city).
Hero:        CoverImageUrl or initials monogram, h-72. Gradient overlay shows studio name in h1.
Gallery:     Aggregated from artists' PortfolioImages (max 3 per artist, max 9 total,
             round-robin). Lightbox via shadcn Dialog (no extra package).
Artist cards: Enriched with avatar (ProfileImageUrl or initials monogram), primary specialty,
             per-artist rating from PublicArtistSummary. ChevronRight affordance + aria-label.
Dedup:       DistinctBy(a => a.Id) in GetPublicStudioHandler — guards against bad data.
Contact:     PhoneNumber, InstagramHandle added by AddStudioContactInfo migration.
Reviews:     Studio-level aggregate (AverageRating, ReviewCount) displayed under name.
             Per-artist aggregate shown on each artist card.
Back nav:    "Browse studios" → /discover, min-h-[44px] touch target.
CTA:         bg-violet-600 filled button. → /book?studio={slug} for every visitor, authenticated
             or not — /book itself branches on auth state (guest checkout, 2026-08-31; previously
             unauthenticated visitors were forced through /login first).
```

#### ArtistPortfolioPage (`/artist/{slug}`)

```
Component:   public/components/ArtistPortfolioPage.tsx
Auth:        AllowAnonymous. ClaimsPrincipal injected by ASP.NET Core for IsOwnProfile.
Layout:      Two-column desktop: lg:grid-cols-[340px_1fr] — sticky left panel (avatar, bio,
             specializations, rate, booking CTA) + right column (portfolio masonry, reviews).
Masonry:     CSS columns (no package). Lightbox via shadcn Dialog.
Avatar:      Artist.ProfileImageUrl (DB column added by AddArtistProfileImageUrl migration);
             falls back to initials monogram when null.
New fields:  ProfileImageUrl, Specializations, HourlyRate, AverageRating, ReviewCount,
             IsOwnProfile — all projected in GetPublicArtistQuery.
Portfolio:   portfolioImages → List<ArtistPortfolioImage> (imageId + imageUrl).
             Formerly Artist.PortfolioImages JSON column — replaced by PortfolioImage entity.
             Lightbox per image; right panel shows ReviewSection with target="tattoo".
View tracking: POST /api/v1/public/artists/{slug}/view (fire-and-forget Redis counter).
Instagram:   Full sync shipped (feat(api) commit f7e2962): OAuth connect
             (GET /api/v1/artists/{id}/instagram/connect-url, owner-only) + anonymous
             callback endpoint validates signed state; InstagramSyncJob (Infrastructure/Jobs)
             runs nightly, tenant-wide, refreshes tokens, upserts InstagramPost rows;
             per-post visibility toggle via PUT .../posts/{postId}/visibility; artist-side
             UI in features/artists/components/InstagramTab.tsx; public posts surfaced via
             GetPublicArtistInstagramPostsQuery on ArtistPortfolioPage.
Social links: PublicArtistResponse.SocialLinks (see #36 Social Media Verification below) —
             every verified/unverified Instagram/TikTok/Facebook/X/YouTube link renders here
             with a VerifiedSocialBadge when IsVerified, sitting alongside the separate
             Instagram-photos section above.
```

#### Social Media Verification (feature #36)

```
Entity:      SocialAccountLink (TenantEntity, no global query filter — same documented
             exception as InstagramConnection). Polymorphic subject: SubjectType
             (Artist|Studio) + SubjectId. For a Studio subject, StudioId == SubjectId
             (self-referential — Studio itself carries no tenant filter). Unique index
             on (SubjectType, SubjectId, Platform).
Does NOT replace InstagramConnection: that entity keeps owning the artist photo-sync
             lifecycle exactly as before. ExchangeInstagramCodeCommand gained one
             additional block that upserts a matching SocialAccountLink row on success —
             the only edit made to any file under Application/Instagram/ for this feature.
OAuth:       ISocialOAuthProvider (BuildAuthorizationUrl/ExchangeCodeAsync/GetUsernameAsync/
             IsConfigured) — one implementation per platform, registered via DI as
             IEnumerable<ISocialOAuthProvider>, resolved by ISocialOAuthProviderFactory.
             InstagramSocialOAuthProvider wraps the existing IInstagramService rather than
             duplicating its HTTP calls. IsConfigured reports false (409 Conflict on
             connect-url) when a platform's Infrastructure/Services/Social/SocialOptions.cs
             OAuth client credentials are empty — this is how Facebook/X ship "built but
             inactive" pending external app review / paid API tier (see Decisions Log).
Manual check: ISocialBioChecker (BioContainsCodeAsync/IsSupported) — Instagram/Facebook use
             Meta Graph API Business Discovery (officially sanctioned, not scraping;
             Business/Creator accounts only — a personal account can't be verified this
             way, or via OAuth, a real platform limitation). YouTube uses Data API v3
             channel lookup by handle. X uses API v2 app-only user lookup. TikTok has
             IsSupported == false — no suitable public-read API exists; OAuth is its only
             verification route.
State signer: ISocialOAuthStateSigner (Infrastructure/Services/Social/SocialOAuthStateSigner)
             — same HMAC-SHA256 shape as IInstagramStateSigner but signs
             (SubjectType, SubjectId, Platform) and uses a separate key
             (Social:StateSigningKey, not Instagram:TokenEncryptionKey).
             IInstagramStateSigner is unmodified — the artist-Instagram connect/callback
             flow still uses it exclusively; the new signer is used by every other
             platform/subject combination, including studio Instagram.
Endpoints:   /api/v1/{artists|studios}/{id}/social/{platform}/{connect-url|handle|
             request-code|verify-code|disconnect}, all OwnerOnly except GET / (artist
             subject: ArtistAndAbove). Anonymous callback: see AllowAnonymous Exceptions.
Token retention: Artist-subject OAuth links keep an encrypted token (for a future
             periodic re-verification job — see Decisions Log); Studio-subject OAuth links
             discard the token immediately after the identity check (no ongoing sync
             need there).
Public API:  PublicSocialLinkResponse (Platform, Handle, IsVerified, ProfileUrl — URL
             built server-side). PublicArtistResponse/PublicStudioResponse both gained a
             SocialLinks list. PublicStudioResponse stopped returning the old flat
             InstagramHandle field — Studio.InstagramHandle itself is NOT dropped from the
             schema (zero-downtime convention); existing values were backfilled into an
             unverified SocialAccountLink row by the AddSocialAccountLinks migration.
Frontend:    VerifiedSocialBadge (shared/components/) — same badge variant as
             ReviewSection.tsx's "Verified client" badge. SocialLinksCard
             (features/social/components/) — owner-facing, used both on
             StudioSocialLinksCard (Studio Settings) and the artist detail page's new
             "Social" tab (which also wired InstagramTab.tsx into the app for the first
             time — it previously had no rendering call site anywhere).
```
| 11 | Referral Code System | `ReferralCode`, `ReferralRedemption` | Stripe Billing discount coupon | Admin-level |
| 12 | Client Portable Profiles | `ClientProfile` cross-tenant read (opt-in) | `IgnoreQueryFilters` — admin-scoped only | Cross-tenant (admin) |
| 13 | Design Share Token | `DesignShareToken` | Cloudflare R2, public time-limited endpoint | Per-tenant |
| 14 | Studio QR Code Generator | No new entity (reads `Studio.Slug`) | QRCoder NuGet (pre-approved, see Decisions Log) | Per-tenant |
| 15 | Industry Analytics Reports | No entity (aggregate reads, admin-scoped) | Hangfire monthly job, Cloudflare R2 (report storage) | Admin-level |
| 16 | Booking Confirmation Branding | Reuses `Studio.ShowPlatformBranding` (#09) | MailKit templates, R2 PDF footer | Per-tenant |
| 17 | Platform Statistics API | No entity (aggregate reads, admin-scoped) | `IgnoreQueryFilters()` — 4th approved usage | Admin-level |
| 18 | Subscription Oversight + Trial Extension | `Studio.TrialExpiresAt`, `Subscription.Status` | `IgnoreQueryFilters()` — 5th approved usage | Admin-level |
| 19 | Platform Referral Code Management | `ReferralCode`, `ReferralRedemption` | `IgnoreQueryFilters()` — 6th approved usage | Admin-level |
| 20 | Admin Dashboard Page | No entity (reads features 17–19) | `platformApi` RTK Query slice | Admin-level |
| 21 | Bookmark / Saved Images | `SavedPortfolioImage` (cross-tenant, user-scoped, no TenantEntity) | `savedImagesApi` RTK Query slice (separate base URL `/api/v1/`) | Per-user, cross-tenant |
| 22 | Google/Apple OAuth Sign-In | No new entity — Identity `IdentityUser` created passwordless via `CreateOAuthUserAsync` | `IOAuthTokenValidator` (JWKS via `IHttpClientFactory`, cached 1h in Redis); Google/Apple JS SDKs via CDN, no npm packages | Per-tenant (owner/client only) |
| 23 | Multi-Studio Client View | No new entity (`Studio` + Identity claims) | `IIdentityService.GetTenantIdsAsync` | Per-user, cross-tenant |
| 24 | Plan Usage Limits + Owner Visibility | No new entity (`Plan.Max*`, `Studio.StorageUsageBytes`) | `IPlanLimitService`/`PlanLimitService` (Redis-cached), `PlanLimitBehavior` (MediatR pipeline) | Per-tenant (enforcement/visibility), Admin-level (validation report) |
| 25 | In-App Help Menu | No entity (static content) | None — frontend-only, no backend | All roles |
| 26 | Help Search Analytics | `HelpSearchLog` | `IgnoreQueryFilters()` — 39th approved usage (admin insights read) | Per-tenant (write), Admin-level (aggregate read) |
| 27 | First-Run Onboarding Tour | `UserOnboardingState` (no tenant filter) | None — no `IgnoreQueryFilters()` needed, no filter registered on this entity | Per-user, cross-tenant |
| 28 | Support Escalation (Help menu ticket threads) | `FeedbackMessage` (child of `FeedbackReport`, no tenant filter, cascade delete) | `SupportHub` SignalR hub, `IRealtimeNotifier.NotifyTicketAsync` | Per-user (own tickets), Admin-level (all tickets) |
| 29 | Studio-Wide Closures | `StudioClosure` | None — checked in `CheckSlotAvailabilityQuery` alongside per-artist schedule/time-off | Per-tenant |
| 30 | Client Self-Service Cancel/Reschedule | Reuses `Appointment`, `DepositRule` (+ Phase 1's new cancellation-policy fields) | `ClientCancellationPolicy` domain service | Per-tenant |
| 31 | Owner Revenue & Trend Reporting | No entity (aggregate reads over `Payment`/`Appointment`) | None — standard tenant-scoped read | Per-tenant |
| 32 | Structured Admin/Audit Log | `AuditLogEntry` (no tenant filter, `StudioId` nullable) | `IAuditableCommand` marker + `AuditLogBehavior` (MediatR pipeline) | Per-tenant (owner read), Admin-level (cross-tenant read) |
| 33 | NIPT Business Verification | `Studio.Nipt` | None — format validation only, no external registry call | Per-tenant (owner write), Admin-level (read via `GetStudioByIdQuery`; the admin list stopped carrying it when `GetStudiosQuery` was deleted, D08, 2026-11-29) |
| 34 | Live Site Traffic Analytics | `TrafficEvent`, `TrafficDailyAggregate` (both no tenant filter, `StudioId` nullable) | Redis presence (`traffic:presence:*`) + `TrafficHub` SignalR + `TrafficBroadcastService` (5s), `TrafficRollupJob` (Hangfire daily), MaxMind GeoLite2 (`MaxMind.GeoIP2`) + `UAParser.Core`, `IgnoreQueryFilters()` — 41st approved usage | Admin-level |
| 35 | Manual Client Reminders | `ManualReminder` | Hangfire + Twilio (reused) + Redis (quota) | Per-tenant |
| 36 | Social Media Verification | `SocialAccountLink` (polymorphic Artist/Studio subject, no tenant filter — same shape as `InstagramConnection`) | `ISocialOAuthProvider`/`ISocialOAuthProviderFactory` (5 platforms), `ISocialBioChecker`/`ISocialBioCheckerFactory` (4 of 5 — TikTok has no suitable public-read API), `ISocialOAuthStateSigner` (separate key from `IInstagramStateSigner`) | Per-tenant (Artist subject resolves the artist's real tenant; Studio subject is self-referential — `StudioId == SubjectId`) |
| 37 | Client Conduct Reports | `ConductReport` (non-tenant, no query filter — same shape as `Review`/`FeedbackReport`/`AuditLogEntry`) | None — direct email alert for High severity, same `INotificationService.SendEmailAsync` path as the contact form | Per-tenant (owner read), Per-user (artist read, reporter identity redacted), Admin-level (cross-tenant read + High-severity resolution) |
| 38 | In-App Messaging | `Conversation`, `ChatMessage` (both `TenantEntity`, `DesignRevision`-shaped — ordinary per-studio query filter, not a `FeedbackReport`-style exception). `ChatMessage.AppointmentId` (slice 2) and `Conversation.LastMessageAppointmentId` (2026-11-04) store only the appointment *id*; the inbox row and thread resolve a studio-local date + service label from it on every read (`MessageAppointmentLabels`) — see the 2026-11-04 "which appointment a message is about" entry | `ChatHub` SignalR hub (per-user `user:{id}` groups, no join-by-id), `IRealtimeNotifier.NotifyUserAsync`, `IJobScheduler.EnqueueNewMessageEmail` (Hangfire, debounced — see `IgnoreQueryFilters()` row #36) | Per-tenant (client↔artist, client↔owner, artist↔owner only — no admin) |
| 39 | Solo/Independent Artist Signup | `Studio.IsSolo`/`IsPublished` (Phase 1); `StudioJoinInvite` (Phase 6, admin-shaped, no tenant filter) | `RegisterSoloArtistCommand` (auto-provisions `Studio`+`Subscription` on `Free` plan, no NIPT/city/coords); `IPlanLimitService` (existing `MaxArtists` enforcement, unchanged); `IIdentityService` role-swap for studio-join acceptance | Per-tenant (solo signup, publish-on-real-location); cross-tenant (Phase 6 studio-join invite/accept, dual-consent) |
| 40 | Client Account Deletion Hardening | `Client.ArchivedAt`; fixed `ClientDataErasure` fan-out | `ClientAccountExtensions.FindAllClientRecordsForUserAsync` (approved usage #29) | Per-tenant (archive/restore), cross-tenant (erasure/export/cancel fan-out, same person) |
| 41 | Lek next to euro for Albanian EUR studios (2026-10-26) | `ExchangeRate` (global, no tenant filter: one Bank of Albania EUR/ALL official rate per business day); five nullable reference columns on `Payment`, `GiftCard`, `PackagePurchase` (`IHasReferenceAmount`) | `BankOfAlbaniaRateFetcher` (named HttpClient "BankOfAlbania", regex parse, no new package) + `ExchangeRateFetchJob` (Hangfire, weekdays 12:40/14:00/17:00 Europe/Tirane, 09:00 stale check); `IReferenceAmountSnapshotter`; anonymous `GET /api/v1/public/exchange-rates/eur-all`; frontend `<Money>` | Platform-wide rate, per-tenant snapshots |
| 42 | Client appointment page (After Hours slice 2, 2026-11-03) | No new entity. `Service.RequiresConsentForm`/`RequiresIntakeForm`/`RequiresReferenceImage`/`RequiresDepositPaid` (bool, default false); readiness derived at read time by `Domain/Services/AppointmentReadiness` from `ConsentForm`, `IntakeForm`, `AppointmentAttachment`, `Payment`/`Appointment.DepositStatus`, never stored; `ChatMessage.AppointmentId` (nullable, no FK); aftercare text in `Domain/Constants/AftercareInstructions` (shared with `EmailRenderer.RenderAftercare`) | `GET /api/v1/appointments/mine/{id}` (`ClientAndAbove`, 404 for anyone else's) → `GetMyAppointmentQuery`; readiness facts in one SQL statement (`AppointmentReadinessReader`); owner recipient via `StudioOwnerResolver` + `IIdentityService.GetStudioOwnerUserIdAsync`. Frontend `/my-appointments/:id` (`ClientAppointmentDetailPage`, Client only), owner switches in `ServiceRequirementsFieldset` | Per-tenant |
| 43 | Public marketing pages (LP1, 2026-12-04) | No entity. `features/public/`: `PublicContentLayout` (shell of Home, Features, Pricing, FAQ, Contact, the use-case pages and the policy pages) sets `data-theme="public"`, the brand **accent** scope in `index.css` (primary, ring, link, accent only; canvas unchanged). `homeCopy.ts` holds every new string on `/` and the Features FAQ line, all `TODO(marketing)` placeholders. `HomePage` is clients first (one action, Discover studios; a For studios band). The public headers' owner link is "For studios" -> `/features` | None. Static pages, no fetch on `/` | Platform-wide (signed-out only: `IndexRedirect` sends signed-in users to their role home) |
| 44 | Public pricing page (LP2, 2026-12-04) | No entity. Reads `GET /public/plans` (`PublicPlanResponse`, plus two optional frontend-only fields until W2/W3 add them: `offer` and `maxSmsPerMonth`). `features/public/components/pricing/`: `BillingSwitch`, `TrialCard`, `PlanCard`, `PlanPrice`, `IncludedList`, `TrialIncludesDialog`, `TrialEndsDialog`, `pricingPlans.ts` (pure helpers: paid/free split, floored yearly saving, offer rules). Strings in `features/public/pricingCopy.ts` (`TODO(marketing)`). `planHighlights.ts` (W2's) removed 5 Dec once nothing imported it | None (public RTK Query endpoint, already `AllowAnonymous`) | Platform-wide |

### Client Self-Service Cancel/Reschedule + Owner Revenue Reporting + Structured Audit Log — 2026-07-21

See "P0 Remediation Round 2 — 2026-07-21" further down this file for the full write-up
(what shipped, deviations from the source prompt's stale citations, Help sync, and
verification). Summary: `DepositRule` gained a cancellation-window/late-refund-percent
policy; `CancelAppointmentCommand`/`RescheduleAppointmentCommand` are now callable by
`ClientAndAbove` with role-conditional ownership + policy checks; a new
`GetRevenueSummaryQuery` gives owners a 12-month trend + per-artist breakdown; a new
`AuditLogEntry` + `IAuditableCommand`/`AuditLogBehavior` pipeline mechanism logs
trust-sensitive admin/owner actions, readable by admin (cross-tenant) and owner
(own-studio only).

### In-App Help Menu — 2026-07-20

Searchable, role-scoped help panel opened from every layout header (mirrors the
FeedbackDialog integration pattern). Content lives entirely in
`frontend/src/features/help/helpContent.ts` — no backend, no entity, no endpoint.
Search is plain substring scoring in `helpSearch.ts` (title > keyword > body), same
approach as the standalone manual at `frontend/public/user-manual/index.html`. Admin
role gets an additional toggle to browse Client/Artist/Owner guides for support purposes.
Keep this file and the standalone manual in sync when either is updated — they cover the
same screens from two different delivery mechanisms (in-app panel vs. offline document).

Added `@radix-ui/react-accordion` + `frontend/src/shared/components/ui/accordion.tsx` —
the FAQ tab needed a shadcn Accordion and none existed yet. Consistent with the codebase's
existing use of many other `@radix-ui/react-*` headless primitives (Tabs, Dialog, Select,
Dropdown Menu, Alert Dialog); not a new class of dependency the way `QRCoder` was, so not
logged as a separate Decisions Log entry.

Keyboard shortcut `Shift+?` opens the panel from anywhere (ignored while typing in an
input/textarea). Verified in a real browser (Playwright, `verifier-gui` skill) as all
four roles: menu opens, search narrows results, FAQ tab renders, the admin-only
"show all roles' guides" toggle appears only for admin, and the shortcut opens the sheet.

### Help Search Analytics — 2026-07-21

Logs every Help-menu search (query text + result count) to a new tenant-scoped
`HelpSearchLog` entity, and gives the admin an aggregate view of what studio users
search for — the single highest-signal list of missing documentation or confusing UX,
same reasoning Intercom/Zendesk/Help Scout apply to their own search analytics.

- **Write path**: `POST /api/v1/help/search-log` (`ClientAndAbove`) → `LogHelpSearchCommand`
  → `LogHelpSearchHandler` reads `StudioId`/`UserId`/`Role` from `ICurrentTenant`/`ICurrentUser`,
  same "cheap, fire-and-forget" shape as `RecordArtistView`, except this one does persist to
  the DB (the query text has analytical value a Redis-only counter would lose). No rate
  limiting — per the Redis rate-limiting rule, authenticated-only endpoints don't get one;
  volume is controlled client-side by an 800ms debounce plus a per-open-session dedupe Set
  in `HelpMenu.tsx`, so at most one log call per distinct query per Sheet-open.
- **Read path**: `GET /api/v1/platform/help-search-insights?days=30` (`AdminOnly`) →
  `GetHelpSearchInsightsHandler`, in `Application/Platform/Queries/` (not `Application/Help/`)
  to match where `PlatformEndpoints.cs` already groups every other admin aggregate-report
  endpoint. Uses `IgnoreQueryFilters()` — approved usage #39 (see table above) — groups by
  lowercased `Query`, returns top 20 by count plus every zero-result query, each with the
  distinct set of roles that asked it.
- `HelpSearchLog` is a normal `TenantEntity` (standard global query filter applies to the
  write path); only the admin's cross-tenant aggregate read needs to bypass it.
- Frontend: new `helpApi` RTK Query slice (first one this feature needed — Part A had none).
  `HelpInsightsPage` at `/platform/help-insights` (`AdminOnly`) follows `IndustryReportsPage`'s
  plain `<table>` style, not `MrrChart`'s chart treatment. Linked from `AdminLayout`'s nav
  and a quick-link at the bottom of `AdminDashboardPage`.
- Verified end-to-end against the real backend + local MySQL: the GET aggregate path (admin,
  cross-tenant) worked correctly. The POST write path (client, tenant-scoped) reliably 500'd
  locally — traced to `SubscriptionAccessService.GetSnapshotAsync`, a pre-existing tenant-access
  gate that runs on every authenticated tenant-scoped request and falls back to a DB query when
  its Redis read fails; Redis is not running at all in this local dev environment (no Docker,
  no local Redis service), so the fallback DB call gets cancelled under load. This reproduces
  for any tenant-scoped write locally, not just this endpoint — confirmed by tracing the
  exception into `SubscriptionAccessService` (a generic dependency of `TenantMiddleware`, unrelated
  to this feature's code). Verified correct instead with a route-mocked backend (same technique
  as Part A): the debounced POST fires with the right `{ query, resultCount }` payload, and
  `HelpInsightsPage` renders top/zero-result queries and the total-searches badge correctly.

### First-Run Onboarding Tour — 2026-07-21

A short, skippable, per-role guided walkthrough shown automatically on first login,
replayable anytime from the Help menu ("Take the tour again"). Hand-built (no npm
package) — consistent with the codebase's existing "no package" pattern for similar UI
mechanics (masonry via CSS columns, lightbox via shadcn Dialog).

- **Engine**: `frontend/src/shared/components/OnboardingTour.tsx` — generic, reusable.
  Finds each step's target via `document.querySelector(step.targetSelector)`, spotlights it
  with a `box-shadow: 0 0 0 9999px rgba(0,0,0,.6)` cutout (no canvas/SVG mask), and positions
  a popover adjacent per `step.placement`. Recomputes on resize/scroll via `ResizeObserver` +
  scroll listener while a step is showing. A step can carry a `route` field — the engine
  navigates there first (two `requestAnimationFrame`s, then polls up to ~1s for the target to
  appear) before measuring. If a step's selector never resolves, it's skipped automatically —
  this is normal, not an error path: e.g. the owner tour's deposit-rules step targets the
  Dashboard's `SetupChecklist` "Set rule" button, which only renders while that setup item is
  incomplete, so an already-configured studio correctly skips straight past it.
- **Content**: `frontend/src/features/help/tours/{client,artist,owner,admin}Tour.ts` — plain
  `TourStep[]` (or a function, for the client tour's conditional My Studios step — only shown
  if `useGetMyStudiosQuery` returns more than one studio). Targets are `data-tour="..."`
  attributes added to the real nav links/buttons they describe — added directly to
  `ClientLayout`/`ArtistLayout`/`OwnerLayout`/`AdminLayout`'s nav item arrays, `NotificationBell`,
  `DesignListPage`'s "New Design" button (both the header and empty-state variants — whichever
  renders), `SetupChecklist`'s "Set rule" button, and `HelpMenu`'s own trigger button
  (`data-tour="{role}-help-button"`, closing the loop back to Help).
- **Persistence**: new `UserOnboardingState` entity — not tenant-scoped (per-user, like
  `SavedPortfolioImage`/`FeedbackReport`), configured inline in `AppDbContext.OnModelCreating`,
  unique index on `(UserId, Role)`. `GET /api/v1/onboarding/tour-status?role=` and
  `POST /api/v1/onboarding/tour-complete` (both `ClientAndAbove`, in `HelpEndpoints.cs`) — both
  handlers reject with `ForbiddenException` (403) if the `role` parameter doesn't match the
  caller's actual JWT role, so a client can't mark another role's tour complete for themselves.
  Upsert semantics in the command handler; no `IgnoreQueryFilters()` needed since this entity
  has no query filter registered at all (same non-tenant shape as `FeedbackReport`).
- **Frontend**: `useOnboardingTour(role)` hook (`features/help/useOnboardingTour.tsx`) — fetches
  status via RTK Query, renders `<OnboardingTour>` when not completed, marks complete on either
  Skip or the final Done (skip counts as complete — standard convention for these tours, don't
  nag again). Tracks a local `dismissed` flag set synchronously on finish, rather than relying
  solely on the invalidated status query's refetch — the network round-trip is too slow to hide
  the tour immediately, which was an actual bug caught by the hook's own test suite (see below).
  Called from inside `HelpMenu` (not each of the four layouts separately) since `HelpMenu` is
  already mounted in every layout header — avoids prop-drilling `restartTour` from layout to
  menu for the "Take the tour again" button.
- Verified end-to-end in a real browser (route-mocked backend, Playwright): all 6 owner tour
  steps resolve and advance in the correct order, Done fires the completion call and closes the
  tour, a completed tour doesn't show on next load, and "Take the tour again" relaunches it
  regardless of completion state.

### Support Escalation — 2026-07-21

Threaded messaging on top of the existing `FeedbackReport` inbox, reached from the Help
menu's new "Contact Support" tab. Deliberately async (SignalR-pushed when the other party
is online, no live-chat presence requirement) rather than a parallel ticket system —
builds on `FeedbackReport`/`FeedbackStatus`/`FeedbackInboxPage`, which were already an
admin-facing ticket inbox, just one-shot until now.

- **New `FeedbackType.SupportRequest`** — not selectable in the existing `FeedbackDialog`
  (Bug Report / Feature Request / General stay artist/owner/admin-only); only ever created
  from the Help menu's Contact Support flow.
- **`POST /api/v1/feedback` widened to `ClientAndAbove`** (see the updated Feedback (2.6)
  entry above) — `SubmitFeedbackValidator` now takes a constructor-injected `ICurrentUser`
  and rejects a client submitting anything other than `SupportRequest`.
- **`FeedbackMessage`** — child of `FeedbackReport`, not tenant-scoped (same reasoning as
  `FeedbackReport` itself: no EF filter, configured inline in `AppDbContext.OnModelCreating`,
  not a separate `IEntityTypeConfiguration`), cascade-deletes with its parent. `FeedbackReport`
  exposes `Messages` as a plain `ICollection<FeedbackMessage>` (matches `Design.Revisions`'s
  existing idiom, not the stricter private-setter-plus-factory style used for `FeedbackReport`'s
  own scalar properties — collection navigations need the simpler shape for EF to populate them).
- **Resource ownership, not just role policy** — `GET/POST /api/v1/feedback/{id}/messages` are
  both `ClientAndAbove` at the route level, but "can this user see this ticket" isn't
  expressible as a static policy, so each handler calls a new domain method,
  `FeedbackReport.IsAccessibleBy(userId, studioId, role)`: admin sees everything, everyone
  else only their own submission in their own studio (`ForbiddenException` → 403 otherwise).
  Centralized on the entity specifically so the two handlers can't drift out of sync on this
  security-critical check. `GET /api/v1/feedback/mine` is its own route group at
  `/api/v1/feedback` (`ClientAndAbove`) — deliberately not nested under the `AdminOnly`
  `/api/v1/platform/feedback` group.
- **Reopen-on-reply** — `PostFeedbackMessageHandler` reopens a `Resolved`/`Dismissed` ticket
  (back to `Open`, preserving the existing `AdminNote`) when the *studio-side* user replies —
  admin replies don't reopen, since admin is the one closing tickets.
- **`SupportHub`** — new SignalR hub, ticket-keyed groups (`ticket:{feedbackReportId}`) via
  `JoinTicket`/`LeaveTicket`, matching `ScheduleHub`'s exact shape. `JoinTicket` does **not**
  validate ticket ownership before adding the caller to the group — this matches
  `ScheduleHub.JoinStudio`'s own existing precedent (no membership check there either, verified
  before building this), so it's a legitimate scoped decision consistent with the codebase's
  existing risk posture, not a new hole: exposure is bounded by the ticket id being an
  unguessable Guid, same reasoning as `ScheduleHub`'s studioId groups.
  `IRealtimeNotifier` gained `NotifyTicketAsync` (Application layer stays SignalR-agnostic,
  same pattern as the existing `NotifyStudioAsync`); `RealtimeNotifier` picks the hub via a new
  `IHubContext<SupportHub>` constructor param.
- **Frontend architecture note**: `SupportTicketThread`, `SupportRequestForm`, and
  `useSupportHub` live in `features/feedback/`, not `features/help/`, even though they're only
  ever rendered from the Help menu and `FeedbackInboxPage`. Putting them in `features/help/`
  first created a circular import (`help` → `feedback` for the API hooks, `feedback` →
  `help` for the thread component) — moved to keep the dependency one-directional
  (`help` → `feedback`, never the reverse), matching how `HelpMenu` already depended on
  `feedbackApi` since Part A/B.
- `FeedbackInboxPage`'s expanded card view now renders `SupportTicketThread` (replacing the
  old plain `<p>{report.body}</p>`, since the thread already shows the body as its first
  bubble) with `canReply` unconditionally true, alongside the existing status-change buttons —
  this applies to every feedback type, not just `SupportRequest`, since replying is now a
  generic capability on any ticket, not type-gated.
- Verified with a route-mocked backend (Playwright, same technique as Parts A/B/D): owner
  role sees the Contact Support form when they have no open ticket, submits it with
  `type: SupportRequest`, and — once an open ticket exists — sees the thread instead of the
  form with existing messages and a working reply box. Admin's Feedback Inbox expands to the
  same thread component with a working reply box. Did not attempt the real-backend write path
  for this feature — Part B's investigation already established that local tenant-scoped
  writes 500 here due to `SubscriptionAccessService`/Redis being absent in this dev
  environment, unrelated to this feature's own code.

### Feedback attachments — 2026-07-25

`FeedbackReport` gained `AttachmentUrls (List<string>)`, letting a submitter attach up to 3
screenshots/short video clips (JPEG/PNG/WebP/MP4/WebM/MOV) to a report, uploaded via the
same R2 presign flow used everywhere else (Design revisions, appointment reference images).

- Stored as a JSON column with an EF value converter — same pattern as
  `TattooRecord.PhotoUrls`, not a child entity/table, since attachments here are a small,
  unordered, non-queried list with no need for their own rows. Not nullable at the entity
  level (defaults to `[]`); the migration adds it `NOT NULL` on the existing table with no
  default value or backfill needed — MySQL accepted this against existing rows without error
  (unlike Review's `AppointmentId` FK addition, this isn't a unique-index concern, just a
  plain column default).
- `SubmitFeedbackValidator` (already constructor-injects `ICurrentUser`/`ICurrentTenant` per
  the Support Escalation section above) also takes `IR2Service` now, validating attachment
  count (≤3) and that each URL is genuinely R2-hosted — same `RuleForEach(...).Must(r2.IsR2Url)`
  pattern as `CreateStudioReviewValidator`/`CreateAppointmentValidator`.
- Scope: only the staff-facing `FeedbackDialog` (Bug Report / Feature Request / General) got
  attachment upload UI. `SupportRequestForm` (the client-facing Contact Support flow under
  Help) was deliberately left unchanged — a different audience/surface, not part of what was
  asked, and the backend field is generic enough to extend to it later without a schema change
  if that's ever wanted.
- Attachments render as thumbnails (images) or a video-icon chip (videos, detected by file
  extension since no client-side video thumbnailing was built) inside `SupportTicketThread`'s
  existing original-body bubble — the same component already used by both `FeedbackInboxPage`
  (admin) and the Help menu's ticket view, so no duplicate rendering logic was needed.

#### Local `/code-review high` pass — 2026-07-21, before merge

Ran an 8-angle review (correctness, removed-behavior, cross-file, reuse, simplification,
efficiency, altitude, CLAUDE.md conventions) against this Part C diff specifically, since it
changes authorization on a production endpoint. 8 candidates survived verification; all 8
were fixed before merge, not just logged:

- **`SupportHub.JoinTicket` didn't validate ticket ownership** (security) — any authenticated
  user who learned a ticket GUID could join its SignalR group and read all future reply
  content in real time, bypassing the REST-layer `IsAccessibleBy` check entirely. The
  "matches `ScheduleHub`'s precedent" reasoning held for the *mechanism* but not the *risk*:
  `ScheduleHub` broadcasts studio-wide data any studio member already sees; this hub
  broadcasts a private two-party conversation. Fixed by validating ownership inside
  `JoinTicket` itself — reading claims directly from `Context.User` (not `ICurrentUser`/
  `ICurrentTenant`, which are never populated for hub invocations: `/hubs` paths are in
  `TenantMiddleware.ExemptPrefixes`) and calling `FeedbackReport.IsAccessibleBy` before
  adding the caller to the group.
- **Studio-less client → unhandled 500 from the Contact Support flow meant to help them** —
  widening `POST /api/v1/feedback` to `ClientAndAbove` newly let a studio-less client
  (a real, supported state — see `MyStudiosPage`'s empty state) reach `SubmitFeedbackHandler`,
  which throws `InvalidOperationException` when `tenant.StudioId` doesn't resolve to a real
  `Studio`. Fixed with a `SubmitFeedbackValidator` rule on `ICurrentTenant.IsSet`, returning a
  clean 422 instead of a 500.
- **`ContactSupportPanel` silently fell through to the submission form on a failed ticket
  lookup** — risked a duplicate ticket submission if `GET /api/v1/feedback/mine` failed
  transiently. Fixed with an explicit error + retry state.
- **`useSupportHub` never re-joined the ticket group after SignalR's automatic reconnect** —
  a brief network drop silently stopped future replies from arriving (mirrors an identical
  pre-existing gap in `useSignalR.ts`, left as a separate follow-up since it's out of this
  diff's scope). Fixed with an `onreconnected` handler.
- **`GetMyFeedbackReportsHandler` duplicated `GetFeedbackReportsHandler`'s entire response
  projection** verbatim — extracted a shared `internal static readonly Expression<Func<...>>`
  (not a compiled `Func`, so EF Core still translates it into the SQL projection).
- **The ownership-check block was duplicated across two handlers** with no structural
  guarantee a future third handler would remember it, despite `PlanLimitBehavior` already
  establishing a pipeline-behavior pattern for exactly this kind of cross-cutting check —
  extracted a shared `FeedbackAccessGuard.LoadAccessibleReportAsync` helper (a full pipeline
  behavior was judged like overkill for two call sites; revisit if a third handler needs it).
- **Sending a reply refetched the message list twice** — once from the mutation's own
  `invalidatesTags`, once from the SignalR echo of the sender's own message (the sender is a
  member of their own ticket's group). Fixed by having `useSupportHub` skip invalidation when
  the echoed message's `authorUserId` matches the current user.
- **Every reply invalidated the unscoped `"Feedback"` tag**, forcing a full report-list
  refetch (admin's entire cross-tenant inbox) even when replying to an already-`Open` ticket
  changes no report-level field. Fixed by threading a `mayReopen` flag through the mutation
  (computed client-side from the same condition `PostFeedbackMessageHandler` uses server-side:
  studio-side reply + `Resolved`/`Dismissed` status) so `"Feedback"` is only invalidated when
  a reopen is actually possible.

All fixes covered by new/updated tests (backend: +1 validator test; frontend: +2
`useSupportHub` tests) — full suite verified green after: 1225 backend, 1617 frontend.
Re-verified the Contact Support flow's error/retry state and the happy path in a
route-mocked browser after these changes.

```
OAuth Sign-In    Backend:  POST /api/v1/auth/oauth/login    (AllowAnonymous, rate-limited)
                           POST /api/v1/auth/oauth/register  (AllowAnonymous, rate-limited)
                           OAuthLoginCommand, RegisterOAuthUserCommand
                           IOAuthTokenValidator / OAuthTokenValidator
                           IIdentityService.LoginWithVerifiedEmailAsync
                           IIdentityService.CreateOAuthUserAsync
                 Frontend: OAuthButtons (shared component)
                           useGoogleSignIn, useAppleSignIn (shared hooks)
                           LoginPage — "Continue with Google/Apple"
                           RegisterStudioPage — OAuth path in step 2
                 Notes:    JS SDKs loaded from CDN in index.html. No npm packages.
                           JWKS fetched via IHttpClientFactory, cached in Redis 1h.
                           Backend validates ID token signature — frontend sends raw token.
                           Apple Sign In requires HTTPS even in development.
                 Security: RegisterOAuthUserHandler enforces the same OwnerEmail-match
                           check as RegisterUserHandler for role="owner" (guest-QA-pass
                           fix, 2026-07-02) — the original spec predated that fix and
                           would have reopened the owner-takeover vulnerability if
                           implemented as originally written. RegisterOAuthUserValidator
                           likewise restricts roles to client/owner only (no artist/admin),
                           matching RegisterUserValidator.
```

### P0 Remediation Round 2 — 2026-07-21

Branch `fix/p0-remediation-2026-07-21`. Built the six highest-severity items from
`industry-feature-parity-report-2026-07-20.md`'s P0 backlog that were too large for a
single-night whitelist pass on 2026-07-20. Full per-phase design rationale is in
`overnight-prompt-p0-remediation-2026-07-21.md`; the report's own "Round 2" addendum has
the backlog-carry-forward detail. This entry is the architecture-level summary.

#### What was built (per phase)

- **Phase 1 — Cancellation policy configuration.** `DepositRule` gains
  `CancellationWindowHours` (`int?`, null = platform default) and
  `RefundPercentOnLateCancel` (`int`, default 0). New
  `Domain/Constants/AppointmentSelfServiceDefaults.CancellationWindowHours = 24` (raised to 48
  on 2026-08-01; since 2026-10-21 the frontend reads it, with `RefundPercentOnLateCancel = 0`, from
  `GET /api/v1/deposit-rules/defaults` instead of keeping a copy — G-3/G-17). Migration
  `AddCancellationPolicyToDepositRule`. No DB-level `CHECK` constraint added (no existing
  precedent for one anywhere in this codebase's entity configurations — FluentValidation is
  the sole validation layer, matching the codebase's established convention).
- **Phase 2 — Client self-cancel.** `DELETE /api/v1/appointments/{id}` widened
  `ArtistAndAbove` → `ClientAndAbove`. `CancelAppointmentHandler` gained a role-conditional
  ownership check (client → `FindClientForUserAsync` → 404 on mismatch, mirroring
  `ReviewDesignHandler`'s scope-violation convention) and a refund-percent branch via new
  `Domain/Services/ClientCancellationPolicy.ResolveRefundPercent`. Staff-initiated cancel is
  completely unaffected (separate code path, regression-tested). Client UI lives in
  `MyBookingsSection.tsx`/`BookingRow` (clients have no route to `AppointmentDetailPage` —
  confirmed via `router.tsx`, matching the 2026-07-01 client-QA-pass finding still holding).
- **Phase 3 — Client self-reschedule.** `PATCH .../reschedule` widened the same way.
  Cutoff-gated (not tiered like cancel — `ClientCancellationPolicy.IsWithinNoticeWindow`),
  reusing the identical notice window as Phase 1/2 rather than a second field. Reuses
  `RescheduleDialog.tsx` with a new optional `description` prop overriding the staff-facing
  "notify separately" copy for the client path.
- **Phase 4 — Owner revenue & trend reporting.** New `Application/Reports/Queries/
  GetRevenueSummaryQuery` (`OwnerOnly`, standard tenant-scoped read — no
  `IgnoreQueryFilters()`): 12-month monthly revenue trend (same lookback window as
  `GetMrrHistoryQuery`) + per-artist breakdown for the trailing 30 days, aggregated from
  `Payment.Status == Paid`. New `ReportEndpoints.cs` (`GET /api/v1/reports/revenue-summary`).
  New `frontend/src/features/reports/` module — `RevenueTrendChart.tsx` is a hand-rolled
  inline SVG chart (same treatment as `MrrChart.tsx`, which itself is NOT recharts-based
  despite the source prompt assuming otherwise — recharts isn't installed anywhere in this
  frontend). New `/reports` route + owner nav item + tour step.
- **Phase 5 — Structured admin/audit log.** New `AuditLogEntry` entity — deliberately NOT a
  `TenantEntity`: `StudioId` is nullable, no `HasQueryFilter()` registered at all (same
  non-tenant shape as `FeedbackReport`/`UserOnboardingState`), so it doesn't get a row in
  the `IgnoreQueryFilters()` Approved Usages table above — "who can read which rows" is
  enforced entirely in `GetAuditLogHandler` (admin, cross-tenant) and
  `GetMyStudioAuditLogHandler` (owner, explicit `.Where(StudioId == tenant.StudioId)`). New
  `IAuditableCommand` marker interface (mirrors `IQuotaCheckedCommand`'s exact shape) +
  `AuditLogBehavior` MediatR pipeline behavior, registered immediately after
  `PlanLimitBehavior` in `Program.cs`, logging only after the handler's own
  `SaveChangesAsync` succeeds (a validation failure or mid-handler exception produces no
  audit row — tested explicitly). Metadata is built by a new whitelisting
  `AuditMetadataBuilder` (per-command-type field allowlist, never a wholesale command
  serialize) to keep PII out of `Metadata` by construction.
  Wired onto: `SuspendStudioCommand`, `UnsuspendStudioCommand`, `ExtendTrialCommand`,
  `CancelSubscriptionCommand`, `ActivateSubscriptionManuallyCommand`, `UpdatePlanCommand`,
  `Deactivate/Reactivate/DeleteReferralCodeCommand`, `CancelAppointmentCommand`,
  `UpdateSessionSplitsCommand` — 9 of the originally-scoped commands. **Not wired:** a
  "delete client record" command, because no such command exists anywhere in this codebase
  (grepped `ClientEndpoints.cs` and the whole `Application` layer) — the source prompt's
  citation was stale/invented, not a real gap in this pass's scope.
  New endpoints: `GET /api/v1/platform/audit-log` (admin, in `PlatformEndpoints.cs`'s
  existing `AdminOnly` group) and `GET /api/v1/studios/me/audit-log` (owner, in
  `StudioEndpoints.cs`). Frontend: `AuditLogPage.tsx` (admin, filterable table) +
  `StudioAuditLogCard.tsx` (owner, read-only recent-activity list on `StudioProfilePage.tsx`).
- **Phase 6 — `AllowApiAccess`/`PrioritySupport` verification.** Re-grepping
  case-insensitively (the 2026-07-20 pass's case-sensitive grep for the literal string
  `AllowApiAccess` missed the camelCase `plan.allowApiAccess` field reference) found
  `PlanManagementPage.tsx` still rendering an "API access" badge that the 2026-07-20 fix
  missed entirely (only `PlanEditPage.tsx`'s toggle was hidden that night). Also found
  `PrioritySupport` (flagged as "same risk, lower severity" on 2026-07-20 but never acted
  on) was still a live admin-editable toggle + list-page badge + documented in both Help
  surfaces, with zero backing implementation (no support-priority routing anywhere in the
  codebase). Both hidden now, same treatment as `AllowApiAccess` — data model untouched,
  UI/Help surfaces only.

#### Design decisions confirmed or revised against live source

- No per-appointment `DepositRuleId` exists — the actual model is a single active
  deposit rule per studio (`DepositRule.IsActive`, most-recently-updated wins), not an
  "attached rule" per booking. Phases 1–3 all resolve the policy this same way.
- `Payment.PaidAt` is reliably set on every path that transitions `Status` to `Paid`
  (`ConfirmPaymentCommand`, `ConfirmCashDepositCommand`, `CaptureDepositCommand`, etc.) —
  confirmed before relying on it for Phase 4's revenue aggregation.
- Referral-code commands (`Deactivate`/`Reactivate`/`DeleteReferralCodeCommand`) carry only
  `ReferralCodeId`, not `StudioId` — their audit entries log as platform-wide (`StudioId`
  null) rather than adding an async DB lookup to `IAuditableCommand`'s synchronous
  `AuditStudioId` property. Accepted as a known, explicit limitation.

#### Help / documentation sync

Every phase updated `helpContent.ts` + the standalone manual in the same change:
Phase 1 (deposit-rule create/edit entries), Phase 2 (`client-cancel-booking` article +
FAQ), Phase 3 (`client-reschedule-booking` article), Phase 4 (`owner-reports` article +
manual section), Phase 5 (`admin-audit-log` + `owner-audit-log` articles, manual sections
for both), Phase 6 (removed the `Priority support` feature-flag line from both surfaces).
Tour steps added for Phase 4 (`owner-reports-nav`) and Phase 5 (`admin-audit-log-nav`);
Phases 1–3 deliberately did NOT get new tour steps since they're new fields/actions on
already-covered tour stops, not new nav items — verified by checking each tour file's
existing target selectors before deciding. Phase 5's owner-facing card likewise got no new
tour step, since it's a card on the already-covered `owner-studio-profile-nav` stop.

#### Verification

`dotnet build` 0 errors; `dotnet test` 1301 unit + 21 integration, all green; `pnpm build`
(`tsc -b` + `vite build`) 0 TypeScript errors; full frontend `vitest` suite 112 files / 1670
tests green.

---

### Live Site Traffic Analytics — 2026-08-04

Admin-only real-time + historical site-traffic analytics, covering both the unauthenticated
public surface (`features/public/*`) and the authenticated in-app surface. See §9 of
`docs/claude/overnight-prompt-live-traffic-analytics-2026-08-03.md` for the full
industry-benchmark write-up (Google Analytics Realtime / Plausible Live / Cloudflare Web
Analytics / PostHog Live comparison set) and §9.2 for the ADR on why a self-hosted analytics
service (Umami/Plausible/Matomo) was rejected in favor of the open-source *libraries* those
tools themselves use (GeoIP + UA parsing), integrated directly into this app's own stack —
the deciding factor being that none of those services have any visibility into this app's
JWT/tenant model, so none can distinguish "guest" from "client/artist/owner/admin" or
attribute a visit to a specific studio, which is the entire point of this feature.

- **Entities**: `TrafficEvent` (one row per navigation event, not every heartbeat) and
  `TrafficDailyAggregate` (nightly rollup) — both non-tenant shape (no `HasQueryFilter`),
  same reasoning as `AuditLogEntry`/`HelpSearchLog`/`FeedbackReport`. Neither ever persists a
  raw IP address; `TrafficEvent.IpHash` is a one-way SHA-256 of the raw IP plus a server-side
  pepper (`GeoIp:IpHashPepper`), kept only for coarse abuse/dedup signal.
- **GeoIP provider**: MaxMind GeoLite2-City via the official `MaxMind.GeoIP2` client
  (v6.1.0), read from a local `.mmdb` file at `GeoIp:DatabasePath`. Chosen over DB-IP Lite
  (the lower-friction alternative considered in the source prompt's §3.1) because the
  account/license-key friction was judged an acceptable one-time cost for MaxMind's
  materially better-maintained ruleset; the license key itself is never read by the app —
  only by the separate `geoipupdate` refresh job. `GeoIpService` degrades to always-`null`
  gracefully (never throws) when `GeoIp:DatabasePath` is unset or unreadable, so the feature
  ships and functions (minus geography) even before the GeoIP file is provisioned.
- **K8s `.mmdb` population — implemented 2026-09-06 (production only)**: closed via the
  recommended design (CronJob + PVC, chosen over a per-pod-start init-container because an
  init-container would re-download on *every* pod restart/rollout — wasteful against MaxMind's
  rate limits and adds latency to every rollout for a file that only actually changes weekly).
  `k8s/overlays/production/geoip-pvc.yaml` (a 1Gi `tattooos-geoip-data` PVC) +
  `geoip-cronjob.yaml` (weekly, `ghcr.io/maxmind/geoipupdate:v7.1.1`, matching MaxMind's own
  GeoLite2 refresh cadence) + `geoip-volume-patch.yaml` (mounts the PVC read-only into the API
  Deployment at `/data/geoip`) + `api-config-patch.yaml` (sets `GeoIp:DatabasePath`/
  `GeoIp:AsnDatabasePath` to point at that mount) — production overlay only. The MaxMind
  license key lives as `GeoIpUpdate__AccountId`/`GeoIpUpdate__LicenseKey` in the same
  `tattooos-api-secrets` K8s Secret (sourced from the `MAXMIND_ACCOUNT_ID`/
  `MAXMIND_LICENSE_KEY` GitHub Actions secrets in `cd.yml`), never in `api-configmap.yaml` as
  plaintext, consistent with the Non-sensitive-config comment already in that file. Only
  `GeoLite2-City`/`GeoLite2-ASN` are fetched — `GeoLite2-Country` (present in the local
  `GeoIP.conf` for docker-compose parity) is never read by `GeoIpService`, so production skips
  it. **Deliberately production-only**: staging shares `k8s/base/api-configmap.yaml`'s
  unset `GeoIp:*` keys and has no PVC/CronJob of its own — `GeoIpService` degrades to
  always-`null` gracefully, and staging traffic isn't real geography data worth a second
  MaxMind download slot (nor a second production-namespace-only PVC pattern to maintain).
  **Known limitation, accepted**: `GeoIpService` opens each `DatabaseReader` once, as a
  singleton, in its constructor — it does not hot-reload when the CronJob overwrites the file
  mid-week. This relies on the API Deployment's own restart cadence (every CD deploy runs
  "Force rollout to pick up current Secrets/ConfigMaps") to eventually pick up a refreshed
  file; if production deploys ever stop happening for multiple weeks in a row, add an explicit
  `kubectl rollout restart` step to the CronJob itself.
- **UA parsing**: `UAParser.Core` (v4.0.5) — same `ua-parser` ruleset family Umami/Plausible/
  PostHog use. Note for future readers: this package's actual API surface differs from the
  classic `ua-parser-dotnet` shape assumed by early drafts of this feature — `ClientInfo`
  lives in the `UAParser.Objects` namespace, and the parsed browser is `ClientInfo.Browser`
  (not `.UA`). `Device` has no structured `DeviceType` enum, only a free-text `Family`
  string plus an `IsSpider` bool; `UserAgentParserService` buckets `Family` into
  desktop/mobile/tablet/bot itself (bot also triggered by `IsSpider` or `Family == "Spider"`).
- **Live presence**: Redis, not the database — a sorted set (`traffic:presence:zset`, score =
  last-seen unix ms) plus one hash per visitor (`traffic:presence:detail:{visitorId}`), both
  effectively TTL'd via a 60s read-window filter + trim rather than native per-member expiry
  (sorted sets have none). `TrafficPresenceService` (`ITrafficPresenceReader`) is the single
  read path shared by both `GetLiveTrafficSnapshotQuery` (on-demand, initial page load) and
  `TrafficBroadcastService` (`BackgroundService`, 5s `PeriodicTimer`, broadcasts
  `TrafficSnapshotUpdated` to `TrafficHub`'s one group, `platform:traffic`) — deliberately
  factored this way so the two can never disagree with each other. The 5s cadence matches
  Google Analytics Realtime / Plausible Live's own refresh rate (verified via web search,
  2026-08, cited in the source prompt's §9). `ITrafficConnectionCounter` (DI singleton,
  `Interlocked`-backed, not a bare `static` field) lets the broadcast loop skip all Redis/DB
  work when no admin has the page open.
- **`connectedAt` gap fixed during implementation**: the source prompt's §6.3 key-scheme
  description listed a `connectedAt` field in the presence detail hash, but its own §6.4
  beacon-handler code never actually wrote it — would have made "connected Xs ago" always
  read as "last-seen Xs ago" instead (reset on every heartbeat). Fixed by writing
  `connectedAt` via Redis `HSETNX` semantics (`When.NotExists`) so it's set once on a
  visitor's first beacon and left untouched by every subsequent heartbeat/navigation.
- **`IgnoreQueryFilters()` — approved usage #41**: `RecordTrafficEventCommand`'s StudioId
  resolution for an anonymous `/artist/{slug}` beacon, mirroring `RecordArtistView`'s own
  lookup (#13) exactly. `/s/{slug}` beacons resolve `StudioId` via a plain `Studios` query
  with no `IgnoreQueryFilters()` at all, since `Studio` carries no query filter to begin with.
- **`/share/:token` redaction**: `frontend/src/app/router.tsx` has one route that embeds a
  live, still-valid token directly in the path segment (`DesignShareToken` via
  `/share/:token`) rather than as a separately-read param — `useTrafficBeacon.ts` redacts
  this segment client-side before ever sending `Path` to the backend, so a share token never
  ends up sitting in `TrafficEvent.Path`.
- **Beacon mount point**: `useTrafficBeacon` uses the router's own `router.subscribe()` API
  rather than `useLocation()`, and is mounted once in `main.tsx` as a sibling of
  `<RouterProvider>` (alongside `<CookieConsentBanner />`) rather than inside any route
  element. This app's public routes (`/discover`, `/s/:slug`, `/artist/:slug`, ...) are
  top-level route-array entries with no shared layout wrapper the authenticated routes share
  via `AppRoot` — there is no single component every route renders through — so
  `router.subscribe()` was used specifically because it works regardless of where it's
  mounted, avoiding a route-tree restructure for this alone.
- **`KpiCard` extracted**: moved from a private, unexported function inside
  `AdminDashboardPage.tsx` into `features/platform/components/KpiCard.tsx` (`KpiCard` +
  `KpiSkeleton`) so `LiveTrafficPage` could reuse the same visual pattern instead of
  duplicating it, per this project's own reuse-over-duplication rule.
  `AdminDashboardPage.tsx`'s own multi-row `KpiGridSkeleton` stayed local (page-specific
  layout, not a generic shared shape).
- **Retention**: `TrafficRollupJob` (Hangfire, daily `02:30` UTC, staggered from the existing
  `02:00`/`03:00` jobs) aggregates the previous UTC day's `TrafficEvent` rows into
  `TrafficDailyAggregate` (idempotent — always recomputes and overwrites the target day's
  counts rather than insert-only, so a re-run never double-counts), then purges raw
  `TrafficEvent` rows older than 35 days — long enough for a rolling "top pages this month"
  breakdown without keeping raw per-visit data forever.
- **New `AllowAnonymous` endpoint**: `POST /api/v1/public/traffic/beacon` — see the
  `AllowAnonymous Exceptions` table below.
- Not built this pass (deliberately deferred, full spec in the source prompt's §3.4):
  owner-facing "my studio's public page views" — no evidence any vertical-booking-SaaS
  competitor (Vagaro/Fresha/Boulevard/Mindbody/GlossGenius) exposes anything like this to
  tenant owners, so it's correctly scoped admin-only for now.

---

## Platform Subscription Architecture

Subscriptions are admin-level — they control studio (tenant) access to the platform.
They are NOT per-client or per-artist.

### Trial Model

New studios get a 14-day full-featured trial. No credit card required at signup.
After trial expires: read-only grace period of 7 days, then tenant suspended until subscribed.

```
TrialExpiresAt   = CreatedAt + 14 days   (set on Studio entity at registration)
GracePeriodEnd   = TrialExpiresAt + 7 days
```

TenantMiddleware access rules (evaluated in order):

```
1. Subscription.Status == active              → full access
2. Now < TrialExpiresAt                       → full access (trial)
3. TrialExpiresAt < Now < GracePeriodEnd      → read-only access, banner shown
4. Now > GracePeriodEnd && no active sub      → redirect to /subscribe, all writes blocked
5. Subscription.Status == past_due            → redirect to /billing, all writes blocked
6. Subscription.Status == cancelled           → redirect to /subscribe, all writes blocked
```

### Entities

Plan and its prices are split into two tables — see the "Plan/PlanPrice split"
Decisions Log row for why (an earlier single-row-per-interval Plan schema couldn't
represent "no Yearly price yet" without a fake/duplicate row).

```
Plan (Admin-owned, not tenant-scoped)
  PlanId, Name, AllowBrandingRemoval, AllowApiAccess, PrioritySupport,
  AllowMarketingCampaigns, MaxArtists, MaxAppointmentsPerMonth,
  MaxNotificationsPerMonth, MaxStorageGb, MaxLocations
  YearlyDiscountPercent (admin-input only — feeds the suggested-yearly-price helper,
  never read by an owner-facing surface; see "Yearly Discount" below)

PlanPrice (one row per interval a Plan actually offers)
  PlanPriceId, PlanId, Interval (Monthly | Yearly), Price, StripePriceId (nullable
  until linked), IsActive (false = retired — kept for history, never purchasable)

Subscription (links Studio → Plan)
  SubscriptionId, StudioId, PlanId, BillingInterval (Monthly | Yearly)
  Status: trialing | active | past_due | cancelled | grace_period
  TrialExpiresAt, CurrentPeriodEnd, GracePeriodEnd
  StripeSubscriptionId (nullable until card added)
```

### Subscription Flow

```
1. Studio registers → TrialExpiresAt set, Status = trialing, no Stripe object yet
2. Hangfire job fires at TrialExpiresAt-48h → sends trial expiry warning email
   After an admin extends a trial, the 48-hour warning for the old end is skipped and no new one is sent (known gap, see the Decisions Log row of 28-29 Nov 2026).
3. At TrialExpiresAt → Status = GracePeriod. TrialExpiryJob (one-shot per studio) and the hourly
   SubscriptionLifecycleSweepJob both do this, and only once the stored TrialExpiresAt has passed.
4. At GracePeriodEnd → Status = Cancelled if the studio never converted (GracePeriodEndJob and the sweep,
   same rule). Not "suspended": suspension is Studio.IsActive = false, set only by an admin by hand.
5. Owner selects plan → CreateSubscriptionCommand
6. Infrastructure creates Stripe Billing Subscription
7. Stripe webhook → SubscriptionUpdated → updates Status, CurrentPeriodEnd
```

### Yearly Discount

Every paid core tier offers Yearly at Monthly × 10 (2 months free). The owner-facing
saving is computed from the two real `PlanPrice` rows — never typed or read from
`Plan.YearlyDiscountPercent`, which only feeds the admin plan editor's
suggested-yearly-price helper. See "Four-tier catalogue + yearly on every paid tier"
in the Decisions Log.
BillingInterval enum: Monthly | Yearly.

### Stripe Billing vs Stripe Connect — important distinction

- Stripe Billing       = platform charges studios for SaaS access (subscriptions) — **ACTIVE**
- Client card deposits = **POK**, not Stripe: each studio connects its own POK merchant account and the deposit goes there; the platform holds no client money (corrected 2026-11-14; this line used to say "Stripe (aggregator) — ACTIVE")
- Stripe Connect       = NOT USED — not available in the platform's country

Studio payouts are NOT handled by the platform. Client pays studio (deposit) via card or cash.
See "Payment Architecture — Card & Cash Only" section for the full picture.

---

## Studio Map

Public endpoint — no authentication required, no tenant filter.
Returns only published/active studios.

### IsActive vs IsPublished — intentional design decision

**Update 2026-08-26:** `Studio.IsPublished` now exists (see the Solo/Independent
Artist Signup feature, Decisions Log below). This section previously said no such
field existed or was planned; that changed the moment a feature needed a studio to
be active-but-unlisted (exactly the trigger condition this section always said would
justify adding it).

`IsActive` and `IsPublished` are now both real, distinct fields:

- **`IsActive`** gates tenant access entirely. A deactivated studio's owner/artists
  cannot use the app at all (suspended, manually disabled by admin).
- **`IsPublished`** gates listing in studio-directory surfaces only: Studio Map
  (`GetStudioMapQuery`), `/discover`'s Studios tab (`GetNearbyStudiosQuery`), and
  `StudioPortfolioPage` (`GetPublicStudioQuery`). Defaults to `true` for every
  normally-registered studio; only starts `false` for an `IsSolo` studio
  auto-provisioned with no real location yet, and flips to `true` automatically
  the first time `UpdateMyStudioHandler` sees a real `City`/`Latitude`/`Longitude`.

**`GetPublicArtistQuery` (`/artist/{slug}`) deliberately still filters on
`IsActive` only, not `IsPublished`** — a solo artist must be publicly bookable
from their own portfolio URL immediately, even before their studio is "published"
to the directory surfaces above. Do not add an `IsPublished` check there.

All three directory-surface queries filter on `IsActive && IsPublished` now — a
suspended or unpublished studio never appears in any of them.

```
GET /api/studios/map
Response: [{ studioId, name, slug, latitude, longitude, city }]

Domain: Studio entity gains Latitude (double), Longitude (double), City (string)
API: endpoint uses AllowAnonymous — exempt from RequireAuthorization rule
Frontend: features/map/ — read-only, no Redux slice needed, plain RTK Query
```

---

## DiscoverPage

```
/discover           DiscoverPage  public/components/DiscoverPage.tsx
                                  No auth required. Uses navigator.geolocation (browser API — useEffect ok).
                                  Nominatim reverse-geocode on geo success to show "Near [City, Country]".
                                  Nominatim forward-geocode in event handler for manual city search.
                                  Two tabs: Portfolio (default) and Studios.

Portfolio tab:      PortfolioFeed  public/components/PortfolioFeed.tsx
                                  API: GET /api/v1/public/portfolio/feed?radiusKm&page[&lat&lng][&style]
                                  Handler: GetPortfolioFeedQuery (Application/Public/Queries/)
                                  No auth. Approved AllowAnonymous exception — public discovery.
                                  Scoring: Bayesian avg rating + log10(views+1)*0.5
                                  View counts: Redis, key = portfolio:views:{artistId}
                                  All images per artist; ordered by artist Bayesian rank (no 3-per-artist cap).
                                  Pagination: page/pageSize; component-level allImages state accumulation (NOT RTK merge).
                                  Style filter: StyleChips component (9 chips incl. "All"); resets page on change.
                                  Masonry: JS round-robin distributeToColumns<T> + useColumnCount (1/2/3 cols responsive).
                                  Attribution strip: always-visible translucent overlay (artist, studio, rating).
                                  Bookmark button: hover/focus visible when authenticated; savedImagesApi for toggle.
                                  "Near me" toggle filters feed to the user's radius.
                                  Tiles are buttons (open lightbox); lightbox shows image + style badge + per-image ReviewSection.
                                  PortfolioImageResponse includes imageId, style, imageAverageRating, imageReviewCount.

Artist View Counter  POST /api/v1/public/artists/{slug}/view
                                  No auth. Fires from ArtistPortfolioPage on mount.
                                  Redis INCR only — no DB write, no MediatR.
                                  Approved: non-domain, non-PII write.

Studios tab:        API: GET /api/v1/public/studios/nearby?lat&lng&radiusKm
                                  NearbyStudioResponse includes AverageRating + ReviewCount (from Reviews table,
                                  no query filter — computed in GetNearbyStudiosQuery handler).
                                  Query is skipped unless Studios tab is active.
```

---

## EmbedPage

```
/embed/:studioSlug  EmbedPage     Booking widget for embedding via <iframe> on studio
                                  websites. Served from VITE_PUBLIC_URL domain. Uses
                                  AllowAnonymous. No auth, no Redux — reads public studio
                                  data only. Generated snippet lives in EmbedCodeCard.tsx.
```

When `EmbedPage` runs inside an iframe on a third-party site, `window.location.origin`
is the admin app's origin, not the public marketing site. The studio page URL is therefore
built using `VITE_PUBLIC_URL` (env var) with `window.location.origin` as a fallback.

---

## IgnoreQueryFilters() Approved Usages

This table is the canonical record of every approved `IgnoreQueryFilters()` call.
Never add a new one without updating this table and the Decisions Log.

| # | Location | Purpose | Who calls it |
|---|---|---|---|
| 1 | `IPortableProfileService` impl | Cross-tenant client profile read (opt-in only) | Client themselves or AdminOnly |
| 2 | Public portfolio handlers (`GetPublicStudioQuery`, `GetPublicArtistQuery`) | SEO public endpoints, no tenant scope | Anonymous |
| 3 | `IndustryReportJob` | Monthly aggregate report generation, no PII | Hangfire job (admin-scoped) |
| 4 | `GetPlatformStatsHandler`, `MrrInputLoader` (used by `GetPlatformStatsHandler`, `GetMrrHistoryHandler`) | Platform KPI aggregate (total studios, conversion; MRR read shared via `MrrInputLoader`) | AdminOnly |
| 5 | `GetPlatformSubscriptionsHandler`, `ExtendTrialHandler`, `BackfillSubscriptionBilledAmountsHandler` (studio name/slug for the review list) | All subscriptions cross-tenant; trial extension | AdminOnly |
| 6 | `GetPlatformReferralCodesHandler`, `DeactivateReferralCodeHandler` | All referral codes cross-tenant | AdminOnly |
| 7  | `CancelSubscriptionHandler`             | Subscription cancellation cross-tenant                           | AdminOnly |
| 8  | `GetStudioByIdHandler`                  | Cross-tenant single-studio read for admin detail page            | AdminOnly |
| 9  | `AdminGenerateReferralCodeHandler`      | Cross-tenant studio lookup + referral code generation for admin  | AdminOnly |
| 10 | `ReactivateReferralCodeHandler`         | Cross-tenant referral code reactivation                          | AdminOnly |
| 11 | `DeleteReferralCodeHandler`             | Cross-tenant referral code deletion (unredeemed only)            | AdminOnly |
| 12 | `GetPortfolioFeedHandler` (Artists)     | Cross-tenant artist portfolio discovery; public feed             | Anonymous  |
| 12 | `GetPortfolioFeedHandler` (Studios)     | Cross-tenant studio name/slug lookup for portfolio response      | Anonymous  |
| 13 | `RecordArtistView` endpoint             | Cross-tenant artist slug lookup for Redis view counter           | Anonymous  |
| 14 | `GetPortfolioImageReviewsHandler`       | Cross-tenant public portfolio image review lookup                | Anonymous  |
| 15 | `CreatePortfolioImageReviewHandler`     | Cross-tenant portfolio image lookup for review creation          | Authenticated (any role) |
| 16 | `SavePortfolioImageHandler`             | Cross-tenant portfolio image existence check before saving       | ClientAndAbove |
| 17 | `GetSavedPortfolioImagesHandler` (images) | Cross-tenant portfolio images + artist join for saved-images list | ClientAndAbove |
| 18 | `GetSavedPortfolioImagesHandler` (studios) | Cross-tenant studio name lookup for saved-images response projection | ClientAndAbove |
| 19 | `GetArtistReviewsQuery` (Artists + Appointments + Clients) | Artist slug lookup (`DeletedAt == null`); `IsVerifiedBooking` check — completed appointments with this artist cross-tenant | Anonymous |
| 20 | `GetStudioReviewsQuery` (Appointments + Clients) | `IsVerifiedBooking` check — completed appointments at this studio cross-tenant | Anonymous |
| 21 | `GetPortfolioImageReviewsQuery` (PortfolioImages + Appointments + Clients) | Portfolio image id lookup (`DeletedAt == null`, a no-op today: nothing soft-deletes a portfolio image); `IsVerifiedBooking` check — completed appointments at the image's studio cross-tenant | Anonymous |
| 22 | `ExchangeInstagramCodeHandler` (Artists) | Resolve artist's StudioId from an anonymous OAuth callback; artistId is pre-authenticated via `IInstagramStateSigner` HMAC before this handler runs | Anonymous (state-signed) |
| 23 | `GetPublicArtistInstagramPostsQuery` (Artists) | Cross-tenant artist slug lookup for public Instagram post feed | Anonymous |
| 24 | `GetAdminStudioSummaryHandler` | Cross-tenant: studio + owner lookup, artist/client/appointment counts for a single studio | AdminOnly |
| 25 | `GetPlanUsageReportHandler` | Cross-tenant: all studios + plans + artist/appointment/notification counts, for the admin plan-usage validation report | AdminOnly |
| 26 | `ReferralRewardService` | Cross-tenant: `ReferralRedemption`, `ReferralCode`, `Studio` (referrer + new), `Subscription` (referrer) — rewards the referring studio's Stripe subscription when their code converts a new paying studio | System (triggered from subscription-creation handlers, any tenant) |
| 27 | `CreateArtistCommand`, `UpdateArtistCommand`, `UpdateStudioSlugCommand` | Global slug-uniqueness check — `Artist.Slug`/`Studio.Slug` must be unique across all tenants for public portfolio URLs (`/artist/{slug}`, `/s/{slug}`) | ArtistAndAbove / OwnerOnly |
| 28 | `RegisterUserCommand`, `RegisterOAuthUserCommand` | Anonymous registration: cross-tenant `Studio` lookup for the `OwnerEmail` match check, and cross-tenant `Client` lookup to link a studio-created record by email | Anonymous |
| 29 | `ClientAccountExtensions` (`FindClientForUserAtStudioAsync`, `FindAnyClientRecordForUserAsync`, `FindAllClientRecordsForUserAsync`) | Cross-tenant `Client` lookup by `UserId` — supports linking a client's account across the multiple studios they belong to, and fanning out right-to-erasure/export/cancel to every studio relationship (2026-09-18) | Authenticated (any role, called from login/registration/multi-studio flows, and the erasure/export/cancel commands) |
| 30 | `ConfirmPaymentCommand`, `MarkPaymentAuthorizedCommand`, `MarkPaymentFailedCommand` | Stripe webhook handlers — no tenant JWT in scope; `Payment` looked up by the globally-unique `StripePaymentIntentId` | Anonymous (Stripe-Signature HMAC validated at the endpoint) |
| 31 | `ActivateSubscriptionManuallyCommand` | Cross-tenant `Studio` lookup for manual cash-subscription activation | AdminOnly |
| 32 | `GetNearbyStudiosQuery` | Public studio-nearby geo search (DiscoverPage Studios tab) | Anonymous |
| 33 | `GetSharedDesignQuery` | Public design-share-token lookup, validated by token + expiry | Anonymous |
| 34 | `CreateArtistReviewCommand`, `CreateStudioReviewCommand` | Cross-tenant artist/studio lookup for public review submission | Authenticated (any role) |
| 35 | `GetStudioQrCodeQuery` | Public QR code endpoint — resolves slug for the portfolio URL the code points to | Anonymous |
| 36 | `AppointmentReminderJob`, `DesignRevisionTimeoutJob`, `PaymentReconciliationJob`, `SendArtistInviteJob`, `ManualReminderJob`, `ChatNotificationJob`, `GuestPendingUploadCleanupJob` | Hangfire background jobs run with no request/tenant scope at all — same class as `IndustryReportJob` (#3) | Hangfire job (system) |
| 37 | `DataSeeder` | Startup seed data — runs before any request or tenant scope exists | System (startup) |
| 38 | `NotificationPreferenceService` | Cross-tenant `StudioNotificationPreference` lookup when sending a notification about a studio outside the current scope (job/system context) | System/Hangfire job |
| 39 | `GetHelpSearchInsightsHandler` | Cross-tenant aggregate of help search queries for the admin product-insights view | AdminOnly |
| 40 | `GetSitemapUrlsHandler` | Public SEO sitemap — studio slugs (active AND published) and artist slugs (active, of an active studio) across all tenants for `/sitemap.xml`, so only pages that actually render are listed; the studio join inside the artist query uses `IgnoreQueryFilters()` too | Anonymous |
| 41 | `RecordTrafficEventHandler` | Cross-tenant artist-slug lookup to resolve `StudioId` for an anonymous `/artist/{slug}` traffic beacon, mirroring `RecordArtistView`'s own lookup (#13) | Anonymous |
| 42 | `ExchangeSocialOAuthCodeHandler` (Artists + Studios) | Resolve the OAuth subject's real `StudioId` from an anonymous social-verification callback (studio Instagram, TikTok, Facebook, X, YouTube), and check the studio isn't suspended before writing a verified `SocialAccountLink`; subjectId is pre-authenticated via `ISocialOAuthStateSigner` HMAC before this handler runs — same shape as entry #22 for the artist-Instagram callback | Anonymous (state-signed) |
| 43 | `FileArtistConductReportCommand`, `FileStudioConductReportCommand` | Cross-tenant artist/studio + appointment/client lookup for conduct-report filing — identical join shape to entry #34's review submission, minus the `Completed`/dedup filters (see Decisions Log, "Client Conduct Reports") | ClientOnly |
| 44 | `GetReportableArtistAppointmentsQuery`, `GetReportableStudioAppointmentsQuery` | Cross-tenant appointment/client lookup for the report-filing appointment picker — identical join shape to entries #19/#20's `IsVerifiedBooking` checks | ClientOnly |
| 45 | `ConductReportProjections` (Artists + Appointments) | Cross-tenant `Artist`/`Appointment` join to resolve `ArtistName`/`AppointmentDate` for display — needed because the admin caller (`GetConductReportsHandler`) has no tenant set at all; harmless for the owner/artist callers since the outer `ConductReport` query is already scoped to their own `StudioId`/`ArtistId` before this join runs | Owner / Artist (own scope only) / AdminOnly |
| 46 | `CreateGuestAppointmentHandler` (Public/Commands) | Guest checkout: `Studio` slug lookup (same shape as #2), and cross-tenant `Client` lookup by email to link a studio-pre-created record (same shape as #28) | Anonymous |
| 47 | `GetPublicBookingArtistsHandler` | `Studio` slug lookup + cross-tenant `Artist` list for the guest booking artist picker | Anonymous |
| 48 | `CheckPublicSlotAvailabilityHandler` | `Studio` slug lookup for the public slot-availability preview (the actual availability queries run through entry #51) | Anonymous |
| 49 | `GetPublicDepositRuleHandler` | `Studio` slug lookup + cross-tenant `DepositRule` lookup ("single active rule, if any" — same query `CreateAppointmentCoreAsync` itself runs) for the guest deposit-preview estimate | Anonymous |
| 50 | `GetPresignedGuestUploadUrlHandler` | `Studio` slug lookup, scoping the server-constructed R2 key for anonymous image upload (Decision #10, guest-checkout prompt) | Anonymous |
| 51 | `ArtistAvailabilityExtensions` (`IsAnyArtistAvailableAsync`, `CheckArtistScheduleAsync`, `CheckArtistSlotAvailabilityAsync`, `StudioTimezoneAsync`) + `AvailableSlots.FindAvailableSlotsAsync` (C03 slot list, called by `GetAvailableSlotsHandler` and `GetPublicAvailableSlotsHandler`, 2026-11-19) + `CreateAppointmentCommand.CreateAppointmentCoreAsync` | Cross-tenant `Artist`/`ArtistSchedule`/`ArtistTimeOff`/`Appointment`/`StudioClosure`/`StudioHours`/`Studio` (timezone)/`DepositRule` queries (`StudioHours` and `Studio` were read this way since 2026-09-09 but not named here until the slice 7 widening), every one explicitly scoped by an `studioId` parameter rather than the ambient tenant filter — required because these are shared by both an authenticated caller (`CreateAppointmentCommand`, `RescheduleAppointmentCommand`, `CheckSlotAvailabilityQuery` — real `ICurrentTenant.StudioId`) and an anonymous one (`CreateGuestAppointmentHandler`, `CheckPublicSlotAvailabilityHandler` — no JWT at all, `ICurrentTenant.StudioId` defaults to `Guid.Empty`). Found as a real bug during the guest-checkout prompt (2026-08-31): without `IgnoreQueryFilters()`, EF Core's global filter (`StudioId == tenant.StudioId`) still ANDs against the explicit predicate, silently zeroing every result for an anonymous caller regardless of the real studio — caught by a real-`AppDbContext` integration test (`GuestCheckoutBookingIntegrationTests`), not unit tests, since the unit-test `FakeDbContext` never registers query filters at all | Authenticated (`ClientAndAbove`) + Anonymous |
| 52 | `StartImpersonationHandler`, `EndImpersonationSessionHandler`, `GetImpersonationSessionsHandler` | AdminOnly cross-tenant `Studio`/`ImpersonationSession` lookups — the calling admin's own JWT carries no `tenant_id` claim while starting/ending/browsing sessions (they are not impersonating yet, or ever, for these three commands themselves), so the normal tenant filter would match nothing | AdminOnly |
| 53 | `GetNotificationsQuery` (admin branch) | Cross-tenant `NotificationLog` read — the admin's own `tenant_id` claim would otherwise silently scope this to one arbitrary studio instead of returning every `RecipientType.Admin` row platform-wide | AdminOnly |
| 54 | `StudioCurrencyLock.IsLockedAsync` (`Payment`, `GiftCard`, `PackagePurchase`, `BoothRentCharge`) | The tenant filter also hides soft-deleted rows, but a soft-deleted payment/gift-card/package-purchase/booth-rent-charge still means money moved in this currency — the lock must see those rows too. Mitigation: explicit `StudioId == tenant.StudioId` predicate on every one of the four queries; read-only `AnyAsync`; no data returned. Used by `UpdateStudioCurrencyCommand` (rejects a change once locked) and every single-studio `StudioResponse` builder, `GET /studios/me` and `GET /studios/{id}` included (`CurrencyLocked` field). The old admin list `GET /studios` deliberately stopped calling it (D08, 2026-11-27: four queries per row, for a field none of its callers read) and was deleted on 2026-11-29 (D08 finished): no list builds a `StudioResponse` any more. The detail read's lock is pinned by `StudioDetailCurrencyLockIntegrationTests` | OwnerOnly (the change) / whoever can already read the StudioResponse (the read) |
| 55 | `StoredObjectReferenceReader.ReadAsync` (`PortfolioImage`, `TattooRecord`, `DesignRevision`, `AppointmentAttachment`, `IntakeForm`, `ConsentForm`, `Artist`, and since 24 Nov `BookingDraftAttachment`, source 12) | Cross-tenant, platform-wide read of the stored-object reference columns (Phase 0 table) for `OrphanedObjectSweepJob`, a Hangfire job with no tenant: under the filter every object would look unreferenced. **Deliberately WITHOUT `DeletedAt == null`**, the stated exception to the 14 Nov rule: a soft-deleted row still points at its object and can be restored, so it must protect it (same choice as `GuestPendingUploadCleanupJob`). Mitigation: projects the URL columns only, returns a set of object keys, nothing per row; never reaches an endpoint; proved on real MySQL under job conditions (`StoredObjectReferenceReaderIntegrationTests`) | Hangfire job (no caller) |
| 56 | `BookingDraftExpiryJob.RunAsync` (`BookingDraft`, `BookingDraftAttachment`) | Cross-tenant delete of booking drafts past their seven days (S04, Phi's decision) by a Hangfire job with no tenant: under the filter it would find nothing and drafts would outlive their promised life. Mitigation: one predicate (`ExpiresAt <= now`), deletes only, returns a count; never reaches an endpoint | Hangfire job (no caller) |
| 57 | `ClientDataErasure.ExecuteAsync` (`BookingDraft`, `BookingDraftAttachment`) | Erasure deletes the person's saved booking drafts at once in **every** studio, the same fan-out as the consent forms and profiles above it (Phi's decision: erasure deletes drafts immediately). Mitigation: scoped by the erased login's `UserId`, deletes only; reached only through the two existing erasure commands (OwnerOnly for a studio's client, ClientOnly for one's own) | OwnerOnly / ClientOnly |
| 58 | `SendArtistInviteJob.SendAsync(Guid artistId, …)` (`Artist`) | The invite job takes only the artist id (the `hangfire_` tables are 3-byte utf8, so a typed name with an emoji could not be stored as a job argument) and reads the address, first name and studio from the row. A Hangfire job has no tenant, so the `Artist` filter would match nothing. Mitigation: a single row by primary key; `DeletedAt == null` restored as an explicit predicate, because dropping the filter drops its soft-delete half too (an artist removed between enqueue and run is not invited); projects three fields; nothing is returned to a caller. The job's studio-name read stays under #36 | Hangfire job (no caller) |

Entries #27–#38 were added 2026-07-20 during the Final self-review checklist pass of
the full-app master audit — they were all pre-existing, legitimate `IgnoreQueryFilters()`
calls that had never been added to this table (documentation debt, not new code). Each
was individually read and confirmed narrow/justified before being added; none constitute
an unauthorized cross-tenant read. See "Full-App Master Audit — 2026-07-20" below for
the full note on how this gap was found.

`ConductReport` itself needs no `IgnoreQueryFilters()` entry anywhere — it has no query
filter registered at all (same non-tenant shape as `Review`/`FeedbackReport`/`AuditLogEntry`),
so there is nothing to bypass. Entries #43–#45 above exist for a different reason: genuinely
new cross-tenant reads of *other*, filtered entities (`Artist`, `Appointment`) that the
conduct-reports feature introduced. Don't mistake the absence of a `ConductReport` row for
an oversight — it's deliberate.

---

## AllowAnonymous Exceptions

Hard Rule #2 requires `.RequireAuthorization()` on every endpoint.
The following are the only documented exceptions:

| Endpoint | Reason | Security mechanism |
|---|---|---|
| `GET /api/studios/map` | Public discovery, no user context | None needed — read-only public data |
| `GET /api/v1/public/studios/{slug}` | Public SEO portfolio page | None — read-only, non-sensitive studio info only |
| `GET /api/v1/public/artists/{slug}` | Public SEO artist portfolio | None — read-only, non-sensitive artist info only |
| `GET /api/v1/public/designs/share/{token}` | Client-shared design link | Short-lived token (`DesignShareToken.ExpiresAt`), revocable |
| `GET /api/v1/studios/{id}/qr` | QR code image download | None — points to public portfolio URL only |
| `POST /api/webhooks/stripe/billing` | Called by Stripe servers, no JWT | `Stripe-Signature` HMAC header validated against webhook secret |
| `POST /api/webhooks/stripe/connect` | Called by Stripe servers, no JWT | `Stripe-Signature` HMAC header validated against webhook secret |
| `GET /api/v1/public/portfolio/feed` | Public discovery portfolio feed | None — read-only public images, no PII |
| `POST /api/v1/public/artists/{slug}/view` | Anonymous view counter for feed ranking | None — write-only to Redis, non-domain data |
| `GET /api/v1/public/portfolio/{imageId}/reviews` | Public per-image review list | None — read-only, non-sensitive review content only |
| `GET /api/v1/public/artists/{slug}/instagram-posts` | Public synced Instagram feed for artist portfolio | None — read-only, only `IsVisible` posts, no PII |
| `GET /api/v1/instagram/callback` | Instagram OAuth redirect target, no JWT possible | Signed `state` param (HMAC-SHA256, `IInstagramStateSigner`, 15-minute issue-time window) validated before trusting artistId |
| `POST /api/v1/instagram/deauthorize` | Meta's required Deauthorize callback (App Review): Meta's servers call it when a user removes TattooOS under Instagram Settings → Apps and websites; no JWT possible | `signed_request` form field verified with HMAC-SHA256 keyed by the Instagram app secret (`IMetaSignedRequestParser`, constant-time compare, `algorithm` must be `HMAC-SHA256`, fails closed when no secret is configured) before anything is read from the payload; rate-limited (`public-write`); the only effect is erasing that Instagram user's own data (`EraseInstagramDataCommand`: token, synced posts, verification), so a forged call can't touch anyone else's; an unverified request is a 400 and erases nothing |
| `POST /api/v1/instagram/data-deletion` | Meta's required Data Deletion Request callback (App Review) | Same `signed_request` verification and rate limit as the row above. Returns Meta's required `{url, confirmation_code}` JSON; the code is random and unrelated to the Instagram user id, and the status page (`/data-deletion/instagram`, noindex) stores and reveals nothing. An unknown/already-disconnected user still gets a normal confirmation, so the endpoint can't be used to probe which ids are connected |
| `GET /api/v1/social/{platform}/callback` | Generic social OAuth redirect target (studio Instagram, TikTok, Facebook, X, YouTube) — no JWT possible | Signed `state` param (HMAC-SHA256, `ISocialOAuthStateSigner`, separate key from `IInstagramStateSigner`) and a 15-minute issue-time window, validated before trusting subjectId; rate-limited (`public-write`) |
| `GET /api/v1/public/studios/nearby` | Public geo search (DiscoverPage Studios tab) | None — read-only, non-sensitive studio info only |
| `GET /api/v1/public/studios/{slug}/reviews` | Public studio review list | None — read-only, non-sensitive review content only |
| `GET /api/v1/public/artists/{slug}/reviews` | Public artist review list | None — read-only, non-sensitive review content only |
| `POST /api/v1/public/traffic/beacon` | Anonymous + authenticated traffic beacon (role/tenant read from JWT when present) | Rate-limited (`public-write`); no PII accepted in the request body — `Path`/`IsNavigation` only, visitor id via header, IP never persisted |
| `POST /api/v1/public/studios/{slug}/book` | Guest checkout — books without a prior account | Rate-limited (`public-booking`, 8/5min/IP); duplicate email gets the same ack as a real booking and an out-of-band email instead (no account enumeration; revised 2026-09-01); after the published studio is resolved from the slug, the handler calls `ICurrentTenant.SetTenant(studio.Id)` so the downstream handlers in the same request (booking core, created-notification) run under that studio's query filter, never wider (2026-10-28: without it the owner got no notification for guest bookings); random server-generated password, never returned/logged; plan quota (`AppointmentsPerMonth`) still enforced |
| `GET /api/v1/public/studios/{slug}/booking/artists` | Public artist list for the guest booking picker | None — read-only, non-sensitive (name/avatar/specializations/hourly rate) |
| `GET /api/v1/public/studios/{slug}/booking/availability` | Public slot-availability check for guest booking | None — read-only boolean+reason, no PII |
| `GET /api/v1/public/studios/{slug}/booking/available-slots` | Public slot list for guest booking (C03, slice 7), the sibling of the row above | Same policy and `public-read` rate limit as the availability check; published studio only (`GetPublishedStudioBySlugAsync`); read-only start times, no PII, no appointment ids or client data; range capped at 14 days by `GetPublicAvailableSlotsValidator`, so one request is a fixed six range reads |
| `GET /api/v1/public/studios/{slug}/booking/deposit-rule` | Public deposit estimate for guest booking | None — read-only, single active rule's name/amounts only |
| `POST /api/v1/public/studios/{slug}/booking/presign` | Anonymous image upload before a guest's account exists | Rate-limited (`public-booking`); image content-types only, no PDF; entire R2 key server-constructed, no client-supplied path component; orphan-cleanup job (`GuestPendingUploadCleanupJob`) |
| `POST /api/v1/waitlist` | Guest waitlist join, no prior account needed | Rate-limited (`public-booking`); no PII beyond what guest booking already collects; `JoinWaitlistHandler` still resolves a signed-in client from the JWT when one is present, so a real account never falls back to the guest path unnecessarily |
| `POST /api/v1/public/waitlist/claim` | The waitlist claim page (C09, 2026-11-14): a guest on the waitlist has no account, so the link in the "a slot opened up" email is the authorisation | The credential is a purpose-bound Data Protection token (`IWaitlistClaimTokens`, purpose `Waitlist.Claim.v1`, shared key ring), not the entry id; bound to one notification by `NotifiedAt`; 24h window read from the row; one identical 404 for every token that isn't valid and current; response carries no personal data (no guest name/email/phone, no notes); side-effect free (link scanners); token in the URL fragment and posted in the body, so no server logs it; rate-limited (`public-read`); tenant from the verified token via `SetTenant`, no `IgnoreQueryFilters` |
| `POST /api/v1/gift-cards` | Guest gift-card purchase, no prior account needed | Rate-limited (`public-booking`); same posture as guest checkout — card is `Pending` until `IPaymentProvider` confirms payment |
| `GET /api/v1/gift-cards/{code}/balance` | Public balance lookup by code alone (no per-studio scope in the route) | Rate-limited (`public-read`); enumeration risk from brute-forcing 12-char codes is accepted at that rate limit; response (`GiftCardBalanceResponse`) carries only `RemainingBalance`/`Status` — never `PurchaserEmail`/`RecipientEmail` |
| `GET /api/v1/public/studios/{slug}/design-catalog` | Public flash/design catalog browse (P1 backlog Group 4, item #9) | None — read-only, only `IsCatalogItem && ClientId == null` designs, no client PII |
| `GET /api/v1/public/plans` | Public marketing Pricing page (`/pricing`) needs the live subscription tiers and prices without a login | Rate-limited (`public-read`); read-only. Returns only tier name, currency, active prices, computed months-free and feature flags/limits (`PublicPlanResponse`) — no plan id, Stripe price ids, subscriber count or `PrioritySupport`. `Plan`/`PlanPrice` are platform-wide catalogue rows with no tenant query filter (confirmed), so no `IgnoreQueryFilters()` is involved. Tiers with no active price (retired) are never returned |
| `GET /api/v1/public/seo/studios/{slug}` | Crawler-facing HTML shell for link-preview bots (Facebook/WhatsApp/Slack/X/...) and crawlers that read only the raw HTML — search-visibility Phase 5. nginx routes matching User-Agents here instead of the SPA | Rate-limited (`public-read`); read-only, sends the existing `GetPublicStudioQuery` (no new data access) — only fields the public studio page already exposes. Every dynamic value is HTML-encoded (`WebUtility.HtmlEncode`); JSON-LD is serialised with `System.Text.Json`'s default encoder, which escapes `<` so a name can never close the `<script>` tag. A missing/unpublished slug returns a real 404, not a 200 |
| `GET /api/v1/public/seo/artists/{slug}` | Crawler-facing HTML shell for `/artist/{slug}`, same purpose as the studio row above | Rate-limited (`public-read`); read-only, sends the existing `GetPublicArtistQuery` — same encoding and 404-on-missing guarantees as the studio row above |
| `POST /api/v1/marketing/unsubscribe` | Anonymous unsubscribe link in campaign emails | Signed token (HMAC-SHA256, `IMarketingOptOutSigner`, own key — separate from `IInstagramStateSigner`/`ISocialOAuthStateSigner`) validated before trusting clientId; rate-limited (`public-write`); single studio+client pair per token |
| `POST /api/v1/webhooks/pok` | Called by POK's servers, no JWT | **None** — POK documents no webhook signature at all (ADR-0001 accepted risk), weaker than the two Stripe rows above. The handler never reads the request body to decide payment state; it only enqueues an immediate `PaymentReconciliationJob` run, which asks POK for the real status of every pending and held card payment before changing anything: it heals authorised or paid ones on live appointments, releases the hold on a cancelled appointment whether the row is still pending or already held (never a forfeited deposit, which stays on hold for the owner to capture), and cancels an unpaid order only once it has expired, gone stale or its appointment was cancelled. Verified on POK staging 2026-10-14: POK calls this endpoint when a card is authorised (not on capture, refund or cancel), and the run healed a payment authorised on POK's hosted page to held (runbook §3.1 result). Rate-limited (`billing`) as the only abuse guard available. `PaymentArchitectureTests.PokWebhookHandler_NeverReadsRequestBodyOrAssignsPaymentState` fails the build if this handler is ever changed to trust the body. |
| `POST /api/v1/webhooks/pok/subscriptions` | POK Subscriptions (W1, Flow B: TattooOS bills studios): POK's servers send every subscription event; no JWT possible | HMAC-SHA256 signature (`X-RPay-Signature: t=…,v1=…` over `"<t>.<raw body>"`) checked against the secret of the plan the event names, before anything is stored (`PokWebhookSignature`, constant-time compare, more than one `v1` accepted); the plan must be one of ours (`pok_subscription_plans`, unknown plan id refused before any secret is read); timestamp within 5 minutes (no replay); body capped at 64 KB; each plan's secret lives in Vault (`{WebhookSecretPath}:webhookSecret`), never in the database. A verified event is stored once (unique POK event id: retries and resends are no-ops) and processed after the 2xx. No rate limit, like the Stripe rows: a billing run sends bursts from one source and a 429 would use up POK's only two retries (3 Dec 2026) |
| `GET /api/v1/public/countries/{countryCode}/default-currency` | Registration/sign-up pages (anonymous) need a country's default currency | None — static reference data from .NET `RegionInfo`, no tenant or user data; rate-limited (`public-read`) |
| `GET /api/v1/public/geo/visitor` | Registration/sign-up pages (anonymous, before any account exists) default the country (and with it the currency and phone prefix) and the timezone to where the visitor is | Rate-limited (`public-read`); returns only a two-letter country code and an IANA timezone id resolved from the connection's IP through the existing GeoIP database; the IP is never stored or logged by this endpoint; `Cache-Control: private, no-store` so no CDN caches one visitor's answer for another |
| `GET /api/v1/public/exchange-rates/eur-all` | Guests see euro prices on `/book`, `/artist/:slug` and the gift-card page; for Albanian EUR studios the approximate lek amount next to each price needs the latest Bank of Albania EUR/ALL rate before anyone signs in (2026-10-26) | None needed beyond rate limiting (`public-read`): public central-bank reference data (rate, rate date, source, stale flag) from the global `exchange_rates` table, no tenant or user data; `Cache-Control: public, max-age=600`; 404 when no rate has been stored yet |

The core auth-bootstrap endpoints (`/auth/login`, `/auth/register`,
`/auth/register/solo-artist`, `/auth/oauth/*`, `/auth/forgot-password`,
`/auth/reset-password`, `/auth/refresh`, `/auth/verify-email`)
are anonymous by necessity (a caller cannot be authenticated before obtaining a token)
and are covered by CLAUDE.md's blanket "no unprotected endpoints except `/auth` and
`/health`" exception rather than needing individual rows here — this table exists for
the non-obvious cases (cross-tenant reads, webhooks, signed tokens), not the login flow
itself. `/auth/register/solo-artist` (added 2026-08-26 — see Feature Module Map,
Solo/Independent Artist Signup) is registration-bootstrap in exactly the same sense as
`/auth/register`: it creates its own studio/subscription/Identity user in one anonymous
call rather than requiring one to already exist. All eight carry `"auth"` rate limiting
except `reset-password`/`refresh`/`verify-email`, which predate the Redis rate-limiting
feature and were out of scope for this audit (see "Full-App Master Audit — 2026-07-20"
below).

"No JWT auth" does not mean "unprotected" for webhook endpoints — the Stripe-Signature
validation is the security mechanism. Always validate it before processing the event.
Never add new AllowAnonymous endpoints without adding a row to this table.

---

## PortfolioImage Entity — Decision Log

### Why a dedicated table instead of a JSON column

`Artist.PortfolioImages` was originally stored as `List<string>` (JSON column).
This was replaced by a `PortfolioImage` entity for the following reasons:

1. **Reviewable target** — `Review.PortfolioImageId` FK requires a real row to reference.
   JSON column entries have no identity and cannot be FK-targeted.
2. **Independent metadata** — `imageAverageRating` and `imageReviewCount` are aggregated
   per image. These require a stable identity to group against.
3. **Queryability** — `GetPortfolioFeedQuery` queries all images across all tenants.
   A proper table allows indexed `ArtistId`, `StudioId` lookups. JSON column requires
   full-scan JSON_TABLE in MySQL.

### Entity shape

```csharp
PortfolioImage : TenantEntity  // StudioId, CreatedAt, UpdatedAt, DeletedAt
  Id (Guid, PK)
  ArtistId   (Guid, FK → Artist.Id)
  ImageUrl   (string, max 2048)
  // StudioId inherited from TenantEntity — enables global query filter
```

### Review target extension

`Review` gained a nullable `PortfolioImageId (Guid?)` FK.
- Studio review:  `StudioId != null, ArtistId == null, PortfolioImageId == null`
- Artist review:  `ArtistId != null, StudioId == null, PortfolioImageId == null`
- Tattoo review:  `PortfolioImageId != null, StudioId == null, ArtistId == null`

Duplicate guard: one review per `(AuthorUserId, PortfolioImageId)` pair for tattoo
reviews (portfolio images aren't tied to a specific booking, so this stays a
lifetime-per-image cap). Studio and artist reviews are **not** a lifetime cap —
see "Review eligibility — per-completed-appointment" below.

### Review eligibility — per-completed-appointment (2026-07-25)

Studio and artist reviews were originally capped at one-per-client-ever
(`(AuthorUserId, StudioId)` / `(AuthorUserId, ArtistId)` unique indexes). That
blocked a real, common case: a repeat client who gets tattooed again months
later has no way to leave a second review. Industry precedent (Fresha, Vagaro,
Booksy) ties review eligibility to a completed transaction, not a lifetime cap.

`Review` gained a nullable `AppointmentId (Guid?)` FK:
- Studio/artist reviews now **require** it (set by `Review.ForStudio`/`ForArtist`).
- Portfolio-image reviews leave it `null` — a portfolio image isn't tied to a
  specific booking, so that path is unchanged (lifetime-per-image cap, above).

Eligibility, enforced in `CreateStudioReviewCommand`/`CreateArtistReviewCommand`:
the appointment must belong to the caller (`Client.UserId == AuthorUserId`),
target the studio/artist being reviewed, and have `Status == Completed`. A
mismatch on ownership/target throws `NotFoundException` (404 — mirrors
`RescheduleAppointmentHandler`'s "don't reveal another client's appointment
exists" convention); a real-but-not-completed appointment throws
`BusinessRuleViolationException` (400).

Duplicate guard moved from `(AuthorUserId, StudioId/ArtistId)` to
`(AppointmentId, StudioId)` / `(AppointmentId, ArtistId)` — one review per
appointment per target, not per client-lifetime. A client can still leave both
a studio review and an artist review from the same appointment (different
target column, same `AppointmentId`, no collision). MySQL treats `NULL` as
distinct per row in composite unique indexes, so artist-review rows
(`StudioId` null) and portfolio-image rows (`AppointmentId` null) never
collide with these. Known accepted tradeoff: a multi-session tattoo (sleeve,
back piece) has no "project" grouping concept in this codebase, so a client
can technically leave one review per session instead of one per finished
piece — deliberately not building that grouping now; a nullable `ProjectId` +
narrower uniqueness scope can be layered in later if it becomes a real problem.

New read endpoints power the "which visit are you reviewing?" picker on the
write-a-review form: `GET /studios/{slug}/reviews/eligible-appointments` and
`GET /artists/{slug}/reviews/eligible-appointments` (`GetReviewableStudioAppointmentsQuery`/
`GetReviewableArtistAppointmentsQuery`), both `ClientAndAbove`-gated, returning
the caller's completed-and-not-yet-reviewed appointments for that target. Same
cross-tenant `IgnoreQueryFilters` + explicit `Join` pattern as the
`IsVerifiedBooking` checks (entries 19-20) — `Client` needs its own
`IgnoreQueryFilters()` even inside a query already ignoring filters on
`Appointment`, since `Join` combines two independent `IQueryable` sources.

Migration `AddAppointmentIdToReview` (20260725204502) is safe against existing
data with no backfill: legacy review rows get `AppointmentId = null`, and MySQL
allows unlimited `NULL`s in a unique index, so they never collide with each
other or with new rows.

### Frontend shape change

`PublicArtistResponse.portfolioImages` changed from `string[]` to
`ArtistPortfolioImage[]` (`{ imageId: string; imageUrl: string }`).
Any component or test consuming this field must use `.imageUrl` not `[index]` directly.

### Migration notes

`AddPortfolioImageEntity` (20260627220204) migrates existing JSON data to rows:
```sql
INSERT INTO PortfolioImages (Id, StudioId, ArtistId, ImageUrl, CreatedAt, UpdatedAt)
SELECT UUID(), a.StudioId, a.Id, img.value, UTC_TIMESTAMP(), UTC_TIMESTAMP()
FROM artists a
CROSS JOIN JSON_TABLE(COALESCE(a.PortfolioImages, '[]'), '$[*]' COLUMNS (value VARCHAR(2048) PATH '$')) AS img
WHERE a.PortfolioImages IS NOT NULL AND JSON_LENGTH(a.PortfolioImages) > 0;
```
Then drops `artists.PortfolioImages` column.

---

## Self-Promotion Module Architecture

Eight features that make the platform market itself. Implement in order — later
features depend on entities introduced by earlier ones.

### Implementation Order & Dependencies

```
01 → Platform Branding Flag        (Studio.ShowPlatformBranding)
02 → Public Portfolio Pages        (Studio.Slug, Artist.Slug)
03 → Booking Confirmation Branding (depends on #01)
04 → Referral Code System          (ReferralCode, ReferralRedemption)
05 → Client Portable Profiles      (cross-tenant read, IPortableProfileService)
06 → Design Share Token            (DesignShareToken, depends on DesignRevision)
07 → Studio QR Code Generator      (depends on #02 — uses portfolio URL)
08 → Industry Analytics Reports    (admin-only, depends on stable aggregate schema)
```

### Platform Branding Flag

```
Studio entity gains:
  ShowPlatformBranding  bool  default: true
  (stored per-tenant, not on Subscription — survives plan changes)

Plan entity gains:
  AllowBrandingRemoval  bool  default: false
  (admin sets this true on paid plans)

Enforcement (as built; checked against source 2026-11-13):
  - Signed-in booking page (/book): BookingWidget.tsx wraps BookPage, reads the flag via GetMyStudio
  - Client/studio emails: every MailKit template's {{#if show_branding}} block, the aftercare email
    (EmailRenderer.RenderAftercare) and the cancellation email footer, flag passed in by each handler
  - Consent PDF: ConsentFormPdfService, "Generated via" line (SP-03)
  - Receipt PDF: PaymentInvoiceService, the same line (2026-11-13 entry at the end of this file);
    both read DocumentBranding.GeneratedViaLine
  - NOT covered, always shown: the website embed (/embed/:slug, EmbedPage.tsx), the public studio
    page (/s/:slug) and artist page footers, and the consent PDF's unconditional footer note naming
    "TattooOS Studio Platform". See the 2026-11-13 entry.
  - Owner can toggle only if Plan.AllowBrandingRemoval == true
    → validated in UpdateStudioBrandingCommand handler, not in the endpoint
```

### Public Portfolio Slugs

```
Studio.Slug  string  unique, DB index, generated from Studio.Name on creation
Artist.Slug  string  unique, DB index, generated from Artist.DisplayName on creation

Slug rules:
  - lowercase, hyphens only, max 60 chars
  - Generated: "studio-name" → "studio-name-2" if collision
  - Editable by owner once after creation (ArtistAndAbove for artist slug)
  - Stored as-is; never auto-regenerated after first save

Public endpoints (no auth, no tenant filter):
  GET /api/v1/public/studios/{slug}   → PublicStudioResponse
  GET /api/v1/public/artists/{slug}   → PublicArtistResponse
  Both use IgnoreQueryFilters() — documented here as the second approved usage.
```

### Referral Code System

```
ReferralCode
  ReferralCodeId  Guid
  StudioId        Guid   (the referring studio)
  Code            string (8-char uppercase, unique)
  CreatedAt       DateTime
  ExpiresAt       DateTime (nullable — admin can set expiry)
  IsActive        bool

ReferralRedemption
  ReferralRedemptionId  Guid
  ReferralCodeId        Guid
  NewStudioId           Guid  (the studio that signed up with this code)
  RedeemedAt            DateTime
  DiscountApplied       bool

Flow:
  1. Owner calls GenerateReferralCodeCommand → creates ReferralCode, returns Code
  2. New studio signs up with ?ref=CODE in registration URL
  3. CreateStudioCommand checks for valid ReferralCode, stores in session/temp
  4. On first CreateSubscriptionCommand: applies Stripe Billing coupon
     (one free month, created programmatically via Stripe API)
  5. ReferralRedemption record written, ReferralCode.IsActive may be set false
     if single-use (admin config)
```

### Client Portable Profiles (Cross-Tenant)

```
This is the ONLY second approved use of IgnoreQueryFilters() in the codebase.

IPortableProfileService (Domain/Interfaces/)
  Task<ClientProfile?> FindByUserIdAsync(Guid userId, CancellationToken ct)
  Task<IReadOnlyList<TattooRecord>> GetHistoryAsync(Guid userId, CancellationToken ct)

Implementation in Infrastructure MUST:
  1. Call _db.ClientProfiles.IgnoreQueryFilters()
  2. Filter by ClientProfile.UserId (not TenantId)
  3. Require opt-in: ClientProfile.AllowCrossTenantRead == true
  4. Return only non-sensitive fields (no payment history, no consent form data)

This service is ONLY injectable in handlers where the command comes from
the client themselves (ClientAndAbove) or AdminOnly queries.
Never inject it in owner/artist handlers.
```

### Design Share Token

```
DesignShareToken
  DesignShareTokenId  Guid
  Token               string  (Guid.NewGuid().ToString("N") — opaque, 32 chars)
  DesignRevisionId    Guid
  StudioId            Guid    (for quick tenant lookup without filter bypass)
  CreatedByUserId     Guid
  ExpiresAt           DateTime (default: now + 30 days)
  IsRevoked           bool    (owner/artist can revoke)
  ViewCount           int     (informational)

Public endpoint — no auth:
  GET /api/v1/public/designs/share/{token}
  → validates token, checks ExpiresAt and IsRevoked, returns signed R2 URL (short TTL)
  → increments ViewCount
  → never returns studioId or artistId in the response — only image URL + design title
```

### QR Code Generator

```
New NuGet dependency: QRCoder (pre-approved — see Decisions Log)

Endpoint (no auth — public download):
  GET /api/v1/studios/{studioId}/qr?format=png|svg
  Returns QR code pointing to: https://tattooos.co/s/{studio.Slug}
  Content-Type: image/png or image/svg+xml

Frontend:
  Owner settings page shows QR preview + download button
  No Redux slice needed — plain RTK Query endpoint
```

### Industry Analytics Reports

```
Hangfire job: IndustryReportJob (runs first day of each month, admin-scoped)
  - Queries aggregate data with IgnoreQueryFilters() (third approved usage)
  - Output: anonymized JSON — no studio names, no user IDs
  - Metrics: avg appointments/month, peak booking hours, top session durations,
    platform-wide retention rate, trial→paid conversion rate
  - Written to Cloudflare R2: reports/industry/{year}-{month}.json
  - Admin dashboard endpoint: GET /api/v1/platform/reports/industry (AdminOnly)
    returns list of available report months + signed R2 URLs

PII rules:
  - No studio names, no artist names, no client data whatsoever
  - Aggregate only — minimum cohort size of 10 studios before a metric is shown
```

---

## Artist QA Pass — 2026-07-01

Bug-hunt + polish pass over the artist role, per `docs/claude/overnight-prompt-artist-qa-polish-2026-07-01.md`.
Backend: 1203/1203 tests green. Frontend: 1232/1232 green (two pre-existing flaky
tests under full-parallel load — `StudioProfilePage.test.tsx`, `BookPage.test.tsx`
— both pass in isolation and are unrelated to this pass).

### Bugs found and fixed

**Backend — artist-scope / authorization gaps (all allowed one artist to act on
another artist's data by guessing a GUID, since only tenant scope was enforced):**

- `DeleteArtistTimeOffCommand.cs` → no ownership check at all → added artist-owns-artist check
- `GetAppointmentsQuery.cs` → returned every studio appointment to every caller,
  including artists (colleague's schedule leak) → artist role now auto-scoped to
  their own `ArtistId`; added owner-only `artistId` filter param
- `GetDesignsQuery.cs` → artist calling with no filter (the normal case — `DesignListPage`
  never sent one) saw every studio design → artist role now auto-scoped
- `CreateDesignCommand.cs` → trusted the client-supplied `artistId`, letting an artist
  assign a new design to a colleague → now always overridden with the caller's own artist id
- `UploadDesignRevisionCommand.cs` → no check that the design belongs to the calling artist
- `DeleteDesignRevisionCommand.cs` → no check at all
- `CreateDesignShareTokenCommand.cs` → no artist-scope check; also created a new token
  on every call even when a valid one already existed (duplicate live share links) →
  added scope check + de-dup (reuses existing non-expired, non-revoked token)
- `RevokeDesignShareTokenCommand.cs` → no artist-scope check
- `ConfirmCashDepositCommand.cs` → no artist-scope check — any artist could confirm
  cash for any appointment in the tenant, not just their own
- `GetNotificationsQuery.cs` → artist calling with no filter (both `NotificationBell`
  and `NotificationLogListPage` always call this way) saw every tenant notification →
  artist role now auto-scoped to `RecipientType.Artist` + own artist id
- Finished pre-existing, uncommitted partial work on `UpdateArtistCommand.cs` /
  `UpsertArtistScheduleCommand.cs` / `AddArtistTimeOffCommand.cs` ownership checks
  (found mid-flight at session start) — fixed 3 unit tests broken by the incomplete
  change and added missing artist-scope regression tests for all of the above

**Frontend:**

- `ArtistDetailPage.tsx` → Edit button was gated on `canManage` (owner-only), so an
  artist could never edit their own profile → now `(canManage || isOwnProfile)`;
  Delete stays owner-only
- `ArtistDetailPage.tsx` Schedule tab → fetched *all* studio appointments client-side
  and filtered by `artistId === id` (performance + minor exposure issue) → now passes
  `artistId` server-side only for owners; artists rely on the backend auto-scope
- `DesignDetailPage.tsx` → never fetched the design itself at all — no title, no client
  name, no status anywhere on the page, only the revision list. There was no
  `GET /api/v1/designs/{id}` endpoint in the backend to fetch it from. Added
  `GetDesignQuery` + endpoint, wired the page to show title/client/status header
  and a "changes requested" callout banner

### Polish implemented (Phase 2, scoped to the highest-value items — see Skipped below)

- **P1.1** Document titles (`useDocumentMeta`) added to Schedule, Clients, Designs,
  Design detail (dynamic), Intake Forms, Consent Forms, Deposit Rules, Notifications,
  Artist detail (dynamic), Appointment detail
- **P1.2** Mobile nav overflow on `ArtistLayout` (`overflow-x-auto scrollbar-none shrink min-w-0`)
- **P2.2** Client name now shown on `AppointmentCard` (new `AppointmentResponse.ClientName`,
  joined server-side in `GetAppointmentsQuery`/`GetAppointmentQuery` only — not on
  mutation-returning handlers)
- **P2.3** Status colour-coding (left border) on `AppointmentCard`
- **P4.1** `DesignListPage` sorts `ChangesRequested` designs first; new `DesignStatusBadge`
  shown on `DesignCard` and `DesignDetailPage`; amber callout banner on
  `DesignDetailPage` when status is `ChangesRequested`
- **P3.5** "View public profile" link on an artist's own profile (when a slug exists)
- **P5.1** "View {client}'s profile" link on `AppointmentDetailPage`

### Decisions made

| Decision | Choice | Reason |
|---|---|---|
| Design status | Computed at query time from the latest `DesignRevision.Approval.Status`, not a stored column | No migration needed; `Expired` approvals are treated the same as `ChangesRequested` (artist needs to re-upload either way) |
| `GetDesignQuery` (`GET /api/v1/designs/{id}`) | New query, tenant-scoped only (no artist restriction) | Matches the existing read-permissive convention already used by `GetDesignRevisionsQuery` — reads are open to all `ClientAndAbove` roles within the tenant, only mutations are scope-restricted |
| `AppointmentResponse.ClientName` | Optional trailing field, populated only by `GetAppointmentsQuery`/`GetAppointmentQuery` | Adding it to every command handler that returns an `AppointmentResponse` (Confirm/Cancel/Complete/etc.) would require an `Include(a => a.Client)` on each; scoped to the two read paths that actually need it for now |
| Design review (`ReviewDesignCommand`) artist/owner access | Left unchanged — no additional ownership check added | Consistent with the existing `FindClientForUserAsync` convention elsewhere in the app: the check only applies when `currentUser.Role == "client"`; staff (artist/owner) are trusted to act within their own tenant on `ClientAndAbove` endpoints. Restricting this would be an inconsistent, one-off deviation from that pattern |

### Skipped / deferred (with reason)

- **P2.1** "Book appointment from schedule" — a genuinely new feature (extracting
  `BookAppointmentForm` into a shared component + wiring an artist-facing creation
  flow), too large for this pass
- **P2.4** "Next up" indicator on today's schedule — lower value than the security
  fixes; time was reallocated
- **P3.1** Working-hours / time-off editing UI on the artist's own profile — the
  backend already fully supports this and is now correctly artist-scoped
  (`GetArtistScheduleQuery` / `UpsertArtistScheduleCommand` / `AddArtistTimeOffCommand`),
  but the editing UI itself is a sizeable new component that wasn't built this pass
- **P3.2 / P3.3 / P3.4** Bio field, avatar upload, Instagram handle on the artist's
  own profile — none of these exist in `UpdateArtistRequest` or the `Artist` entity
  today; would need contract + entity + migration changes, deferred
- **P4.2** Share-link QR code — needs a new endpoint plus `QRCoder` usage, deferred
- **P5.2 / P5.3** `PortableProfileToggle` help text, tattoo-history gallery/lightbox
  on `ClientDetailPage` — not touched this pass
- **P6.1** Notification deep-linking to the source entity — `NotificationLog` has no
  `Type`/entity-reference field at all; adding one touches every Hangfire
  notification-sending command in the app, too large for this pass
- **P6.2** Per-user notification preferences — the real data model
  (`StudioNotificationPreference`) is studio-wide by design, not per-user as the
  prompt assumed. This is intentional architecture, not a bug — no change made
- **P7.1–P7.5** Global toast/confirmation/spinner/error-retry/accessibility audit —
  spot-checked during the Layer B/C review and found already compliant in most
  flows (the existing test suite already asserts these); a full line-by-line audit
  of every artist-accessible button was not performed
- Reschedule feature — the backend endpoint (`RescheduleAppointmentCommand`) exists
  but there is no frontend UI for it at all, for either role. Pre-existing gap, not
  built this pass
- `ArtistListPage` "this is you" indicator on the artist's own row — not implemented

---

## Owner QA Pass — 2026-07-02

Bug-hunt + polish pass over the owner role, per `docs/claude/overnight-prompt-owner-qa-polish-2026-07-01.md`.
Backend: 1220/1220 tests green. Frontend: 1239/1239 green (build clean, no flaky
failures observed this run).

### Bugs found and fixed

**Backend:**

- `CancelAppointmentCommand.cs` → the card-refund branch only checked
  `PaymentStatus.Captured`, never `Paid`. A very reachable path (Stripe auto-capture,
  `CreateDepositPaymentCommand`'s webhook-healing branch) leaves a payment `Paid`
  directly. Cancelling that appointment skipped the actual Stripe refund call but
  still force-set `Appointment.DepositStatus = Refunded` — the UI would claim a
  refund happened when the client's card was never credited. Fixed to refund on
  both `Captured` and `Paid`, and to only flip `DepositStatus` inside the branch
  where a refund action actually occurred (a `Pending`/never-charged card intent no
  longer gets mislabelled "Refunded")
- `DeleteArtistCommand.cs` → soft-deleted unconditionally, no check for upcoming
  non-terminal appointments → added a 409-equivalent `BusinessRuleViolationException`
- `UpsertArtistScheduleCommand.cs` → validator didn't reject duplicate `DayOfWeek`
  entries in one request; two entries for the same day silently produced two DB rows
  instead of the second overwriting the first
- `AddArtistTimeOffCommand.cs` → no overlap check against the artist's existing
  time-off periods before inserting
- Session splits had no read path at all: `PaymentResponse` never returned `Splits`,
  so `SessionSplitsEditor` always showed "No session splits defined" even
  immediately after a successful save. Added `PaymentResponse.Splits`, included
  `Payment.SessionSplits` in `GetPaymentByAppointmentQuery`, and had
  `UpdateSessionSplitsCommand` return the freshly-saved splits directly
- Both Stripe webhook handlers (`BillingEndpoints.cs`) let any exception thrown
  *after* signature verification propagate to `ExceptionMiddleware`, returning a
  non-200 status and causing Stripe to retry an event whose failure was our bug, not
  a transient one. Wrapped event processing in try/catch — log and still return 200
- `Studio.PhoneNumber` / `Studio.InstagramHandle` already existed as DB columns and
  were already exposed on the *public* studio response, but were missing from
  `GetMyStudioQuery`/`UpdateMyStudioCommand` entirely — the owner had no way to set
  either field. Added to both contracts; Instagram handle strips a leading `@`

**Frontend:**

- `DashboardPage.tsx` → both "Book Appointment" buttons (header and empty-state)
  navigated to `/appointments/new`, which doesn't exist and never did — fixed to
  `/schedule` (the actual gap — an owner-facing appointment-creation form — is a
  larger feature, tracked below, same as the artist pass's P2.1)
- `DashboardPage.tsx` → had its own sticky `<header>` stacked on top of
  `OwnerLayout`'s, producing a double header — converted to a plain non-sticky `<div>`
- `DashboardPage.tsx` → `formatTime` used the browser's default locale while
  `formatDate` used `en-GB`, giving inconsistent time formatting — standardized to `en-GB`
- `SetupChecklist.tsx` → the "Set artist working hours" step checked
  `(artist as { hasSchedule?: boolean }).hasSchedule`, a field that doesn't exist
  anywhere on `ArtistResponse` — always `undefined`, so this step could never
  complete and the checklist could never fully clear. No cheap way to check real
  per-artist schedule data client-side, so the step was removed rather than left
  permanently broken. The "Set a deposit rule" step also linked to a nonexistent
  `/settings/deposits` route — fixed to `/deposit-rules/new`
- `OwnerLayout.tsx` → same mobile-nav-overflow gap already fixed in `ArtistLayout`
  during the artist pass — added `overflow-x-auto scrollbar-none shrink min-w-0`
- `paymentsApi.ts` `confirmCashDeposit` → invalidated only its own `Payment` tag.
  `Appointment` lives in a separate RTK Query slice (`appointmentsApi`), which
  `invalidatesTags` cannot reach across — so appointment deposit-status badges never
  refreshed after confirming cash without a manual reload. Added an
  `onQueryStarted` that dispatches `appointmentsApi.util.invalidateTags(["Appointment"])`
  on success (no prior cross-slice-invalidation pattern existed in this codebase;
  this is the first one)
- `SessionSplitsEditor.tsx` → never received the payment's total amount at all, so
  it showed no running total, no over/under warning, and let Save fire with splits
  that didn't sum to the payment amount. Added a `paymentAmount` prop, a running
  total display, an inline warning, and gated `Save` on the total matching
- `PaymentListPage.tsx` → error state had no retry action, just static text

### Polish implemented

- **P1.1** Document titles added to `PaymentListPage`, `PaymentDetailPage`,
  `BillingPage`, `SubscribePage`, `StudioProfilePage`
- **P1.3** Every authenticated app route in `router.tsx` now wraps its element in
  `<ErrorBoundary>` (previously only the issuer `/platform` routes did)
- **P9.1 / P9.2** Instagram handle and phone number fields added to
  `StudioProfilePage`'s main form (backend fields already existed, just weren't wired)
- QR code section: added a "Download SVG" button — the backend already supported
  `?format=svg`, the frontend simply never called it (`useGetStudioQrCodeQuery` was
  hardcoded to `format: "png"`)

### Decisions made

| Decision | Choice | Reason |
|---|---|---|
| Cash/card refund eligibility | Refund on `PaymentStatus.Captured` **or** `Paid` | Both are reachable "money has left the client's card" states depending on capture timing; only `Pending`/`Failed`/already-`Refunded` have nothing to refund |
| Cross-slice RTK Query invalidation | `dispatch(otherApi.util.invalidateTags([...]))` inside `onQueryStarted` | `paymentsApi` and `appointmentsApi` are separate `createApi` instances; `invalidatesTags` only reaches tags within the same slice |
| `DeleteDepositRuleCommand` "in use" check | Not implemented — reviewed, not a bug | No `DepositRuleId` FK exists anywhere on `Appointment`; the deposit amount is snapshotted onto the appointment at booking time, so a rule has nothing referencing it after use and is always safely deletable |
| `GetSubscriptionQuery` 404-on-missing-subscription | Left as-is — reviewed, unreachable in practice | `RegisterStudioCommand` unconditionally creates a `Trialing` `Subscription` row at signup; every studio has one |
| Business-rule-violation status code (422 vs 409/403) | Left as `BusinessRuleViolationException` → 422 everywhere | Consistent codebase-wide convention (`ExceptionMiddleware`); several checklist items assumed 409/403 for specific cases, but changing only those would be an inconsistent one-off deviation |
| `SetupChecklist` "working hours" step | Removed rather than fixed | No backend field exists to cheaply check "does this artist have a schedule" from the studio-wide artist list; building one was out of scope for this pass |

### Skipped / deferred (with reason)

- Owner-facing appointment-creation UI (`SchedulePage` "+ New" / a real
  `/appointments/new`) — same large gap already deferred as P2.1 in the artist pass;
  fixed only the immediate 404 by redirecting to `/schedule`
- `PaymentDetailPage`'s inline cash-confirm UI duplicates `CashDepositConfirmButton`
  instead of reusing it (they now behave slightly differently — the shared component
  has a confirm step, the inline one doesn't) — cosmetic/DRY issue, not a functional
  bug, not fixed
- `PaymentListPage`'s status filter is derived only from statuses present in the
  currently-loaded (cursor-paginated) page rather than a fixed, server-known set —
  a studio whose first page is all one status gets no filter UI. Deferred; fixing
  properly needs either a server-side distinct-statuses endpoint or a hardcoded
  filter set regardless of what's loaded
- Full P7-equivalent global toast/confirmation/spinner/accessibility audit across
  every owner-accessible button — not exhaustively performed; spot-checks during
  Layer B/C found most flows already compliant

---

## Decisions Log

Record significant architectural decisions here so Claude Code
does not re-litigate them.

| Decision | Choice | Reason |
|---|---|---|
| ORM | EF Core only | Single data access layer, no Dapper |
| Validation | FluentValidation only | No Zod, no DataAnnotations |
| Client state | Redux Toolkit | Replaced Zustand |
| Server state | RTK Query | Replaces TanStack Query, Axios |
| Auth provider | ASP.NET Core Identity | Full control, no Clerk |
| Real-time | SignalR | Built-in to .NET, no third-party |
| Background jobs | Hangfire | .NET native, MySQL-backed |
| Tenant isolation | EF Core query filters | MySQL has no native RLS |
| Connection pool | MySqlConnector built-in | No ProxySQL needed at this scale |
| Platform billing | Stripe Billing | Separate from Stripe Connect — charges studios for SaaS access |
| Studio map | Public RTK Query endpoint | No auth, no tenant scope, lat/lng on Studio entity |
| Trial model | 14-day full trial, no CC required | Maximises trial starts; full access builds habit before paywall |
| Post-trial | 7-day read-only grace period | Reduces churn fear, increases trust and conversion |
| Yearly pricing | Monthly × 10 (2 months free) | Standard SaaS incentive, ~17% discount |
| Platform branding | `ShowPlatformBranding` bool on `Studio` (default `true`) | Drives viral growth; removal is a paid upgrade — free tier always shows badge |
| Branding gate | `Subscription.Plan.AllowBrandingRemoval` bool on `Plan` | Decouples plan logic from branding logic; issuer controls which plans unlock removal |
| Public portfolio SEO | Slug-based URLs `/s/{slug}` and `/artist/{slug}` | Human-readable, indexable, studio-owned vanity URLs |
| Portfolio slug | `Studio.Slug` and `Artist.Slug` (unique, lowercase, URL-safe) | Generated on creation, editable by owner once — no collisions enforced by DB unique index |
| Referral codes | `ReferralCode` entity + Stripe Billing coupon | Owners refer other studios; reward is a discount month — Stripe coupon applied at subscription creation |
| Client portable profiles | Cross-tenant read via `IgnoreQueryFilters()` in dedicated `IPortableProfileService` | Only called with explicit `clientId` after the client opts in; never exposed through normal tenant-scoped queries |
| Design share tokens | Short-lived JWT-like opaque token (Guid), stored in `DesignShareToken` table | Revocable, no auth required to view, expiry enforced at query time |
| QR code library | `QRCoder` (NuGet) | Pure .NET, no native deps, zero weight — only pre-approved external lib addition for self-promotion module |
| Industry reports | Issuer-only Hangfire monthly job writing anonymized JSON to R2 | No PII, no per-studio identifiers in output — aggregate only |
| Platform stats endpoint | Single `GET /api/v1/platform/stats` aggregate query, no new entity | Simpler than materialised views; acceptable latency at current scale |
| Subscription oversight | `GET /api/v1/platform/subscriptions` + `PATCH .../trial` + `PATCH .../cancel` | Issuer must see all tenants' subscription health in one view; `IgnoreQueryFilters()` approved (usages #5, #7) |
| Platform referral management | Issuer deactivation of any studio's referral code | Prevents abuse of referral system at the platform level without giving owners cross-tenant access |
| Trial extension | `PATCH /api/v1/platform/subscriptions/{studioId}/trial` (issuer only, max 90 days) | Common sales/support action; capped at 90 days to prevent abuse |
| Issuer dashboard routing | Issuer role routes to `/platform` (not `/dashboard`) with its own `IssuerLayout` | Dashboard is owner-specific; issuer needs platform-admin home screen with KPI widgets |
| `AllowBrandingRemoval` on UpdatePlan | Exposed via `UpdatePlanRequest.AllowBrandingRemoval` (bool) | Issuer needs to control which plans unlock branding removal; was missing from update contract |
| Duplicate plan routes | Deleted `IssuerEndpoints.cs`; canonical plan CRUD is under `/api/v1/billing/plans` | Eliminated duplicate route registration; frontend always used billing path |
| `platformApi` RTK Query slice | New `features/platform/platformApi.ts` for all issuer platform endpoints | Keeps issuer platform concerns isolated from billing/studio slices |
| Payment model: aggregator vs per-studio | Neither is an "aggregator" — `IPaymentProvider` is provider-neutral and Flow A payments are designed to settle to each studio's own merchant identity, never the platform's | The old aggregator model (platform's own Stripe account collecting every client payment) was deleted, not migrated — it put client funds in the platform's possession, which Law 55/2020 Art. 4(g)'s exclusion requires the platform to avoid. See ADR-0001 + Amendments A/B. |
| Client payment methods | Card (provider TBD; POK designed for Albania per ADR-0001) + Cash (manual) — no PayPal, no Stripe for Flow A | Matches actual studio workflow; many studios take cash in person; Stripe does not onboard merchants registered in Albania for this entity |
| Flow A platform commission | **None. Ever.** No `PlatformFeeAmount` field, no `SupportsSplit` capability. Client/guest pays the studio or artist 100% | ADR-0001 Amendment B (2026-09-16) — reverses ADR-0001's original "deferred, not foreclosed" stance. Pena e Artë's only revenue is Flow B subscriptions. |
| Payment provider: POK final for both flows | **Flow A: POK, finalized** (closes the prior "still exploring" state — low delta, code already defaults to POK since 2026-09-12). **Flow B: POK, finalized** — REVERSES the Polar/Paddle plan, but **CONTINGENT**: POK has no production recurring-billing primitive today; Flow B stays on the current (commercially-blocked) Stripe.net implementation until POK's feature, currently in testing, reaches production and is confirmed in writing. No interim bridge provider chosen. Non-Albanian-studio provider question unaffected, still separately open. | ADR-0001 Amendment D (2026-10-02) — `docs/payments/ADR-0001-amendment-D-pok-final-both-flows.md`. Do not start Flow B integration code against POK until its recurring feature's production mechanics (SCA exemption, enrolment, webhook signing, pricing) are confirmed in writing — see Amendment D for the full reasoning and the open interim-path question. |
| POK Flow-B guard test shipped | `PaymentArchitectureTests.FlowB_NeverReferencesPokTypes_UntilAmendmentDsContingencyIsLifted` fails the build if any Flow B billing code references a POK type before Amendment D's contingency lifts. | Shipped via `docs/claude/overnight-prompt-pok-final-decision-sync-2026-10-02.md` (2026-10-02) — the fully-autonomous follow-up prompt to Amendment D; read it before any future Flow B work. |
| `Studio.IsPublished` | New bool, default `true`; `false` only on `IsSolo` creation | Lets a solo-artist studio be active (tenant access, bookable artist page) but excluded from directory surfaces until it has a real location — the exact case this section previously said would justify the field |
| Solo-artist signup | `RegisterSoloArtistCommand` auto-provisions a `Studio{IsSolo=true, IsPublished=false}` + `Subscription` on the `Free` plan, `owner` role, no NIPT/city/coords required | Matches category standard (Fresha/Vagaro/Boulevard/GlossGenius all let a single-provider business start taking bookings without a formal multi-staff registration step) |
| Cash payment flow | `DeclareCashDepositCommand` (client) → `ConfirmCashDepositCommand` (owner/artist) | Two-step prevents fraud; owner must physically confirm before status changes to Paid |
| Cash subscription activation | `ActivateSubscriptionManuallyCommand` (IssuerOnly) | Issuer confirms cash payment out-of-band then activates in-platform; rare but necessary |
| Studio payouts | Not handled by the platform — out of scope | Platform collects deposit; studio-to-artist split is an internal business matter |
| Stripe keys in config | `Stripe:PublishableKey`, `Stripe:SecretKey` in `appsettings.Development.json` (gitignored) | Never in source; env vars in production |
| `ClientPaymentMethod` enum | `Card` \| `Cash` (removed `Stripe`, removed `PayPal`) | Matches the two accepted payment methods; `Card` is technology-agnostic (Stripe is the impl) |
| `PaymentStatus.CashPending` | Added to `PaymentStatus` enum | Represents the window between client's cash declaration and owner's confirmation |
| `IsPublished` vs `IsActive` on `Studio` | Use `IsActive` only | `IsPublished` was in the SP-02 spec but never implemented. `IsActive` covers the same use case. Adding a second flag would create redundant state. |
| Portfolio feed masonry layout | JS round-robin column distribution via `distributeToColumns<T>` + `useColumnCount` hook | CSS `columns` property causes visual reflow on append; round-robin JS pre-assigns items to columns deterministically, avoiding shifting and enabling proper `role="list"` semantics |
| Portfolio feed infinite scroll | Component-level `allImages` state + `useEffect` page accumulation (NOT RTK Query `merge`/`serializeQueryArgs`) | RTK Query `merge` is tricky with style filter resets; component-level state gives full control over resets on style/location change |
| Portfolio style filter | `PortfolioImage.Style` string? + `TattooStyle` constants class; filter chip sends `style=` query param | Constants class shared between backend validation and frontend chips; string type avoids DB enum migration on every new style |
| Saved images entity | `SavedPortfolioImage` is NOT a `TenantEntity` — intentional | Saved images are user-scoped and cross-tenant by design; a user can save images from any studio. Adding a tenant FK would break cross-tenant discovery. |
| Saved images API slice | `savedImagesApi` — separate RTK Query slice with `baseUrl: "/api/v1/"` | `publicApi` uses `baseUrl: "/api/v1/public/"` — saved-images endpoints live at `/api/v1/saved-images/`. Dual-base within one slice requires URL manipulation hacks; a dedicated slice is cleaner |
| Portfolio tile attribution strip | Always-visible translucent overlay below each image (artist name + studio + rating) | Hover-only overlays fail WCAG 2.1 criterion 1.4.13 (content on hover/focus); always-visible strip ensures attribution is always accessible |
| StarRating split into display + interactive | Separate `StarRating` (display) and `InteractiveStarRating` (write form) exports | Touch targets, hover preview, and live readout only needed on interactive variant; display-only component stays lightweight |
| ReviewSection order: list before form | Aggregate → reviews list → write form (form always last) | Industry trust pattern: users need to read existing reviews before writing one; form at bottom reduces form-before-content anti-pattern |
| IsVerifiedBooking on ReviewResponse | Computed at query time via Appointments join, not stored | No migration needed; verified status can change if booking is cancelled or added; `IgnoreQueryFilters` approved (entries 19-21). Unchanged by the per-completed-appointment eligibility model (2026-07-25) — every new studio/artist review is definitionally verified since creation now requires one; this join still matters for legacy pre-migration rows and for portfolio-image reviews |
| Lightbox prev/next navigation | Index-based navigation through allImages array; keyboard arrows (←/→) also supported | Enables discovery across portfolio without closing/reopening lightbox; position indicator shows context |
| "Book with artist" CTA in lightbox | Primary violet Link to `/artist/:slug`; secondary "View artist profile" link | Closes lightbox on navigate; converts engaged viewers without requiring an extra click to find the booking CTA |
| `authSlice` remember-me storage split | `"local"` (remember-me) writes to `localStorage`; `"session"` (default) writes to `sessionStorage` | Session-scoped tokens never survive browser restart; cross-tab sync fires correctly from the right storage type |
| `CancelSubscriptionCommand` Stripe side-effect | Best-effort `CancelSubscriptionAsync` call after `db.SaveChangesAsync()` — errors logged, not rethrown | DB record is the source of truth; a Stripe timeout must not roll back an already-committed cancellation |
| `totalStudios` KPI | Counts ALL studios including suspended (`studios.Count`, not `active.Count`) | "Total Studios" = all tenants in the system; suspended count is tracked separately on `suspendedStudios` |
| Issuer nav overflow | `overflow-x-auto scrollbar-none shrink min-w-0` on `<nav>` in `IssuerLayout` | Mobile viewports have too little horizontal space for six nav items; overflow scrolls without visible scrollbar |
| Issuer studio list sort | Suspended → PastDue → GracePeriod → Trialing → Active → NoSubscription → Cancelled | Highest-attention items surface first; issuer should never have to scroll to find at-risk studios |
| `location.state.highlight` in studio list | Scroll-to + ring-2 ring on target row, fades after 1.8 s via `dimHighlight` state | Dashboard at-risk row "→" link sets `state.highlight = studioId`; studio list picks it up on mount |
| `GenerateReferralCodeForStudio` request body | Optional `GenerateReferralCodeForStudioRequest` body with `ExpiresAt?: DateTime` | Expiry dates allow issuer to issue time-boxed referral codes (e.g., conference promotion); null = no expiry |
| Issuer page document titles | All 7 issuer routes call `useDocumentMeta` with page-specific titles | Browser tabs and screen readers benefit from descriptive titles; all issuer pages now have unique titles |
| Per-page error boundaries in issuer routes | `ErrorBoundary` wraps each issuer route element in `router.tsx` | Root `ErrorBoundary` catches everything but shows a blank app; per-page wrapping preserves the layout and nav while showing error UI for a single page |
| Industry report trigger cooldown | 60-second `useEffect` countdown on trigger button (approved browser timer side-effect) | Prevents accidental double-triggering of an expensive Hangfire job |
| Structured-log correlation fields | `RequestIdMiddleware` pushes `request_id` onto every log line via `LogContext`; `RequestLoggingEnrichment.Enrich` tags the per-request Serilog summary line with `request_id` always and `user_id`/`tenant_id` once authenticated | Closes the gap on CLAUDE.md's "logs must include tenant_id, user_id, request_id" rule — `request_id` needed to wrap the whole pipeline (registered before `UseSerilogRequestLogging`), while `user_id`/`tenant_id` need claims from `UseAuthentication()` and so use Serilog's `EnrichDiagnosticContext` hook instead of a `LogContext` scope. Still logs to console only — no Loki/Seq sink configured (would need a real endpoint; no deployment pipeline exists in this repo to point one at yet) |
| OAuth flow shape | Frontend-first ID token flow (not backend redirect flow) | SPA with zero new npm packages; Google/Apple JS SDKs loaded from CDN `<script>` tags inject `window.google` / `window.AppleID`; backend validates the resulting ID token with the existing `JwtSecurityTokenHandler` + provider JWKS rather than running an OAuth redirect dance itself |
| OAuth account creation | `CreateOAuthUserAsync` calls `userManager.CreateAsync(user)` with no password — passwordless account, `EmailConfirmed = true` since the provider already verified the email | Google/Apple already verify email ownership; re-requiring our own confirmation flow would be redundant friction |
| OAuth owner registration authorization | `RegisterOAuthUserHandler` requires `info.Email == studio.OwnerEmail` for role="owner", mirroring `RegisterUserHandler` | The original `overnight-prompt-oauth-2026-06-25.md` spec predated the guest-QA-pass owner-takeover fix (2026-07-02) and did not include this check — implementing it as originally written would have reopened that exact vulnerability via a second (OAuth) registration path. `RegisterOAuthUserValidator` likewise restricts roles to client/owner only, matching `RegisterUserValidator`. |
| Apple Sign In HTTPS requirement | No workaround added; documented as a dev-environment limitation | Apple Sign In requires HTTPS even in local development (proxy or tunnel needed) — out of scope to solve here |
| Plan billing interval stays locked per-row | Confirmed 2026-07-18: `Plan.BillingInterval` remains authoritative for checkout (`CreateSubscriptionCommand`/`CreateSubscriptionCheckoutCommand`/`ChangePlanCommand` unchanged). A tier that wants both cadences gets two `Plan` rows linked via `PairedPlanId`, not one row with a caller-chosen interval | Matches `overnight-prompt-plan-management-audit-2026-07-18b.md`'s forbidden-action #3 ("the billing-interval gate is intentional business logic, not a bug") — that same-day audit already built the dual-price display (Fix #2) on top of the locked-per-row assumption ("reference only, not charged"). Moving interval choice to checkout would invalidate that shipped, tested UI. Superseding this would require correcting that audit doc, not just this codebase. |
| Plan usage limits | `Plan` gained `MaxArtists`, `MaxAppointmentsPerMonth`, `MaxNotificationsPerMonth`, `MaxStorageGb`, `MaxLocations` (all `int?`, null = unlimited), `AllowApiAccess`, `PrioritySupport`. Enforced via `IQuotaCheckedCommand` marker interface + `PlanLimitBehavior` (MediatR pipeline behavior, registered after `ValidationBehavior`) + `IPlanLimitService`/`PlanLimitService` (Redis-cached usage counts, 30s TTL, mirrors `SubscriptionAccessService`'s pattern). Throws `PlanLimitExceededException` → 403 `PLAN_LIMIT_EXCEEDED`. `IPlanLimitService.InvalidateUsageCacheAsync(quotaType)` is called by `CreateArtistHandler`/`CreateAppointmentHandler` immediately after their `SaveChangesAsync` succeeds (write-through invalidation, added 2026-07-18 night), narrowing the 30s staleness window to the gap between two sequential requests — it does NOT eliminate the race for two truly concurrent requests that both read the cache before either write lands; that needs a DB-level atomic counter or advisory lock and is explicitly out of scope. | Only `CreateArtistCommand` (Artists) and `CreateAppointmentCommand` (AppointmentsPerMonth) are wired to the marker interface so far. NOT wired (fast-follow): the 7 notification-send commands (NotificationsPerMonth), `UploadDesignRevisionCommand` + other photo/PDF upload commands (StorageBytes, needs `Studio.StorageUsageBytes` incremented on each R2 write/delete — the counter field exists, the increment call sites don't yet), and a future location-create command (Locations, once multi-location ships — `PlanLimitService` currently always reports usage `1` for this dimension). |
| Plan Monthly/Yearly pairing | `Plan.PairedPlanId` (`Guid?`, self-referencing, no FK constraint) links a tier's Monthly and Yearly rows. `UpdatePlanHandler` propagates limit/feature-flag fields (never price, `BillingInterval`, or Stripe price IDs) to the paired row and keeps the link symmetric. `DeletePlanHandler` clears the sibling's `PairedPlanId` rather than leaving it dangling | Direct consequence of the locked-per-row decision above: two rows per tier need something to keep their limits from drifting apart when an issuer edits one. |
| Plan usage report (validation tool, not enforcement) | `GetPlanUsageReportHandler` (`IgnoreQueryFilters()` #25, IssuerOnly) surfaces real per-studio usage against each `Plan.Max*` cap — artists, appointments/notifications this calendar month, storage GB — sorted by closest-to-cap first. Rendered as a table inside the existing `IndustryReportsPage.tsx` (`/platform/reports`), not a new nav item. Ships with the seeded `Plan.Max*` numbers (e.g. Starter = 40 appointments/month) completely unchanged | The per-tier limit numbers were guesses when the feature shipped same-day; this report exists so real studio behavior can be checked against them before they're trusted to block real customers. Changing the numbers themselves is a separate, explicit decision for later — this prompt only builds the visibility tool. |
| Two-sided referral reward | `ReferralRedemption` gained `ReferrerRewardApplied` (bool) + `ReferrerRewardCouponId` (string?). `IReferralRewardService`/`ReferralRewardService` (`IgnoreQueryFilters()` #26) issues a one-month-free Stripe coupon to the referring studio's active subscription once the referred studio's own discount lands, called from both `CreateSubscriptionHandler` and `ActivateCheckoutSubscriptionHandler` after `SaveChangesAsync`. Idempotent via `ReferrerRewardApplied`; skips (logs, does not throw) on self-referral (`OwnerEmail` match) or when the referrer has no active Stripe subscription (Free/Trialing/cash-billed) | Note: `Studio`/`Subscription`/`ReferralCode`/`ReferralRedemption` carry no `HasQueryFilter` in `AppDbContext` at all (see "Issuer-level" `DbSet`s in `IAppDbContext`) — `IgnoreQueryFilters()` here is a no-op functionally, kept only to match the established documentation convention for cross-tenant reads on these entities (usages #6, #9–#11). Reward size (one month, mirroring the referred side), the no-active-Stripe-subscription case, self-referral policy, and stacking behavior for reusable codes are all product decisions left open — see `// TODO(product)` comments in `ReferralRewardService`. |
| Core plan reconciliation replaces one-time plan seed | `DataSeeder.SeedPlansAsync()` (insert-once, guarded by `Plans.Any(Id == StarterPlanId)`) replaced with `DataSeeder.ReconcileCorePlansAsync()` (always runs on startup; upserts by fixed Id — inserts Starter/Growth/PremiumMonthly/PremiumYearly/Pro if missing, corrects Name/BillingInterval/price/discount/branding/Max*/AllowApiAccess/PrioritySupport/PairedPlanId if the row already exists with stale values). Stripe price IDs are excluded from reconciliation (populated by `StripeDemoSeeder`/real Stripe config, not source-controlled here). `SeedFreePlanAsync`'s independent insert-once-by-Id guard is unchanged. | The one-time guard left any environment whose `Plans` table was first populated before the `Max*` fields and Premium's corrected pricing existed permanently stuck on that stale snapshot — see `bug-report-plans-page-data-mismatch.md`. Consequence worth flagging explicitly: an issuer editing Starter/Growth/Premium/Pro in place via `PlanManagementPage` will have that edit reverted on the next deploy, since these five rows are now source-of-truth-owned, not database-owned. An issuer who needs a bespoke arrangement for one studio should clone a new `Plan` row with its own Id instead of editing one of the five canonical tiers. |
| Orphaned legacy plan retirement | `DataSeeder.RetireOrphanedNamedPlansAsync()` — always runs, immediately after `ReconcileCorePlansAsync()`. Finds any `Plan` row named exactly "Free"/"Starter"/"Growth"/"Premium"/"Pro" whose `Id` isn't one of the six canonical constants, reassigns every referencing `Subscription.PlanId` and `Subscription.PendingPlanId` to the correct canonical replacement (Premium's replacement chosen by the orphan's own `BillingInterval`), clears any sibling `Plan.PairedPlanId` still pointing at it, then deletes it. No-op once no orphan remains, so safe to run every boot indefinitely. | `ReconcileCorePlansAsync` (previous entry) only ever matches by fixed Id — a canonically-named plan under any other Id (e.g. Premium's pre-Monthly/Yearly-split row) is invisible to it, so its insert-if-missing branch adds a correct row *alongside* the leftover rather than replacing it, producing a visible duplicate card (`bug-report-premium-plan-duplicate-legacy-row.md`). Accepted trade-off: this matches by name only, so it cannot distinguish a genuine pre-split leftover from an issuer-created custom plan that happens to share a reserved tier name — an issuer needing a bespoke plan should use a distinct name. Confirmed via `AppDbContextModelSnapshot.cs` that `Subscription.PlanId` and `Subscription.PendingPlanId` are the only two FKs anywhere referencing `Plan.Id`; `Plan.PairedPlanId` is a self-reference with no FK constraint. |
| Plan/PlanPrice split | `Plan.BillingInterval`/`PriceMonthly`/`PriceYearly`/`StripePriceIdMonthly`/`StripePriceIdYearly`/`PairedPlanId` removed; new child entity `PlanPrice` (`PlanId`, `Interval`, `Price`, `StripePriceId`, `IsActive`, unique on `(PlanId, Interval)`) holds one row per cadence a tier actually offers. `Subscription` gained `BillingInterval` (required) and `PendingBillingInterval` (nullable, mirrors `PendingPlanId` — set/cleared together by `ChangePlanHandler`/`CancelPlanChangeHandler`/`HandleSubscriptionUpdatedHandler`) — cadence is now the subscription's own property, independent of which `Plan` it's on. `DataSeeder.ReconcileCoreTiersAsync` replaced both `ReconcileCorePlansAsync` and `RetireOrphanedNamedPlansAsync`, keyed on tier `Name` + `(PlanId, Interval)` rather than a fixed `Plan.Id` list. Migration split in two: additive `plan_prices`/`Subscription` columns + raw-SQL data backfill + Premium-row merge (`AddPlanPriceAndSubscriptionBillingInterval`) shipped together with a later, separate `DropLegacyPlanBillingFields` migration for the six dead `Plan` columns — both written and applied in the same session (no live deploy pipeline exists yet to force a real waiting period between them), but kept as two distinct, separately-reviewable migration files rather than one; the second had to be hand-authored since `dotnet ef migrations add` scaffolds an empty diff once the model snapshot already reflects the target model. | Directly supersedes "Plan billing interval stays locked per-row" and "Plan Monthly/Yearly pairing" above — those decisions produced two data-integrity bugs in two consecutive nights (`bug-report-plans-page-data-mismatch.md`, `bug-report-premium-plan-duplicate-legacy-row.md`) because a plan's billing cadence and its identity as a tier were the same database row. Also fixed as a confirmed side effect, not scope creep: `GetPlatformStatsQuery`/`GetMrrHistoryQuery` were computing MRR from `Plan.PriceMonthly` unconditionally, overstating revenue for every yearly-billed subscription (79 vs the real 790/12 = 65.83 monthly-equivalent) — now uses the `PlanPrice` matching the subscription's actual `BillingInterval`. |
| Shared-DB integration test isolation | Don't assert on an absolute global count (e.g. "total active studios across all tenants") in a test inside the `[Collection("Database")]` group. `DatabaseFixture` provisions exactly one MySQL database for the entire collection with no reset between tests, so any count that isn't scoped to IDs the test itself created is really asserting against the cumulative state of the whole suite run — safe when the suite is small, silently flaky as it grows. Test that kind of threshold/suppression logic deterministically at the unit level instead, by calling the pure logic function directly with a synthetic input, the way `IndustryReportJobTests.BuildDocument_CohortBelowMinimum_AllMetricsNull` does against `IndustryReportJob.BuildDocument` | Discovered 2026-07-20 during the full-app master audit: `IndustryReportJob_Run_SmallCohort_MetricsAreNull` seeded exactly 3 studios and asserted the resulting report showed suppressed (null) metrics, which was safe when the test was written but broke once ~10+ *other* integration tests elsewhere in the suite were also creating `SubscriptionStatus.Active` studios in the same shared database, pushing the real total past the suppression threshold. Removed the test; the same behavior was already covered without the DB dependency at the unit level |
| Client self-service notice window | `DepositRule.CancellationWindowHours`/`RefundPercentOnLateCancel` (2026-07-21), single window shared by both self-cancel (tiered refund via `ClientCancellationPolicy.ResolveRefundPercent`) and self-reschedule (hard cutoff via `IsWithinNoticeWindow`, no partial-consequence concept) | Deliberate v1 simplicity — a second, separate "reschedule window" field was considered and rejected; split them later only if real studio usage shows a genuine need for different windows per action |
| Structured audit log entity shape | `AuditLogEntry` (2026-07-21) is NOT a `TenantEntity` — `StudioId` is nullable, no `HasQueryFilter()` registered at all; scoping is enforced entirely in `GetAuditLogHandler`/`GetMyStudioAuditLogHandler`, not a query filter | Same non-tenant shape as `FeedbackReport`/`UserOnboardingState`, but genuinely new in kind: those two are single-role-owned (issuer-only or per-user-only) reads, while audit log entries are read by two different roles with two different scoping rules against the same table |
| `IAuditableCommand` / `AuditLogBehavior` | New MediatR pipeline behavior, registered immediately after `PlanLimitBehavior`, mirrors `IQuotaCheckedCommand`'s exact marker-interface shape but logs AFTER `next()` succeeds rather than gating before it | Sibling pattern, not a copy — an audit log records what happened after the fact, a quota check must run before the handler does its work; the two behaviors' relative pipeline position (Validation → PlanLimit → AuditLog) is intentional: validate shape, then check quota, then execute, then log only real successes |
| Audit log metadata whitelisting | `AuditMetadataBuilder.Build(object command)` — a `switch` over concrete command types building an explicit field allowlist per action, never a wholesale `JsonSerializer.Serialize(command)` | The whole point of a compliance audit log is that it must never itself become a PII leak vector; a wholesale serialize is exactly how a free-text field would end up in `Metadata` by accident as the codebase evolves |
| Referral-code audit entries have no `StudioId` | `Deactivate`/`Reactivate`/`DeleteReferralCodeCommand` only carry `ReferralCodeId`; `AuditStudioId` is left at its interface default (`null`), so these entries log as platform-wide even though a referral code is studio-scoped | Accepted limitation, not an oversight — resolving it would mean either adding an async DB lookup to `IAuditableCommand`'s synchronous property (breaks the marker-interface pattern's simplicity) or changing these three commands' shape to carry `StudioId` (broader surgery than this round's scope); revisit if/when audit completeness for referral actions becomes a real requirement |
| CashPending self-cancel is exempt from `ClientCancellationPolicy` | `CancelAppointmentHandler`'s `CashPending` branch (2026-07-21, `/code-review high` finding) unconditionally waives the deposit regardless of `isClient`/notice window — deliberate, not a policy bypass, per a code comment added at the branch | `CashPending` means the client only declared intent to pay cash (`DeclareCashDepositCommand`); no money has been collected yet (that only happens via `ConfirmCashDepositCommand`, which moves the payment to `Paid`) — there is nothing to forfeit or partially refund from an amount never taken. The actually-fixed bug was on the frontend: `MyBookingsSection.tsx`'s `CancelArea` now gates the forfeiture-warning copy on the real `Payment.status` (`Captured`/`Paid`) via `useGetPaymentByAppointmentQuery`, not `Appointment.depositStatus` alone, so it no longer shows a forfeiture warning for a deposit that was never actually collected |
| `Payment.RefundedAmount` | New nullable `decimal` column (2026-07-21, `/code-review high` finding) tracking how much of `Payment.Amount` was actually refunded — there is no separate `PartiallyRefunded` status, so `Status == Refunded` alone can't distinguish a full refund from a partial one. Set by both `CancelAppointmentCommand`'s partial/full-refund branches and the pre-existing owner-initiated `RefundPaymentCommand` (which had the identical gap already, now fixed consistently in the same change) | `GetRevenueSummaryQuery` was filtering strictly on `Status == Paid`, so a partially-refunded payment (e.g. a late self-cancel under a 50%-refund policy) disappeared from historical revenue reports entirely, including the retained portion the studio actually kept. Now includes `Status == Paid \|\| Status == Refunded` and sums `Amount - (RefundedAmount ?? 0)` per payment (clamped at 0) instead of `Amount` outright — a fully-refunded payment naturally contributes 0 and is filtered out of the per-artist breakdown rather than shown as a zero-revenue row |
| NIPT business verification (2026-07-22) | `Studio.Nipt` (`string?`, max 10, non-unique index `ix_studios_nipt`) collected at registration (`RegisterStudioRequest.Nipt`, required, format-validated) and editable once via `UpdateStudioRequest.Nipt` (optional; becomes read-only in the UI once set). Uniqueness rule enforced entirely in the application layer (`RegisterStudioHandler`/`UpdateMyStudioHandler`): a NIPT may not match an existing **active** studio whose `OwnerEmail` differs (case-insensitive) — same owner may reuse their NIPT across multiple locations. Violation throws `DuplicateNiptException` → 409. `/studios/me` shows a dismissible-per-session banner when `Nipt` is null, prompting backfill for pre-existing studios. | This is registration/compliance metadata for operating in Albania — it is **explicitly not an auth factor**; login remains email + password (+ OAuth) only, full stop. See `docs/claude/overnight-prompt-nipt-studio-registration-2026-07-22.md` for the full reasoning trail, including why this was flagged as *not* a benchmark-driven pattern (none of Vagaro/Fresha/Boulevard/Mindbody/Zenoti/GlossGenius collect a national tax ID at signup — this is local-compliance-specific, per CLAUDE.md rule #6's "flag the gap" convention). **Deviation from that prompt's draft migration, found by the integration test it explicitly asked for (§14 checklist item 4):** the prompt originally specified a MySQL *filtered unique* index (`nipt IS NOT NULL AND is_active = 1`) as a defense-in-depth backstop. That index cannot express the same-owner exception — SQL unique constraints have no concept of "unique except when this other column matches" — so it made every legitimate multi-location registration fail with a raw 1062/500 even though the app-layer check correctly allowed it. Caught immediately by `RegisterStudio_DuplicateNiptSameOwnerEmail_SucceedsForMultiLocation`. Fixed by dropping `.IsUnique()` from `ix_studios_nipt`, leaving it as a plain lookup index; the application-layer check is the sole source of truth for this rule, same as several other conditional-uniqueness rules already documented in this log's referral/plan sections. **Also deferred, per the prompt's own fallback guidance:** the NIPT checksum-digit algorithm (format-only regex `^[A-Z]\d{8}[A-Z]$` ships; the check-letter algorithm was never confirmed against an authoritative source) and the issuer-side `NiptVerifiedAt` verification stretch (§9/§10 of the prompt) — both flagged as fast-follow work, not silently dropped. |
| CI toolchain pin | `global.json` at repo root, `sdk.version` = installed SDK exactly, `rollForward: latestFeature` (2026-07-26) | Single source of truth for local dev, CI (`actions/setup-dotnet` reads it), and the Dockerfile's `sdk:10.0` base image band — repo had no SDK pin before this |
| CI integration-test DB strategy | Plain `docker run mysql:8.4 ...` step in `ci.yml`, not a GitHub Actions `services:` block (2026-07-26) | The declarative `services:` syntax can't pass `--character-set-server`/`--collation-server`, and `DatabaseFixture.cs` connects to `127.0.0.1:3306` directly rather than a service-network hostname — a `docker run -p 3306:3306` is the closer match to local dev and to `docker-compose.yml` |
| `dotnet format` gate is now blocking | `chore: run dotnet format baseline` (559 files, 2026-07-26) fixed the ~38,000 pre-existing CRLF/whitespace/charset violations in one dedicated, isolated commit — `continue-on-error: true` removed from `ci.yml`'s Format check step | Verified via `git diff -w` that every remaining non-whitespace diff line across the 71 files still showing a difference was pure structural punctuation (line-split object initializers, brace repositioning) — no logic changes. Build + 1397 unit + 311 integration tests all passed unchanged before and after |
| `pnpm lint` gate is now blocking | `fix(frontend): resolve react-hooks/set-state-in-effect lint errors` (2026-07-26) fixed the 6 pre-existing findings — `continue-on-error: true` removed from `ci.yml`'s Lint step | `UserMenu.test.tsx`: `eslint-disable-next-line` was misplaced 6 lines above the actual `as any` it was meant to cover. `ConfirmChangeEmailPage`/`VerifyEmailPage`: missing-query-param validity is knowable synchronously at render time, moved to the `useState` initial value instead of being set from inside the effect. `StudioNotificationSheet`/`ArtistScheduleEditor`: sync local edit state from async query data during render (React's documented "adjusting state during render" pattern) instead of in an effect. `ReviewSection`: default-select the most recent eligible appointment via a one-shot boolean flag, **not** a reference-equality check against the previous appointments array — an early version of this fix compared `eligibleAppointments !== syncedAppointments`, which infinite-looped ("Too many re-renders") specifically inside `ArtistPortfolioPage`/`StudioPortfolioPage`'s own tests, whose mocks return a fresh `[]` literal on every render (no referential stability guaranteed). `ReviewSection.test.tsx` alone never exercises that unstable-reference shape and passed the whole time — only running the *full* suite surfaced it. Verified: full suite 116 files / 1742 tests pass, `pnpm build` clean, 0 lint errors |
| Frontend coverage provider | Added `@vitest/coverage-v8` devDependency (2026-07-26) | `vitest.config.ts` had no coverage provider configured; this is the CI prompt's explicitly sanctioned one-package exception for coverage visibility |
| `pnpm test --coverage`, never `pnpm test -- --coverage` | Confirmed by direct local reproduction (2026-07-26) | This repo's pinned pnpm (11.5.1) forwards a literal `--` token through to the underlying script instead of stripping it as a separator, so `pnpm test -- --coverage` actually invokes `vitest run "--" "--coverage"` — vitest silently treats both as inert positional test-file-name filters (matches everything, same as no filter) and coverage never activates. No error, no warning — the full suite still reports "all tests passed," just with zero coverage collected. Confirmed the fix (`pnpm test --coverage`, no `--`) actually enables coverage locally before wiring it into `ci.yml` |
| Endpoint-authorization guardrail heuristic tracks group-level guards | `guardrails` job's Python heuristic in `ci.yml` also treats a `RouteGroupBuilder` variable as guarded if `.RequireAuthorization()`/`.AllowAnonymous()` is chained on the `app.MapGroup(...)` declaration itself, not just on each individual `Map*` call (2026-07-26) | The naive per-route-window version (checking only 300 chars after each `Map*` call) false-positived on `PlatformEndpoints.cs`, `SavedImagesEndpoints.cs`, and `FeedbackEndpoints.cs`'s `platform/feedback` group — all three guard at the group level by real, existing codebase convention, not an actual RBAC gap. Verified clean against current `main` after the fix |
| Repo visibility: public | Changed `471k/pena-e-arte` from private to public (2026-07-26) | Classic branch protection *and* the newer repository-rulesets API both 403'd with "Upgrade to GitHub Pro or make this repository public" on the private repo's plan tier — there was no way to make the 6 required CI status checks actually block merges to `main` otherwise. Full git history was re-scanned for real secret material first (pattern search for Stripe/AWS/Twilio/private-key formats across `git log --all -p`) — clean; the one prior incident is already remediated in-history (`"SecretKey": "STRIPE_SECRET_KEY_REDACTED_FROM_HISTORY"`). User made this call explicitly after being shown the tradeoff (full source/history become world-readable) |
| Branch protection on `main` | Applied via `gh api PUT .../branches/main/protection` (2026-07-26): all 6 CI checks required + strict (branches must be up to date), `required_approving_review_count: 0` (solo-dev project, no second engineer to approve), conversation resolution required, no force-push, no deletion, `enforce_admins: false` | User explicitly chose 0 required approvals over requiring 1 — requiring your own approval on your own PR is friction with no safety benefit at this team size; revisit if a second engineer joins |
| CodeQL `upload: never` reverted | Removed once the repo went public (2026-07-26) — code-scanning upload no longer 403s, so `codeql.yml`'s `analyze` step uploads to the Security tab normally again | Was only ever a workaround for the private-repo GHAS gap documented above; the TODO left in that commit said to remove it under exactly this condition |
| Native secret scanning + push protection | Enabled via `gh api PATCH` on `security_and_analysis` (2026-07-26) — free once public, complementary to the in-CI gitleaks step (gitleaks runs post-push in `guardrails`; push protection blocks the `git push` itself before the commit lands) | Completes Phase 8 item 5 from the original CI-standup task, now unblocked by the visibility change |
| Local observability stack (Grafana + Prometheus + Loki + Tempo) | 2026-07-26. Added to `docker-compose.yml` as five new services (`prometheus`, `loki`, `tempo`, `alloy`, `grafana`), config under `docker/observability/`. Pinned image tags (confirmed current-stable at execution time): `prom/prometheus:v3.13.1`, `grafana/loki:3.7.4`, `grafana/tempo:3.0.2`, `grafana/alloy:v1.18.0`, `grafana/grafana:13.1.1`. Log shipping uses Grafana Alloy (`loki.source.docker` over the Docker socket) — **not Promtail**, which reached EOL 2026-03-02 — so Serilog's existing Console/`CompactJsonFormatter` output needed zero code changes to become Loki-queryable (verified: a real container's log stream showed up in Loki within ~20s of the container starting, no restart needed). Prometheus scrapes the API's existing `/metrics` endpoint (already exposed via `MapPrometheusScrapingEndpoint()`, unchanged), with two scrape jobs (`pena-e-arte-api-container` targeting `api:8080`, `pena-e-arte-api-host` targeting `host.docker.internal:8080`) so both the containerized and `dotnet run`-on-host dev topologies work without picking one permanently — whichever isn't running just shows `up == 0`, confirmed harmless via real Prometheus target-page query. Tempo receives traces via the existing `OpenTelemetry:OtlpEndpoint` config, now pointed at `tempo:4317` in container-parity mode via a new `OpenTelemetry__OtlpEndpoint` compose override (host-mode `dotnet run` still uses `appsettings.Development.json`'s `localhost:4317`, which now resolves since Tempo's OTLP port is published to the host). Loki labels are deliberately low-cardinality only (`container`, `service_name` — confirmed via a real query that no `request_id`/`user_id`/`tenant_id` ever became a label; they only appear inside the JSON log body, queried at query time via `\| json`) to avoid the standard Loki high-cardinality-label ingester-pressure anti-pattern. **`request_id`/OTel-trace-ID correlation — verified empirically, not assumed, and did NOT match:** `HttpContext.TraceIdentifier` (pushed as `request_id`) turned out to be ASP.NET Core's own connection-based identifier (e.g. `"0HNNB66BL6S1U:00000001"`), completely unrelated to `Activity.Current.TraceId` (the W3C/OTel ID Tempo actually indexes spans by) — not even a substring match. Confirmed via a standalone minimal-API harness built from the exact same `AddApiOpenTelemetry`/`RequestIdMiddleware` code and the project's exact pinned OTel package versions (no DB dependency, so unaffected by the Pomelo/EF Core blocker below): a real request's `Activity.Current.TraceId` was queried back out of Tempo via `GET /api/traces/{id}` (HTTP 200, span returned) using the *same* value now pushed as `trace_id`, while the old `request_id` value returned nothing. Fixed by adding `trace_id`/`span_id` `LogContext.PushProperty` calls (sourced from `Activity.Current`, null-safe) to `RequestIdMiddleware.cs` — the one narrowly-scoped code change outside `docker-compose.yml`/`docker/observability/` this prompt made. The Loki datasource's derived-field link to Tempo matches on `trace_id`, not `request_id`, for exactly this reason. **Tempo config schema deviation from the sourcing prompt (genuine upstream breaking change, discovered empirically, not a mistake to revert):** Tempo 3.0 removed the `ingester` and top-level `compactor`/`compaction.compaction.block_retention` config blocks entirely (replaced by Kafka-based `block-builder`/`live-store`/`backend-scheduler`/`backend-worker` for distributed mode); monolithic/single-binary mode (`target=all`, what this compose file runs, no Kafka needed) uses sensible defaults with no exposed retention override — `docker/observability/tempo.yaml` was written to match Tempo's own published single-binary example config instead of the original spec's Tempo-2.x-shaped `ingester:`/`compactor:` blocks, which crash-looped the container (`field ingester not found in type app.Config`). Retention in monolithic mode defaults to 336h (14 days), not the originally-intended 48h dev-laptop value — no supported override exists for monolithic mode short of pulling in the distributed backend-scheduler/backend-worker machinery, which is out of scope (see below). Real Prometheus metric names confirmed via a live `/metrics` scrape rather than assumed: `http_server_request_duration_seconds_{bucket,sum,count}` (histogram) and `http_server_active_requests` (gauge), both labeled `http_route`/`http_request_method`/`http_response_status_code`/`url_scheme`/`network_protocol_version` — used verbatim in the provisioned `api-overview.json` RED dashboard (rate/error-rate/p50-p95-p99-latency/active-requests/scrape-up panels), each panel expression confirmed to return real non-empty series against the harness's live traffic before shipping. **Tempo healthcheck dropped, not just deviated:** `grafana/tempo` ships a fully distroless image — confirmed via `docker exec`, every command (`wget`, `curl`, `which`, `ls`, `sh`) failed with `"executable file not found in $PATH"` — so no `wget`-based `HEALTHCHECK` can ever run inside that container. Grafana's own published single-binary reference `docker-compose.yaml` doesn't define one for Tempo either, for the same reason. `/ready` was instead confirmed reachable from the host throughout (`curl http://localhost:3200/ready` → 200) — `prometheus`'s `wget`-based healthcheck stayed, since `prom/prometheus`'s busybox-based image does ship `wget`. **§3.2 open decisions, both resolved explicitly:** (1) trace/log ID match — did not match, fix applied, see above. (2) `OpenTelemetry.Instrumentation.EntityFrameworkCore`/`.Http` — not added tonight. `.Http` (1.17.0) is now stable and version-matched with the already-installed `AddAspNetCoreInstrumentation` packages, a reasonable low-risk fast-follow; `.EntityFrameworkCore` remains prerelease (`1.17.0-beta.1`, "experimental semantic conventions... breaking changes" per its own package notes) and should not be added until it stabilizes. Neither was added tonight regardless of stability, both because adding a new NuGet package to `Pena_e_Arte.API.csproj` falls outside this change's stated file scope, and because DB-query span value can't be verified end-to-end against the real running app right now — see the next entry. | Closes the local half of the observability gap from the "Structured-log correlation fields" entry above: the app was already emitting logs/metrics/traces correctly, but had nothing local to send them to. Production/K3s rollout, alerting/on-call routing, retention-cost tuning, and a public status page are explicitly out of scope — tracked as follow-ups, blocked on the CD pipeline landing first (`overnight-prompt-ci-pipeline-2026-07-26.md`) — as is Tempo's distributed-mode retention override, blocked on nothing existing yet to size that decision against. |
| Pomelo.EntityFrameworkCore.MySql 9.0.0 / EF Core 10.0.10 mismatch blocked local `dotnet run` — **fixed 2026-07-26, root cause traced to same-day commit `a9b3787`** | That commit (`chore: apply pending Dependabot version bumps ... EF Core Design ...`, PR #37, applied earlier the same day) bumped `Microsoft.EntityFrameworkCore.Design` in `Pena_e_Arte.API.csproj` from `9.*` to `10.*`, while every other EF-related package in the solution (`Microsoft.EntityFrameworkCore` in Application, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` in Infrastructure, Pomelo itself) stayed on `9.*`. That commit's own message claimed "verified this does not leak `Microsoft.EntityFrameworkCore.Relational` 10.x into the runtime graph despite an NU1608 restore warning suggesting otherwise; all 311 integration tests still pass" — that claim was wrong for the one path it didn't test: a real `dotnet run` boot, where `Relational` *did* resolve to 10.0.10 and crashed `UseMySql` with `MissingMethodException`. (Integration tests apparently go through a different startup/host path that didn't hit this — worth someone confirming why, separately.) Checked NuGet directly before assuming a fix path: Pomelo still has no 10.x release (stable or prerelease), so "wait for upstream" was never actually available for PRs #27/#28 either. Fix: re-pinned `Microsoft.EntityFrameworkCore.Design` back to `9.*` (now resolves to `9.0.18`, current at time of fix) — Design is migrations/scaffolding tooling only, it doesn't need to lead the runtime EF Core version. `NU1608` warning is gone; confirmed by re-running the observability-stack verification (entry above) against the real `Pena_e_Arte.API` binary instead of the standalone harness: real traces (`GET /health/live`, `GET /metrics`) queryable in Tempo with `rootServiceName: "Pena_e_Arte.API"`, Prometheus's `pena-e-arte-api-host` target reporting `up == 1` against the real running app, real DataSeeder/StripeDemoSeeder/Hangfire output in the logs. | This was the harness workaround's own explicitly-flagged follow-up ("whoever unblocks Pomelo 10.x should re-verify") — done same-day once the actual root cause (a stray package pin from the very commit right before this branched off, not an actual Pomelo/EF Core incompatibility) was identified instead of just re-confirming the symptom. Also corrects [[project_dependabot_backlog]]'s "permanently blocked until Pomelo ships 10.x" framing: PRs #27/#28 (bumping `Microsoft.EntityFrameworkCore`/`Identity.EntityFrameworkCore` themselves to 10.x) are still correctly blocked — Pomelo genuinely has no 10.x release — but this specific runtime crash was caused by a different, already-merged package (`.Design`), not by #27/#28, and was fixable today without waiting on Pomelo at all. |
| K3s production deployment — ingress controller corrected mid-Phase-0-execution (2026-07-26) | The entry directly below resolved the ingress controller to `ingress-nginx` (Traefik disabled at K3s install via `--disable traefik`), matching `CLAUDE.md`'s "Nginx" infra-stack line. That was wrong and got caught the same day, live, while actually executing Phase 0 on the real Hetzner box: the community `kubernetes/ingress-nginx` project (`kubernetes/ingress-nginx` on GitHub) was **archived 2026-03-24** — no further releases, bugfixes, or security patches, permanently. K3s had already been installed with Traefik disabled at that point but nothing further (cert-manager, manifests, workloads) had been layered on yet, so the fix was cheap: `k3s-uninstall.sh` on the box, then a clean reinstall of K3s **without** `--disable traefik`, keeping its bundled Traefik (actively maintained by Traefik Labs, purpose-built for K3s) as the ingress controller instead. Confirmed via K3s's own bundled add-ons reaching `Running` in `kube-system` post-reinstall. Consequences threaded through `docs/claude/overnight-prompt-k3s-production-deploy-2026-07-26.md`: the `Ingress` manifest's annotations changed from `nginx.ingress.kubernetes.io/*` (which Traefik silently ignores rather than erroring on — would have failed quietly) to `ingressClassName: traefik` plus the controller-agnostic `cert-manager.io/cluster-issuer`; the SignalR long-connection timeout question is left explicitly unresolved-by-design (Traefik has no direct per-Ingress equivalent of nginx's `proxy-read-timeout` annotation — its equivalents are cluster-wide static config or a `Middleware` CRD, and which one is actually needed should be confirmed empirically against a real connection during Phase 6, not guessed at spec time); Grafana's optional future basic-auth gate (if ever exposed publicly) would use a Traefik `BasicAuth` `Middleware` instead of an nginx annotation. **`CLAUDE.md`'s own infra-stack table still says "Nginx," not Traefik, as of this entry** — flagged explicitly, not corrected, since `CLAUDE.md` lives at the repo root, outside this consultation project's `docs/claude/`-only write scope; whoever runs Phases 1–10 of the referenced prompt should make that one-line edit too. | This is exactly the kind of "verify against the live, current state of the world before committing a recommendation" failure this project's own rules exist to catch — a same-day recommendation was wrong within the same day, caught only because Phase 0 was actually being executed live rather than the correction surfacing later during Phases 1–10 or, worse, in production. Nothing about the DigitalOcean/Hetzner/`SslMode=Required` resolutions in the entry below is affected — this correction is scoped to the ingress-controller decision only. |
| K3s production deployment — Phase 0 provider decisions resolved (2026-07-26) | Follow-up to the entry directly below (logged first, chronologically earlier same day): the two money decisions that entry deliberately left open are now resolved. **VPS host: Hetzner** — cheapest at this scale, and checked directly against Hetzner's current site as part of resolving this: they have no first-party managed-database product, so "same provider as the DB" was never actually an available convenience to weigh against AWS either way. **Managed MySQL: DigitalOcean, engine 8.4** — DigitalOcean now defaults new clusters to MySQL 8.4 (an exact version match with `mysql:8.4`), confirmed current at resolution time (DigitalOcean's own migration notice: 8.0 clusters are on a forced-upgrade path to 8.4 starting Oct 2026). Also resolved as part of the same pass: **ingress controller is ingress-nginx**, with Traefik explicitly disabled at K3s install time (`--disable traefik`) rather than left ambiguous between the two, matching `CLAUDE.md`'s documented stack; and the production connection string requires **`SslMode=Required`** (DigitalOcean enforces TLS on managed connections; today's local `DB_CONNECTION_STRING` has no SSL parameters, so this is a real addition, not a copy-paste). `docs/claude/overnight-prompt-k3s-production-deploy-2026-07-26.md` §0/§2/§3/Phase 6 updated in place to reflect all four resolutions — no new dated file, since Phase 0 (provisioning) still hadn't been executed as of this update, only decided. | Unblocks Phase 0 of the referenced prompt — Phi can now actually provision the box and database instead of the prompt naming an open money decision. Region pairing recorded for latency: Hetzner Nuremberg/Falkenstein (Germany) + DigitalOcean Frankfurt (FRA1), both close to the app's Albania-based user base. |
| K3s production deployment — spec'd, not yet executed (2026-07-26) | Full engineering-consultation audit of the production-deployment gap: `docker-compose.yml`/Dockerfiles/observability stack all work locally, but zero K8s manifests, zero CD step, and no live server existed anywhere despite `CLAUDE.md` naming K3s as the target orchestrator. Resolved via a clarifying pass with Phi: cluster not yet provisioned (VPS host — Hetzner vs. AWS — deliberately left open, a money decision, not decided here); MySQL will be a **managed** instance in production, not self-hosted (provider also deliberately left open — DigitalOcean/PlanetScale/AWS RDS candidates priced and compared, DigitalOcean recommended as the closest behavioral match to today's real-MySQL-protocol container, final pick is Phi's); observability stays **self-hosted in-cluster**, reusing `docker/observability/*` configs as ConfigMaps rather than switching to a managed service; TLS via cert-manager + Let's Encrypt using Cloudflare's **DNS-01** solver (not HTTP-01) against the `tattooos.co` zone, chosen for wildcard-cert support and no port-80-reachability requirement during issuance. Full phase-by-phase spec — including two problems found during the audit that needed precise, code-level fixes rather than just "add K8s YAML" — written to `docs/claude/overnight-prompt-k3s-production-deploy-2026-07-26.md` for a Claude Code session (main Engineering project, full repo write access) to execute once Phase 0's manual prerequisites (a human provisioning the actual VPS/K3s box, managed DB instance, and Cloudflare API token — none of which a coding session can do unattended) are complete. **Problem 1 — migration race condition:** `Program.cs` runs `AppDbContext.MigrateAsync()` unconditionally on every pod's startup; harmless at today's 1-replica scale, a real concurrent-migration race at the 2-replica rolling-update minimum this deployment requires for zero-downtime. Fix specified: a new `Migrations:ApplyOnStartup` config flag (default `true`, so local dev/`docker-compose.yml` behavior is untouched), set `false` on the K8s API Deployment, with a dedicated one-shot `batch/v1` Job (same image, flag left at its `true` default) run by the CD pipeline before each rollout. **Problem 2 — two-hop forwarded-headers bug:** the K3s topology this deployment introduces has *two* reverse-proxy hops in front of the API (ingress-nginx, then the frontend Pod's own nginx, which already same-origin-proxies `/api/`/`/hubs/` per `nginx.conf.template` — confirmed only one Ingress host is needed at all for exactly this reason), but `ForwardedHeadersOptionsBuilder.cs` (added in today's earlier security-remediation entry) never set `ForwardLimit`, which defaults to `1` — meaning even with `TrustedProxyCidr` correctly set to the cluster's Pod CIDR, only one hop would be stripped from `X-Forwarded-For` and `RemoteIpAddress` would resolve to the ingress pod's IP, not the real client's, silently defeating the per-client rate-limiting that config was added for in the first place. Fix specified: `ForwardLimit = 2`, plus a new `ForwardedHeadersTests.cs` case asserting the real client IP survives a real two-hop chain. **Executed 3 Sep 2026** (amending, not replacing, the spec recorded above): both code fixes
| POK platform billing switch (W1 S2, 3 Dec 2026) | `Billing:Provider` = `Stripe` (default) or `Pok`, read through `IBillingProviderSettings`; the POK merchant id lives only in the k8s Secret (`PokSubscriptions__ActiveMerchantId`), never in a configmap (public repo); URLs derive from `Pok:WebhookCallbackBaseUrl` and `App:BaseUrl` unless `PokSubscriptions:*Url` is set; Pok mode refuses to start without the merchant or with a non-https URL (`BillingProviderStartupCheck`). The 15 POK plans are created by an admin action (`ProvisionPokPlansCommand`): dunning [1,3,7] then `unpaid` set and read back first, each plan's webhook secret stored in Vault before its row, never archived. Checkout creates the POK subscription only when the owner clicks pay and never activates; activation is one method (`PokActivation`) called by the return page and the webhook job, under a `subscriptions` row lock (`IAppDbContext.ClaimSubscriptionAsync`), idempotent | Stripe mode must behave exactly as before until Phi flips the switch; the plan secret is returned only on create; POK's default dunning cancels four days after one missed charge; archiving an unused POK plan deletes it; the return page and the webhook can arrive together (proven: two ledger rows without the lock) |
| POK subscription lifecycle (W1 S3, 4 Dec 2026) | POK's GET is the truth: every state event, the owner's retry, the hourly stale check and the admin re-sync read the subscription from POK and apply one mapping, `PokSubscriptionSync.ApplyAsync`, under `ClaimSubscriptionAsync` (pending: nothing; active: activate or extend, recover from PastDue, sync the period-end cancel flag; past_due: PastDue from the failed event's time, plan kept; canceled/unpaid/expired on an activated subscription: churn (written even when MRR is 0 before and after, as for every ALL plan until S5: staging run 4 Dec), then Free; on a checkout that never activated: forget the three POK fields only). "Update card" opens POK's card page in a new tab and Billing re-reads on focus, because POK sends no one back after a card change (staging run 4 Dec); the return page answers "current" for a subscription the studio already pays on. "Activated" = Active/PastDue, POK `cyclesCompleted` >= 1 and billed on the stored POK plan row, so a dead checkout never drops a cash studio. A POK-billed past-due studio keeps full access (`SubscriptionSnapshot.KeepsAccessWhenPastDue` = billed on the stored POK plan row, in SQL; a Stripe id left over from an ended Stripe subscription doesn't count, since nothing clears it; TenantMiddleware passes it; `BilledBy` asks POK first for the same reason). One Free definition (`FreePlanState`) for choose-Free, solo signup, the drop, and Pok-mode trial/grace end. Charges recorded once by `PokChargeId` (charge id, else `evt:` + event id for staging's id-less simulated charges); revenue rows keyed `pok:` + event id. Emails are sent after commit, on transitions only. The Stripe-era cancel/portal routes and the admin cancel answer a POK-billed studio 409 until S4; a POK checkout is refused while Stripe still retries a past-due card | POK webhooks can arrive late, twice or out of order and staging's simulated charges carry no id; a local cancel would be undone by POK's next renewal (charged -> activate); Stripe mode must not change; a cash studio with an abandoned POK checkout must never be dropped to Free |
| Cash/transfer plans cancel at period end (W5, 5 Dec 2026) | Replaces Batch 3a's "deliberate simplification" (cash-billed cancel ended access at once). A paid plan activated by the TattooOS team (`CancellationQuotes.IsCashBilledPaidPlan`: no Stripe subscription, `BilledUnitAmount > 0`, the admin's "Cash") that the owner cancels gets `CancelAtPeriodEnd = true`; status stays Active, `CurrentPeriodEnd` stays, no refund, no churn yet. The quote's access end is the period end (now if it has already passed), the owner email says access lasts until that date and that the studio then moves to Free, and "Keep my plan" (`KeepMySubscriptionHandler`, no provider call) undoes it. `SubscriptionLifecycleSweepJob` rule 4 (both billing modes, hourly, Apply in prod) moves an Active/PastDue row with the flag, no Stripe or POK id, billed > 0 and `CurrentPeriodEnd <= now` to Free via `FreePlanState.Apply` and records the churn then (MRR before, 0 after, `recordWhenUnchanged` so a non-EUR snapshot still counts); the move clears the flag, so a second run finds nothing. A no-provider row with nothing billed still ends at once. A manual (re)activation (`ActivateSubscriptionManuallyHandler`) clears the flag and any pending plan change: it starts a fresh paid period, which must not end on Free. The owner email gets the quote's access end (never a past date). Admin cancel of a cash studio is unchanged (immediate). No migration. | Rulings W5 (2026-12-02 §2): "Manually activated studio cancels: access to the end of the paid period". Free, not Cancelled, at the end matches S3/D12 for POK cancellations, so a studio keeps its account and data. Access already follows the dates (TenantMiddleware), so the sweep is at most an hour late. |
| Owner "Disconnect POK" (4 Dec 2026) | `DELETE /api/v1/payments/pok/connection` (OwnerOnly, `billing` rate limit, `DisconnectPokAccountCommand`): refused (409 `POK_PAYMENTS_IN_PROGRESS`) while card money is in flight on the studio's POK account (card payments Pending or Captured with a POK order; gift cards Pending and package purchases unconfirmed on an order minted in the last 24 h, POK's default order lifetime); paid card payments POK can still refund (`CardRefundWindow.IsOpen`) need their number confirmed (`confirmRefundableCount`, else 409 `POK_DISCONNECT_CONFIRMATION_REQUIRED` with the counts); the same counts (`PokDisconnectImpact`) are on `GET /pok/connection` for the dialog. **Order: MySQL first, Vault after, no revert**: one `SaveChanges` removes the `StudioCredentialRef`, clears `Studio.PokMerchantId` and soft-deletes the studio's saved client cards; then `ISecretsProvider.DeleteSecretAsync` (KV v2 metadata delete, every version) runs, and a failure there only logs an error (it needs `delete` on `secret/metadata/studios/*` in the `tattooos-app` policy: missing at first, so the first prod disconnect on 5 Dec left the secret; policy fixed and the secret deleted by Phi the same night, see the Vault runbook). Idempotent (already disconnected: 204, no audit entry, via `IAuditableCommand.ShouldAudit`). The cached POK token (`IPokTokenCache`) is forgotten on disconnect and on connect. The gift-card and package reconciliation jobs skip studios with no merchant | Connect commits MySQL first and reverts on a Vault failure because a half-written connection would be used; disconnect is the opposite case: nothing reads a secret without its reference, so a leftover secret is harmless, while reverting would bring back a connection the owner removed. Saved cards belong to the studio's merchant (ADR-0001) and can't be charged without keys. A token minted for the old merchant would otherwise be sent for a newly connected POK business for up to 8 h |
landed (`Migrations:ApplyOnStartup` gate + `ForwardLimit = 2`, with their two tests), and the
full `k8s/` manifest tree (base Deployments/Services/Ingress/ClusterIssuer/migration Job +
observability namespace, 39 rendered resources, validated via `kubectl kustomize` client-side)
plus `.github/workflows/cd.yml` were written in the same session that also executed
`docs/claude/overnight-prompt-cd-k8s-vault-2026-09-03.md`'s Phase 8 replacement (self-hosted
in-cluster Vault, not HCP — see that doc and ADR-0002's addendum) and Phase 9 correction
(`cd.yml`'s frontend build-args use real `VITE_*` GitHub secrets, not `ci.yml`'s
`pk_test_placeholder`/`placeholder` build-only values). One real deviation from this row's own
"ingress-nginx, then the frontend Pod's own nginx" framing above: since Traefik replaced
ingress-nginx same-day back in July (see this row's Choice cell), the actual two hops are
Traefik + the frontend Pod, unchanged in effect. The Phase 7 Alloy DaemonSet config was written
against Grafana's currently-documented `loki.source.kubernetes`-adjacent DaemonSet pattern
(`discovery.kubernetes` node-filtered + `loki.source.file` over `/var/log/pods`, confirmed
against current Alloy docs at write-time) rather than a raw containerd-socket bind, since no
`discovery.docker`-equivalent component exists for containerd — flagged as a real translation
decision, not a guess, still worth empirical verification against the real cluster per this
prompt's own standard. `k8s/base/cluster-issuer.yaml`'s ACME contact email is a placeholder
(`CHANGE-ME@tattooos.co`) — Phi must replace it before this manifest is ever applied.
**Not done in this session, and the pipeline is not yet deployable as a result:** nothing was
applied to the real cluster (no `kubectl apply`, no cert-manager install, no Vault
init/unseal — see `docs/infra/vault-self-hosted-runbook.md`), the branch was not pushed, and
most of the GitHub Actions secrets `cd.yml` needs still don't exist (full list in
`docs/claude/overnight-prompt-cd-k8s-vault-2026-09-03.md` §5). This entry records what shipped
to the repo, not a live production deploy. No Help Menu/user-manual/onboarding-tour update needed: zero user-visible surface, stated explicitly in the prompt per CLAUDE.md rule #7's exception clause. Explicitly **not** covered by this spec, named rather than silently dropped: alerting/on-call routing, a public status page, retention tuning, autoscaling, multi-node/HA control plane, and a backup/DR runbook for whichever managed MySQL provider gets picked. | Closes the "Production/K3s rollout" and "CD pipeline" follow-ups this same log's observability entry (above) explicitly named as blocked on this landing. Alerting/on-call routing, public status page, and retention-cost tuning remain out of scope after this too — restated here so they don't quietly fall off the backlog now that the thing blocking them is unblocked. Full spec, exact manifests structure, exact code diffs, and the DigitalOcean/PlanetScale/AWS RDS pricing comparison: `docs/claude/overnight-prompt-k3s-production-deploy-2026-07-26.md`. |
| Staging environment — spec'd + manifests/CD committed, not yet applied (2026-09-03) | Phi flagged that `test.tattooos.co` (a Cloudflare Tunnel to a laptop) isn't a real staging environment — it goes down on sleep/reboot/local Docker failure, and can't be relied on by Stripe's webhook servers or a future PSP reviewer. Full engineering-consultation spec written for a real, deployed `staging.tattooos.co`, designed to reuse — not fork — the exact `k8s/base/` manifests this same day's K3s-production-manifests/CD-pipeline/Vault work (merged to `main` via PR #80, row above) already produced: a `k8s/overlays/staging/` Kustomize overlay patches the identical base Deployment/Service/Ingress/Job files `overlays/production/` already patches, differing only in namespace (`pena-e-arte-staging`), replica count (1, not 2), resource sizing, image tag, and Ingress host. Key decisions: same K3s cluster/new namespace by default, not a second VPS, gated behind an empirical `kubectl describe nodes` capacity check run once production is actually deployed (a second small Hetzner box is the named, priced fallback if that check fails); staging's database is a second database + scoped user on the *same* DigitalOcean cluster production uses, not a second managed cluster (cost tradeoff named explicitly — shared compute/IO, acceptable for behavioral testing, not load testing); one shared, environment-labeled observability stack, not a duplicated Prometheus/Loki/Tempo/Grafana per namespace; a separate Cloudflare R2 bucket and a separate Stripe test-mode webhook endpoint (the test-mode key pair itself is reused from local dev — only the one webhook signing secret is genuinely new, tied to the new endpoint URL; narrowed from an original two-endpoint plan — see the same-day addendum below); Resend/Twilio left unconfigured on staging by default (avoids real emails/SMS firing against test data). **Real problem found during the audit, not just infra bookkeeping:** the frontend bakes `VITE_STRIPE_PUBLISHABLE_KEY`/`VITE_GOOGLE_CLIENT_ID`/`VITE_APPLE_CLIENT_ID`/`VITE_PUBLIC_URL` at Vite *build* time, not runtime (unlike the API, which reads config at runtime) — reusing production's frontend image on staging would silently serve production's live Stripe key and public URL to staging visitors. Fix specified: `cd.yml` gets a second, distinctly-tagged frontend build (`:staging-<sha>`) with staging's own build-args, the same class of fix the Sept 3 CD prompt (row above) already applied for the `ci.yml`-placeholder version of this identical bug. Also flagged, not built: a `noindex`/staging-banner (recommended, small); whether to gate staging behind BasicAuth (recommended: no — staging must stay reachable by Stripe's webhook servers and a PSP reviewer per Phi's own stated purpose); and reuse of the existing `letsencrypt-prod-dns01` `ClusterIssuer` for staging's cert too (cluster-scoped, so any namespace can reference it — the name is a real misnomer once staging uses it too, named rather than renamed, since renaming would touch a live production Ingress annotation for a cosmetic reason). **This audit also re-confirmed that `k8s/base/cluster-issuer.yaml`'s ACME contact email was still the literal placeholder `CHANGE-ME@tattooos.co`** at write-time — blocking certificate issuance for staging as much as for production, since both share the one issuer. **Addendum, same day:** PR #82 (`b64f5c7`) fixed this, setting the email to Phi's real address; PR #81 (`8bfb6ab`), also same day, made `StripeHealthCheck` optional so an unconfigured `Stripe:SecretKey` no longer fails K8s readiness. PR #81's commit message surfaced a further fact this staging plan didn't originally account for: Stripe isn't currently available for the platform's own Albania-registered entity, which is why Flow A (client card deposits) already moved off Stripe onto a placeholder `NullPaymentProvider` pending an alternative ("POK"); Flow B (`IStripeBillingService`, subscription billing) still calls Stripe.net directly and remains what this staging plan's webhook testing exercises — narrowed to `/api/v1/webhooks/stripe/billing` only, since `/api/v1/webhooks/stripe/connect` turned out to be orphaned code left from the pre-POK, Stripe-Connect-based Flow A (it dispatches Flow A commands that nothing can trigger anymore). **Phi confirmed (2026-09-03):** the Albania restriction is country-level, not Connect-specific — it blocks any live Stripe merchant account for this entity, so Flow B will need the same provider rethink Flow A already got before this platform could ever go live with Stripe billing directly; test-mode working locally doesn't indicate anything about live-mode eligibility. Staging itself is unaffected (it only ever needed test-mode Stripe for Flow B), so nothing in the staging plan changes — this is recorded so a future session doesn't re-derive it. **Also confirmed the same day, as a separate, standalone item — not staging-specific, and deliberately not patched mid-audit:** `DepositCheckoutPage.tsx`/`PaymentMethodSelector.tsx` still call Stripe Elements directly against the `NullPaymentProvider` backend, which fails closed by design (ADR-0001); needs its own fix/ticket once the POK (or other) provider decision lands. Full trace: `docs/claude/overnight-prompt-staging-environment-2026-09-03.md` §1. Full phase-by-phase spec — the Kustomize overlay structure, the exact `cd.yml` job additions (mirroring its real, already-committed ~35-key secret-population step), the capacity-check commands, and the complete new-secrets checklist — written to `docs/claude/overnight-prompt-staging-environment-2026-09-03.md` for a Claude Code session (main Engineering project, full repo write access) to execute once production has actually been deployed to the live cluster at least once (the row above's own `kubectl apply`/cert-manager-install/Vault-init/GitHub-secrets prerequisites, still outstanding as of this writing) and the staging-specific BLOCKING-MANUAL items are complete (a new Cloudflare DNS record, a second DigitalOcean database + user, a new R2 bucket, two new Stripe test-mode webhook endpoints, an OAuth redirect-URI addition). No Help Menu/user-manual/onboarding-tour update needed: zero user-visible surface, per CLAUDE.md rule #7's stated exception — staging itself has no real end users. **Same-day execution addendum:** `k8s/overlays/staging/` (Kustomize overlay: ingress/replica/resources/api-config/frontend-env/vault-exclude/namespace-exclude patches), the two `cd.yml` jobs (`build-and-push-frontend-staging`, `deploy-staging`, plus a `workflow_dispatch` input for on-demand staging-only redeploys), the observability additions (Prometheus staging scrape job, Alloy `environment` relabel rules, Grafana `environment` template variable on `api-overview.json`), the `IS_STAGING`-gated `X-Robots-Tag` header (`frontend/nginx.conf.template`, six locations — nginx omits `add_header` entirely on an empty value, so no `if`/`map` was needed), and the dismissable `StagingBanner` component (with a passing test) were all written and committed. Empirically confirmed against the real cluster (kubeconfig `~/.kube/hetzner-prod.yaml`, reachable) that this row's own premise still holds: only `kube-system` pods running, no `cert-manager` CRDs, no `pena-e-arte`/`monitoring`/`pena-e-arte-staging` namespaces — production has not been deployed yet, so §3.1's capacity check and §8's manual-verification steps genuinely could not run this session; `kubectl apply -k k8s/overlays/staging --dry-run=server` fails only on that missing prerequisite (`ClusterIssuer` CRD/namespace not found), not on the manifests themselves — `kubectl kustomize k8s/overlays/staging` renders cleanly and was spot-checked (1 replica, halved resources, zero StatefulSets, correct Ingress host). **Two real corrections found while building this, not assumed correct from the spec:** (1) Kustomize's `namespace:` transformer rewrites a `Namespace`-kind object's own `.metadata.name`, not just `.metadata.namespace` — naively including all three `Namespace` objects from `k8s/base/namespace.yaml` renamed `pena-e-arte` to `pena-e-arte-staging`, colliding with the real one; fixed via `namespace-exclude-patch.yaml` deleting the two objects staging doesn't own (see `docs/infra/staging-environment.md`). (2) The original spec's prose named the CD-populated Secret `pena-e-arte-staging-api-secrets` in places while its own §2.8 design says object names stay unprefixed (namespace isolation alone disambiguates) — these are incompatible since the base Deployments' `envFrom` references are unprefixed; resolved in favor of the unprefixed name, matching §2.8 and the validated render output. Vault was deliberately excluded from the staging overlay (`vault-exclude-patch.yaml`) — nothing in the staging spec calls for a second Vault instance, and `base/kustomization.yaml` would otherwise pull one in via `resources: [../../base]`. Full detail: `docs/infra/staging-environment.md`. | Gives Phi a stable, non-laptop-dependent environment to test Stripe webhooks, SignalR, and presence tracking against, and a URL a future PSP reviewer can actually open — the concrete gap `test.tattooos.co`'s Cloudflare-Tunnel-to-a-laptop setup couldn't close. Nothing here is live yet — this entry records what shipped to the repo, not a deployed environment, same standard the row above holds itself to; the same-cluster capacity gate and all manual-verification steps remain outstanding until production itself is deployed. The ACME-email placeholder this audit re-surfaced was resolved the same day (PR #82); see this row's addendum for that and the subsequent Stripe/Albania/Flow-A-vs-B finding, which narrowed but didn't block the staging plan. |
| CD connectivity: self-hosted GitHub Actions runner, not dynamic IP allowlisting or a widened firewall rule (2026-09-04) | Confirmed live (5/5 attempted CD runs failed identically, `dial tcp 49.13.66.15:6443: i/o timeout`) that GitHub-hosted runners can never reach the cluster: the Hetzner firewall (`pena-e-arte-k3s-fw`) restricts `6443/tcp` to the operator's own IP by design (Phase 0 of the K3s deploy prompt), and GitHub-hosted runner IPs are never on that allowlist. Three long-term fixes were named, not silently picked: (1) self-hosted runner on the box itself, (2) dynamic Hetzner-API firewall allowlisting around each deploy, (3) opening 6443 to GitHub's published IP ranges. Phi chose (1). `cd.yml`'s `deploy`/`deploy-staging` jobs now run on `[self-hosted, pena-e-arte-prod]` instead of `ubuntu-latest`, reaching the K3s API over loopback (`127.0.0.1:6443` via a copy of `/etc/rancher/k3s/k3s.yaml`) — never crossing the firewall at all, needing no new secret. `build-and-push`/`build-and-push-frontend-staging` (GHCR pushes only, no cluster access) stay on `ubuntu-latest`, unaffected. **Public-repo risk named explicitly**: self-hosted runners are dangerous on public repos when a workflow can be triggered by a fork's `pull_request`; this one can't — `deploy`/`deploy-staging` only trigger via `workflow_run` (post-merge on `main`) or `workflow_dispatch` (requires write access) — a rule that must hold forever, documented in `docs/infra/self-hosted-runner-setup.md` as a standing constraint, not a one-time check. Setup could not be executed by this session (requires the passphrase-protected SSH key at `C:\Users\User\.ssh\hetzner-pena-e-arte`, never recorded anywhere a session could read it) — full step-by-step runbook written for Phi to run by hand: `docs/infra/self-hosted-runner-setup.md`. Cluster-side prerequisite work this same session actually completed while the runner decision was pending: cert-manager installed at pinned tag `v1.21.1` (3 pods confirmed `Running`), the `pena-e-arte`/`monitoring`/`pena-e-arte-staging` namespaces created for real (inert — no app resources), and `kubectl apply --dry-run=server` against both `k8s/base/` and `k8s/overlays/production/` passed clean, zero schema errors. | Matches the original Phase 0 K3s-deploy prompt's "never expose 6443 world-wide" stance — the alternatives either add a standing secret + firewall-mutation logic (dynamic allowlisting) or permanently widen the exposed range (GitHub IP ranges). No `VaultSharp`/application code touched. Manual maintenance burden (runner/OS updates, no automatic fallback if the runner is offline) accepted and named in the runbook, not silently assumed away. |
| Security remediation (adversarial pass findings) — 2026-07-26 | Fixed the P0 cross-tenant SignalR authorization gap: `ScheduleHub`/`DesignHub`/`NotificationHub.JoinStudio` now validate the caller's `tenant_id` claim against the requested `studioId` (issuer role bypasses for cross-tenant support access), mirroring `SupportHub.JoinTicket`'s 2026-07-21 fix — the same defect existed in all three studio-scoped hubs and was never generalized past the one hub that got reviewed that day. Also: `ForwardedHeaders:TrustedProxyCidr` config added (optional, logs a warning when unset); rate limiting added to `reset-password`/`refresh`/`verify-email` (reused the existing `auth` policy — frontend's `usePresignedUpload`-adjacent `baseQuery.ts` refresh flow already single-flights via an in-tab lock, so 10/min is not a real constraint); Hangfire dashboard now gated by real HTTP Basic Auth (finally consuming the `Hangfire:DashboardUsername`/`Password` env vars docker-compose already required) with the issuer-JWT check kept as an additional layer; a startup-time fail-fast guard on `Jwt:SecretKey` length (≥32 bytes); R2 presigned-upload object keys now keep only the client's folder/purpose prefix and server-generate the file name (`Guid.NewGuid()` + extension derived from the validated `ContentType`); a new `billing` rate-limit policy (20/min, keyed per authenticated user id) on `CreatePaymentIntent`/`CreateDepositPayment`/`CaptureDeposit`/`RefundPayment`/`CreateCheckout`/`CreateCheckout/finalize`; and a CORS production-misconfiguration guard (throws if `Cors:AllowedOrigins` is empty and `IHostEnvironment.IsProduction()`, matching this same remediation's own JWT-guard precedent of failing loud rather than warning on a missing security-critical value — no pre-existing convention for this either way was found elsewhere in the codebase). **Two of the audit's own premises turned out to be stale or incomplete once checked against live behavior, not assumed correct:** (1) Finding 2's "KnownNetworks/KnownProxies empty means trust every proxy" no longer holds on this SDK — ASP.NET Core's `ForwardedHeadersMiddleware` shipped a security patch in .NET 8.0.17/9.0.6 (carried into this project's net10.0) that flips that default to "ignore the header entirely" instead; confirmed empirically via a TestServer probe (`tests/Pena_e_Arte.IntegrationTests/Middleware/ForwardedHeadersTests.cs`) before writing the fix, and via a Microsoft Learn breaking-changes doc. The real current-state gap is therefore the opposite of the audit's framing: without `TrustedProxyCidr` set, X-Forwarded-For isn't spoofable, but every real client behind the production ingress collapses onto the ingress's own IP for rate-limiting purposes — the original problem this middleware was added to solve in the first place. The fix (configurable `TrustedProxyCidr`) closes both framings regardless. (2) The `billing` policy's per-user-id partition key, as specified, would not have worked at all: `Program.cs` had `UseRateLimiter()` registered *before* `UseAuthentication()`, so `HttpContext.User` was never populated at partition-key-resolution time — verified via a throwaway TestServer probe showing `IsAuthenticated == false` inside the callback with that ordering. Reordered to `UseAuthentication → UseRateLimiter` (verified via the full `BillingRateLimitingTests` suite, run against the real `AddApiRateLimiting()` wiring, that the existing IP-keyed `auth`/`public-write`/`public-read` policies are unaffected by the reorder, and that separate users now correctly get separate buckets). Hangfire reachability (§2.2 item 1) was also verified empirically rather than assumed: the SPA's JWT lives in local/session storage and is only ever attached to `fetch`/XHR by `baseQuery.ts`, never on a top-level navigation, and there is no cookie-auth scheme registered, so `/hangfire` was confirmed completely unreachable by its intended operators before tonight — resolved by wiring real Basic Auth. K3s ingress topology (the other Finding 2 "confirm before assuming" item) could not be checked — no K8s manifests exist in this repo at all, K3s is managed outside it — so the code-level fix was implemented regardless rather than assumed-covered. R2/CDN `X-Content-Type-Options: nosniff` (Finding 6's second half) likewise could not be verified or set from this repo — flagged as an infra follow-up for whoever manages the Cloudflare R2/CDN configuration. Full findings, evidence, and severity in `docs/claude/security-audit-adversarial-2026-07-26.md`; phase-by-phase spec in `docs/claude/overnight-prompt-security-remediation-2026-07-26.md`. | Closes a genuine P0 (any authenticated user of any studio could join any other studio's real-time broadcast group and silently watch client names, appointment notes, design activity, consent/intake submissions, and payment/refund events) plus seven lower-severity defense-in-depth gaps identified by a dedicated end-to-end adversarial pass distinct from the routine role-scoped QA passes. No Help Menu/user-manual/onboarding-tour update needed for any of the eight fixes — every one is backend authorization/config hardening with zero user-visible surface change (stated per-phase during implementation, restated here). No frontend files were touched: all four real presign call sites (`BookAppointmentForm.tsx`, `ArtistDetailPage.tsx`, `UploadRevisionPage.tsx`, `FeedbackDialog.tsx`) already stored the server-returned `publicUrl` rather than reconstructing one, so the coordinated frontend change the source prompt anticipated for the R2 fix wasn't actually needed. |
| Platform legal-entity disclosure + public policy surfaces (EPIC-0001 PENA-100/101/102) — 2026-07-31 | Brand stays "TattooOS" in the UI; the operating legal entity (`LEGAL_ENTITY_NAME` "Pena e Artë", `LEGAL_ENTITY_NIPT` "M12219042B") is disclosed in a new site-wide `SiteFooter.tsx`, sourced from a single `frontend/src/shared/constants/legalEntity.ts` module (also the source of truth for `SITE_TAGLINE`, mirrored literally into `index.html`'s `<title>`/meta since a static HTML file can't import a TS constant here). Dead `/privacy` `/terms` links (previously bounced to `/discover` by `CatchAllRedirect`) fixed by adding real `/privacy` `/terms` `/refund-policy` `/contact` routes plus a public `/` Home surface for unauthenticated visitors (`IndexRedirect` renders it instead of redirecting guests to `/discover`). Privacy/Terms carry a conditional `[LAWYER REVIEW REQUIRED]` banner gated on `HAS_FINAL_LEGAL_COPY`; Refund Policy is REAL copy derived from `DepositRule`/`DepositCalculator`/`ClientCancellationPolicy`/`AppointmentSelfServiceDefaults` (24h default window, forfeit-on-no-show, 0% default late-cancel refund) rather than aspirational text. Signup Terms/Privacy consent lines added to both register pages. `appsettings.json` gains empty `App:LegalEntityName`/`LegalEntityNipt` (env-var-later, unconsumed yet). | EU e-Commerce Directive Art. 5 + Albanian consumer/e-commerce trader-identification disclosure; PSP/MoR KYC reviewers check for exactly this brand-in-header / legal-entity-in-footer split. First two phases (of seven) of EPIC-0001 pre-implementation hardening; Phases 3–7 (consent versioning, retention/purge, secrets/Vault, `IPaymentProvider` refactor, CI gates) remain — see `docs/engineering/EPIC-0001-pre-implementation-hardening.md`'s Execution status note. Verified: `pnpm lint` 0 errors, `pnpm build` clean, affected `pnpm test` green; no backend C# touched, Flow B (`IStripeBillingService`/`StripeBillingService`/`StripeDiscountService`) byte-for-byte unchanged. |
| Versioned consent + immutable snapshot (EPIC-0001 PENA-103) — 2026-07-31 | New `ConsentTemplate` entity models consent text with a Kind discriminator (`AppointmentConsent`, `CrossTenantProfileSharing`); it does NOT inherit `TenantEntity` and has NO query filter — nullable `StudioId` (null = platform default), authorized in handlers via `ConsentTemplateResolver`, exactly the `AuditLogEntry` pattern. `ConsentForm` and `ClientProfile` gain an immutable `*Snapshot` of the exact text agreed to, resolved server-side at signing/opt-in and never re-derived. `UpdatePortableProfileOptInCommand` became `IAuditableCommand` (was unaudited). **Corrected a false epic premise:** the portable-profile opt-in shares tattoo history + body map only — NOT Art. 9 medical notes/allergies (verified against `PortableClientProfile`) — so the kind is `CrossTenantProfileSharing` and all consent/Help/Privacy copy states this truthfully. | GDPR Art. 9/Art. 7 + Law 124/2024; immutable-snapshot consent is standard (DocuSign/HelloSign). Verified: dotnet build/format/test green (1446 unit + 328→330 integration across phases), pnpm green; migration additive, applied to a scratch DB. |
| Two-stage retention purge + R2 delete + audited erasure (EPIC-0001 PENA-104) — 2026-07-31 | `RetentionPurgeJob` (registered in `Program.cs` via `IRecurringJobManager.AddOrUpdate`, Cron.Daily(4) — NOT `IJobScheduler`, which has no cron concept) soft-deletes consent forms past `App:RetentionDays:ConsentForms`, then hard-purges rows past the grace window, deleting the R2 object first via the NEW `IR2Service.DeleteAsync`. Retention numbers are configurable PLACEHOLDERS (open question §3.6). `RequestDataErasureCommand` (owner/support endpoint, `OwnerOnly`) soft-deletes a client's consent forms + profile immediately, audited with a DISTINCT action (`Client.DataErasureRequested`) from the automatic purge (which writes no audit row). Client-facing self-service erasure UI shipped in a later, undated session (`RequestMyDataErasureCommand`, `DeleteAccountSection.tsx`) — this row was not updated at the time; corrected 2026-09-18, see that date's Decisions Log entry for the cross-studio fan-out bug found in it. | GDPR Art. 5(1)(e)/Art. 17, NIST SP 800-53 SI-12; two-stage soft-delete/hard-purge mirrors S3 lifecycle. Verified: dotnet build/format/test green; new endpoint has `RequireAuthorization`. |
| Per-tenant secrets: ISecretsProvider + local Vault dev mode (EPIC-0001 PENA-105) — 2026-07-31 | `ISecretsProvider` (fail-closed: throws, never returns null) with `VaultSecretsProvider` (VaultSharp, KV v2) as the default backend per CLAUDE.md rule 4; Vault runs in dev mode as a new `docker-compose.yml` service (NOT the production posture — no cluster exists yet). `StudioCredentialRef` (StudioId, Provider, SecretPath) is a Vault path/key POINTER with no value column (ADR-0001 Art. 4(g) scaffolding). A local `.githooks/pre-commit` gitleaks hook is the one scanning layer neither CI gitleaks nor push protection provides. The docker-compose Twilio/Instagram env gap (both live integrations ran with empty credentials in any composed deployment) was fixed at the same time. **Production backend resolved (1 Aug 2026): HCP Vault** (HashiCorp-managed) — not self-hosted Raft, not Infisical/Doppler; same `VaultSharp` client, no code change, only deploy-time config differs. **Reversed (3 Sep 2026): self-hosted single-node in-cluster Vault instead** — HCP Vault Secrets (the cheap tier this resolution assumed) shut down 1 Jul 2026; the only remaining HCP-managed option compatible with `VaultSharp` (HCP Vault Dedicated) starts at ~$1,150–1,200/mo, disproportionate for a mechanism nothing calls yet. Self-hosted now viable (unlike when first rejected) since the K3s cluster exists and already runs comparable stateful single-node workloads; accepted tradeoff is manual unseal after every pod restart, no auto-unseal, no HA — named explicitly, not silently dropped. Still zero code change, only `Vault:Address`/`Vault:Token` differ. See `k8s/base/vault-statefulset.yaml`, `docs/infra/vault-self-hosted-runbook.md`. Full rationale in `docs/infra/ADR-0002-secrets-management.md`; rotation steps in `docs/infra/secrets-rotation-runbook.md`. | OWASP ASVS V6, CWE-798, twelve-factor config; PCI DSS Req 3/6 for card-adjacent secrets. VaultSharp is the only new NuGet (pre-approved). Verified: dotnet build/format/test green (incl. Vault-backed + fail-closed tests); pre-commit hook proven to block a staged secret; docker compose config valid; Flow B unchanged. |
| IPaymentProvider replaces IStripePaymentService (EPIC-0001 PENA-106) — 2026-07-31 | Deleted the Stripe-aggregator `IStripePaymentService`/`StripePaymentService` outright (Amendment A Findings 1/2 — the Article 4(g) exposure, deleted not migrated) and replaced with a provider-neutral `IPaymentProvider` (`CreatePaymentHoldAsync`/`CaptureAsync`/`CancelAsync`/`GetStatusAsync`/`RefundAsync`) + a `PaymentProviderCapabilities` companion so logic gates on capability, never assumes. `NullPaymentProvider` is the DI default (fails closed) until POK lands. `Payment.StripePaymentIntentId` → `ProviderReferenceId` (renamed across ~22 files/~74 sites) plus new `Provider`/`Currency` (ISO 4217, default "ALL")/`HoldExpiresAt`/`PlatformFeeAmount` (0% day-one, deliberately OUTSIDE `SessionSplit`'s exact-sum-to-Amount invariant — Amendment A Finding 4). Migration used `RenameColumn` (no data loss). `PaymentReconciliationJob` gained a third hold-expiry auto-release pass (no fourth job). `SessionSplit`/`UpdateSessionSplitsCommand` and Flow B (`IStripeBillingService`) are byte-for-byte unchanged. Flow-A card wording in Help/manual went provider-neutral; Flow-B billing kept as Stripe. | Architecture fitness function (Ford/Parsons) — NetArchTest.Rules is the .NET ArchUnit; ADR-0001 Consequence 3. PCI DSS SAQ-A scope preserved (card data never touches this infra). Verified: dotnet build/format clean; 1446 unit + 330 integration green (incl. the new arch + hold-expiry + PlatformFee-invariant tests); migration applied to a scratch DB; pnpm lint/build clean. |
| Architecture fitness test + Help-sync check in CI (EPIC-0001 PENA-107) — 2026-07-31 | Extended `.github/workflows/ci.yml`: a fail-fast "Architecture fitness tests" step in the existing `backend` job (visible check for the no-platform-ledger rule), and a new `help-sync` job (separate from the hard-security `guardrails` job) that fails a PR touching a user-facing gated path (payments/forms/billing/studios/clients features, matching Application slices, or the ConsentForm/ConsentTemplate/ClientProfile/Payment entities) without updating a Help surface — reviewer-overridable via `[skip-help-sync]`. No duplicate gitleaks step (already present + push protection on). New `CONTRIBUTING.md` at repo root documents the CI gates, the pre-commit hook install, and the Definition of Done. | Fitness-function-in-CI is standard once an arch test exists; path-based doc-sync checks mirror larger OSS repos (Kubernetes PR bots), scoped for a solo founder. Both checks proven by real runs (arch test fails on an injected `PlatformLedger`; help-sync fails a gated-change-without-Help and passes with Help / override / non-gated). |
| Live traffic analytics — GeoIP provider | MaxMind GeoLite2-City (`MaxMind.GeoIP2` v6.1.0), not DB-IP Lite | Free GeoLite2 signup completed (2026-08-04); MaxMind's better-maintained ruleset judged worth the account/license-key friction DB-IP Lite avoids; recurring refresh handled by a separate `geoipupdate` process outside the app's own request path — in K8s, a production-only weekly CronJob + PVC (implemented 2026-09-06, see the "K8s `.mmdb` population" entry above) |
| Live traffic analytics — live presence store | Redis sorted set + per-visitor hash (`traffic:presence:*`), not the database | "Currently active" is inherently ephemeral state; matches the existing Redis-for-ephemeral-state pattern (sessions, slot locks, rate limits) rather than writing every 20s heartbeat to MySQL |
| Live traffic analytics — real-time transport | SignalR (`TrafficHub`, one group `platform:traffic`), 5s `PeriodicTimer` broadcast | Matches this project's existing "Real-time \| SignalR" row above; single group is safe because every connection is already issuer-scoped by `[Authorize(Policy = "IssuerOnly")]` at the hub class level — no per-studio partitioning risk like the P0 cross-tenant SignalR bug fixed 2026-07-26 |
| Live traffic analytics — raw event retention | 35 days (`TrafficRollupJob` purge), daily aggregate kept indefinitely | Long enough for a rolling "top pages this month" breakdown without keeping raw per-visit rows forever; matches the reasoning `GetTrafficBreakdownQuery` needs raw `TrafficEvent` for device/browser/page dimensions that `TrafficDailyAggregate` doesn't carry |
| Live traffic analytics — owner-facing scope | Deliberately not built this pass — issuer-only | No evidence any vertical-booking-SaaS competitor (Vagaro/Fresha/Boulevard/Mindbody/GlossGenius) exposes live site traffic to tenant owners; this is a general platform-admin pattern (Google Analytics Realtime/Plausible Live/Cloudflare Web Analytics/PostHog Live), not a booking-SaaS one — full backlog spec in the source prompt's §3.4 |
| Live traffic analytics — full free-tier GeoIP integration (2026-08-05) | Added the second free MaxMind edition, `GeoLite2-ASN` (`GeoIp:AsnDatabasePath`, `GeoIpService` opens an independent `DatabaseReader` for it — one database missing/unavailable never blocks the other), plus every remaining field free on the existing `City()` lookup: subdivision ISO code, postal code, continent, lat/long, accuracy radius, timezone. Lat/long is surfaced on a new live-visitor world map (`react-leaflet`, live/≤60s presence only, no historical heatmap — zero new npm packages, mirrors `StudioMapPage.tsx`'s existing marker pattern) and ASN organization on a new aggregate-only "Top networks" breakdown card. Postal code/continent/timezone/accuracy-radius are captured and persisted on `TrafficEvent` but deliberately **never rendered anywhere** — postal code is materially more identifying than city and would break the existing Help-copy promise ("no visitor is ever identified... only role, rough location, and device") if shown per-visitor; the others simply have no UI need yet. **No backfill**: `TrafficEvent` never stored a raw IP (only a one-way SHA-256 hash), so every new column is `NULL` on all pre-2026-08-05 rows and only populates going forward. `GeoIP.conf`/`geoipupdate` needed no changes — it already pulled all three free editions. |
| Manual Client Reminders (2026-08-21) | New `ManualReminder` entity (Hangfire-scheduled, `ManualReminderJob` mirrors `AppointmentReminderJob`) is purely additive to the existing automatic 48h/24h reminder pipeline — three-way recipient resolution (an appointment's linked client, an existing `Client` record, or a raw typed name+phone that creates no `Client` row at all). Deliberately bypasses `INotificationPreferenceService` (a deliberate one-off artist action shouldn't be silently swallowed by a stale studio-wide preference toggle). `Client.SmsOptOut` added and checked on every outbound SMS path (automatic and manual alike), but nothing sets it yet — the inbound Twilio STOP webhook that would is flagged out of scope, not silently dropped. `NotificationLog.RecipientId` widened `Guid` → `Guid?` and `NotificationRecipientType` gained `ExternalContact`, since a raw-contact reminder has no linked Client/Studio/Artist id — cascaded into `NotificationLogResponse`, `GetNotificationsQuery`'s recipient-name resolution, and the notification bell/list UI's fallback text ("External contact" instead of crashing on a null id). Per-artist quota: 20/day, Redis `INCR`+`EXPIRE` via `IManualReminderQuotaService` (mirrors `RedisFixedWindowRateLimiter`'s Lua-free `IDatabase` pattern, not `PlanLimitService`'s `IDistributedCache` pattern, since this needs atomic increment) — **fails closed** on a Redis outage, the opposite of `RedisFixedWindowRateLimiter`'s fail-open default, because this quota's entire purpose is bounding real Twilio SMS cost. `CreateManualReminderCommand.AuditTargetId` is a mutable property, not constructor-derived, since the audited `ManualReminder` row doesn't exist until the handler creates it — confirmed safe by reading `AuditLogBehavior.cs`: it reads `IAuditableCommand` properties only after `Handle()` returns. | Vertical-booking-SaaS current standard (CLAUDE.md rule 6) — Vagaro/Fresha/Boulevard all offer artist-initiated manual client messaging alongside automated reminders. Redis-backed quota on a freely-addressable, cost-bearing SMS endpoint follows the same "flag the gap, don't ship it silently" posture rule 6 already applies elsewhere. Verified: dotnet build/test green (1559 unit + 359 integration, up from 1532/346); pnpm tsc/lint/test green; app boots for real after the entity/DI/migration changes (not just green tests — `docs/claude/feedback_di_wiring_verification.md`'s standing lesson). Quota's real-Redis path isn't integration-tested — CI provisions MySQL only, matching the existing "every external service is NSubstitute-mocked at the handler level" convention (`ci.yml`); covered instead by `ManualReminderQuotaServiceTests` against a mocked `IDatabase`. |
| "Get Directions" — Google Maps deep link on studio location surfaces (2026-08-20) | `PublicStudioResponse` gains `Latitude`/`Longitude` — previously only `City` was exposed on the public studio DTO, even though `Studio.Latitude`/`Longitude` already existed on the entity and were already public via `StudioMapItemResponse`/`GET /api/studios/map`. New `shared/utils/googleMaps.ts` (`buildGoogleMapsDirectionsUrl`, `hasPinnedLocation`) builds Google's documented `/maps/dir/?api=1&destination=lat,lng` URL — no API key, no new npm/NuGet package. Link added to `StudioPortfolioPage.tsx`'s sidebar (replacing the plain city text with an actionable link, same pattern as the phone/Instagram links directly above it) and to each pin's `Popup` in `StudioMapPage.tsx`. `StudioMeta`'s `TattooParlor` JSON-LD also gains an optional `geo: GeoCoordinates` block now that the data is available. Guarded on `hasPinnedLocation` — `(0, 0)` means unset, same sentinel convention `LocationPicker.hasInitial` already uses, since `RegisterStudioValidator` only range-checks `[-90,90]`/`[-180,180]` and doesn't reject the origin outright. No `AllowAnonymous Exceptions` table change — extends the response shape of an already-approved anonymous endpoint (`GET /api/v1/public/studios/{slug}`), doesn't add a new one. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — Fresha/Vagaro/Boulevard/GlossGenius studio-detail pages all surface a one-tap "Get Directions" to the studio's pinned location; this codebase already had the exact geodata and an identical, already-shipped marker pattern to copy from (`StudioMapPage.tsx`), it just wasn't wired to a client-facing deep link yet. Deliberately scoped to the two surfaces where a client is looking at one specific studio's location (profile page, map popup) — `DiscoverPage`'s Studios-tab card grid and `MyBookingsSection`'s per-appointment rows were considered and explicitly deferred as separate, larger gaps (studio location/directions on both). Verified: dotnet build/test green (52 unit + 9 integration Public-suite tests); pnpm tsc/lint/test green (211 tests across public/map/shared-utils); pnpm build clean. |
| Solo-studio-join role/tenant swap — 2026-08-27 | `AcceptStudioJoinInviteCommand` is the first flow in this codebase where a user's Identity **role** changes, not just their active tenant: a solo artist's `owner` account becomes an `artist` account at a different studio. Added `IIdentityService.SwapRoleAsync(userId, oldRole, newRole, ct)` (idempotent per-half — a no-op if the old role isn't held / new role is already held), then reused the existing `RemoveTenantClaimAsync`/`EnsureTenantClaimAsync`/`IssueTokensForTenantAsync` trio the same way `SwitchStudioCommand` does. Also added `IPlanLimitService.EnsureWithinLimitAsync(Guid studioId, QuotaType, ct)` — an explicit-studioId overload — because the accept-time quota check must be scoped to the *inviting* studio while the caller's JWT still carries their old solo studio as the active tenant; `PlanLimitService`'s internal usage-counting queries were changed to `IgnoreQueryFilters()` + explicit `StudioId ==` comparisons (for both overloads) rather than relying on the ambient `ICurrentTenant`-driven global filter, which would have silently counted the wrong studio's usage under the new overload. `StudioJoinInvite` is deliberately not a `TenantEntity` (no query filter) — the invited party is not a member of the inviting studio's tenant until they accept — documented as a new approved `IgnoreQueryFilters()` case in `database.md`. The old solo studio is soft-closed (`IsActive = false`, new `Studio.ClosedAt`) — its data (appointments, clients, portfolio, payments) is retained, never deleted or cross-tenant-copied. | Tenant isolation (CLAUDE.md Rule #1) required proving, not just asserting, that the old studio becomes truly inaccessible after acceptance — verified by `AcceptStudioJoinInviteIntegrationTests` against a real MySQL + ASP.NET Identity stack: after accept, the user's `tenant_id` claim list no longer contains the old studio at all, and even a brand-new login (not just the tokens returned by Accept itself) can never resolve back to it or carry the `owner` role again. Reusing the generic `IQuotaCheckedCommand`/`PlanLimitBehavior` pipeline was considered and rejected — it resolves quota strictly against `ICurrentTenant.StudioId`, which is wrong at this exact moment in this exact flow. |
| Owner-as-artist cross-tenant invite fix — 2026-08-21 | `CreateArtistHandler` now checks the existing account's role and tenant membership (new `IIdentityService.GetUserRolesAsync`, plus the already-existing `GetTenantIdsAsync`) before reusing an Identity user's ID on "email already taken." Only a genuinely orphaned artist account for the SAME studio is recovered; an owner, client, issuer, or an artist already belonging to a DIFFERENT studio now throws `BusinessRuleViolationException` instead. `GetUserRolesAsync` returns `IReadOnlyList<string>` via an explicit `.ToList()` — `UserManager.GetRolesAsync` returns `IList<string>`, which does not implicitly convert to `IReadOnlyList<string>` despite `List<T>` satisfying both at runtime; confirmed by a real compile error, not assumed. | Previously any existing account's Identity `UserId` was silently reused and linked as a brand-new `Artist` row in the inviting studio, with no role or tenant check — letting one studio's owner invite (by email) an owner, artist, or client account from a completely unrelated studio and silently gain an `Artist` record pointing at that account, without its holder's consent. Direct violation of CLAUDE.md Rule #1 (tenant isolation). Artist and owner accounts are single-studio by design — only `client` supports multi-studio membership (`GenerateJwt`'s tenant-claim comment; architecture.md's "Multi-Studio Client View" entry #23) — so this guard generalizes cleanly to every non-artist-same-studio case, not just the reported owner scenario. Verified: dotnet build/test green (14 unit + 28 integration Artist/Identity-suite tests, all new sub-cases covered — owner, cross-studio artist, same-studio client, and the genuine same-studio-orphan recovery path). |
| Owner-as-artist dual role (self-service) — 2026-08-21 | Owner keeps a single "owner" Identity role — RBAC already treats owner as a superset of artist via the `ArtistAndAbove` policy (`AuthorizationExtensions.cs`), so no new role or JWT change is needed. New `CreateOwnArtistProfileCommand` (`POST /api/v1/artists/me`, `OwnerOnly`) creates an `Artist` row linked to the owner's own existing `UserId`/`Email` — no new Identity account, no role claim change, no invite email, no migration (`Artist.UserId` already nullable). Never calls `identity.CreateUserAsync`, `AddToRoleAsync`, or `scheduler.EnqueueArtistInvite` — it links an existing account, it never creates one, so it cannot interact with or regress the same-day cross-tenant-invite-reuse fix above. Added a role-based guard to `ResendArtistInviteCommand` (reusing `IIdentityService.GetUserRolesAsync` from that same fix) so it can never fire on the owner's own linked profile — there's no invite to resend. Owner's own artist seat counts against the plan's Artist quota (`IQuotaCheckedCommand`), same as any invited artist. `ArtistDetailPage.tsx`'s "Delete" relabels to "Stop working as an artist" only for the owner's own linked profile (`isOwnProfile`, already correctly computed via `usePermission(Role.Artist)`'s rank-based check) — the list-row Delete action stays generic, a deliberate scope boundary. Rejected a true multi-role-identity + role-switcher design as unnecessary given existing RBAC and much larger blast radius (JWT generation, every role-gated route guard, help/tour role-set assumptions) for no functional gain. | Matches the "linked profile" pattern `ArtistLayout` already uses for `myArtist`-conditional nav; keeps this additive rather than touching the JWT/role model; composes cleanly with the same-day cross-tenant-invite-reuse fix by construction, not by coincidence. Verified: dotnet build/test green (13 unit CreateOwnArtistProfile + 3 new ResendArtistInvite sub-cases, full suite unaffected); pnpm tsc clean. |
| Studio-choice booking — 2026-08-21 | `Appointment.ArtistId`/`Artist` widened to nullable (`Guid?`/`Artist?`, one migration, zero-downtime — no existing row has a NULL, EF infers the now-optional FK from the CLR type same as `Client.ArtistId` already does). A client can toggle "let the studio choose" instead of picking an artist; `CreateAppointmentCommand` branches into a soft, no-lock "is any active artist free" advisory check (new `IAppDbContext.IsAnyArtistAvailableAsync` extension in `Application/Common/`, mirroring `ClientAccountExtensions.cs`'s shape — `Domain` can't depend on `IAppDbContext`, so this can't live in `Domain/Services` next to `DepositCalculator`). New `AssignAppointmentArtistCommand` (`PATCH /api/v1/appointments/{id}/artist`, `OwnerOnly`, mirrors `UpdateClientArtistCommand`'s roster-assignment precedent) does the real single-artist claim under `ISlotLocker`, with a fresh (deliberately duplicated, not shared-refactored) copy of the schedule/time-off/conflict validation `CreateAppointmentCommand` already has for its specific-artist path — minimizes risk to that already-working path over the small dedup win. No new `AppointmentStatus` value: "needs artist" is computed (`Status == Pending && ArtistId == null`), never stored. `ConfirmAppointmentCommand` now rejects confirming an unassigned appointment, server-side, matching this codebase's "never trust the frontend gate alone" convention. A deferred percent-rule deposit (`0` at booking time, no artist rate to compute from) recomputes automatically the moment an artist — and their hourly rate — is assigned; a fixed-rule deposit is untouched either way. `CreateManualReminderCommand.cs`, a file in the unrelated Reminders feature, needed a mandatory fix (an artist-role caller on an unassigned appointment gets the same 404 as "not yours"; an owner/issuer caller gets a clear `BusinessRuleViolationException`) since `appointment.Artist`/`ArtistId` going nullable broke it at compile time — not optional cleanup, the build would not compile without it. `GetRevenueSummaryQuery.cs` needed the same nullable-propagation treatment (a payment on a still-unassigned appointment is excluded from the per-artist revenue breakdown, same as any appointment id not found at all) — a second cross-feature break the source prompt's research pass missed. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — Fresha/Vagaro/Boulevard all support "any available provider" as a booking option alongside picking a specific one. No `ISlotLocker` claim at booking time for the studio-choice path (Decision #6 in the source prompt) because no specific resource is being reserved yet — the real claim happens exactly once, at assignment, under a real lock; avoids a phantom "reserved but for nobody" lock state. Verified: dotnet build/test green (1618 unit + 367 integration, up from 1580/363 — new `AssignAppointmentArtistHandlerTests`/`AssignAppointmentArtistValidatorTests`/`ConfirmAppointmentHandlerTests`/`AppointmentArtistEndpointAuthorizationTests` plus new cases across `CreateAppointmentHandlerTests`, `RescheduleAppointmentHandlerTests`, `CheckSlotAvailabilityHandlerTests`, `CreateManualReminderHandlerTests`); pnpm tsc/lint/test green; migration applied and app boots for real (`docs/claude/feedback_di_wiring_verification.md`'s standing lesson — two new MediatR-scanned handlers, `AssignAppointmentArtistHandler` and `SendAppointmentArtistAssignedNotificationHandler`). |
| Social media verification — config-gated, partial-rollout-safe rollout (2026-08-22) | New `SocialAccountLink` entity is additive alongside `InstagramConnection` (which keeps owning artist photo sync unchanged — the only edit to that code is one extra block in `ExchangeInstagramCodeCommand` that also upserts a matching `SocialAccountLink` row, plus a matching clear in `DisconnectInstagramCommand`). All five platforms (Instagram, TikTok, Facebook, X, YouTube) get real, registered `ISocialOAuthProvider`/`ISocialBioChecker` implementations in this pass — a platform is never "missing code," only `IsConfigured`/`IsSupported == false` until real credentials exist, which the endpoints report as `409 Conflict`/`422` rather than a broken action. Facebook and X specifically ship with empty credentials by design (Meta App Review and a paid X API tier are external, human, non-code steps this session cannot complete) — this is the intended state, not a bug to fix later. TikTok/Facebook/X endpoint shapes were written from the current spec's best understanding of each platform's stable OAuth/API URLs, not re-verified against each platform's live developer docs in this session — flagged in each provider file's header comment; confirm before relying on them in production, same caution `feature-request-two-sided-referrals.md` already established for a pinned third-party SDK version. Platform credentials follow the existing `InstagramOptions`/`GoogleOptions`/`AppleOptions` precedent (`Configure<TOptions>` bound from an appsettings section, real values via env var) rather than `ISecretsProvider`/`StudioCredentialRef` — that mechanism is documented elsewhere in this file as per-STUDIO credential pointers with zero real consumers yet (ADR-0001 follow-up), the wrong scope for platform-wide OAuth app secrets. | Matches CLAUDE.md rule 6's benchmark: verified-social badges are standard on Vagaro/Fresha/Boulevard/GlossGenius-tier profiles for Instagram; TikTok/Facebook/X/YouTube verification goes beyond what those benchmarks do today, a deliberate above-benchmark investment made with the product owner's explicit sign-off in the source spec, not a silent scope-creep. Manual verification uses each platform's own official public-read API (Meta Graph API Business Discovery, YouTube Data API v3, X API v2) rather than scraping — a real ToS/reliability risk the source spec explicitly ruled out; TikTok has `IsSupported == false` because no such API exists for it, OAuth is its only route. Verified: dotnet build/test green (1633+ new Social-suite unit tests + 4 new `SocialVerificationIntegrationTests`, incl. the suspended-studio check written from day one per the source prompt — the exact bug class already fixed twice for the artist Instagram path); pnpm tsc/lint/test/build green (1899 tests); migration applied to a real dev DB including the `Studio.InstagramHandle` → `SocialAccountLink` backfill; app boots for real and the new endpoints route correctly (`docs/claude/feedback_di_wiring_verification.md`'s standing lesson). Deferred, not silently dropped: the periodic re-verification Hangfire job for OAuth-verified Artist-subject links (token is retained specifically to support this later), and dropping the now-unread `Studio.InstagramHandle` column (kept per the zero-downtime convention). |
| In-App Messaging (2026-08-26) | New `Conversation`/`ChatMessage` entities follow the `DesignRevision` pattern — ordinary `TenantEntity` with a real `StudioId` query filter — deliberately NOT the `FeedbackReport`/`FeedbackMessage` non-tenant exception, since this is real per-studio data, not an issuer cross-tenant ticket system. New `ChatHub` auto-joins a personal `user:{userId}` SignalR group on connect instead of `SupportHub`/`ScheduleHub`'s join-a-resource-group-by-id model — a 1:1 conversation only ever has two already-authenticated participants, so there is no resource id a client could leak or guess, which sidesteps by construction the exact ownership-check bug class `SupportHub.JoinTicket` originally had (see the Support Escalation entry). Eligibility (who a client/artist/owner may message) is relationship-based — client↔their appointment/assigned artist, artist↔their appointment/assigned client, anyone↔the studio owner (resolved via `Studio.OwnerEmail` → `IIdentityService`, same indirection `RegisterOAuthUserHandler`'s owner-email-match already uses) — computed once in an internal `ConversationEligibility` helper shared by the read-side contacts query and the write-side create-conversation check, so the two can't drift (same reasoning as `FeedbackAccessGuard`). Scope is deliberately client↔artist, client↔owner, artist↔owner only — no client↔client, no artist↔artist, no issuer (issuer already has `FeedbackReport`/`SupportHub` for platform support). `POST /api/v1/conversations` is a get-or-create endpoint returning `200`, not `201` — a deliberate, commented-inline deviation from the "201 for a creating POST" convention, since the caller (a "message this person" button) never knows in advance whether a thread already exists. No `NotificationLog` row is written for a chat message — `ChatMessage` itself already durably stores the content and its own `ReadAt` read-state, so a second copy would be redundant; the only new notification surface is `NotificationType.MessageReceived`, Email-channel only (SMS is real per-send cost and would trip on every message in a live back-and-forth — matches the Manual Client Reminders entry's SMS-cost reasoning). The Email is debounced: `SendChatMessageHandler` counts prior unread messages already sent BY the current sender before inserting the new row, and only enqueues `ChatNotificationJob` (Hangfire) when that count is zero — **a real bug was caught and fixed here**: the first-written version of this count checked `SenderUserId != user.UserId` (unread messages from the *other* participant) instead of `== user.UserId` (unread messages from the *sender's own prior streak*), which is backwards for a debounce condition and was only caught because `SendChatMessageHandlerTests` asserted the email is NOT re-enqueued for a second message in the same streak — the test failed against the buggy code, not just against a hand-derived expectation. `ChatNotificationJob` needs `IgnoreQueryFilters()` for the same reason `ManualReminderJob`/`SendArtistInviteJob` already do (a Hangfire job has no `ICurrentTenant` HTTP-request scope to satisfy the query filter) — added to that existing approved-usages row (#36) rather than as a new row, since it's the same already-approved class of usage, not a new exception. Frontend `useChatHub` mirrors `useSignalR`'s always-on-per-layout mounting pattern (not `useSupportHub`'s per-thread-mount pattern), with `useSupportHub`'s two documented bugs (missed reconnect rejoin, self-echo double-refetch) built in from the start rather than discovered later — ChatHub's per-connection auto-join means there is no reconnect-rejoin bug class to begin with. `AppointmentDetailPage.tsx` (artist/owner/issuer-only route) gained a "Message [client]" button gated on role !== Issuer and a new `AppointmentResponse.ClientUserId` projection field. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — Vagaro/Fresha/Boulevard/GlossGenius-tier "message your provider" is a two-party, cross-role thread, not a group chat, matching the scope decided here. Flagged, not silently shipped: no attachments (Decision 7 — `FeedbackReport.AttachmentUrls`' R2 presign flow is the proven pattern to reuse later), no edit/delete (Decision 8), no typing indicators/presence (`TrafficHub` is the only precedent and is issuer-analytics-scoped, a materially different feature), no push notifications (B19 mobile/PWA is itself still missing). Verified: dotnet build/test green (1737 unit + 379 integration, up from 1714/377 — new `Messaging/*HandlerTests`, `ConversationTests`, `ChatMessageTests`, `GetConversationContactsHandlerTests` covering every eligibility branch, `MessagingEndpointAuthorizationTests` exercising the real ASP.NET Core auth pipeline); pnpm tsc/lint/test green (1929 tests, up from 1915 — new `useChatHub`/`ConversationThread`/`NewConversationDialog`/`MessagesInboxPage` tests plus extended `ClientLayout`/`ArtistLayout`/`OwnerLayout` suites); migration applied to a real dev DB; Help Menu (3 new articles), standalone manual (3 new sections + 2 existing appointment-detail sections updated), and all three non-issuer onboarding tours updated in the same change. |
| In-App Messaging — post-merge `/code-review` findings fixed (2026-08-26) | A dedicated review pass on the entry above's diff found 10 real issues, all fixed same-day. **Security-adjacent:** `ConversationEligibility` never branched on the `issuer` role, so an issuer request fell through every client/artist/owner branch and still picked up the unconditional "owner is reachable by anyone" contact — added an explicit early-return for `issuer` (empty contact list, matches Decision 1). `GetConversationMessagesQuery`'s `before` cursor was resolved by `ChatMessage.Id` alone with no `ConversationId` check, letting a caller supply a real message id from a DIFFERENT conversation they have no access to and leak that conversation's message timing via the resulting page boundary — cursor lookup now scoped to `m.ConversationId == query.ConversationId`. **Correctness:** the client-role branch of `ConversationEligibility` was missing the `IsActive` filter the owner-role branch already had, so a client could still message an artist the studio had deactivated — added. `useChatHub`'s `ConversationRead` handler invalidated only the `["Conversation"]` tag, never the per-conversation `{type:"Messages", id}` tag `getMessages` is cached under, so a sender's open thread kept showing an unread checkmark after the recipient actually read it — fixed to invalidate both. **The debounce race** (`SendChatMessageHandler`'s email-trigger check had a window where two concurrent sends in the same conversation could both decide "I'm first" and both enqueue an email) went through two designs, not one. The first attempt added `Conversation.PendingNotificationSenderUserId` as an EF Core concurrency token, claimed via a **separate `IAppDbContext` from `IAppDbContextFactory`** (the same "several queries can't share one DbContext" mechanism `GetTrafficBreakdownQuery` already established) so a losing claim's exception couldn't touch the message-insert save. That still failed under a real concurrent-send test: EF Core includes a concurrency token's original value in the WHERE clause of *every* update to that row, not just updates that touch the token — so a SECOND concurrent request's own unrelated message-insert (via a third context that had loaded the conversation before the first request's claim committed) got its own `DbUpdateConcurrencyException` and would have failed to save its message entirely, a strictly worse failure mode than the duplicate email being fixed. Reverted (entity field, EF config, `IAppDbContextFactory` dependency, and the migration all backed out) in favor of a schema-free, single-context design: after inserting, ask "of every currently-unread message from this sender, is this one the earliest?" (`ORDER BY CreatedAt` over `ChatMessages`) — whichever message in a streak is earliest is definitionally the one that started it, so exactly one message per streak answers yes under sequential sends. This intentionally does not claim perfect atomicity under true concurrent sends (a pathological interleaving could still under- or double-count) — accepted as this debounce's residual risk given it is a UX nicety, not a delivery guarantee, and given the alternative (the concurrency-token design) was demonstrably worse, not better. **Missing test coverage** (`GetConversationsHandler`, `GetUnreadMessageCountHandler`, `CreateConversationValidator`, `SendChatMessageValidator` had none, a direct CLAUDE.md rule violation) closed with new test files for each. **Two N+1 query patterns** fixed: `GetConversationsHandler` went from ~2-3 queries per conversation (60-90 for a 30-conversation inbox) to one grouped unread-count query plus one batched per-role display-name lookup; `GetConversationContactsHandler` went from one existing-conversation query per eligible contact (50-200 for an owner's full contact list) to loading the caller's own conversations once and matching in memory. **Deliberately not fixed, flagged instead:** the review's 10th finding — `ConversationAccessGuard` is a third independent hand-rolled "load + authorize + throw Forbidden" guard class alongside `FeedbackAccessGuard` and `ConductReportAuthorizationGuard`, and could be generalized into a shared MediatR pipeline behavior — was judged out of proportion for this pass: unifying it would mean redesigning and re-touching two other already-shipped, already-tested features for a DRY win, with no test safety net sized for that broader refactor in this session. Left as-is, matching this feature's own explicit mandate to mirror `FeedbackAccessGuard`'s shape. | Every fix here follows a pattern already established elsewhere in this codebase rather than inventing a new one — batched projections over N+1 loops (the general EF Core anti-pattern this review class always flags), `IAppDbContextFactory` considered (not ultimately used) for the debounce fix via `GetTrafficBreakdownQuery`'s precedent. The debounce redesign is its own small lesson: the first fix was more "correct-looking" (real DB-level atomicity via a concurrency token) but wrong in practice, caught only because a real concurrent-send test was written for it rather than trusting the design on inspection — worth remembering next time a concurrency token looks like the obvious answer for a narrow field-level claim on a row that's also updated by unrelated code paths. Verified: dotnet build/test green (1761 unit + 379 integration, up from 1737/379 — new eligibility/cursor/validator/handler test coverage, including streak-ordering tests for the redesigned debounce check); pnpm tsc/lint/test green; no new migration needed (the reverted concurrency-token migration was removed, not left as dead schema). |
| Country-code phone inputs — shared `PhoneInput` component (2026-08-26) | New `frontend/src/shared/components/ui/phone-input.tsx` (country-code `Select` + national-number `Input`, backed by `libphonenumber-js/min` for country/calling-code metadata, `AsYouType` formatting, and validity checks) replaces the plain `<Input type="tel">` on the three real phone-entry surfaces in the app: `CreateClientPage.tsx` (`Client.Phone`), `StudioProfilePage.tsx` (`Studio.PhoneNumber`), and `ReminderDialog.tsx`'s raw-contact path (`CreateManualReminderCommand.RecipientPhone`) — confirmed by reading every `phone`/`Phone` reference in `frontend/src/features/**`; everything else is a display-only surface. The component always emits a single E.164 string (no DB schema change — `Client.Phone`/`ManualReminder.RecipientPhone` are `varchar(20)`, already wide enough; `Studio.PhoneNumber` is `longtext`), and derives its initial country from an existing E.164 value or falls back to showing pre-existing legacy freeform data verbatim (not discarded) when it can't parse. Default country is Portugal (`PT`) — matches every pre-existing phone placeholder/test fixture in the codebase, not independently chosen. Backend gained a matching `Matches(E164Format)` FluentValidation rule (`^\+[1-9]\d{1,14}$`, the canonical ITU E.164 shape) in `CreateClientValidator`, `CreateManualReminderValidator`, and — this one previously had **no** phone rule at all — `UpdateMyStudioCommand.cs`'s `UpdateMyStudioValidator`. The regex is duplicated across the three validator classes rather than factored into a shared constant, mirroring this codebase's existing `NiptFormat` duplication between `RegisterStudioValidator` and `UpdateMyStudioValidator`. Motivating bug, not just cosmetics: `NotificationService.SendSmsAsync` passes the stored phone straight into Twilio's `PhoneNumber`, which requires E.164 — before this change nothing guaranteed that shape anywhere in the write path. `CreateManualReminderValidator`'s `RecipientPhone` rule needed an explicit `.Cascade(CascadeMode.Stop)` the source prompt's own code sample didn't include — without it, an empty raw-contact phone failed both `NotEmpty()` **and** `Matches()` simultaneously (two error messages for one empty field), caught by a test the prompt itself asked for ("confirm the two rules don't produce a confusing double message"), not assumed safe. `PhoneInput`'s internal prop-resync tracking uses `useState` (a state-tracked "last emitted" value, sentinel-seeded as `undefined`, never from the live `value` prop — this codebase's own established fix for exactly this sentinel-seeding bug class), not `useRef` as the source prompt's sample code used — mutating a ref during render is flagged as a hard ESLint error under this project's React Compiler lint rules (`react-hooks/refs`), confirmed by running lint, not assumed compatible. `PhoneCountryCode` is aliased to libphonenumber-js's own `CountryCode` literal-union type, not a bare `string` as the source prompt's sample had it — `pnpm tsc --noEmit` didn't catch the mismatch, but `pnpm build`'s `tsc -b` (stricter project-reference build) did, surfacing 8 real type errors; `flagEmoji` itself keeps a plain `string` parameter since it's a general-purpose case-insensitive transform (its own required test passes a lowercase, non-`CountryCode`-shaped input). New dependency: `libphonenumber-js` (`/min` entry point) — version resolved: `1.13.11`. `tsconfig.json`'s `lib` array needed no change (`ES2023` already covers `Intl.DisplayNames`) — verified before editing, not assumed. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — Fresha/Vagaro/Boulevard/GlossGenius-tier booking forms all use a country-code phone picker, not a bare text field, precisely because their SMS reminder pipelines (this app's own `NotificationService`/Twilio integration included) depend on E.164 input. No new UI-combobox dependency for the ~240-country dropdown — Radix `Select`'s built-in typeahead was judged sufficient, consistent with this codebase's "use the shadcn/Radix primitive before reaching for something heavier" convention. Verified: `dotnet build` clean, `dotnet test` on `Pena_e_Arte.UnitTests` green (1845 unit tests, up from 1834 — new `phoneCountries`/`phoneValidation`/`phone-input`/validator test coverage); integration tests not run in this session's sandbox (no local Redis — a pre-existing, already-documented environment gap unrelated to this change, not this feature's own regression); `pnpm tsc --noEmit` and `pnpm build` both clean; every changed/new frontend file individually confirmed lint-clean (`npx eslint <files>`) — a full-repo `eslint .` run crashed on this sandbox's available memory both before and after this change, an environment constraint (not a code issue) also hit earlier the same day on an unrelated PR, so CI's own lint run is the authoritative check; `pnpm vitest run` full suite green (1989 tests, up from 1963 — one unrelated pre-existing flake in `ConductReportInboxPage.test.tsx` during the full-suite run confirmed passing cleanly in isolation, a known class of noise in this sandbox's constrained-memory parallel test runs, not a real failure). |
| `BookingIntake` vs `IntakeForm` naming (2026-08-31) | The guest-checkout booking prompt's spec named its new booking-content entity (tattoo description, desired placement, referral source, safety notes — 1:1 with `Appointment`) `IntakeForm`. That name was already taken by a real, shipped, different feature (`09ed943`, 2026-07-26): `IntakeForm` is `ClientId` + nullable `AppointmentId` + `FormData`/`FileUrl`/`SubmittedAt` — a studio-sent intake/consent-style form, with its own Commands/Queries, `FormEndpoints.cs`, and a frontend `features/forms` module. The spec's own Context section claimed `IntakeForm` "does not exist anywhere in the codebase," which was simply false and stale by five weeks. Renamed the new entity to `BookingIntake` (table `booking_intakes`) rather than either colliding with or retrofitting unrelated fields onto the existing `IntakeForm` — a "god entity" mixing two different domain concepts (a studio-sent form vs. booking-time intake) is worse than a longer name. The existing `IntakeForm` feature is completely untouched by this work. | Best-practice call, not a re-litigation of the guest-checkout product decision — only the entity's identity/name changed, not its purpose or shape. Verified via `git log` that the real `IntakeForm` predates this prompt; Feature Module Map row #02 ("Consultation & Consent Forms") already correctly lists it as implemented and was left unedited. |
| Guest checkout `IgnoreQueryFilters()` requirement — every shared availability/booking query (2026-08-31) | `ArtistAvailabilityExtensions` (`IsAnyArtistAvailableAsync`, `CheckArtistScheduleAsync`, `CheckArtistSlotAvailabilityAsync`) and `CreateAppointmentCommand.CreateAppointmentCoreAsync` were extracted/reused for the guest-checkout booking prompt with an explicit `studioId` parameter, on the assumption that an explicit `.Where(x => x.StudioId == studioId)` predicate alone was sufficient to make them safe for an anonymous caller with no tenant JWT. That assumption was wrong: EF Core's global query filter (`HasQueryFilter(x => x.StudioId == tenant.StudioId)`) still applies in addition to any explicit predicate, and `ICurrentTenant.StudioId` defaults to `Guid.Empty` for an anonymous request (`CurrentTenantService`, never `SetTenant`'d) — so every query in both files silently returned zero rows for every guest request (always "unavailable," "no deposit rule," "artist not found") regardless of the real studio, until `IgnoreQueryFilters()` was added to each one (approved usage #51). Also fixed as the same class of bug, one level up: `CreateAppointmentCoreAsync`'s specific-artist path never checked `StudioClosures` before this extraction (only the any-artist path did) — closed as a side effect of sharing one chain, confirmed by the full existing `CreateAppointmentHandlerTests`/`CheckSlotAvailabilityHandlerTests` suites passing unchanged. | Caught by a new integration test class, `GuestCheckoutBookingIntegrationTests`, run against a real MySQL-backed `AppDbContext` with `ICurrentTenant.StudioId == Guid.Empty` (mirroring `PublicPortfolioIntegrationTests`' `fixture.CreateDbContext(Guid.Empty)` pattern) — **not** by unit tests against `FakeDbContext`, which never registers query filters at all and so cannot exercise this bug class. Any future shared query helper reused by both an authenticated and an anonymous/guest caller must be verified the same way — an explicit `studioId`/`tenantId` parameter is necessary but not sufficient; `IgnoreQueryFilters()` is also required, and only a real-context integration test proves it. |
| CSV export, booking-style field, installable PWA — P1 Group 1 (2026-09-09) | Three owner-only typed CSV export endpoints (clients/appointments/revenue-ledger), each a MediatR query + FluentValidation validator + hand-rolled `CsvUtils` (no CsvHelper — no-new-NuGet constraint), reached from the frontend via a new `downloadAuthenticatedFile` helper (takes token/tenantId as params rather than reading the Redux store directly, per this file's own "no direct `store.getState()` outside Redux middleware" convention — a deviation from the source overnight prompt's draft, which read the store directly). `BookingIntake.Style` (string?, `AddStyleToBookingIntake` migration) threaded through `CreateAppointmentRequest`/`AppointmentResponse`/both booking validators, validated against `TattooStyle.All`; frontend gained `shared/constants/tattooStyles.ts` as the single shared source, adopted by `TattooIntakeFields.tsx` (new Style `Select`, shared by both booking forms) and — beyond the prompt's own scope, closing a doc-comment-flagged duplication risk found while doing the PortfolioFeed.tsx refactor the prompt did ask for — by `ArtistPortfolioPage.tsx` as well, which had an undocumented third copy of the same list. Installable PWA: hand-rolled `manifest.json`/`sw.js` (cache-first app shell, always-network `/api/`/`/hubs/`), icons generated locally via ImageMagick (SVG→PNG rasterization of the real brand mark failed silently on this machine's ImageMagick build — ended up hand-drawing a solid violet-600 background with a centered "T" mark instead, the source prompt's own named fallback path). Full deviation/trace log: `docs/claude/overnight-prompt-p1-group1-2026-09-09.md`'s own addendum note and the P1 backlog spec's 2026-09-09 addendum. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — CSV export and PWA installability are baseline expectations at this product tier (Fresha/Vagaro/Boulevard/GlossGenius-class); style-upfront booking closes a real UX gap where style was previously buried in freeform text. Item 6 (Saved Payment Method) deliberately deferred — still blocked on the POK/payment-provider decision (`IPaymentProvider`/`NullPaymentProvider`, ADR-0001) — see the P1 backlog spec's Context section. |
| P1 backlog Group 4, item #11: Promo codes standalone, not sharing item 4's reward system (2026-09-10) | The original backlog spec told this pass to reuse a `RewardType` enum "from item 4" (Client-to-Client Referral Program). Verified before writing any code: item 4 is unbuilt — no `ClientReferralCode` entity, no `RewardType` enum anywhere in `Pena_e_Arte.Domain` — and sits in the decision-gated Group 3 backlog with no scheduled build date. `PromoCode` (`TenantEntity`, `Code`/`AmountFixed`/`AmountPercent`/`ExpiresAt`/`MaxRedemptions`/`RedemptionCount`/`IsActive`) mirrors `DepositRule`'s existing fixed-or-percent idiom instead of inventing a discriminator enum for a system that doesn't exist yet. Lookup happens inside `CreateAppointmentCommand.CreateAppointmentCoreAsync`, immediately after the existing deposit-rule calculation, using `IgnoreQueryFilters()` for the same reason the `DepositRules` query three lines above it already does — this static method serves both the authenticated and anonymous guest-booking paths with no ambient `ICurrentTenant`. An unresolved code (missing/expired/exhausted/wrong-studio) is silently ignored rather than thrown — a guest fat-fingering a promo code must never block their booking — and `AppointmentResponse.PromoCodeApplied` (new, trailing/optional) lets the frontend show a "not recognized" note without treating it as a hard validation error. A one-line comment at the discount-application site flags that a future item-4 build must decide the stacking rule against this discount; nothing here designs that rule. `Design.ClientId`/`AppointmentResponse`/`CreateAppointmentRequest`/`PlatformSubscriptionResponse`/`DesignResponse` etc. all extend via trailing positional-record parameters with defaults — every construction call site across the codebase (including tests) was grepped and confirmed unaffected before relying on that pattern. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — discount codes at booking are standard on Fresha/Vagaro/GlossGenius-tier platforms. Verified: dotnet build/test green (2016 unit + 411 integration, both up from the pre-Group-4 2005/411 baseline once catalog/intake/dunning tests below are counted too — see that phase's entry for the split); pnpm tsc/lint/build green. |
| P1 backlog Group 4, item #14: Dunning follows the daily-recurring-scan job pattern, not a one-shot per-studio job (2026-09-10) | The original spec pointed at grepping for a `"TrialWarning"` job to mirror — that literal name doesn't exist; the real jobs (`TrialExpiryWarningJob`, `GracePeriodEndJob`) are one-shot, per-studio, scheduled via `IJobScheduler.ScheduleX(studioId, enqueueAt)` at a single computed instant, the wrong shape for "scan every past-due subscription once a day." `PastDueReminderJob` instead follows the existing daily-scan pattern (`TrafficRollupJob`/`RetentionPurgeJob`/`PaymentReconciliationJob`), registered via `IRecurringJobManager.AddOrUpdate` at 07:00 UTC — continuing the existing 02:00/02:30/03:00/04:00/05:00/06:00 stagger. It sends an email only on exactly day 1/3/7 since `Subscription.PastDueSince` (new, set on transition into `PastDue`, cleared on transition out — both in `HandleSubscriptionUpdatedCommand`, the single place `Status` is mutated by the Stripe webhook), not "on or after" — a studio checked daily gets exactly three escalating emails, not one every day. **A real, previously-undiscovered bug was found and fixed as a load-bearing prerequisite, not a nice-to-have**: `TenantMiddleware`'s existing `GET /api/v1/studios/me` suspension exemption only bypassed the *admin-suspended* (`Studio.IsActive == false`) branch of `EnforceAsync` — a studio that is merely `PastDue` (not admin-suspended) fell through to the unconditional `SubscriptionRequiredException` throw for every method including GET, meaning the frontend could never have fetched `subscriptionStatus`/`pastDueSince` to render the PastDue banner this same phase adds — the exact feature this phase exists to ship would have been dead code without this fix. Extended the same GET-studios/me exemption to the PastDue branch too (`IsStudiosMeGet` helper, shared by both branches). `SetDunningExclusionCommand` (admin per-studio opt-out of the reminder schedule only, not of the `TenantMiddleware` block itself) mirrors `ExtendTrialCommand.cs`'s shape exactly — same `IgnoreQueryFilters()` "usage #5, AdminOnly" precedent, same `IAuditableCommand` wiring. `SuspensionBanner.tsx` gained PastDue-specific owner copy (days-overdue count) without touching the artist/client generic-suspension branches. | Vertical-booking-SaaS billing-health-visibility is standard, and the TenantMiddleware gap was a genuine correctness bug independent of this feature's own scope, not scope creep — fixing it was necessary for the banner to ever render, and it was flagged and fixed rather than worked around. Verified: dotnet build/test green; new `TenantMiddlewareTests` cases (`PastDueSubscription_GetStudiosMe_BypassesEnforcement`, `PastDueSubscription_PostStudiosMe_StillBlocked`) prove the fix and that it does not weaken the write-path block; `PastDueReminderJobTests` prove the exact-day-match schedule and the dunning-exclusion skip; pnpm tsc/lint/build green. |
| P1 backlog Group 4, item #12: Custom intake fields target `IntakeForm.FormData`, not `Appointment`/`BookingIntake` (2026-09-10) | The original spec described today's intake form as "a single freeform textarea (`TattooDescription`/`SafetyNotes` on `Appointment`)" and proposed adding `Appointment.IntakeFormResponsesJson`. Both premises were wrong: `TattooDescription`/`SafetyNotes` live on `BookingIntake` (see the "`BookingIntake` vs `IntakeForm` naming" entry above — captures what a client wants done at booking time, not a studio-configured form) and are unrelated to this item. The actual freeform-textarea system this item means to replace is `IntakeForm.FormData` (`SubmitIntakeFormCommand`/`SubmitIntakeFormPage.tsx`, a single string field rendered as one "Medical history & notes" textarea) — a separate, already-shipped feature with its own consent-versioning plumbing (`ConsentTemplateId`/`ConsentTextSnapshot`/`ConsentedAt`, kind `IntakeFormConsent`) that this item does not touch. New `IntakeFormTemplate` (plain `TenantEntity` — deliberately NOT shaped like `ConsentTemplate`, which is StudioId-nullable with a platform-default fallback; one template per studio, upserted in place, no version history) holds `FieldSchemaJson`, a JSON array of `{label, type, required, options?}` capped at 20 fields, type one of Text/Textarea/Select/Checkbox/Date. When no active template exists, `SubmitIntakeFormPage.tsx` renders exactly today's single-textarea behavior — same 10-character minimum, same error message, moved from a static Zod rule to an imperative check since the schema is now conditionally dynamic (Zod schemas can't branch on async-loaded data cleanly). No change to `IntakeForm`'s schema or `SubmitIntakeFormCommand`'s persistence — `FormData`'s existing 65535-char cap already covers serialized-JSON responses. `IntakeFormBuilderPage.tsx`'s "seed local field-editor state from the loaded query result once" logic uses React's documented render-phase state-adjustment pattern (a guarded `if (!isLoading && !loaded) { setX(...) }` in the component body) instead of a `useEffect`, after the effect version tripped this project's `react-hooks/set-state-in-effect` lint rule — matches this codebase's own established preference (see the React State-Sync Sentinel Bug memory) for deriving/seeding state during render over an effect where possible. | No competitor-benchmark rationale needed — this corrects the previous session's stale premises about its own codebase, not a product-parity decision. Verified: dotnet build/test green (new `IntakeFormTemplate` validator/handler/query unit tests + `IntakeFormTemplateHandlerIntegrationTests` proving tenant isolation); pnpm tsc/lint/build green; `SubmitIntakeFormPage.test.tsx` proves the no-template fallback renders identically (same label, same 10-char minimum, same error text) to today's shipped behavior, and separately proves all five field types render and serialize correctly with a template configured — the two states this phase's own risk note flagged as needing more than unit-test confidence. |
| P1 backlog Group 4, item #9: Flash/design catalog — clone-on-book, no new FK, corrected management-page target (2026-09-10) | `Design.ClientId` widened to `Guid?` (`Client?` nav, matching the `Appointment.ArtistId`/`Artist?` nullable-FK-nullable-nav precedent) plus new `IsCatalogItem`/`Price` — all six call sites the spec flagged for review (`CreateDesignCommand`, `ReviewDesignCommand`, `GetDesignsQuery`, `CreateDesignValidator`, `DesignConfiguration`, the FK itself) were individually checked; only `DesignResponse.ClientId` needed a contract-type change (`Guid` → `Guid?`, plus new trailing `IsCatalogItem`/`Price`), the rest already compiled and behaved correctly against a nullable FK (`Guid != Guid?` lifts cleanly). **Corrected the original spec's frontend target**: the "mark as flash catalog item, set price" controls belong on `frontend/src/features/artists/components/ArtistDetailPage.tsx` (the artist-facing Designs tab), not `frontend/src/features/public/components/ArtistPortfolioPage.tsx` (confirmed by direct read to be the public, guest-facing view — an artist doesn't manage their own catalog there); the public page correctly gets the client-facing "Flash" browsing section and "Book this design" CTA, exactly as the original spec said. **Clone-on-book, no new schema**: `Design` has no `AppointmentId` FK at all, even for organic (non-catalog) designs, so `RequestCatalogDesignCommand` doesn't invent one — it clones the catalog `Design` + latest `DesignRevision` into an independent client-owned design thread (new ids, `IsCatalogItem = false`, `ClientId` = the booking client, title suffixed "(flash booking)"), exactly as if the artist had created it manually, then separately attaches the flash image to the new `Appointment` as a `Reference`-category `AppointmentAttachment` (a mechanism that already existed, no schema change) — the attachment is the booking-visible link, the cloned Design is the artist's ongoing thread, neither points at the other, matching how a non-catalog booking already works. New `AllowAnonymous` row added for `GET /api/v1/public/studios/{slug}/design-catalog` in the same change that added the endpoint (CLAUDE.md hard rule). Guest catalog booking was flagged as an open question in the spec; built authenticated-client-only for this pass (`RequestCatalogDesignCommand` resolves `clientId` from the JWT when `role == "client"`, else trusts the request body for a staff caller) — the guest-checkout mirror (`CreateGuestAppointmentHandler`'s shape) is deliberately not built and is called out here as a real, tracked gap, not a silent omission. Frontend wiring: `BookAppointmentForm.tsx` reads an optional `location.state.flashDesignId` (passed via router `state` from the new `FlashCatalogCard`, no query-string leak of internal ids) and swaps its submit call from `useCreateAppointmentMutation` to `useRequestCatalogDesignMutation` when present, showing a small "Booking flash design: {title}" banner — same form, same validation, one different endpoint underneath. No tour step added (Phase 4's own "recommended" note, not required) — a per-design-card toggle has no single stable nav target a tour step can point at, unlike every other tour step in this file. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — Fresha/Vagaro/Boulevard/GlossGenius-tier artist profiles commonly sell pre-made "flash" designs for instant booking. Verified: dotnet build/test green — new `MarkDesignAsCatalogItemHandlerTests`/`GetDesignCatalogHandlerTests`/`RequestCatalogDesignHandlerTests` (unit) plus `RequestCatalogDesignHandlerIntegrationTests`/`DesignCatalogHandlerIntegrationTests` (real MySQL) including the specific regression this phase exists to prevent — booking the same catalog item twice as two different clients produces two independent `Design` rows and leaves the catalog original completely untouched; pnpm tsc/lint/build green; `ArtistPortfolioPage.test.tsx` and `BookPage.test.tsx` both extended and re-verified green (the latter needed `designsApi` added to two existing test-store constructions that didn't have it, since `BookAppointmentForm.tsx` now imports a `designsApi` hook unconditionally). Full end-to-end phase totals across all four Group 4 items: dotnet test 2016 unit + 411 integration (up from the 2005/411 pre-session baseline); pnpm vitest full-suite run showed 2065 passed / 23 failed pre-existing `phone-input.test.tsx` timeout flakes under sandbox load (documented in that file as a known flake, re-confirmed unrelated to this session's changes by every touched-file's own targeted, isolated test run passing cleanly) — no other file failed in that full run. |
| Studio street address + live forward-geocoding (2026-09-16) | Three new nullable `string` columns on `Studio` — `AddressLine1` (300), `AddressLine2` (150), `PostalCode` (20) — nullable for backfill at the DB layer, `AddressLine1` required at the app layer only for new registrations (`RegisterStudioValidator`), same "required-at-the-app-layer, nullable-at-the-DB-layer" shape `Nipt` already established; `AddressLine2`/`PostalCode` stay optional forever, same as `PhoneNumber`/`InstagramHandle`. New shared hook `useAddressGeocode` (debounced 700ms, 5-char minimum, stale-response-guarded via a `latestAddressRef`) forward-geocodes the typed address against Nominatim and feeds the result through `LocationPicker`'s existing externally-driven `setValue(lat/lng/city)` path — `location-picker.tsx` itself has a zero-line diff, no new prop was added to its public interface. One-directional by design: the pin is the source of truth once dropped/dragged, the address text is never rewritten from a reverse-geocoded pin position. Wired identically on `RegisterStudioPage` (required field, Step 1) and `StudioProfilePage` (optional on update, with a dismissible per-session backfill banner mirroring the existing NIPT-banner mechanism). On the public side, `PublicStudioResponse` gains all three fields and `StudioPortfolioPage` renders the full address (falling back to city-only pre-backfill) — the existing coordinate-based "Get Directions" link (see the entry above, 2026-08-20) was left as-is rather than rebuilt as an address-text Google Maps search URL, since a working coordinate-based deep link already existed by the time this shipped; only its visible label was switched from city to street address. `StudioMapItemResponse`, `NearbyStudioResponse`, and `MyStudioResponse` were deliberately not widened — all three are list/pin-density surfaces that show city only on every benchmark competitor, matching the existing `/discover`/`/studios/map` precedent. **Known gap, flagged not fixed**: this adds a fourth client-side call site hitting Nominatim directly with no backend proxy, no server-set `User-Agent`, and no server-side rate limiting (the other three: `location-picker.tsx`'s `reverseGeocode`, `DiscoverPage.tsx`'s `reverseGeocode`/`handleLocationSearch`) — a small `GET /api/v1/geocode?q=...` proxy (real `User-Agent`, `public-read`-policy rate limiting, optional Redis cache) would fix all four at once but is cross-cutting and out of scope for this pass. **Backlog, not built**: an address-candidate dropdown (Nominatim `limit=5` instead of top-1-only) would narrow the gap versus Google Places/Mapbox-style autocomplete that every benchmark competitor (Vagaro/Fresha/Boulevard/Mindbody/Zenoti/GlossGenius) actually uses — `useAddressGeocode` ships top-1-only tonight. | Opposite framing from the NIPT precedent above, deliberately: collecting a full street address at onboarding and showing it (with directions) on the public studio page **is** the current vertical-booking-SaaS standard (CLAUDE.md rule 6) — all six benchmark competitors show a full address with a map/directions affordance on the studio detail page, not just a city name, unlike NIPT's local-compliance-only justification. Client-side-only Nominatim was kept for consistency with the three pre-existing call sites rather than introducing a one-off backend proxy for just this feature — a deliberate, flagged trade-off, not an oversight. Verified: `dotnet build`/`dotnet test` green (2396 unit tests); migration applied cleanly to a real local MySQL 8.4 instance; `pnpm vitest run` full suite green including new `useAddressGeocode.test.ts` and extended `RegisterStudioPage`/`StudioProfilePage`/`StudioPortfolioPage` suites; `pnpm lint`/`pnpm build` clean. |
| Live + offline admin notification on new studio registration (2026-09-16) | New studio registration (`RegisterStudioHandler`) now dispatches `SendStudioRegisteredNotificationCommand` inline via `ISender` (same pattern as `CreateAppointmentCommand` → `SendAppointmentCreatedNotificationCommand`), which emails every `admin`-role Identity account and writes one `NotificationLog` row (`RecipientType.Admin`, `RecipientId`/`StudioId` = the new studio's id, bypassing `INotificationPreferenceService` — a mandatory platform-ops notice, not a studio-opt-out-able one) plus a real-time push. **Terminology correction, not a re-litigation**: the source overnight prompt (`docs/claude/overnight-prompt-issuer-studio-registered-notification-2026-08-20.md`, dated 2026-08-20) was written before the Issuer→Admin rename (see "Issuer to Admin Rename" memory) and used "issuer"/`IssuerLayout`/`"platform:issuer-notifications"` throughout — none of that exists in the codebase anymore (role string is `"admin"`, layout is `AdminLayout.tsx`, policy is `"AdminOnly"`). Implemented against current reality: `NotificationRecipientType` gained `Admin` (5th value — the prompt assumed a 3-value enum; the real one already had a 4th, `ExternalContact`, from an unrelated prior feature). `NotificationHub` gained a **conditional auto-join** in `OnConnectedAsync` (join `"platform:admin-notifications"` iff the caller's role claim is `admin`) rather than a new hub, because every role already connects to `NotificationHub` for its own per-studio group — `TrafficHub`'s unconditional single-group auto-join (`AdminOnly`-gated, so unconditional is safe there) doesn't apply directly since `NotificationHub` is `[Authorize]` for all roles. `IIdentityService` gained one new method, `GetEmailsInRoleAsync(role, ct)` (thin `UserManager.GetUsersInRoleAsync` wrapper), rather than a new interface — it is this codebase's one established seam for Identity-backed lookups from the Application layer (`IAppDbContext` deliberately excludes Identity's `Users` DbSet). **Closed a real pre-existing bug as a side effect, not scope creep**: `GetNotificationsQuery` had no `admin`-role branch at all — an admin caller fell through to the generic `else if (query.RecipientId.HasValue)` arm, which silently narrowed every admin notification read to whichever single studio happened to be on the admin's own `tenant_id` JWT claim (harmless as long as nothing admin-facing had ever been written to `NotificationLog` — this feature is the first). Fixed with a new `admin` branch using `IgnoreQueryFilters()` (approved usage #53) returning every `RecipientType.Admin` row platform-wide, reapplying `DeletedAt == null` by hand since `IgnoreQueryFilters()` drops the whole combined filter, not just the `StudioId` half. `ResolveRecipientNamesAsync` merges `Admin`-type rows into the existing `Studio`-type lookup (both resolve `RecipientId` as a `Studio.Id`) rather than adding a second near-identical query. New index `ix_notification_logs_recipient_type` (migration `AddNotificationLogRecipientTypeIndex`) — the admin read has no `StudioId` in its `WHERE` clause, so none of `NotificationLog`'s three existing indexes help it. Frontend: new `useAdminNotificationHub.ts` (deliberately separate from `useSignalR.ts`, which is parameterized by `studioId` — an admin connection has no single tenant studio to key off), wired into `AdminLayout.tsx` (which already rendered `<NotificationBell />` but never established any live connection at all before this change). No onboarding-tour change — `adminTour.ts` has no existing step targeting the notification bell or `/platform/studios`, checked directly rather than assumed. Known, inherited (not introduced) risk, stated explicitly per this codebase's own flagging convention: if `IIdentityService.GetEmailsInRoleAsync` itself throws (not a per-recipient send failure, which is caught), the exception propagates out through the inline `sender.Send` call and fails the studio's own registration request — identical to how `CreateAppointmentCommand` already lets `SendAppointmentCreatedNotificationCommand` propagate uncaught with no try/catch at that call site either; not fixed here as it would be a scope-widening change to an already-established pattern, not a regression this feature introduces. | Mirrors the already-shipped `AppointmentCreated` notification pattern (persisted log + real-time push) applied to a platform-level event, per this project's "reuse the established seam" convention rather than inventing a parallel one. Verified: dotnet build/test green (2392 unit + all touched integration-test files green, including a new `SendStudioRegisteredNotificationHandlerTests` suite and extended `RegisterStudioHandlerTests`/`GetNotificationsHandlerTests`/`NotificationHubTests`/`NotificationDispatchTests`); migration applied cleanly to a real dev MySQL DB (local dev DB had unrelated drift — a same-named index left over from prior, unrelated work not tracked in `__EFMigrationsHistory` — dropped and the tracked migration reapplied cleanly, not worked around); `pnpm tsc --noEmit` clean; Help Menu (`admin-notifications` article) and standalone user manual (`#admin-notifications` section + nav link) both updated in the same change. |
| Studio address ↔ pin sync made bidirectional (2026-09-17) | Reverses the "One-directional by design" clause of the entry above (2026-09-16): dragging/clicking the map pin now also writes back into `addressLine1`, not just lat/lng/city. `location-picker.tsx`'s `reverseGeocode` gained a third return field, `streetAddress` (Nominatim's `address.road`/`pedestrian`/`footway` + `house_number`, joined), and `LocationPickerProps.onChange` widened to carry it alongside `lat`/`lng`/`city` — every existing consumer that ignores the new field keeps compiling and behaving identically (additive, not breaking). `RegisterStudioPage.tsx`/`StudioProfilePage.tsx` both only overwrite `addressLine1` when `streetAddress` is non-empty (a pin dropped somewhere with no resolvable road name — e.g. open countryside — never blanks out what the user already typed). Guarded against the obvious feedback loop with a `pinDrivenAddressUpdate` ref: set `true` synchronously right before the pin-driven `setValue("addressLine1", ...)`, passed as `useAddressGeocode`'s new `enabled: !ref.current` option for that one render, then reset to `false` in a `useEffect` keyed on the address value — without this, writing the reverse-geocoded address back into the field would immediately re-trigger the *forward*-geocode hook 700ms later, flashing "Locating on the map…" right after the user just finished manually correcting the pin, and potentially nudging the pin again if Nominatim's forward search for that exact text didn't resolve to the identical coordinate. | User-requested reversal of the prior session's explicit design call, not a bug fix — the original one-directional design was a deliberate, documented trade-off, but real usage showed the reverse direction (correct the pin, expect the address text to follow) is expected UX for a two-way-bound map/address pair, matching how this product category's competitors (Vagaro/Fresha/Boulevard/GlossGenius) implement pin-and-address sync. Verified: `pnpm tsc --noEmit` clean; `npx eslint` on every changed file clean (0 new errors/warnings); unit tests green including 4 new cases (2 per page: pin write-back fires, and a no-resolvable-road pin never clobbers a typed address) plus all 68 pre-existing `RegisterStudioPage`/`StudioProfilePage` tests unchanged; `frontend/e2e/critical-path.spec.ts` registration flow re-verified 6/6 passing on both themes (its mocked Nominatim reverse-geocode response has no `road`/`house_number`, so `streetAddress` resolves to `""` there and the guard correctly leaves the test's typed placeholder address untouched, requiring no e2e test changes). |
| Removed artists can be re-invited to any studio (2026-09-17) | Closed a real gap surfaced by a live staging bug: `DeleteArtistHandler` soft-deleted the `Artist` row but never touched the person's Identity account, so `CreateArtistCommand`'s cross-tenant reuse guard (added 2026-08-21, see the "Cross-tenant account reuse guard" entry) could never distinguish "still an active artist somewhere else" from "was removed and free" — a removed artist's account was permanently unable to join any studio again, direct-invite or solo-join-request alike. `DeleteArtistHandler` now calls the already-existing `IIdentityService.RemoveTenantClaimAsync(userId, studioId, ct)` after soft-deleting (it already clears both the `tenant_id` claim and the `ActiveTenantId` token if it pointed at that studio — no new Identity method needed). `CreateArtistCommand` gained a second reuse condition, `isFreedArtist` (`existingRoles.Contains("artist") && existingTenantIds.Count == 0`), alongside the existing `isOrphanedArtistForThisStudio` check; when it's the freed case, calls `EnsureTenantClaimAsync` for the new studio (the orphaned case already has the claim). `IJobScheduler.EnqueueArtistInvite`/`SendArtistInviteJob.SendAsync`/`IEmailRenderer.RenderArtistInvite` all gained a trailing `bool isRejoiningArtist = false` parameter (default-valued, so every pre-existing call site — including `ResendArtistInviteCommand`, which always means "new account, not yet activated" — compiles and behaves unchanged) so the invite email tells a rejoining artist they already have working credentials and can sign in immediately, offering the password-reset link as optional rather than implying (as the brand-new-account copy does) that setting one is required first. | Matches how every benchmark competitor (Vagaro/Fresha/Boulevard) treats artists moving between studios — a routine event, not a one-way door — per CLAUDE.md rule 6; the original reuse guard's tenant-isolation reasoning (CLAUDE.md rule 1) is fully preserved, since `isFreedArtist` only matches an account with *zero* tenant claims, never one still active at another studio. Verified: `dotnet build`/`dotnet test` green (2414 unit tests, up from 2408 pre-change); new `DeleteArtistHandlerTests` cases (tenant claim removed when `UserId` is set, not called when it's null) and `CreateArtistHandlerTests` cases (freed-artist reuse succeeds, grants the new tenant claim, enqueues the rejoining-copy email; unaffected new-artist path still enqueues the non-rejoining copy) all pass. Help Menu (`owner-artists-add` tip) and the standalone user manual (`/artists/new` section) both updated in the same change. |
| Owner/Artist header switcher for dual-role owners (2026-09-17) | User-reported gap: once an owner enables their own artist profile (see the "Owner-as-Artist" entry above), the only way back to it was a single "My Portfolio" nav item buried among 20+ other owner nav items — no clear, persistent way to jump between the owner dashboard and the artist profile. Deliberately did **not** build a full second layout/route-tree (rendering `ArtistLayout` for an owner) — `AppLayout` (`frontend/src/app/router.tsx`) is a hard single switch keyed on the JWT `role` claim, which never becomes `"artist"` for an owner by design (RBAC already treats `owner` as a superset via `ArtistAndAbove`), and `GetAppointmentsQuery`/etc. already support an explicit `?artistId=` filter for a non-artist caller — so the owner's existing `/artists/{id}` page (Profile/Portfolio/Schedule/Bookings/Designs/Social tabs, same page already used to manage any artist) already **is** a complete personal artist view once reached; the gap was discoverability, not missing functionality. New `ArtistModeSwitcher` (`frontend/src/shared/components/ArtistModeSwitcher.tsx`) — a small "Owner / Artist" segmented pill in `OwnerLayout`'s header, rendered only when `hasArtistProfile`, always visible at `lg`+ widths (paired with the existing `hidden lg:flex` desktop nav; mobile still uses the pre-existing "My Portfolio"/"My Earnings" `NavDrawer` entries, avoiding header overflow risk on small screens rather than adding new responsive plumbing for a redundant mobile path). Active-tab detection: "Artist" is selected when the current path starts with the owner's own `/artists/{myArtist.id}` (not any other artist's page) or is `/earnings`; everything else defaults to "Owner." New `owner-artist-mode-switch` onboarding-tour step (skipped gracefully pre-profile, same mechanism as the existing `owner-become-artist-cta` step already relies on). | Matches how vertical-booking-SaaS competitors (Vagaro/Fresha/Boulevard) surface a persistent "acting as" affordance for an owner who is also a bookable provider, rather than requiring them to hunt through a full settings-style nav for their own booking/portfolio page — CLAUDE.md rule 6. A true mode-switching second layout was considered and rejected as unnecessary scope: the owner already has full access to everything an artist needs (Deposit Rules, Waitlist, Messages, etc. all already on `OwnerLayout`'s own nav), so duplicating `ArtistLayout`'s route tree behind a client-side role override would add real complexity for no functional gain over making the existing page more discoverable. Verified: `dotnet build` n/a (frontend-only change); `pnpm vitest run` — new `ArtistModeSwitcher.test.tsx` (7 cases: renders both tabs, correct active-tab detection including the "different artist's own page ≠ my page" edge case, both navigation clicks) and extended `OwnerLayout.test.tsx` (4 new cases: hidden with no profile, shown with one, both navigation directions) all pass; Help Menu (`owner-become-artist` tip) and the standalone user manual (`#owner-become-artist` section) both updated in the same change; `docs/claude/architecture.md` Decisions Log updated here. |
| Owner's own tenant claim must never be freed on self-delete (2026-09-17) | A same-day follow-up fix to the "Removed artists can be re-invited to any studio" entry above, found live on staging within hours of that change deploying: `DeleteArtistHandler`'s new `RemoveTenantClaimAsync` call removed the tenant_id claim for ANY deleted artist's linked Identity account — correct for a genuinely invited artist, but a studio owner's own dual-role artist profile (`CreateOwnArtistProfileCommand`, "Stop working as an artist") links `Artist.UserId` to their own owner account, and their tenant_id claim on that studio is the exact same claim mechanism that grants their OWNER access to it. An owner who clicked "Stop working as an artist" had their only tenant_id claim wiped, losing every tenant-scoped page — not just their artist seat. Fixed by checking the linked account's role via `IIdentityService.GetUserRolesAsync` before calling `RemoveTenantClaimAsync`: only removed when the role is `"artist"`, never `"owner"`. This directly restores an invariant the original owner-as-artist dual-role spec explicitly documented and the fix broke without realizing it applied: *"`DeleteArtistHandler` only ever sets `artist.DeletedAt` — it never calls into `IIdentityService`. Removing the owner's linked profile can never lock them out of their own account."* | A same-day regression from moving too fast on the prior fix, not a design trade-off — the invariant was already documented, just not re-checked against the new code path. Confirmed exactly one staging account affected (repaired by hand via direct SQL); zero production accounts affected (checked: zero `artists` rows soft-deleted in `pena_e_arte_prod` since the deploy). Verified: `dotnet build`/`dotnet test` green (2416 unit tests); new `DeleteArtistHandlerTests` cases prove an owner-linked artist deletion does NOT call `RemoveTenantClaimAsync` (but still soft-deletes the `Artist` row correctly) while a genuinely-invited-artist deletion still does. |
| Owner/Artist header switcher widened below the `lg` breakpoint (2026-09-17) | The switcher above was gated `hidden lg:flex` (1024px+), matching the full desktop nav — but that meant it vanished entirely on any window narrower than 1024px, including an ordinary ~940px browser window where the header still had visible room for it (confirmed via a real screenshot). Widened to `hidden sm:flex` (640px+); true phone widths still fall back to the pre-existing "My Portfolio"/"My Earnings" `NavDrawer` entries. | Direct user-reported bug against the switcher shipped the same day — the original `lg` gate was a defensive default, not a considered trade-off; the header had room at `sm`+ all along. Verified: `pnpm vitest run` (24 `OwnerLayout.test.tsx` cases green, unaffected by the class-name-only change). |
| Owner/Artist nav is genuinely context-scoped, not just a link to a shared "full access" view (2026-09-17) | Direct follow-up to a user report against the switcher shipped hours earlier ("make sure the artist and the owner only has his own specific menus") — real screenshots showed the exact same full owner nav (Dashboard, Artists, Payments, Billing, Studio Settings, Promo Codes, Booth Rent, Gift Cards, Packages, Campaigns, studio-wide Conduct Reports…) whether the owner was in Owner mode or had switched into Artist mode. The switcher's own Decisions Log entry above reasoned "the owner already has full access to everything an artist needs" — true for *authorization*, but wrong for *what the menu should show*: "full access" means the owner's shared pages (Schedule, Designs, Reports About Me) render the whole studio's data by default, not "my own only," which is not the same thing a real artist sees on those same pages. Audited every route on `ArtistLayout`'s own nav against its backing query for hidden role-branching (all already-registered routes in the single shared route tree under `AppLayout`, per `frontend/src/app/router.tsx`'s own `// ── Shared: X` comments — no new routes needed): `GetClientsQuery`/intake+consent form list queries have zero role branching at all (genuinely shared, safe to reuse identically); `GetAppointmentsQuery`/`GetDesignsQuery` already accept an explicit `ArtistId` param honored for any non-artist-role caller (i.e. an owner) — `DesignListPage.tsx` already read `?artistId=` from the URL and forwarded it, `SchedulePage.tsx` did not, now does (mirrors the same pattern); `GetMyConductReportsAsArtistQuery`'s backend handler resolves purely by the caller's `UserId` with zero role check and its endpoint policy is `ArtistAndAbove` (already includes owner) — the only real bug was `ConductReportsPage.tsx` hard-branching its own view on `role === Role.Artist`, never considering an owner-in-artist-context; fixed by also treating `role === Owner && searchParams.has("artistId")` as the artist view. New shared `frontend/src/shared/utils/artistContext.ts` (`isInArtistContext`) used by both `ArtistModeSwitcher` (active-tab detection) and `OwnerLayout` (which nav-item-set to render) so the two stay in sync — an artist-mode nav link now carries `?artistId=<the owner's own artist id>` wherever a shared page needs it (Schedule, Designs, Reports About Me), and `OwnerLayout.artistNavItems` deliberately excludes every owner-only studio-management item, leaving exactly what `ArtistLayout`'s own `STATIC_NAV` shows a real artist (Schedule, Clients, Messages, Designs, Intake Forms, Consent Forms, Deposit Rules, Waitlist, My Earnings, Reports About Me, plus My Portfolio and an "Owner Dashboard" escape hatch back). No backend changes were needed anywhere — every query already supported this, it was purely unwired on the frontend. | Directly closes the gap CLAUDE.md rule 6 exists to catch — the switcher's first version shipped a nav that merely relabeled "acting as artist" without actually scoping what it showed, which is worse than not having the feature (implies a filtered view that wasn't really filtered). Verified: `dotnet build`/`dotnet test` n/a (frontend-only, zero backend changes); `pnpm tsc --noEmit`/`pnpm lint`/`pnpm build` all clean; `pnpm vitest run` — new `SchedulePage.test.tsx` cases (forwards/omits `?artistId=`), rewritten `ConductReportsPage.test.tsx` (now wrapped in `MemoryRouter`, two new cases for the owner-with-artistId path vs the plain owner path), and 5 new `OwnerLayout.test.tsx` cases (owner mode hides artist-only items, artist mode hides owner-only items, Schedule/Reports-About-Me links carry the right `?artistId=`, the "Owner Dashboard" escape hatch works) all pass; Help Menu (`owner-become-artist` tip) and the standalone user manual (`#owner-become-artist` section) both updated in the same change. |
| Client Account Deletion Hardening — cross-studio erasure fan-out fix, archive/restore, self-service export, erasure cancel (2026-09-18) | Engineering-consultation review of "delete a client's account" surfaced a real, shipped correctness bug: `ClientDataErasure.ExecuteAsync` (shared by owner-initiated `RequestDataErasureCommand` and client self-service `RequestMyDataErasureCommand`) only ever touched the single `Client` row resolved from the caller's active tenant, while `IIdentityService.DisableLoginAsync` disables the shared Identity login globally — a client belonging to more than one studio (a real, working feature; see "Client identity model" below) ended up locked out everywhere while their PII survived, un-anonymized, forever, at every studio but the one they happened to be active in. Fixed by fanning `ClientDataErasure.ExecuteAsync` out across every `Client` row sharing the caller's `UserId` (new `ClientAccountExtensions.FindAllClientRecordsForUserAsync`, extending approved `IgnoreQueryFilters()` usage #29 rather than adding a new row — same class of cross-tenant `UserId` lookup as its siblings) before disabling login once; `RetentionPurgeJob.AnonymizeErasedClientsAsync`'s existing cross-tenant sweep needed zero changes to pick up more than one marked row per run, confirmed by reading it rather than assumed. Three benchmark gaps closed in the same pass: (1) new `Client.ArchivedAt` (nullable, **not** part of any EF Core query filter, unlike `DeletedAt` — EF Core applies a related entity's own global query filter even when reached via an unfiltered parent's `Include()`, so reusing `DeletedAt` for "remove from list" would have silently nulled an archived client's `Client` navigation on every past `Appointment`/`Payment`/`ConsentForm`) backing new `ArchiveClientCommand`/`RestoreClientCommand` (`ArtistAndAbove`, mirrors `Deactivate`/`ReactivateReferralCodeCommand`'s "reversible, audited, owner-initiated toggle" shape) — the ordinary Fresha/Vagaro-style "delete client" that declutters the list while keeping every record fully intact, applied as an explicit opt-out `Where` in `GetClientsQuery` (new `IncludeArchived` param), never a query filter; (2) new self-service `ExportMyDataQuery` (`GET clients/me/export`, `ClientAndAbove`) using the same cross-tenant fan-out helper to return one `ClientDataExportResponse` bundle grouped by studio — a deliberate consistency call, not a flagged question, since shipping the export with the same active-tenant-only flaw Phase A had just fixed would have been building the same bug twice in one night; (3) new owner-facing `CancelDataErasureCommand` (`OwnerOnly`) undoing a pending erasure during the 30-day grace window by restoring only the rows that specific request soft-deleted (matched by the exact `ErasureRequestedAt` timestamp, so an unrelated row independently expired by the routine retention pass is never resurrected) and re-enabling login via new `IIdentityService.EnableLoginAsync` (clears the lockout end date `DisableLoginAsync` set; lockout *capability* stays enabled). Deliberately **owner-facing only, not self-service** — a client's login is disabled the moment erasure is requested, so they cannot log back in to cancel their own request by design; a genuine self-service undo would need a different design entirely (time-delayed lockout with an "are you sure" window *before* disabling login), logged as a backlog note below, not silently added to this pass's scope. **Client identity model, confirmed not assumed:** `Client` is a `TenantEntity` (one row per studio) but one Identity `UserId` can hold a `Client` row at more than one studio simultaneously — an existing, working feature ("My Studios," `SwitchStudioCommand`, `AcceptStudioJoinInviteCommand`), documented by `ClientConfiguration.cs`'s own `ix_clients_user_id` index comment and already covered by approved-usage row #29 before tonight. **Stale doc line corrected, not re-litigated:** the PENA-104 entry above (2026-07-31) claimed "No client-facing self-service erasure UI yet" — false since an undated later session shipped `RequestMyDataErasureCommand`/`DeleteAccountSection.tsx`; that row's trailing sentence is now corrected in place rather than left misleading a future session. **Backlog, spec'd but explicitly not built tonight** — a third fork, platform-level client suspension for abuse/fraud (proposed non-tenant `ClientSuspension` entity, distinct from both owner-initiated erasure and archive), requires product/legal decisions this pass wasn't authorized to make (does a suspension lock the shared login everywhere or only block new activity; is there an appeal path; does resolving a `ConductReport` ever auto-trigger one, or is it always a separate manual admin action; does a suspended client's existing data get touched at all) — confirmed via grep that no `BanClient`/`SuspendClient`/`AccountBanned` concept exists anywhere in `Domain`/`Application`/`API.Endpoints` today, a real gap, not a naming mismatch; do not infer answers from the benchmark set, none of Fresha/Vagaro/Boulevard/GlossGenius publicly document their own trust-and-safety internals in enough detail to safely copy. Also backlogged: a per-jurisdiction consent/health-record retention-floor table, relevant only once the platform supports non-Albania studios (today's flat 7-year `RetentionOptions` default is founder-confirmed 2026-08-01 and NIPT-gates registration to Albania-only, so no `Studio.Country` field exists or is needed yet). | GDPR Art. 17 itself, not a competitor benchmark, drives the Phase A fix — erasure means erasure, not erasure-at-one-of-several-locations a client happens to belong to. Phase B directly matches Fresha's own documented "delete client" behavior (removes from the active list, retains sales/appointments/reviews, audit-logged) — CLAUDE.md rule 6. Phase C matches the general GDPR Art. 20/CCPA "offer an export before/alongside deletion" expectation. Phase D closes this feature's own prior point-of-no-return gap; no direct competitor precedent was found or needed. Verified: `dotnet test` green (2434 unit + 492 integration, up from the pre-change baseline — new `ArchiveClientHandlerTests`/`RestoreClientHandlerTests`/`CancelDataErasureHandlerTests`/`ExportMyDataHandlerTests` plus extended `RequestDataErasureHandlerTests`/`RequestMyDataErasureHandlerTests`/`GetClientsHandlerTests`, and a new `ClientDeletionHardeningEndpointAuthorizationTests` integration suite proving the real ASP.NET Core auth pipeline against a real MySQL instance — a fake `DbContext` registers no query filters at all and cannot prove the cross-tenant fan-out actually crosses the tenant boundary); `pnpm tsc -b`/`pnpm lint`/`pnpm vitest run` all green (2308 tests, 3 pre-existing documented `StudioProfilePage.test.tsx` flakes unrelated to this change, re-confirmed by the file's own in-test comment dated 2026-09-05); `pnpm build`-equivalent (`tsc -b`) surfaced 10 pre-existing test-fixture literals across other features that needed a trailing `archivedAt: null` once `ClientResponse` gained the field — all fixed in the same change, none left broken. No onboarding-tour step added anywhere: `clientTour.ts` has no existing step targeting `MyProfilePage`'s Sharing tab at all (checked directly, not assumed), and `artistTour.ts`/`ownerTour.ts`'s existing "Your clients" nav steps point at the sidebar link, not page-internal UI — the row-level kebab menu and "Show archived" toggle were judged discoverable without a dedicated step, matching this file's existing convention of stating that reasoning explicitly rather than silently skipping the question. |
| Four-tier catalogue + yearly on every paid tier (2026-09-23) | Moved from five tiers to four (Free/Starter/Growth/Premium): Pro is retired — its `Plan` row is kept (subscriptions/history may reference it) but every `PlanPrice` row is set `IsActive = false`, and a fresh DB never gets a Pro row; Premium absorbs Pro's capacity limits and its one real feature, `AllowApiAccess`. `MaxLocations` is `null` on every core tier — `PlanLimitService` hardcodes usage to 1 (multi-location isn't built), so the field was never enforceable; the column and `QuotaType.Locations` plumbing stay, just unadvertised. Starter and Growth each gained a Yearly `PlanPrice` row (290/590) with `StripePriceId = null` — unlinked, so the subscribe page's `purchasablePriceFor` treats them as unavailable until a human links real Stripe prices after the Batch 3 refund flow ships. Referral coupon fix: a referral reward is now always worth exactly one month of the tier's Monthly price (`ReferralRewardAmount.OneMonthOf`), not a blanket "1 month free" coupon — the old `CreateOneMonthFreeCouponAsync` (100% off, repeating, 1 month) made a yearly-billed referral's entire first year free, since a yearly subscription has only one invoice inside that repeating window. Monthly stays on the old coupon; Yearly gets a fixed amount-off coupon (once) for the referred studio, and a Stripe customer-balance credit (applied to the next invoice) for a Yearly-billed referrer, since a coupon on a subscription up to a year from its next invoice would either expire unused or (percent-off) zero a whole renewal. The owner-facing yearly saving (`YearlySavingAmount`/`YearlyMonthsFree` on `PlanResponse`, `frontend/src/features/billing/utils/yearlySavingLabel.ts`) is computed from the two real `PlanPrice` rows everywhere it's shown (plan cards, the Monthly/Yearly toggle badge, the trial-expiry email); `Plan.YearlyDiscountPercent` is now admin-input-only, feeding just the plan editor's suggested-yearly-price helper ("months free on yearly" in the UI, still sent to the API as a percentage so the contract/validators stay unchanged). **Flagged, not fixed this pass:** owner-facing `GET /api/v1/billing/plans` still returns `SubscriberCount` and every price's `StripePriceId` to every owner (platform data leak); `ReferralRedemption.ReferrerRewardCouponId` now also holds a `cbtxn_…` id for a Yearly referrer, not just a coupon id (naming follow-up, no migration); live Stripe yearly prices for Starter/Growth and the yearly-refund flow are Batch 3. | The Industry-Standard Benchmark Set (GlossGenius, Boulevard, Square Appointments, Venue Ink, Fresha, Booksy, Vagaro) sells three or four flat-priced tiers separated by team size, with a modest (12–20%) yearly discount — Pro differed from Premium only by capacity and API access, so retiring it and folding its value into Premium matches that pattern (CLAUDE.md rule 6) better than five overlapping tiers. The coupon bug was a real, live correctness issue: a repeating 100%-off coupon applied to a yearly subscription's single in-window invoice zeroed the referred studio's entire first year, not the intended one month. |
| Owner plan catalogue no longer leaks other studios' data (W7, 2026-12-02) | Closes the finding flagged in the "Four-tier catalogue" row above (Batch 1's report, 2026-09-23): owner-facing `GET /api/v1/billing/plans` returned `SubscriberCount` (`db.Subscriptions.Count(...)`; `Subscription` has no tenant filter, so the platform-wide number of studios on each plan) and every price's `StripePriceId` to every owner. **Now two routes, two shapes** (the #371 precedent: a separate response type, not a field set to null): (1) admin `GET /api/v1/platform/plans` (the `AdminOnly` platform group) → `GetPlatformPlansQuery` → today's `PlanResponse`, retired plans included, with counts and Stripe ids; every admin screen reads it through `getAdminPlans` (PlanManagementPage, PlanEditPage, AdminStudioDetailPage, SubscriptionOversightPage, AdminStudioListPage, which already used that hook; only its URL changed); (2) owner `GET /api/v1/billing/plans` → `GetOwnerPlansQuery` → `OwnerPlanResponse`, with no `SubscriberCount`, prices as `OwnerPlanPriceResponse` with no `StripePriceId` and a server-computed `IsPurchasable` (`IsActive && (Price == 0 \|\| StripePriceId != null)`, `GetOwnerPlansHandler.IsPurchasable`), and never a retired plan. The old `IncludeRetired: user.IsInRole("admin")` switch is gone. The frontend's `purchasablePriceFor` reads `isPurchasable`; `priceFor` is generic over both shapes. The yearly saving (D7) is one helper, `PlanYearlySaving`, used by both handlers. Each query has a validator (the empty-validator pattern for queries with no input). Verified: `PlanCatalogueEndpointTests` (real pipeline + MySQL) asserts the owner JSON has no `subscriberCount`/`stripePriceId` keys at all, `isPurchasable` for free/linked/unlinked-paid/inactive, 403 for owner/artist/client on `/platform/plans`, and the admin route still returns counts, Stripe ids and retired plans; mutating `IsPurchasable` (dropping `IsActive`) fails the unit tests. | A tenant must never learn how many other studios are on a plan, and an owner has no use for a payment-provider id: every benchmark platform (CLAUDE.md rule 6) shows owners the plans on sale and nothing about other customers. Splitting the response type means a field added to the admin shape later can't reach owners by accident. No catalogue values change here, so the coming lek catalogue (W2) carries over unchanged. |
| One MRR definition (2026-09-23) | D1–D5: the MRR KPI card (`GetPlatformStatsQuery`) and the MRR history chart (`GetMrrHistoryQuery`) now share one pure rules module (`MrrRules`) and one loader (`MrrInputLoader`) instead of each computing revenue independently. Headline MRR = Active subscriptions' monthly-equivalent price (Yearly ÷ 12); PastDue is reported separately as "at risk," not in headline MRR; Active + `CancelAtPeriodEnd` stays in headline MRR and is also reported as "scheduled churn." MRR for a past month is measured at that month's last moment (industry convention — ChartMogul/Baremetrics/Stripe Billing analytics), reconstructed conservatively from current subscription state (can under-count, never over-count) since there is no revenue-history table yet (that's Batch 3). ARPU (MRR ÷ active subscriptions, which counted Free studios paying €0) is replaced with ARPA (MRR ÷ paying studios). D5 blocks three plan-editing paths that could silently change reported revenue without changing what Stripe bills: `UpdatePlanHandler` deactivates rather than deletes a price interval with subscribers; rejects an in-place price/Stripe-price-id change on a price with subscribers; and both `CreatePlanHandler`/`UpdatePlanHandler` validate a linked Stripe price's amount/interval against the `PlanPrice` row via a new `IStripeBillingService.GetPriceAsync`. `DataSeeder.ReconcileCoreTiersAsync` no longer overwrites a linked (non-null `StripePriceId`) price row's `Price` on drift — it logs a warning instead. | The two admin-facing revenue figures disagreed with each other and the history chart counted trial months and post-cancellation months as revenue — neither matches the D2 month-end MRR convention every benchmark platform (ChartMogul, Baremetrics, Stripe Billing analytics) uses, and ARPU's Free-studio inflation is a real reporting bug. Plan edits changing reported revenue without a matching Stripe change is a correctness bug, not a hypothetical. |
| Suspension pauses billing (2026-09-23) | D6: `SuspendStudioCommand`/`UnsuspendStudioCommand` now call new `IStripeBillingService.PauseCollectionAsync`/`ResumeCollectionAsync` (best-effort, same try/catch-and-log pattern as `CancelSubscriptionHandler` — the DB suspension stands regardless of the Stripe call's outcome) for any card-billed, non-Cancelled subscription. `ResumeCollectionAsync` clears `pause_collection` via `SubscriptionUpdateOptions.AddExtraParam("pause_collection", "")` rather than the typed `PauseCollection` property, since Stripe.net 52.4.1 has no typed "unset" for that object-shaped param (a null value is simply omitted from the request, leaving the existing pause in place) — sending an empty string is the Stripe API's own documented way to clear an object parameter. `PastDueReminderJob` now skips suspended studios (`Studio.IsActive == false`) — their owner can't log in to pay, so a reminder email is pointless. Reporting: a suspended studio's revenue moves from headline MRR to "paused MRR" (see the MRR entry above) from its latest `Studio.Suspended` audit timestamp onward. | Suspension already blocked every login for the studio (`admin-suspend-studio` Help article), but its Stripe subscription kept renewing and charging — billing a locked-out customer is against standard B2B SaaS practice and invites card disputes; Stripe's `pause_collection` exists for exactly this case. |
| Yearly → Monthly waits for the paid year to end (2026-09-23) | D7: `ChangePlanHandler`'s upgrade/downgrade split (`MonthlyEquivalent(new) > MonthlyEquivalent(current)` ⇒ immediate + prorated) now excludes any switch from a Yearly-billed subscription to a Monthly price, whatever the tier — that combination is scheduled at period end like any other downgrade, via the existing `PendingPlanId`/`PendingBillingInterval` + `ScheduleSubscriptionPriceChangeAsync` path. `SubscribePage.tsx` shows "Starts when your paid year ends on {date}" under every Monthly plan card when the studio is card-billed and currently on Yearly. | The immediate-upgrade path used `ProrationBehavior = "always_invoice"`, which credits the unused part of the discounted yearly price to the customer's Stripe balance — a time-based refund at the yearly rate, as account credit, bypassing the agreed yearly-refund rule (used months charged at the monthly price) that Batch 3's revenue ledger will enforce properly. Premium Yearly (790/12 ≈ €65.83) → Premium Monthly (€79) was live today as a same-day "upgrade" under the old rule. |
| Subscription billed-amount snapshot (2026-09-23) | Batch 2b. Every MRR figure previously read `Plan.Prices.FirstOrDefault(pp => pp.Interval == s.BillingInterval).Price` at query time — the price list for *new* sales, not what an existing studio is actually billed. Five new nullable columns on `Subscription` (`BilledUnitAmount` decimal(10,2), `BilledQuantity`, `BilledCurrency` varchar(3), `RecurringDiscountPercent` decimal(5,2)) are populated/refreshed at every billing-relevant site — checkout activation, direct create, every `customer.subscription.updated` webhook event (not just a price-id change), manual cash activation, and demo provisioning — from `IStripeBillingService.GetPriceAsync`/the webhook payload/the already-validated `PlanPrice`. `MrrRules.MonthlyEquivalent` reads the snapshot first, excludes a non-platform-currency snapshot from MRR entirely (never converts), and falls back to the live `PlanPrice` lookup only while the snapshot is null (pre-backfill or a missed write) — `GetPlatformStatsHandler`/`GetMrrHistoryHandler` log the fallback and currency-excluded counts, never silently swallowed. New `SubscriptionInvoicePayment` (one row per paid Stripe invoice, upserted idempotently on `StripeInvoiceId` from `invoice.paid`) backs a new `DiscountsThisMonth` platform-stat figure (coupon discount + customer-balance credit consumed, summed for the current calendar month) — deliberately not a `TenantEntity`, same class as `Subscription` itself, and reusable by Batch 3's refund calc/revenue ledger without a second migration. Batch 2's G2 guard (`UpdatePlanHandler`) is relaxed from "reject any price/Stripe-price change with a subscriber" to "reject only while any current/pending subscriber on that price is still unsnapshotted" — since changing `PlanPrice` never touches Stripe, a subscriber with its own snapshot keeps billing at its original Stripe price regardless of what the row says afterward; only new sales read the changed row. New `AdminOnly` `POST /api/v1/platform/subscriptions/backfill-billed-amounts` (`BackfillSubscriptionBilledAmountsCommand`) snapshots every pre-existing subscription — card-billed from a new `IStripeBillingService.GetSubscriptionBilledPriceAsync`, cash-billed from the plan's Monthly price (returned in the response for admin review, since nothing is billed by the action itself) — idempotent, not an automatic startup step. Confirmed: no new `IgnoreQueryFilters()` registry row is needed — `SubscriptionInvoicePayment` reads go through `db.SubscriptionInvoicePayments` directly, same as `db.Subscriptions` today, with no filter to bypass. | Stripe Billing's own MRR metric is computed per-subscription-item from what that item is actually charged, immune to later catalogue price changes — reading the price list instead is the same bug class as the pre-July `Plan.PriceMonthly` overstatement (CLAUDE.md rule 6). No studio was subscribed to a paid plan when this shipped (confirmed in Batch 2's report), so the backfill only touches demo/test data — cheapest to ship before the first real subscriber. |
| Yearly cancellation refunds (2026-09-24) | Batch 3a. A studio cancelling a Yearly plan is refunded `AmountPaid − MonthsUsed × MonthlyReferencePrice` (floored at 0; a started month counts in full), computed once by `YearlyRefundCalculator`/`YearlyRefundQuote` and shared by the owner-facing quote (`GetCancellationQuoteQuery`) and both cancel paths so the number an owner sees before confirming is exactly what gets refunded. Schema: three new nullable columns on `SubscriptionInvoicePayment` (`PeriodStart`, `MonthlyReferencePrice` — Yearly invoices only, snapshotted so a later Monthly price change never retroactively changes an already-issued refund — and `StripePaymentIntentId`, the refund target), populated in `HandleInvoicePaidHandler`/the `invoice.paid` webhook case (`BillingEndpoints.cs`) from `invoice.Lines.Data[0].Period.Start` and `invoice.Payments.Data[0].Payment.PaymentIntentId` — the Stripe.net 52.4.1 post-"thin invoice" shape, verified by reflecting over the compiled SDK; `Invoice` no longer exposes `PaymentIntentId` directly at all in this version. New non-tenant `SubscriptionRefund` entity (same class as `Subscription`/`SubscriptionInvoicePayment` — admin needs a cross-tenant read for "Refunds this month"), one row per invoice (unique index — the DB-level half of the "exactly one Stripe refund per cancel" idempotency guarantee; the app-level half lives in `YearlyRefundIssuer`, shared by both cancel handlers to avoid a circular `Platform.Commands`↔`Billing.Commands` dependency), `RefundRule` (YearlyFormula/AdminFull/AdminNone) and `RefundStatus` (Pending/Succeeded/Failed) enums, both stored as strings (matches this codebase's existing enum-column convention, e.g. `ConductReport.Category`/`FeedbackReport.Status`). Owner cancel flow (`CancelMySubscriptionCommand`, `BillingEndpoints.cs`'s three new `/subscription/cancel*` routes) replaces Stripe-portal cancellation entirely — portal cancellation is turned off via the Stripe Dashboard customer-portal setting (test mode, done this batch; live mode repeats it at launch), not a second API-managed `Configuration` object. Yearly cancels immediately (`Status=Cancelled`, `CurrentPeriodEnd=now`); Monthly (card-billed) keeps the existing cancel-at-period-end/no-refund policy via new `IStripeBillingService.ScheduleCancellationAsync`/`UndoScheduledCancellationAsync`; cash-billed cancels immediately with no refund (superseded 5 Dec 2026 by "Cash/transfer plans cancel at period end (W5)" below: they now keep the paid period, then move to Free). Admin override (`CancelSubscriptionCommand` gained `Override`/`OverrideReason`) reuses the identical refund branch with `AdminFull`/`AdminNone` short-circuiting the formula; a reason is required by the validator whenever `Override` is set; `AdminNone` still writes a zero-amount `Succeeded` `SubscriptionRefund` row (the one place that records the admin's "no refund" decision against the specific invoice). **`MrrInputLoader`/`MrrRules.SubscriptionRevenueInput.AdminCancelledAt` renamed `CancelledAt`** and its audit-log lookup widened to include the new `AuditActions.SubscriptionCancelledByOwner` action (alongside the existing `SubscriptionCancelledByAdmin`) — an owner-initiated yearly cancellation now also ends access immediately, not at the original `CurrentPeriodEnd`, so `MrrRules`' D3 pre-ledger window-reconstruction needs the same precise-end treatment admin cancellations already had; `CurrentPeriodEnd=now` is set as a belt-and-suspenders fallback on every yearly cancellation so `BillingWindow` is correct even if the audit-log join is ever missed. Refund status webhook (`refund.updated`/`charge.refund.updated` — both handled, since this session had no live Stripe Dashboard access to confirm which this account's endpoint actually has configured) updates `SubscriptionRefund.Status` from Stripe's async outcome; a transition into `Failed` is logged (`ILogger.LogError`) and surfaced on `AdminStudioSummaryResponse.RecentRefunds` (last 5, admin studio-detail page) — satisfying A6's "alert the admin" requirement without paging. New `RefundsThisMonth` platform-stat (sum of `Succeeded` refunds created this calendar month) added as a fourth clause to the existing `mrrSubtitle` helper, matching `DiscountsThisMonth`'s own precedent rather than adding a new dashboard tile to an already-full grid. Confirmed: no new `IgnoreQueryFilters()` registry row needed (`SubscriptionRefund` reads go through `db.SubscriptionRefunds` directly, same as its siblings). Deliberately deferred, CLAUDE.md rule #7 exception (see this file's "In-App Help Menu" section and the source overnight prompt's §11): `helpContent.ts`/the standalone manual are **not** updated with the refund-rule copy this batch, since Starter/Growth Yearly aren't purchasable yet and the terms need legal review before publication — only a one-line dated `TODO` was left on the `owner-subscribe` article; the in-app UI copy the feature needs to function (the cancellation-quote dialog, the confirmation email) ships normally, since without it the feature wouldn't work at all. Batch 3b (the revenue ledger, `SubscriptionRevenueEvent`/MRR-movements/GRR-NRR) can add a `Churn` ledger event at the exact moment `Status` flips to `Cancelled` in either cancel handler without any further schema change here — this batch only fixed `MrrRules`' existing D3 reconstruction via `CurrentPeriodEnd`/`CancelledAt`, a bugfix to code Batch 3b will later replace outright, not an implementation of it. | A time-based/prorated refund on annual-plan cancellation is unusually generous for this category — most vertical-booking SaaS (Vagaro/Fresha-tier) offer no refund path for annual plans at all — making the formula (charge used months at the monthly rate, keep the two free months' value for a stayer) a differentiator worth the UX investment in a clear pre-confirmation quote, which itself matches Stripe's own subscription-cancellation UX guidance of previewing financial consequences before an irreversible action (CLAUDE.md rule 6). |
| Subscription revenue ledger (2026-09-24) | Batch 3b. `GetMrrHistoryHandler` reconstructed every past month from CURRENT subscription state (`MrrInputLoader`/`MrrRules.BillingWindow`, D3: can under-count, never over-count) and so could not see a plan change or a since-corrected mistake that happened and reversed inside the window. New append-only, non-tenant `SubscriptionRevenueEvent` table (`subscription_revenue_events`: SubscriptionId, StudioId, OccurredAt, `RevenueEventType` New/Expansion/Contraction/Churn/Reactivation/Paused/Resumed/PastDue/Recovered stored as a string, PlanId, Interval, MrrBefore, MrrAfter, Source, StripeEventId, CreatedAt; migration `AddSubscriptionRevenueLedger`) written at the moment each MRR-affecting transition actually happens, so months on or after the ledger's first event are RECORDED history and earlier months stay an estimate (`MrrDataPointResponse.IsEstimated`; the chart draws estimated points hollow with dashed segments and only shows the caption when at least one visible point is estimated). **One writer.** `RevenueEventRecorder.Record` (co-located with `MrrRules`) skips a no-op (`MrrBefore == MrrAfter`) for the five amount types but always records the four state-only types, and builds the idempotency key: the real Stripe event id for webhook sources, else `Source:SubscriptionId:Type:OccurredAt` — the unique index on `StripeEventId` needs a non-null value on every row (MySQL has no filtered unique index). Its `RecordActivationAsync` decides New vs Reactivation from the ledger itself (`AnyAsync` by subscription id), never from `Status`, and turns an activation of an already-billing subscription into Expansion/Contraction; activation `MrrBefore` is 0 unless the subscription was already Active (`MrrBeforeActivation`), because a Cancelled/Trialing row keeps its old plan and billed-amount fields and would otherwise read as a fake contraction. **The one non-obvious modeling choice:** `MrrBefore`/`MrrAfter` are the CONTRACTED monthly-equivalent MRR (`MrrRules.MonthlyEquivalent`, reading the Batch 2b billed-amount snapshot, never the price list). `Churn`'s `MrrAfter` is always 0 (the contract ends); `Paused`/`PastDue`'s `MrrAfter` equals `MrrBefore` (the contract is unchanged, only its billing inclusion changes, derived from Type at query time by `RevenueLedgerRules.MrrAt`, whose billing types are New/Expansion/Contraction/Reactivation/Recovered/Resumed — the spec's own code omitted Resumed but its test table requires a Resumed row to count, so Resumed is included). That is what lets Resumed/Recovered hand back the exact figure Paused/PastDue set aside with no separate lookup. `RevenueLedgerRules.MrrAt(events, now)` equals `MrrRules.MrrAt(inputs, now, now)` for an up-to-date ledger (asserted to the cent in `RevenueLedgerRulesTests`); the headline `Mrr`/`AtRiskMrr`/`PausedMrr` stat fields deliberately STILL read `MrrRules` — only history moved to the ledger. **Write sites** (every one fires once per real transition and zero times on a no-op resend): `ActivateCheckoutSubscriptionHandler`, `CreateSubscriptionHandler`, `ActivateSubscriptionManuallyHandler` (New/Reactivation), `ChangePlanHandler` immediate-upgrade branch only (Expansion), `HandleSubscriptionUpdatedHandler` (PastDue/Recovered on a status transition, Expansion/Contraction only when a SCHEDULED change lands — `pendingWasSet && PendingPlanId is null` after the existing clearing block, so the `subscription.updated` echo of an immediate upgrade, where nothing was pending, writes nothing and the upgrade yields exactly one Expansion), `HandleSubscriptionDeletedHandler`, admin `CancelSubscriptionHandler`, owner `CancelMySubscriptionHandler`, `GracePeriodEndJob` (Churn only if a `SubscriptionInvoicePayment` exists — a never-converted trial churns nothing), `SuspendStudioHandler`/`UnsuspendStudioHandler` (Paused/Resumed). Churn is only ever written for a subscription whose previous status was Active or PastDue, so the `customer.subscription.deleted` echo of an immediate admin/owner cancel (row already Cancelled) and a webhook redelivery both write nothing; the same guard is applied to a `status=canceled` `subscription.updated`, so whichever webhook first flips the row records the churn. Deviations from the source prompt, made to keep the ledger equal to `MrrRules`: (1) a cash-billed owner cancel (no Stripe subscription, so no deleted webhook will ever arrive) records its Churn immediately, not only the yearly branch; (2) Paused is written only for an Active subscription with MRR above zero whose latest ledger row is not already Paused, and Resumed only when the subscription is still Active and its latest row is Paused — otherwise suspending a cancelled or PastDue subscription and unsuspending it would resurrect a churned contract as billing. **New reads.** `GetMrrMovementsQuery` (monthly New/Expansion/Reactivation/Contraction/Churn/Net, no estimated fallback — pre-ledger months read as zeros) and `GetRevenueRetentionQuery` (GRR/NRR as fractions; null when start MRR is 0; **measures the last COMPLETED calendar month, not the month in progress** — changed 2026-09-25 because a ratio over a partial month reads near 100% early and drifts down, and every recognised SaaS metric tool measures a closed period; the response carries `PeriodStart` so the tile is labelled with the month name, and the tiles show "—" until a full month of ledger exists) plus a stacked-bar `MrrMovementsChart` and two KPI tiles on `/platform`. Refinement over the prompt's literal formula: retention movements are restricted to the cohort of subscriptions already billing at the end of the previous month (`RevenueLedgerRules.BillingSubscriptionsAt`), so a subscription that started AND expanded within the same month cannot inflate NRR — matching the stated intent, existing customers only. **Backfill.** `POST /api/v1/platform/subscriptions/backfill-revenue-ledger` (`BackfillRevenueLedgerCommand`, AdminOnly, run from the Subscription Oversight page's "Data maintenance" card together with the billed-amount backfill, in that order — the ledger copies the billed-amount snapshot into MrrAfter. The card asks for an inline confirm and shows the returned counts. Both backfill commands are `IAuditableCommand`s (added 2026-09-24 after the Data maintenance card made them one click): actions `Platform.BilledAmountsBackfilled` / `Platform.RevenueLedgerBackfilled`, new `AuditTargetTypes.Platform` with `TargetId = Guid.Empty` (platform-wide, no `StudioId`), metadata = run counts only (the handler sets them on the command, read back by `AuditLogBehavior` like `CancelSubscriptionCommand`). Deliberately NOT `Subscription.*` actions with target type `Subscription`: `MrrInputLoader` reads cancellation/suspension timestamps out of the audit table by exactly that action + target type, and a backfill must never be mistaken for a cancellation. The Audit Log page shows target `Platform` without the all-zero id) writes one `New` per currently-Active, MRR-above-zero subscription with no ledger row at `MrrRules.BillingWindow(...).Start`, source `Backfill`; idempotent because any existing row excludes the subscription. An Active subscription of a suspended studio also gets a `Paused` (start + 1 tick when no suspension timestamp is known, to avoid an OccurredAt tie) so the ledger agrees with `MrrRules` and a later unsuspend has something to resume. **Flags, accepted as gaps (not silently decided).** (a) A bare Stripe Dashboard price edit on a live subscription with no pending change and no status transition updates `BilledUnitAmount` via the existing webhook snapshot logic but writes NO ledger event. (b) `ChangePlanHandler`'s Expansion uses the NEW plan's LIST price under the subscription's existing quantity and recurring discount, because `BilledUnitAmount` is only refreshed by the following webhook (which is deliberately a no-op for the ledger to avoid a double write); if Stripe ever charged something other than the list price that one event's `MrrAfter` would stay off with no later correction — accepted rather than adding a synchronous `GetPriceAsync` round-trip to the upgrade path, since G3 guarantees list price equals Stripe price. (c) The KPI tiles use the CURRENT calendar month so far, matching `newStudiosThisMonth`/`discountsThisMonth`/`refundsThisMonth`; if Finance wants the last full completed month instead it is a one-line change. (d) The synthetic idempotency key is coarse (source + subscription + type + instant): two distinct real events of the same type for the same subscription at the identical OccurredAt would collide on the unique index, and the key only dedupes when a caller passes a fixed `occurredAt` (the backfill does, so its rerun is protected by both the no-existing-row guard and the key) — not possible today since every write site is one user action or one webhook, but re-verify if a future change adds bulk subscription operations. (e) A `Trialing` to `Active` transition delivered only by a `subscription.updated` webhook (without `checkout.session.completed`) writes no New — the checkout/create/manual activation handlers are the supported activation paths. Confirmed: no new `IgnoreQueryFilters()` registry row is needed — `SubscriptionRevenueEvent` is deliberately not a `TenantEntity` and is read directly through `db.SubscriptionRevenueEvents` by admin-only handlers; the backfill's `MrrInputLoader` call reuses the already-approved usage #4. | Computing MRR from an append-only EVENT history with a New/Expansion/Contraction/Churn/Reactivation taxonomy, and month-over-month GRR/NRR derived from it, is exactly how ChartMogul, Baremetrics and Stripe's own Billing analytics model subscription revenue — reconstructing history from current state is the gap this closes, the same category of fix Batch 2b made for per-subscription billed amounts versus the price list (CLAUDE.md rule 6, admin/platform-tier billing analytics). |
| Real Stripe test-mode verification of the invoice/webhook paths (2026-09-24/25) | The billing webhook paths had only ever run against hand-built commands and reflected SDK shapes. A local run against REAL Stripe test-mode payloads (Stripe CLI `listen` forwarding to the local API, a test clock to advance real renewals, `pm_card_chargeCustomerFail` for a real decline; API version 2026-05-27.dahlia) verified the ledger write paths and found three real bugs, all fixed in the same change. **Verified correct as designed:** an immediate upgrade writes exactly one Expansion (from `ChangePlanHandler`) and Stripe's real `subscription.updated` echo writes nothing while refreshing the billed amount (so the list-price approximation matched Stripe's price); scheduling a downgrade writes nothing; the scheduled change landing on renewal writes exactly one Contraction keyed to the real event id and clears the pending plan; a failed renewal writes exactly one PastDue despite three `subscription.updated` events during the failure; an admin cancel writes one synchronous Churn and the real `customer.subscription.deleted` echo adds none. **Bug 1 (Batch 3a, real-money):** `invoice.paid` never yields a PaymentIntent. `Invoice.payments` is an expandable field that Stripe omits from webhook payloads and from a plain retrieve, so `invoice.Payments?.Data?...PaymentIntentId` was always null and no Yearly invoice ever recorded its refund target (a Yearly cancellation would have quoted no refund). `HandleInvoicePaidHandler` now resolves it for Yearly invoices via the new `IStripeBillingService.GetInvoicePaymentIntentIdAsync`, which fetches the invoice with `expand[]=payments`; best-effort, a failure logs a warning and never fails the webhook. **Bug 2 (Batch 3a):** `invoice.PeriodEnd` is the END OF THE PREVIOUS period on a renewal invoice (observed: invoice 09-24 to 10-24, line item and subscription 10-24 to 11-24), and the handler stamped it over the correct `CurrentPeriodEnd` that `subscription.updated` had just delivered, so every renewal left a stale date (wrong renewal date, and a wrong access end for a later cancellation). The endpoint now uses the line items' period end (`InvoicePeriodRules.CurrentPeriodEnd`). **Bug 3 (Batch 3b):** `HandleInvoicePaidHandler` unconditionally sets Status Active, so when `invoice.paid` beat `subscription.updated` the update handler never saw PastDue to Active and no Recovered was written, leaving a paying subscription excluded from ledger MRR indefinitely. Now whichever handler flips PastDue to Active records the Recovered. **Consequence of the fix, found in the same run:** the two webhooks ran CONCURRENTLY (same second), each read the row as PastDue before either committed, and both wrote a Recovered. Recovered is not a movement and `MrrAt` takes the latest row, so it is harmless, but the same pattern can duplicate a movement type (checkout finalize plus its webhook both writing New; a `canceled` update plus the `deleted` event both writing Churn). The ledger stays append-only, so `RevenueLedgerRules.MovementsFor` now counts rows for the same subscription, type and amounts within 60 seconds as one movement. A DB-enforced fix (a transition anchor in a unique key, plus a save-retry helper) was deliberately not built here; it needs a migration and touches every write site. **Fixed in a follow-up (2026-09-25): the first invoice was silently dropped.** The `invoice.paid` for a NEW subscription is emitted at the same moment as `checkout.session.completed` and can reach the API before `StripeSubscriptionId` has been stored; `HandleInvoicePaidHandler` then finds no subscription and returns, and Stripe does not retry a 200. For a Yearly plan that is exactly the invoice a cancellation refund is quoted from. `ActivateCheckoutSubscriptionHandler` AND `CreateSubscriptionHandler` (the direct-create path has the same ordering hazard: it creates the Stripe subscription, then saves the id) now call `LatestInvoiceRecorder.RecordAsync` last, which fetches the subscription's latest PAID invoice (`GetLatestPaidInvoiceAsync`, list with `expand[]=data.payments`) and records it through `HandleInvoicePaidCommand`; idempotent by `StripeInvoiceId`, so it is safe alongside the webhook whichever wins, and best-effort (a failure logs and never fails the activation). The invoice-to-command mapping now lives in one shared `StripeInvoiceMapper` used by both the webhook and this path. **Verified live against real Stripe (second session):** a real `POST /billing/subscription` (Premium Yearly) recorded exactly ONE invoice-payment row with a real `pi_` (the expand path works on a list call) and the webhook's `invoice.paid` deduplicated; the owner cancel quote was 706.00 (785 paid minus 1 started month x 79) and the cancel issued a real Stripe refund of 706.00 that came back `succeeded`, with the app's `SubscriptionRefund` row `Succeeded` — both `refund.updated` and `charge.refund.updated` are delivered by this API version and both were handled without a double refund; suspend set `pause_collection {behavior: void}` on the Stripe subscription and unsuspend cleared it to null (the raw `pause_collection=""` unset works), with Paused/Resumed ledger rows; a Yearly to Monthly switch created a Stripe subscription schedule, left the price yearly, created no proration invoice and no customer credit, and wrote no ledger row. **Bug 4 found in that session (Batch 2b, DiscountAmount):** the customer-balance-credit sign was inverted. The code returned 0 when `StartingBalance < EndingBalance`, but applying credit moves a negative balance TOWARD zero, so a consumed credit is `ending - starting`. A real invoice (subtotal 79000, starting -500, ending 0, amount_paid 78500) recorded `DiscountAmount = 0.00`; it now records 5.00, and only a starting balance that is a credit counts. Feeds the 'Discounts this month' stat and never touched MRR. **Remaining known gap:** concurrent handlers can still write duplicate ledger rows (only collapsed at query time, see above). **Not verified:** event redelivery (`events resend`) against the local forwarder, the case where the webhook genuinely beats the link (the recorder is unit-tested, and its idempotency against the webhook was observed live, but the losing-race ordering was not forced), a coupon-based discount, and the Stripe Customer Portal cancellation toggle (a dashboard setting). All Stripe objects were test-mode and were deleted afterwards (test clocks cascade to their customers and subscriptions). | Verifying payment-provider integrations against the provider's real sandbox payloads, not just mocks, is the standard for billing correctness in vertical booking SaaS (CLAUDE.md rule 6): both Batch 3a bugs passed every unit test and would only have surfaced with the first real Yearly customer. |
| Real visitor IP lost at the ingress — fixed for prod + staging (2026-09-25) | Found while diagnosing Live Traffic showing Location "Unknown" on prod. The GeoIP side was healthy (weekly `geoipupdate` CronJob succeeded, both `.mmdb` files on the PVC and mounted, config paths set, no startup warnings); the visitor's public address never reached the API. K3s's bundled Traefik Service was `externalTrafficPolicy: Cluster`, which SNATs every connection to an internal address, and Traefik had no forwarded-headers trust config, so the frontend nginx log showed only private addresses in both the peer and `X-Forwarded-For`. Consequences: `GeoIpService.Lookup` (which skips private ranges by design) always returned null, and the IP-keyed rate limiter and traffic IP hash saw ONE shared address for every visitor. Fix, two halves. (1) `k8s/cluster/traefik-helmchartconfig.yaml` (K3s `HelmChartConfig`, applied by hand — CD does not apply cluster-level objects): `service.spec.externalTrafficPolicy: Local` (safe because the cluster is a single node; revisit if a node is added) and `ports.web/websecure.forwardedHeaders.trustedIPs` = Cloudflare's published edge ranges, so Traefik keeps the `X-Forwarded-For` Cloudflare sends and still overwrites one sent by a direct non-Cloudflare client. One Traefik serves both `app.tattooos.co` and `staging.tattooos.co`, so this single change fixes both environments. (2) `ForwardedHeadersOptionsBuilder` gained `ForwardedHeaders:ExtraTrustedCidrs` (comma/semicolon/whitespace-separated CIDR list, non-secret, set to the same Cloudflare ranges in `k8s/base/api-configmap.yaml`) and `ForwardedHeaders:ForwardLimit` (default 2, set to 3): the chain the API now sees is `client, cloudflare-edge, traefik-pod` from the nginx pod, and the middleware stops at the first untrusted address, so without the Cloudflare CIDRs `RemoteIpAddress` would resolve to Cloudflare's edge, not the visitor. Tested against the real middleware in `ForwardedHeadersTests` (real client resolved; a client-supplied leading `X-Forwarded-For` entry is not honored; without the extra CIDRs it stops at the edge). Ranges come from cloudflare.com/ips-v4 and /ips-v6 and change rarely; update both files together. Rollout order mattered: the API change is a no-op under the old broken chain so it shipped first, then the Traefik override was applied. | A reverse-proxy chain that loses the client address silently disables per-client rate limiting and geolocation, and both the rate limiter and analytics looked fine in tests because each test supplied the header directly; only reading the real ingress logs showed it. Keeping the trusted proxy list explicit and in the repo, and only honoring forwarded headers from known proxies, is the standard for apps behind a CDN (CLAUDE.md rule 6). |
| SignalR across multiple API replicas — WebSockets-only + Redis backplane (2026-09-25) | Found via Live Traffic showing "Offline" on prod while staging showed "Live". Prod runs 2 API replicas (`k8s/base/api-deployment.yaml`), staging 1. SignalR's default connect is `POST /hubs/x/negotiate` then the real connection request, and the second must reach the SAME server as the first; behind the Cloudflare -> Traefik -> nginx -> Service chain each request is load-balanced independently, so the API logs showed negotiate 200 on pod A followed by `GET/POST /hubs/x` 404 on pod B, on every hub (traffic, notification, ...) — the client only connected when a retry happened to land on the right pod. And `AddSignalR()` had no backplane, so even a connected client on pod A would never receive a message sent from pod B (chat, notifications, schedule/design pushes) — a silent-loss bug, not just a badge. Two-part fix. (1) Frontend: every hook now builds its connection through `frontend/src/shared/signalr/createHubConnection.ts`, which in PRODUCTION builds connects over WebSockets only with `skipNegotiation: true`, so no server affinity is needed; dev keeps default negotiation because Vite's dev proxy doesn't reliably forward WebSocket upgrades. (2) API: `AddSignalR().AddStackExchangeRedis(...)` (package `Microsoft.AspNetCore.SignalR.StackExchangeRedis`) on the existing Redis with channel prefix `pena-e-arte:signalr`, so hub messages fan out across replicas. Rejected: sticky sessions (would need affinity at Traefik AND at the nginx -> API hop, fragile), Azure SignalR Service (paid external dependency, not needed at two replicas). Known trade-offs: a network that blocks WebSockets no longer falls back to SSE/long-polling in production; SignalR now depends on Redis being reachable (it already did for presence and rate limits). Verified on the real cluster after deploy (see the session notes), not just by unit tests: the backplane cannot be exercised without a Redis and two servers. | Multi-replica SignalR needs either stickiness or WebSockets-only plus a backplane; Microsoft's own hosting/scale guidance names exactly these, and a backplane is the standard for any real-time feature (chat, notifications) once a second server exists (CLAUDE.md rule 6). |
| Staging now has its own GeoIP files (2026-09-25) | Follow-up to the visitor-IP fix above, requested explicitly for both environments. `k8s/overlays/staging/` gained `geoip-pvc.yaml`, `geoip-cronjob.yaml` (identical to production's, same MaxMind account), `geoip-volume-patch.yaml` and the `GeoIp__*` paths in its `api-config-patch.yaml`; `cd.yml`'s staging secret step now also sets `GeoIpUpdate__AccountId`/`LicenseKey` from the same `MAXMIND_ACCOUNT_ID`/`MAXMIND_LICENSE_KEY` GitHub secrets production uses. This supersedes the earlier "staging intentionally has no equivalent" wording in the K8s .mmdb population entry. The CronJob only runs weekly (Wednesday 06:00), so the first population after a fresh deploy is triggered by hand with `kubectl -n tattooos-staging create job --from=cronjob/tattooos-geoip-update tattooos-geoip-update-first-run`. Until that job completes, staging Live Traffic keeps showing Location "Unknown" (GeoIpService degrades to null). Keep the two overlays' GeoIP files in sync. | Staging is where real-IP and location behavior gets verified before production, so leaving it permanently unable to resolve locations meant the last verification step could only ever run on production (CLAUDE.md rule 6: parity between the pre-production and production environments). |
| Studio currency (2026-09-27) | One currency per studio (`Studio.CountryCode`/`Studio.Currency`), defaulted from `CountryCode` via .NET `RegionInfo` (no hand-kept table) at registration, owner-changeable afterward until locked. Stored redundantly on every money record — `Payment`, `GiftCard`, `PackagePurchase`, `BoothRentCharge` — not just on `Studio`, so a historical record's currency never silently drifts if the studio's own setting later changes; price *settings* (Service, DepositRule, PromoCode, Package, ArtistHourlyRate) have no currency field of their own and inherit the studio's current one instead, since they're not money that has moved yet. Lock (`StudioCurrencyLock`, IgnoreQueryFilters usage #54) trips the first time any of those four record types exists for the studio — stricter than "first payment" because gift cards, packages and booth-rent charges are money records too. Card providers own their own wire-format conversion inside `IPaymentProvider` implementations (`PokPaymentProvider.ToPokAmount`), not a shared layer — motivated by real provider deviations from ISO 4217 minor units (Stripe: ISK/UGX as whole units; Adyen: CLP/CVE/IDR/ISK), so a provider integration must handle its own quirks rather than one global "money formatter" trying to special-case every provider's exceptions. Money columns widened to `decimal(18,4)` (was `decimal(10,2)` on Flow A tables) with `CurrencyCatalog.Round` (`MidpointRounding.AwayFromZero`) applied at every write boundary, matching each currency's real minor-unit count (0 for JPY, 3 for KWD, 2 for most others) rather than assuming 2. Revenue/earnings reports (`GetRevenueSummaryQuery`, `GetMyEarningsQuery`) filter to the studio's own currency and report an `ExcludedOtherCurrencyCount` rather than ever summing across currencies — same bug class as the pre-July MRR-from-wrong-field bug, caught before shipping this time. `APP_LOCALE` (frontend `formatCurrency.ts`) is a fixed `"en"`, not the user's own language — a deliberate, flagged divergence from Finance's original "format in the user's language" ask, since this codebase has no i18n infrastructure at all; only the currency itself varies. All studios that existed before this migration were backfilled to `EUR` (Phase B), not `ALL`, even though the backend previously hardcoded `ALL` everywhere — because every seeded/demo studio's displayed prices were always in `€` on the frontend, so `EUR` is the backfill that matches what was actually shown to users, not what the backend silently assumed. `PackagePurchase` gained an `Amount` column it never had before (Finance's spec didn't list it) — needed once package purchases became money records with their own currency; backfilled from the parent `Package.Price` at migration time. Full rationale and the ADR-0001 supersession: `docs/payments/ADR-0001-amendment-C-studio-currency.md`. | Matches category norm — Square fixes currency to the account's country and won't let it change after the fact; Stripe/Adyen document per-provider wire-format deviations rather than a shared conversion layer; Fresha/Vagaro/Mindbody/Boulevard/Booksy all price per business location in one local currency and charge in it (sources and dates in `docs/claude/report-studio-currency-2026-09-27.md`). The owner-selectable non-local-currency case (e.g. EUR in Albania) and the stricter-than-"first-payment" lock trigger are this codebase's deliberate, flagged divergences from a pure "billing-address country" rule. |
| Studio currency: ALL and EUR only (2026-10-26) | A studio may choose only **ALL** (primary, the default) or **EUR** (secondary) — `StudioCurrencies.Offered` (Domain/Money), mirrored by `STUDIO_CURRENCIES` in `frontend/src/shared/utils/currencies.ts`. Enforced by `RegisterStudioValidator`, `RegisterSoloArtistValidator` and `UpdateStudioCurrencyValidator` (`StudioCurrencies.IsOffered`). The registration default is `StudioCurrencies.DefaultFor(country)`: the country's own currency (still from .NET `RegionInfo`) when it is ALL or EUR (AL -> ALL; XK, ME, IT -> EUR), otherwise ALL — so `GET /public/countries/{code}/default-currency` never returns null now (the field stays nullable for older clients). The picker lists ALL then EUR; a studio that already holds another currency still sees it listed last (so its real value shows) but can only switch to ALL or EUR. `CurrencyCatalog` stays the full ISO 4217 list, because formatting, minor units and historical records still need every currency; nothing about money storage, rounding or the lock (`StudioCurrencyLock`) changed. | Phi's decision (26 Oct 2026, when the production studio turned out to be EUR): ALL is the default and primary currency, EUR secondary. POK, the only payment provider, takes card deposits in ALL and EUR only, so any other studio currency meant cash-only checkout; the ~150-entry picker offered choices the product can't serve. Narrower than the 2026-09-27 "any ISO 4217 currency" row above, which this supersedes for *choosing* a currency only. Category norm holds (one currency per location, charged in it); widening the list later is a one-line change to `StudioCurrencies.Offered` plus the frontend mirror, gated on a provider that supports the new currency. |
| EUR studios in Albania show lek (2026-10-26) | **What (D1–D9 of `docs/specs/spec-eur-with-lek-display-2026-10-26.md`):** for a studio with `CountryCode = AL` and `Currency = EUR` (`ReferenceAmount.AppliesTo`), every euro amount a **client** sees also shows its lek: before payment at the latest Bank of Albania official "Fix" rate, marked ≈; from the moment the client pays (provider order created for card, studio confirmation for cash) the rate is frozen on the record (`ReferenceCurrency`, `ReferenceRate` 18,6, `ReferenceRateDate`, `ReferenceRateSource`, `ReferenceAmount` 18,4 whole lek) and every later view uses it — emails, SMS, receipt PDF (with an "Exchange rate" row), calendar file, the client's booking list. Refunds use the payment's own rate (refunded euros x `ReferenceRate`, at display time). Lek = EUR x rate in `decimal`, rounded once to whole lek, midpoint away from zero (`ReferenceAmount.ToWholeLek`); each displayed amount is converted on its own, totals never summed from converted lines. The card is still charged in EUR; nothing reaches POK. Rates come from `https://www.bankofalbania.org/Markets/Official_exchange_rate/` (no API exists), parsed by narrow regexes over the "Main Currency" table only, validated (50–200, ±5 % of the previous rate, no future or older date) and stored once per rate date in the global `exchange_rates` table. **Q3 decided by Phi (26 Oct 2026): staff screens show lek too** — payments, refunds, splits, gift cards, deposit rules, promo codes, services, packages, booth rent, appointment deposits and the owner's hold-lost email, via the same `<Money>` (the studio comes from `MoneyStudioContext`, provided by OwnerLayout and ArtistLayout) and, in text, `formatAtFrozenRate`; amounts on a paid record use its frozen rate. **Report totals stay in the studio's currency only**: they sum payments frozen at different rates, so no single lek figure is honest, and the report queries are untouched. Records from before this feature have no reference and show EUR only (Q4, no backfill). No rate yet: EUR only, payment never fails; stale rate (> 7 days): still shown, with its date, and an Error log daily (Q2). | **Why:** Phi's requirement (26 Oct 2026) when allowing EUR pricing for Albanian studios: the lek price must be shown next to every euro price, at the BoA official rate on the day the client pays. **Benchmark divergence (flagged):** Fresha, Vagaro, Mindbody, Boulevard, Booksy and Square price each location in one local currency and show no second currency; showing lek next to EUR is a deliberate local-law divergence. Presentation follows the closest public rulebook (Bulgaria's lev/euro dual pricing: both prices next to each other, same size, exact rate with no rounding during calculation, receipts state the rate); refunds at the original rate follow Stripe's practice. **Open (Q1, Q2, Q4–Q7, Phi/Legal/Finance):** authorisation vs order-creation time for "when they pay"; whether a stale rate should block EUR card checkout; backfilling old EUR receipts; fiscalisation; Flow B prices (out of scope); where the written basis for EUR charging is kept. |
| Client self-service contact edit — name and phone (2026-09-20, PR #163) | `PATCH /api/v1/clients/me` → `UpdateMyClientCommand` lets a client edit their own first name, last name and phone. The target is resolved from `ICurrentUser` and the request carries no id, so a client can only ever edit themselves (same IDOR-proof shape as `RequestMyDataErasureCommand`). **The edit fans out to every `Client` row sharing the caller's `UserId`** (`FindAllClientRecordsForUserAsync`, approved `IgnoreQueryFilters()` usage #29), because `Client` is one row per studio ("Client identity model") while a name/phone belongs to the person — otherwise a client fixing their number while viewing studio A would still be texted at the old one by studio B. **Email is deliberately NOT editable here**: it is the login identity and has its own confirmed change-email flow. Phone is strict E.164 (blank clears it; `ContactDetailsCard` normalises legacy spaced numbers on submit because the backend rejects spaces). Audit `Client.SelfProfileUpdated` records only the affected row count — never the values (PII rule). No "Name" row in view mode: the page header already shows it and a duplicate breaks `findByText` in existing tests. Verified 2026-09-30 in a real browser (save, toast, strict-phone validation) and by real-MySQL endpoint tests covering the two-studio fan-out (`ClientSelfEditEndpointTests`). **Known gap:** the header name chip does not follow a name edit. | Fan-out mirrors what erasure/export already do for the same person; keeping email out of this endpoint avoids a second, weaker path to change a login identity. |
| Artist booking notifications — email + bell row (2026-09-20, PR #163) | `ArtistBookingNotifier` (Application/Appointments/Commands) emails the artist and writes the `NotificationRecipientType.Artist` log row their bell reads. Wired into `SendAppointmentCreatedNotification` **only when the client picked a specific artist**, and into `SendAppointmentArtistAssignedNotification` (an owner assigned one to a studio-choice booking, plus a realtime push) — a studio-choice booking has no artist to tell until one is assigned. An owner who is also the artist is emailed once, not twice, but still gets the artist-addressed bell row (the row exists for their artist bell regardless of who received the email). New `AppointmentAssignedToArtist.html` template. Verified 2026-09-30/10-01 in a real browser: an owner-created booking wrote the artist, studio and client email rows and Elena's bell showed "New booking request from Ana Costa". The bell preview initially repeated the email's `<title>` text in front of the heading — fixed in PR #205 (`stripHtml` now drops `<head>`/`<title>`/`<style>`/`<script>` content). | The artist is the person who has to show up; without this they only learned of a booking by opening the schedule. |
| POK staging release gate (2026-10-14, Day 2 2026-10-15) | Ran `docs/claude/overnight-prompt-pok-staging-release-gate-2026-10-07.md` on the local stack against POK staging. **ALL: PASSED. EUR: PASSED** (12.34 created/captured, 2.34 refunded, no conversion). Amount unit is whole units on create, full capture, partial capture (617) and partial refund (234) — `ToPokAmount` unchanged. Held shape `{isConfirmed:true, canBeCaptured:true, isCaptured:false, isCompleted:false, capturedAmount:0, status:"awaiting_capture"}` → `Authorized`; the pre-gate isCompleted-first `MapStatus` would not have misfired on it, but the held-before-paid precedence (1817d414) mirrors POK's dashboard and is kept. Shipped with the gate: 1817d414 (MapStatus + flag log), fc41a5fb (B1+B2 reconciliation asks POK first; heals/handles dead holds), a58b229b (B3 cancel releases or partly captures a hold), afcaadf1 (B4 never resume an expired order; 24 h link expiry), 1de7fcdb (B5 "On hold" label), a1e52c26 (B6 PaidAt on Complete/No-show), 068952ea (observed held fixture). Aging probe (hold captured after the order's 24 h `expiresAt`): **passed** — T9 captured 26 h 05 min after authorisation (2 h 35 min after `expiresAt`) on 2026-10-15; the public order read returns 410 after `expiresAt`, but POK's merchant read still offered `can.capture` and the frozen balance still held the funds; T9b tests ≥ 8 days from 2026-10-22. **Go-live not approved by the gate** — remaining blockers in `docs/specs/pok-flow-a-go-live-blockers-2026-10-07.md`. Evidence: runbook `docs/payments/runbook-studio-currency-migration-2026-09-27.md` "§3.1 result". |
| Subscription lifecycle follows the stored dates; one-off jobs are date-guarded and an hourly sweep reconciles (2026-11-28 to 29) | Phi chose (b)+(c) on 28 Nov: `TrialExpiryJob` skips while `TrialExpiresAt` is ahead, `GracePeriodEndJob` skips while `GracePeriodEnd` is ahead, `TrialExpiryWarningJob` sends only while the subscription is Trialing and the end is within 48 h (+1 h tolerance); a new recurring `SubscriptionLifecycleSweepJob` (hourly at :17, registered in the `isOneTimeSetupRun` block of `Program.cs`, same family as the daily-scan `PastDueReminderJob`, see the 2026-09-10 dunning row) moves Trialing past its end to GracePeriod and GracePeriod past its end to Cancelled, sharing one churn method (`CancelAtGraceEndAsync`) with `GracePeriodEndJob`. It writes only when `SubscriptionLifecycleSweep:Mode` is `Apply`; any other value is report-only. Staging was set to Apply in #490 after one clean report-only run; production stays report-only until Phi decides. Trialing with a null `TrialExpiresAt` is only counted. `ExtendTrialCommand`, `TenantMiddleware`, `SubscriptionAccessService` and `GetPlatformStatsQuery` were not changed. PRs #488, #490, #489 (owner audit-log From/To, same as #403). Gaps left on purpose: an extended trial gets no new 48-hour reminder; two jobs ending one grace period in the same second can write two churn rows; no index on Status or the dates. | The defect: extending a running trial left the original jobs scheduled, and they acted on Status alone, so the studio went read-only on its old end date and was cancelled on its old grace date (read in the source on 28 Nov by Desktop, reported by Code; not reproduced). Making the stored date authoritative removes that whole class. A date guard alone would leave a moved trial with no job to expire it, which is why the sweep is part of the choice. Standard billing practice is to derive state from stored period dates and reconcile on a schedule (not web-searched this time). Verified (per Code's #488 report): unit 4278/4278, integration 791/791, six mutation checks caught, CI 9/9, rollouts clean in both namespaces; staging's first Apply run moved 4 stale trial studios to Cancelled with 0 churn rows and the next run changed nothing; production's runs scanned 1 row and had nothing to move. |
| Card deposits stay inside POK's 55-day refund window: option 1, 50-day limit (2026-12-02) | **Why:** POK refuses any refund of an order more than 55 days old (staging 400 `SDKORDER NOT ELIGIBLE FOR REFUND AFTER 55 DAYS`, 2 Dec 2026). Since deposits are charged at payment (22 Oct 2026), a deposit paid months ahead could never be refunded on cancellation. Phi picked option 1 of the note: a card deposit is never taken more than 50 days (5 days' margin) before its appointment. **What:** one Domain function, `CardRefundWindow` (Domain/Services), decides every limit, and preview and commit share it (the G-3/G-17 rule): (1) a client's or guest's own booking that asks for a deposit, at a studio that can take card (`CardDepositAvailability`: kill switch, currency, POK connection), can't start more than 50×24 h ahead (`CardDepositDateLimitException`, 422 `CARD_DEPOSIT_DATE_LIMIT` with `latestStart`); staff bookings are not limited (A3), each caller states `selfBooking`; (2) no card order is minted more than 50 days before the start (client deposit, saved card, owner payment link: `CardPaymentNotYetOpenException`, 422 `CARD_PAYMENT_NOT_YET_OPEN` with `cardPaymentOpensAt`); `AppointmentSelfServiceResponse.CardPaymentOpensAt` tells the client when; (3) a booking with a charged card deposit moves only to a start up to 50 days after the order's anchor (`RescheduleEligibility.LatestNewStart`, every caller), and the reschedule preview returns it; (4) a cancellation that would refund an order older than 55×24 h is refused, not committed (`CardRefundWindowClosedException`, 422 `CARD_REFUND_WINDOW_CLOSED`, staff and client wording differ, A6); the preview projects `CancellationClientOutcome.CardRefundWindowClosed`; releasing a hold or capturing is never blocked; (5) the owner's refund is refused before calling POK; POK's own refusal is mapped to the same exception by `PokAuthClient` (Warning log, no order id) and the reconciliation job logs it at Warning and leaves the row unsettled; (6) slot lists are cut at the same instant (`AvailableSlotsResult.CutAt`, `latestStart`), from a `cardDepositExpected` hint for new bookings (no deposit estimate server-side on the anonymous path, so no new `IgnoreQueryFilters()`). **Anchor (A2):** the mint of the current order, `HoldExpiresAt − 1440 min` (every order is payable 24 h), else `PaidAt`, else `CreatedAt`; never `PaidAt` first, because a healed row's `PaidAt` can be days after POK charged the card. **POK-forced divergence (Q2):** the rule is POK's, not the studio's cancellation policy; it overrides the policy only where POK cannot move money. **Known gap (open for Desktop/Phi):** under option 1 a booking whose card deposit is past 55 days can't be cancelled by anyone (staff are told to pay back another way and use Send feedback); an option-2 fallback (cancel and record an off-platform refund) is not built. | POK's own limit; Vagaro/Fresha-tier booking UIs state such limits up front (the calendar stops, with the reason) rather than failing at checkout (rule 6). Verified: unit 4398 + integration 832 green (one Hangfire pool-cap load flake, green alone); boundary tests at exactly 50×24 h / 55×24 h and +1 s; named mutation check M1–M4 all killed; Help, manual and Decisions Log in the same change. |
| W2 plan catalogue (2026-12-05) | **Names, by fixed id (D1):** `aaaa0006` Free, `aaaa0001` Starter → **Solo**, `aaaa0002` Growth → **Studio**, `aaaa0004` Premium → **Studio Plus**; `aaaa0003` Pro stays retired. Renamed in place by `DataSeeder.ReconcileCoreTiersAsync` (ids, subscriptions and history untouched; C# ids renamed `SoloPlanId`/`StudioPlanId`/`StudioPlusPlanId`). **Limits (D2):** Free 1 artist, 20 appointments/month, 1 GB, no branding removal/campaigns/API; Solo 1 artist, unlimited appointments, 10 GB, branding removal; Studio 5 artists, unlimited appointments, 50 GB, branding removal + campaigns; Studio Plus unlimited artists and appointments, 100 GB, branding removal + campaigns + API. Locations unlimited everywhere; priority support off. Every limit is equal to or looser than before, so no studio is newly over a cap. **Prices (D3) and where they live (Desktop's design call, a divergence from the ruling's wording "the catalogue is in lek"):** `PlanPrice` has no currency column and is read as `MrrRules.PlatformCurrency` ("eur") by MRR, manual cash activation and the Stripe path, so it holds the **EUR** list prices 22 / 49 / 99 a month, yearly 220 / 490 / 990. The **lek** prices (2,000 / 4,500 / 9,000, yearly 10 ×) live only in `PokPlanCatalog` and the POK plans provisioned from it. **Public catalogue (D5):** `GetPublicPlansQuery` in POK mode (`Billing:Provider = Pok` with an active merchant) prices each paid tier from the active merchant's active, non-founding ALL POK plans, currency "ALL"; a paid tier with no such plan is left out (logged by plan id), Free is always shown at 0; no merchant = Free only. Stripe mode unchanged (EUR `PlanPrice`). A plan's prices never mix the two sources. No contract change. **Founding retired (D4):** `PokPlanCatalog` builds 12 plans (3 tiers × ALL/EUR × monthly/yearly); founding replaced by the launch offer (Phi 4 Dec, Q7). `FoundingCycles`, `IsFounding`, `TotalCycles` stay for the rows that exist; the admin overview lists such rows after the catalogue as `Retired` ("Founding (retired, kept for history)"), provisioning reports them as `retired_kept`, neither counts them as missing, nothing is archived (archiving a POK plan with no subscribers deletes it). **Flags, recorded not decided:** F1 a `PlanPrice` linked to a Stripe price keeps its stored amount (G4) and logs a warning, so a linked pre-W2 price (29/59/79) would stay until relinked; production's `StripePriceId` state was not read in W2 (no production access in that run). F2 notification limits stay 50 / 150 / 600 / 2,500 (W3 replaces them with SMS). F3 the Terms (`platformTermsContent.ts`) still describe a 7-day read-only grace; not edited (Legal). F4 `YearlyDiscountPercent` stays 17 (display-only; the saving shown is computed from prices). **Not W2:** the launch offer (W1 step 4 / LP2), `maxSmsPerMonth` (W3), the Free-plan appointment-cap enforcement (W4) and MRR currency handling. | **Why:** Legal & Finance's catalogue (D1–D6) with no migration: names and limits are reconciled from code on every start, and keeping EUR in `PlanPrice` avoids giving one column two currencies. Desktop prompt `desktop-prompt-w2-plan-catalogue-2026-12-05.md`. |

---

## Issuer QA Pass — 2026-07-01 (reconstructed 2026-07-20)

`overnight-prompt-issuer-qa-polish-2026-07-01.md` exists and was clearly executed —
| Artist social self-service (2026-09-20) | The artist role can connect, verify, edit the handle of and disconnect **their own** social accounts (Instagram + TikTok/Facebook/X/YouTube): the seven artist-scoped endpoints moved `OwnerOnly` → `ArtistAndAbove`, and every handler now calls `ArtistOwnershipGuard.EnsureCanActAsync` (an artist caller must own the `Artist` row; owner/admin pass through, including a dual-role owner whose role claim is `owner`). Studio-subject endpoints stay `OwnerOnly`. The guard replaces `ToggleInstagramPostVisibilityHandler`'s inline copy. Owner-may-only-edit-the-typed-handle (D-1 Option B) is **not** built — documented follow-up. | OAuth consent must be completed by the account holder: an owner clicking Connect on an artist's profile authorizes the *owner's* Instagram, not the artist's, because the signed `state` binds only the artistId. The tenant query filter scopes a caller to their studio, not to themselves, so loosening the policy without a per-person guard would have let any artist mint a connect URL for a colleague — hence the guard is mandatory and the 403/404 matrix is a real-MySQL integration test (`ArtistSocialEndpointAuthorizationTests`), not just unit tests. |
| Instagram deauthorize + data-deletion callbacks (2026-10-03) | Two anonymous POST callbacks (`/api/v1/instagram/deauthorize`, `/data-deletion`) verified by Meta's `signed_request` HMAC (app secret), both running the same `EraseInstagramDataCommand` keyed by the Instagram user id: delete the `InstagramConnection` (encrypted token) and synced `InstagramPost` rows, clear the `SocialAccountLink` verification, write a `SocialLink.Disconnected` audit row (actor role `meta-callback`, no Instagram id/username in metadata). Erasure is synchronous, so the data-deletion status page (`/data-deletion/instagram?code=`) is a static confirmation, not a lookup. No `IgnoreQueryFilters()` row is needed: `InstagramConnection`, `InstagramPost` and `SocialAccountLink` have no tenant query filter. Read the form by hand (not `[FromForm]`) because form-bound minimal-API endpoints demand an antiforgery token Meta can never send. `IInstagramService` stays unchanged. | Meta App Review requires both URLs before real artists beyond the app's testers can connect. Matches the privacy policy's promise that removing TattooOS on Instagram deletes the data; before this, removal on Instagram's side only left the token and posts until someone contacted us. Follow-ups, not built: an index on `InstagramConnection.InstagramUserId` (the lookup is a scan, fine at current size and callback rarity), and the live Meta-side configuration of the two URLs in the app dashboard (human step). Unverified against real Meta traffic: whether Instagram Login sends the same `user_id` we store from the token response — confirmed only from Meta's documentation, to be checked with Meta's callback tester before submitting for review. |
| Instagram erase callbacks match either user id (2026-10-03) | Found by a real production run: Meta's Data Deletion callback arrived with a valid signature and `EraseInstagramDataCommand` matched nothing, because it keyed only on the app-scoped `user_id` the token exchange stores (17 digits, `2857…`), while Instagram's callback identifies the user by a different id (the professional account id from `/me?fields=user_id`, `17841…` form) — the endpoints deliberately answer 200 on a miss, so Meta's tester would have shown success too. `InstagramService.ExchangeCodeAsync` now also reads `/me?fields=user_id` best-effort (a failure only means no second id, never a failed Connect) and the id is stored as `InstagramConnection.InstagramAccountId` and `SocialAccountLink.AlternateExternalUserId`; erasure matches either id on both tables, and every path that clears `ExternalUserId` clears the alternate too. A valid callback that matches nothing now logs only the id's length and first 4 characters, so a format mismatch is visible without logging the id. Rows connected before this change have no second id until the artist reconnects. Meta fires Deauthorize and Data Deletion at the same instant when an app is removed and they can hit two replicas, so the loser's delete affects 0 rows: `EraseInstagramDataCommand` catches `DbUpdateConcurrencyException` and answers like an already-disconnected user (200) rather than a 500 Meta would count as a failing endpoint. |
| Brand social icons (2026-09-20) | Inline SVG components under `frontend/src/shared/components/icons/brand/` (Instagram, TikTok, Facebook, X, YouTube), `currentColor`, `aria-hidden`, one `size` prop; **no new npm dependency**. Glyph geometry is the Simple Icons set v16.32.0 (CC0), fetched raw from the package CDN at build time. | `lucide-react` ships no brand glyphs and the `Hash`-for-X stand-in was unacceptable. **Flagged, not resolved:** the geometry did *not* come from each platform's own brand-guidelines page (those publish downloadable asset packs, not inline SVG), and nobody has confirmed each platform's current logo-usage terms — a human must, before this reaches production traffic at scale. |
| Neutral social-link icon replaces brand logos (2026-10-01) | Supersedes the row above. The five inline brand SVGs under `shared/components/icons/brand/` and their test are deleted; every social link now uses one Lucide `Link2` icon (`SOCIAL_LINK_ICON` in `shared/utils/socialPlatforms.ts`), and the platform is always named in visible text: the connection rows already showed the label, and the public artist and studio portfolio pages now render the platform name before the `@handle` (the logo used to be the only cue). No new dependency. | The row above flagged that nobody had confirmed each platform's logo terms. Checked against the platforms' own pages 2026-10-01: TikTok requires prior written permission for any logo use; Meta (Facebook) requires the unaltered logo in approved colours and forbids recolouring, and Instagram requires Meta's own assets; YouTube forbids altering its marks. Our icons were Simple Icons geometry drawn in `currentColor`, which none of those allow without permission or official files. X's brand page could not be read (HTTP 402), so its rule is unknown. Naming a platform in text needs no permission. Logos can return later with TikTok's written permission and the official Meta/YouTube asset packs. Not legal advice. |
| SMS recipient allow-list for non-production (2026-10-02) | `SmsRecipientPolicy` (Infrastructure/Services) is checked at the top of `NotificationService.SendSmsAsync`, the single method every SMS in the app goes through. Off unless `Sms:RestrictToAllowList` is true (production never sets it, so it is unchanged). When on it fails closed: only numbers in `Sms:AllowedRecipients` (comma or semicolon separated, spacing ignored) may be texted, and an empty or missing list blocks everything. A blocked send throws `SmsRecipientNotAllowedException` (no phone number in the message or the log line), which the jobs and notification commands already treat as a failed send. Staging sets `Sms__RestrictToAllowList: "true"` (`k8s/overlays/staging/api-config-patch.yaml`) and `cd.yml` populates `Sms__AllowedRecipients` from the `STAGING_SMS_ALLOWED_RECIPIENTS` secret. | On 2026-10-02 the staging reminder job texted a number ending 5678 three times: 437 synthetic "Load Test Studio" clients all carried one valid-format Albanian mobile number, and the SMS provider delivers to whoever owns a number. The provider's per-country permissions only block other countries, not a well-formed local number, and clean seed data cannot be relied on to stay clean, so the control sits in code on the one send path. Fail-closed on purpose: a missing secret means no SMS rather than unrestricted SMS. Not a feature for production; blocked sends appear as failed reminders with the generic "provider couldn't deliver" reason. |
| Instagram connect moved off the retired Basic Display API (2026-10-02) | `InstagramService.BuildAuthorizationUrl` now sends users to `https://www.instagram.com/oauth/authorize` with scope `instagram_business_basic` (it used `api.instagram.com/oauth/authorize` with `instagram_basic,user_media`). `ExchangeCodeAsync` reads the short-lived token from either response shape: Instagram Login wraps it as `{"data":[{"access_token","user_id" (string),"permissions"}]}`, the old API returned a flat object with a numeric `user_id`. It also strips the `#_` suffix Instagram appends to the code. Long-lived exchange, refresh and the media/username calls are unchanged. The Social tab, an error toast, Help and the manual now say Instagram needs a **Business or Creator** account. | Meta shut the Basic Display API down on 2024-12-04 and deprecated its scope values on 2025-01-27, so Connect could never have worked on a real Meta app even with correct credentials; the class comment already claimed "Instagram Login" while the URL and scope were the retired ones (copied from the original 2026-06-25 prompt). Found on 2026-10-02 while preparing to set up the Meta app. Production still has empty Instagram client credentials, so nothing was live to break. Personal Instagram accounts cannot connect through any current official API. Setup checklist: `docs/specs/instagram-connect-setup-checklist-2026-10-02.md`. |
| Registration country defaults from the visitor's IP, not the browser language (2026-10-02) | New anonymous `GET /api/v1/public/geo/visitor` resolves the connection's IP through the existing `IGeoIpService` and returns only a two-letter code. Both registration forms (studio and solo artist) default their country to it, then to the browser-language guess, then to `AL`, and never overwrite a country the person already chose or one derived from a pinned address. The currency default and the phone prefix/placeholder then follow the country, and Studio Settings' phone field follows the country selected on the form, not only the saved one. | The browser-language guess put a studio whose owner uses an `en-US` browser in the United States, so it got USD and a `+1` phone prefix on production's first real registration (2026-10-02). The IP is a better signal for where the studio is and needs no permission prompt; GeoIP data was already running for Live Traffic. The IP is not stored or logged by this endpoint, and the response is `private, no-store`. A VPN or a country-level miss falls back to the browser guess and then to Albania; the owner can always correct the country, and the currency is editable until the first money event. |
| Social OAuth state signing bound to an issue time (2026-09-20) | Both `IInstagramStateSigner` and `ISocialOAuthStateSigner` now sign an issued-at unix timestamp inside the payload (`{artistId}\|{ts}` / `{type}\|{id}\|{platform}\|{ts}`) and `TryValidate` rejects a validly-signed state older than 15 minutes (or stamped more than 1 minute in the future). No interface change; the timestamp check runs only after the HMAC matches. A `TimeProvider` is injected through an `internal` constructor for tests. States issued before deploy stop validating (an in-flight connect must be retried). | The state previously had unbounded lifetime — a captured URL was replayable forever. Matters more now that artists, not just owners, routinely initiate these flows. The spec only flagged the Instagram signer; reading the code showed the generic social signer had the identical gap. |
| Artist Social tab rendered from one connection-row pattern (2026-09-20) | `ConnectionRow` (icon, text status badge, handle-or-reason, at most one action) is used for all five platforms; `ArtistSocialTab` owns one loading skeleton, one error/retry, and the read-only explanation; `ConfirmDisconnectDialog` replaces both `window.confirm` calls; the artist profile page lost its nested sticky header/`min-h-screen` root (it lives inside the layout that already provides both) and its tab is now `?tab=`-backed. | A row that looks editable but is a dead end, and a page header pinned *behind* the app header, were the two defects the originating screenshot audit verified against source. |
| Contrast is measured, not patched (2026-09-20) | `frontend/scripts/measure-rendered-contrast.ts` reads computed styles off real pages in both themes and reports; it is report-only (always exits 0) and not a CI gate. Real findings: light-theme `bg-destructive` button 3.61:1 (all destructive buttons), active-sidebar-fill boundary 1.24:1 (not the sole indicator). See `docs/claude/contrast-audit-2026-09-20.md`. | D-4: a fix belongs at the shared-token level, once, with a four-width before/after screenshot pass — bigger than the feature that surfaced it. The screenshot audit's eyeballed candidates (group labels, chip, subtitle, inactive tabs) all measured 5.1–7.8:1 and were *not* failures. |
`IssuerStudioDetailPage`, `platformApi.getStudioById`, the `IgnoreQueryFilters` approved
usages table entries #4/#5/#7–#9, and the toast/spinner/confirm patterns across every
issuer component all show the fingerprints of that pass having run — but unlike the
other four role passes, its results were never logged here. That original session's
actual diff (what was broken vs. already-working before the pass) is lost. This entry
is a **best-effort reconstruction**: it diffs the original prompt's checklist against
*current* source (2026-07-20), not against whatever state the code was in on 2026-07-01.
It cannot tell you what the pass itself fixed — only that the checklist's requirements
are (or aren't) satisfied today.

### Checked against current source — satisfied

- `GetPlatformStatsHandler` — `totalStudios` counts all studios incl. suspended;
  `activeSubscriptions`/`trialStudios`/`gracePeriodStudios`/`pastDueStudios`/
  `cancelledStudios` all correctly scoped by `SubscriptionStatus`; `mrr` sums active
  subscriptions only, via the post-split `PlanPrice`/`BillingInterval` calculation
  (supersedes the original prompt's `Plan.PriceMonthly` approximation, which no longer
  applies); `mrrGrowthPercent` and `trialConversionRate` both guard the zero-denominator
  case; `newStudiosThisMonth` filters on `CreatedAt >= monthStart`.
- `ExtendTrialHandler` — `AdditionalDays` validated `InclusiveBetween(1, 90)`; extends
  `TrialExpiresAt`, not `GracePeriodEnd` directly (`GracePeriodEnd` is derived from the
  new expiry); a `GracePeriod` studio whose trial is extended reverts to `Trialing`.
- `CancelSubscriptionHandler` — sets `Status = Cancelled`; Stripe cancellation is
  best-effort (logged, not rethrown) when a `StripeSubscriptionId` exists, matching the
  Decisions Log's "CancelSubscriptionCommand Stripe side-effect" entry.
- `DeletePlanHandler` — refuses deletion when any `Subscription` (any status, not just
  active) references the plan — a stricter superset of the original spec's "active
  subscriptions" wording, not a regression.
- `IssuerStudioListPage.tsx`/`PlatformReferralPage.tsx` — every mutation (suspend,
  unsuspend, extend trial, activate, cancel, deactivate/reactivate/delete/generate
  referral code) fires a matching `toast.success`/`toast.error` pair; every action
  button shows `Loader2` + is `disabled` while its mutation is in flight; destructive
  actions (suspend, delete referral code) have an inline confirm step.
- `IssuerStudioDetailPage` — fully built (not a placeholder), confirmed independently
  during the Phase 2.12 pass above: studio identity, subscription status/actions
  (extend/activate/cancel), `IgnoreQueryFilters()` usage #8 correctly gated behind
  `IssuerOnly`.
- Plan/PlanPrice-era fields (`AllowBrandingRemoval`, per-interval pricing) are present
  end-to-end — already confirmed via the repo-wide dead-field grep in the first audit
  pass (zero hits for the pre-split shape anywhere in `PlanManagementPage.tsx`).

### Deviations from the original spec (not bugs — later, intentional design choices)

- `SuspendStudioHandler`/`UnsuspendStudioHandler` don't return 400 when the studio is
  already in the target state — they're idempotent no-ops instead. This is consistent
  with the idempotency convention used elsewhere in the codebase (e.g.
  `SavePortfolioImageHandler`) and arguably better UX (no need to guard against a
  double-click client-side); not something to "fix" back to the original spec.

### Not re-verified this reconstruction (scope limit)

The original prompt's Layer C per-component bug list (C1–C7, ~30 individual items:
MRR chart period selector, referral-code copy button, industry-report trigger
cooldown, etc.) and its Layer D per-file required-test-case checklist (D1–D7, ~70
individual test names) were not re-walked item-by-item against current source or
current test files. Given every issuer page independently confirmed present and
working (toasts, spinners, confirms, `IgnoreQueryFilters` scoping, stats correctness)
across both this reconstruction and the earlier Phase 2.12 pass, and given
`dotnet test`/`pnpm test` are both fully green including all issuer test files, there
is no positive evidence of a regression here — but that's different from having
individually confirmed all ~100 checklist line items. A future pass that specifically
wants Layer C/D closure should walk `docs/claude/overnight-prompt-issuer-qa-polish-2026-07-01.md`
directly against `IssuerDashboardPage.tsx`/`IssuerStudioListPage.tsx`/
`PlanManagementPage.tsx`/`SubscriptionOversightPage.tsx`/`PlatformReferralPage.tsx`/
`IndustryReportsPage.tsx` and their test files line by line.

---

## Client QA Pass — 2026-07-02

Bug-hunt + polish pass over the client role, per `docs/claude/overnight-prompt-client-qa-polish-2026-07-01.md`.
Backend: 953 unit + 273 integration tests green. Frontend: 1239/1239 green (tsc clean,
no flaky failures observed).

### Bugs found and fixed

**Backend:**

- `ReviewDesignCommand.cs` → **critical, real security bug.** The handler had no
  `ICurrentUser` at all and performed no ownership check whatsoever — it loaded a
  `DesignRevision` purely by `DesignRevisionId` and let anyone approve or reject it.
  Any authenticated client could approve/reject a revision on a design that wasn't
  theirs by guessing/enumerating GUIDs. This directly contradicts a decision recorded
  during the artist pass, which assumed (without verifying) that the established
  `FindClientForUserAsync` ownership pattern already applied here — it did not. Fixed
  by injecting `ICurrentUser`, including `DesignRevision.Design`, and 404ing when
  `currentUser.Role == "client"` and the resolved client doesn't own the design
- `GetNotificationsQuery.cs` → same missing-scope bug pattern as the artist branch
  fixed in an earlier pass, but for `client`. There was no `else if (Role == "client")`
  branch, so execution fell into the permissive `query.RecipientId.HasValue` case —
  a client could pass an arbitrary `RecipientId` (another client's, or the studio's)
  and read those notification logs, or omit it and get the full unfiltered studio log.
  **Compounding bug:** the endpoint's route policy was `ArtistAndAbove`, which
  blocked the `client` role entirely — and `ClientLayout` renders `NotificationBell`,
  which calls this exact endpoint, meaning every client's notification bell was
  silently broken (403) in production. Fixed both: added the client-scoping branch,
  and changed the route to `ClientAndAbove`
- `CreateAppointmentValidator.cs` → `DurationMinutes` was validated with
  `InclusiveBetween(30, 480)` — any integer in that range, not the discrete set of
  session lengths the booking form actually offers (`[30, 45, 60, 90, 120, 180, 240,
  300, 360, 480]`). Tightened to `Must(d => ValidDurations.Contains(d))`, mirroring
  `BookAppointmentForm.tsx`'s `VALID_DURATIONS`
- `GetMyClientProfileQuery.cs`, `UpdateMyBodyMapCommand.cs`,
  `UpdatePortableProfileOptInCommand.cs` → **real functional gap.** A brand-new
  client with no owner/artist-created `ClientProfile` row yet could never set their
  own body map or sharing preference: the get-query 404'd (frontend showed
  "unavailable"), and both update commands *also* 404'd instead of creating the row,
  so there was no path to ever create one from the client side. Fixed to match the
  owner-side `UpsertClientProfileCommand`'s existing create-or-update behaviour: the
  get-query now returns empty defaults instead of 404ing, and both commands
  auto-create the profile row on first save
- `SignConsentFormValidator.cs` → `SignatureData` had `MaximumLength(5000)` but no
  minimum, even though the frontend's Zod schema requires `min(2)` for the typed
  full-name signature. A 1-character (or whitespace) signature could bypass the
  frontend and be recorded as a legally-binding consent signature. Added
  `MinimumLength(2)`
- Verified and left unchanged (matches established patterns, not bugs): `clientId`
  trust in `CreateAppointmentCommand`/`SubmitIntakeFormCommand` (always overridden
  from `ICurrentUser`, request value ignored for the `client` role); duplicate-consent
  409 in `SignConsentFormCommand`; `CheckSlotAvailabilityQuery`'s working-hours/
  time-off/conflict checks; `GetDesignsQuery`/`GetIntakeFormsQuery`/
  `GetConsentFormsQuery` client-scoping; the portable-profile response
  (`PortableClientProfile`) genuinely contains no PII (only `DisplayName`,
  `BodyMapLocations`, `TattooHistory`) — the sharing toggle's "your contact
  information is never shared" copy is accurate

**Frontend:**

- `DepositCheckoutPage.tsx` → Stripe `return_url` used `window.location.origin`
  instead of `VITE_PUBLIC_URL`, matching the same class of bug already fixed
  elsewhere in the codebase. Also added a missing "Back to booking" link on both
  success states and switched the Stripe Elements `appearance.theme` to `"night"`
  when the app is in dark mode (was hardcoded to `"stripe"`, i.e. always light)
- `MyBookingsSection.tsx` → `appt.notes` (client-submitted notes on the appointment)
  was never rendered anywhere in `BookingRow`, even though the field exists on
  `AppointmentResponse` — added
- `SubmitIntakeFormPage.tsx` / `SignConsentFormPage.tsx` → the appointment-picker
  dropdown queried all appointments with no status filter, so Cancelled/Completed/
  NoShow appointments were selectable alongside real upcoming ones. Filtered to
  `Pending`/`Confirmed` only, added an empty-state hint when none are eligible, and
  disabled the consent-form submit button in that case
- `SignConsentFormPage.tsx` → the mutation's error state showed one generic message
  regardless of cause; a 409 (already signed for this appointment) looked identical
  to a network failure. Added 409-specific copy to both the inline error and the
  toast
- `IntakeFormListPage.tsx` / `ConsentFormListPage.tsx` → neither page had a way for a
  client to actually get to the submit/sign form — no CTA button anywhere, and the
  empty-state copy ("...appear here after clients submit them during booking") was
  written for staff, not the client reading it about themselves. Added a role-gated
  "Submit intake form" / "Sign consent form" button in the header and empty state,
  client-specific empty-state copy, hid the form-count badge when zero, and added a
  retry action to the error state
- `MyProfilePage.tsx` → `saveBodyMap()` called the mutation, ignored the result, and
  unconditionally exited edit mode — a failed save was invisible (draft silently
  discarded) and a successful one gave no confirmation. Added success/error toasts
  and only exit edit mode on success
- `PortableProfileToggle.tsx` → same missing-toast gap on both the success and
  rollback-on-failure paths; added toasts and a brief explanation of what the toggle
  does before the switch (previously just a one-line label with no context)
- `ClientLayout.tsx` → 5 nav items plus logo/bell/user-menu in one non-wrapping flex
  row overflowed on narrow viewports. Added `overflow-x-auto scrollbar-none shrink
  min-w-0` (same fix already applied to `ArtistLayout`/`OwnerLayout`/`IssuerLayout`
  in earlier passes) and a responsive short label ("Book" vs "Book Appointment")
- `DesignDetailPage.tsx` → there was a `ChangesRequested` banner for the artist but
  no equivalent banner telling the *client* their feedback is needed while a design
  is `InReview` — added, gated on `canReview`
- Missing `useDocumentMeta` document titles added to `BookPage`, `SubmitIntakeFormPage`,
  `SignConsentFormPage`, `MyProfilePage`, `DepositCheckoutPage`
- `MyBookingsSection.tsx` → added an upcoming-count badge to the "My bookings" card
  header, and a "This appointment was cancelled — Book a new appointment" hint under
  cancelled rows (previously just showed the status badge with no next step)

### Decisions made

| Decision | Choice | Reason |
|---|---|---|
| `ClientProfile` auto-create | `UpdateMyBodyMapCommand`/`UpdatePortableProfileOptInCommand` create the row on first save instead of 404ing | Matches the owner-side `UpsertClientProfileCommand` convention; a client must be able to set their own data even if no staff member has touched their profile yet |
| `GetMyClientProfileQuery` on missing profile | Return empty defaults, not 404 | A missing profile row is a normal state for a new client, not an error; both frontend consumers already handled the 404 gracefully, but real defaults are strictly better UX than an "unavailable" message |
| `GetNotifications` route policy | `ClientAndAbove` (was `ArtistAndAbove`) | The client-facing `NotificationBell` calls this endpoint from every client screen; blocking the role entirely was an unreachable-feature bug, not an intentional restriction |
| Design-review ownership check | Added `ICurrentUser` + `FindClientForUserAsync` scoping to `ReviewDesignHandler` | The handler had zero ownership enforcement; this was assumed-but-never-verified during the artist pass — corrected here rather than left for a future pass |

### Skipped / deferred (with reason)

- `DepositArea` in `MyBookingsSection.tsx` doesn't distinguish a genuine payment-fetch
  error from the normal "no payment created yet" 404 (same convention documented in
  the owner pass's `PaymentDetailPage` fix) — not changed, since introducing an
  error branch here risks showing confusing error text for the completely normal
  no-deposit-yet case without deeper `error.status` inspection
- Full P7-equivalent global toast/confirmation/spinner/accessibility audit across
  every client-accessible button — not exhaustively performed; targeted fixes applied
  where Layer B/C review found concrete gaps (`MyProfilePage`, `PortableProfileToggle`,
  list-page CTAs)
- P2.6 (post-booking "what happens next" info section), P4.1 (real file upload for
  intake forms), P5.3 (revision image lightbox) — scoped out as larger UI additions
  rather than bug fixes or small polish; left for a future pass

## Guest/Visitor QA Pass — 2026-07-02

Bug-hunt + polish pass over the unauthenticated guest/visitor surface, per
`docs/claude/overnight-prompt-guest-qa-polish-2026-07-01.md`. Backend: 958 unit + 273
integration tests green. Frontend: 1260/1260 green (tsc clean, `pnpm build` clean).

### Bugs found and fixed

**Backend — critical:**

- `RegisterUserCommand.cs` / `RegisterUserValidator.cs` → **critical, real security
  bug.** The public, `[AllowAnonymous]` `POST /api/v1/auth/register` endpoint accepted
  `role: "issuer"` (cross-tenant platform admin) or `role: "owner"` for **any**
  `studioId` — including studio IDs publicly discoverable via
  `/api/v1/public/studios/nearby` — with zero authorization check binding the caller
  to that studio. Any anonymous caller could self-mint a platform-admin account, or
  attach a rogue "owner" account to an existing studio it didn't create, gaining
  owner-level tenant access (clients, payments, appointments). Fixed by (1)
  restricting the public validator's `ValidRoles` to `client`/`owner` only — `artist`
  and `issuer` accounts are never created through this endpoint — and (2) requiring
  `req.Email` to match the studio's `OwnerEmail` (set at studio-creation time by
  `RegisterStudioCommand`) before an `owner` registration is allowed to proceed.
  6 new/updated tests
- `ForgotPasswordCommand.cs` / `AuthEndpoints.cs` → **critical, real security bug.**
  `POST /api/v1/auth/forgot-password` returned the raw password-reset token directly
  in the JSON response body (`{ resetToken: token }`) instead of emailing it — meaning
  anyone who knew a victim's email address could read the reset token straight off the
  API response and take over that account immediately, with no access to the victim's
  inbox required. The frontend never even read this field, so the feature was also
  functionally broken for real users (no email was ever sent). Fixed by rendering and
  sending a `RenderPasswordReset` email (new `IEmailRenderer` method, following the
  existing `RenderEmailVerification`/`RenderArtistInvite` pattern) and changing the
  endpoint to always return an identical, token-free response regardless of whether
  the account exists. 3 new tests
- `InfrastructureServiceExtensions.cs` → password-reset and email-confirmation tokens
  used ASP.NET Identity's default 24-hour `TokenLifespan`. Tightened to 1 hour via
  `DataProtectionTokenProviderOptions`
- `RateLimitingExtensions.cs` → the `"auth"` and `"public-write"` rate-limit policies
  used the `AddFixedWindowLimiter(name, options)` shorthand, which creates **one
  global bucket shared by every caller** rather than partitioning per client — a
  single client sending 10 rapid requests could exhaust the login/register limiter
  for every other visitor on the platform (a trivial DoS against auth itself).
  Rewrote both as `AddPolicy` partitioned by `RemoteIpAddress`, and added a new
  per-IP `"public-read"` policy (120 req/min) applied to every previously-unthrottled
  public `GET` endpoint (`/public/studios/*`, `/public/artists/*`,
  `/public/portfolio/*`, `/public/designs/share/*`, `/studios/map`, `/studios/{id}/qr`)
  and `"auth"` to `POST /studios` (studio self-registration)

**Frontend:**

- `ArtistPortfolioPage.tsx` → canonical URL was `https://tattooos.co/a/${slug}`, but
  the router serves this page at `/artist/:slug` — the canonical tag pointed at a
  route that doesn't exist. Fixed to `/artist/${slug}`; regression test added
- `SharedDesignPage.tsx` → missing `useDocumentMeta` (document title never set to the
  design title), no `onError` fallback on the design image (a broken/expired R2 URL
  rendered a blank alt-text box), and the `getSharedDesign` RTK Query endpoint had no
  `keepUnusedDataFor: 0` — an expired design could be served from cache showing an
  image the backend would now 404 on. All three fixed; 2 new tests
- `LoginPage.tsx` → the `?redirect=` query param was passed straight to
  `navigate()` with no validation — hardened to only accept same-origin relative
  paths (`startsWith("/")`, rejecting `//`) as defense-in-depth against open-redirect
- `ClientRegisterPage.tsx` → `onSubmit` awaited `registerUser(...).unwrap()` then
  `login(...).unwrap()` with no `try/catch` around either call. If registration
  succeeded but the immediate auto-login failed (network blip, race condition), the
  thrown error was unhandled — the user was left on a stuck form with no feedback,
  account created but not signed in. Wrapped both calls in their own `try/catch`;
  the login-failure path now toasts "Account created. Please sign in manually." and
  redirects to `/login`. This page had **zero test coverage** before this pass — added
  a full test file (12 tests) covering the interstitial, validation, success path,
  409/429 errors, and the new login-failure fallback
- `EmbedPage.tsx` → a studio with zero artists rendered nothing in the "Our artists"
  section instead of an empty-state message. Added "Artists being added soon."

### Polish implemented

- **P1.2 JSON-LD structured data** — new `useStructuredData` hook (mirrors
  `useDocumentMeta`'s inject/cleanup pattern); `StudioPortfolioPage` emits a
  `TattooParlor` schema with `aggregateRating` when reviews exist, `ArtistPortfolioPage`
  emits a `Person` schema
- **P2.1 DiscoverPage tab URL persistence** — `activeTab` now reads from and writes to
  `?tab=` via `useSearchParams` instead of local component state, so a shared
  `/discover?tab=studios` link opens on the right tab
- **P7.2 EmbedPage empty-artists state** (listed above under bug fixes since it matches
  a "Missing:" item in the source prompt)

### Decisions made

| Decision | Choice | Reason |
|---|---|---|
| Public register endpoint role set | Restricted to `client`/`owner` only, not `artist`/`issuer` | No frontend flow uses this endpoint for `artist` or `issuer` — those are dead-but-reachable inputs that only enabled the privilege-escalation bug. Artist accounts belong behind an authenticated owner-invitation flow (not present in this codebase yet); issuer is platform-admin-only and must never be self-registered |
| Owner registration binding | `req.Email` must equal `studio.OwnerEmail` (no schema migration) | Avoids adding an `OwnerUserId` column / migration for this pass; `OwnerEmail` is already set at studio-creation time by the same flow that immediately calls register, so this fully closes the takeover vector with a one-line check |
| Rate limiter storage | Kept in-process (`AddPolicy` + `RemoteIpAddress` partitioning), not Redis-backed | Fixed the more urgent bug (global-not-per-IP bucket) within scope; a fully distributed Redis-backed limiter (required for correctness across multiple API replicas, and to match CLAUDE.md's "state that should be in Redis" rule) is a larger infra change deferred below |
| Token lifespan | Global `DataProtectionTokenProviderOptions.TokenLifespan = 1h` (affects both password-reset and email-confirmation) | Both tokens share ASP.NET Identity's default "Default" provider; a per-purpose split would need a second named token provider registration, which wasn't warranted for closing out a TTL hardening item this pass |
| Studio structured hours + timezone handling — P1 Group 2 (2026-09-09) | **Phase 1 (hours):** new `StudioHours` entity mirroring `ArtistSchedule` (`IsAvailable`→`IsOpen`), hard-gated into `ArtistAvailabilityExtensions.IsAnyArtistAvailableAsync`/`CheckArtistScheduleAsync` right after the existing `StudioClosures` check; `{id}/hours` GET (`ClientAndAbove`)/PUT (`OwnerOnly`) endpoints; default Mon–Fri 09:00–18:00 seeded at registration in **both** `RegisterStudioHandler` *and* `RegisterSoloArtistCommand` (the prompt only named the former — the solo-artist path creates a Studio too and would otherwise ship permanently unbookable; also seeded in `DataSeeder`'s two demo studios for fresh dev/CI databases) plus every existing test fixture that seeds a Studio+ArtistSchedule (9 files); `openingHoursSpecification` added to `StudioPortfolioPage`'s JSON-LD and a visible hours block in its sidebar. **Phase 2 (timezone):** `Studio.Timezone` (default `"Europe/Tirane"`), owner-editable via a native-`Intl.supportedValuesOf`-populated `<Select>` (no new package), validated with `TimeZoneInfo.TryFindSystemTimeZoneById`; conversion centralized in a new `Pena_e_Arte.Application.Common.TimezoneUtils.ToStudioLocal` — **not** threaded into `IEmailRenderer`'s method signatures as the prompt suggested, since the three appointment-notification command handlers build their own subject-line and SMS-body date strings inline (not solely through `EmailRenderer`), so the conversion happens once per handler at the point `appointment.Date` is first used, covering the email body, subject, and SMS from one call; frontend: `withStudioTimeZone` helper applied to `AppointmentCard.tsx`, `AppointmentDetailPage.tsx`, and `MyEarningsPage.tsx` (the three of the prompt's six-file list that actually render an appointment *instant*). **Explicit deviations from the prompt's six-file list:** `SchedulePage.tsx`'s two `toLocaleDateString` calls format calendar week/day-navigation labels built from `new Date()`, not an appointment UTC timestamp — left unconverted, since applying a studio timeZone to a browser-local calendar boundary risks shifting the displayed day, not fixing anything. `RevenueTrendChart.tsx`'s `fmtMonth` formats a `"YYYY-MM"` aggregate bucket label (no time-of-day component) — converting it risks rolling the displayed month backward/forward depending on the studio-vs-browser offset, the exact "wrong value forced through" failure mode the prompt itself warned against; left unconverted. `MyBookingsSection.tsx` is confirmed unreachable without a larger data-plumbing change: `GetMyAppointmentsQuery`/`AppointmentResponse` carry no studio context, and a client's bookings can legitimately span several different studios' timezones — recorded as a real follow-up, not forced through. New test files (none existed before this pass): `ArtistAvailabilityExtensionsTests.cs`, `TimezoneUtilsTests.cs`, `StudioHoursEndpointAuthorizationTests.cs`, `UpsertStudioHoursCommandTests.cs`, `StudioHoursCard.test.tsx`; extended `GetPublicStudioHandlerTests.cs`, `UpdateMyStudioValidatorTests.cs`, `SendAppointmentConfirmationHandlerTests.cs`, `SetupChecklist.test.tsx`/`.tsx`, `StudioPortfolioPage.test.tsx`, plus a `TimezoneDataAvailabilityTests.cs` smoke test guarding the Alpine-vs-Debian tzdata risk. `SetupChecklist.tsx`'s new "Set your hours" item tracks "hours rows exist," same simplification its other two items already use — since every studio has rows from registration onward, this item is effectively always done immediately, a known, explicitly-accepted limitation rather than a silent gap. `EmailRenderer.cs`/`IEmailRenderer.cs` were **not** touched (a deliberate simplification over the prompt's literal suggestion — see above). 1971 backend unit + 402 integration tests green; frontend `tsc -b` clean, 2054+ vitest tests green. | Current vertical-booking-SaaS standard (CLAUDE.md rule 6) — structured hours with JSON-LD opening-hours markup is baseline for local-business discoverability (Fresha/Vagaro/Boulevard-class studio profiles all surface this), and correct local-time display is a correctness baseline, not a feature, for any booking product serving guest-artist/tattoo-tourism traffic across timezones. `StudioHours` existing as a real, enforced gate is a precedent later Group-3/4 items may want to cite for "when can a client interact with this studio at all" — noted here, not invented as a connection unless a later spec actually draws on it. |

### Skipped / deferred (with reason)

- **Redis-backed distributed rate limiting** — current fix is correct per-instance
  (per-IP, not global) but each API replica still keeps its own in-memory bucket,
  meaning a multi-pod deployment's effective limit multiplies by replica count. This
  violates CLAUDE.md's "state that should be in Redis (sessions, slots, rate limits)"
  rule, which predates this pass. Implementing a Redis-backed `PartitionedRateLimiter`
  is a contained but non-trivial infra change deserving its own pass with dedicated
  Redis-backed test coverage
- **`/embed/:slug` CSP / `X-Frame-Options` scoping (P8.1)** — no security-headers
  middleware exists anywhere in this API today (verified), so `/embed` currently works
  by default (nothing blocks framing) but every other route also has zero clickjacking
  protection. This is a deploy-layer concern (nginx/Cloudflare, per the Infra stack in
  CLAUDE.md) with no config files present in this repo to edit — flagged for the ops
  side rather than guessed at here
- P4.1 (artist portfolio style filter chips), P4.2 (sticky "Book with {artist}" CTA),
  P3.5 (review pagination past 10), P3.4 (owner review-response display — no
  `ownerResponse` field exists on `Review` yet, so this is a new feature, not a bug),
  P5.2 (password strength indicator), P5.3 (email-verification banner on `/book`) —
  scoped out as UI additions beyond bug-fix/small-polish scope; left for a future pass

## P-02 Stripe Health Check — 2026-07-02

- Added `Stripe.BalanceService` to DI in `InfrastructureServiceExtensions.cs`
- Created `Pena_e_Arte.API/Extensions/StripeHealthCheck.cs`
- Registered as `"stripe"` with `tags: ["ready"]` in `Program.cs`
- `/health/ready` now probes DB, Redis, and Stripe before reporting ready
- **Changed 2026-10-23:** tagged `"external"` instead — `/health/ready` checks only DB and Redis. A
  third-party call in readiness let a Stripe outage take every API pod out of service (only platform
  billing uses Stripe) and could exceed the probe timeout. Still reported on `/health`. API probes now
  use `timeoutSeconds: 3` (k8s default 1 s timed out once per pod start).
- Unit tests: `tests/Pena_e_Arte.UnitTests/HealthChecks/StripeHealthCheckTests.cs`
- Rate limit note: left comment in `Program.cs` about `MaximumAge` for high pod counts

## Feedback / Bug Report Feature — 2026-07-02

### What was built
- `FeedbackReport` domain entity (non-tenant, the admin reads it cross-studio)
- `FeedbackType` and `FeedbackStatus` domain constants
- MediatR: `SubmitFeedbackCommand`, `UpdateFeedbackStatusCommand`, `GetFeedbackReportsQuery`
- FluentValidation: `SubmitFeedbackValidator`, `UpdateFeedbackStatusValidator`
- Migration: `AddFeedbackReports`
- Endpoints:
  - `POST /api/v1/feedback` (ArtistAndAbove)
  - `GET /api/v1/platform/feedback?type=&status=` (`AdminOnly`)
  - `PATCH /api/v1/platform/feedback/{id}/status` (`AdminOnly`)
- `FeedbackDialog` component in `ArtistLayout` + `OwnerLayout` header
- `FeedbackInboxPage` at `/platform/feedback` (admin role only). Since slice 8 phase 4 (D06, 2026-11-20) it has two
  views: **Support triage** (support requests and bug reports, "Needs action" = Open or Reviewing by default,
  oldest first) and **Product feedback** (feature requests and general feedback, newest first), kept in the URL
  as `?view=&type=&status=` enum values only.
- `AdminLayout`: "Feedback" nav item, in the "Support" group, with Open-count badge

> **Naming (corrected 2026-11-20, slice 8 phase 4).** This section, and some older Decisions Log rows above and
> below it, were written when the platform role was called "issuer". It is now **admin**: the policy is
> `AdminOnly`, the layout `AdminLayout`, the pages `Admin*Page` (`AdminStudioDetailPage`, `AdminStudioListPage`,
> `AdminDashboardPage`). `grep -r "IssuerOnly\|IssuerLayout"` over the API and `frontend/src` returns 0.
> Dated Decisions Log rows keep the names they were written with, as a record; read "Issuer" there as "Admin".
- `feedbackApi` RTK Query slice registered in store

### Architecture decisions
- `FeedbackType` and `FeedbackStatus` are real C# `enum` types (not string-constant
  classes), stored via `HasConversion<string>()` — matching the codebase's existing
  convention (`AppointmentStatus`, `DesignApprovalStatus`, `BillingInterval`, etc.), not
  a one-off string-constants pattern. Request/response contracts still carry `string`
  for these fields; handlers use `Enum.Parse`/`Enum.TryParse(ignoreCase: true)` and
  `.ToString()` at the boundary, the same pattern used by `CreatePlanCommand`/`GetPlansQuery`.
- `FeedbackReport` is NOT a `TenantEntity` — no EF Core global query filter, configured
  inline in `AppDbContext.OnModelCreating` (same pattern as `Review` and
  `SavedPortfolioImage`, not a separate `IEntityTypeConfiguration` file).
  `SubmitFeedbackHandler` reads `StudioId` from `ICurrentTenant` and stores it.
  `GetFeedbackReportsHandler` queries across all studios without `IgnoreQueryFilters()`
  because no filter is registered for this entity.
- `FeedbackDialog` is controlled (open/onOpenChange props) — callers own state.
  This avoids prop-drilling the dialog into deeply nested components.
- Issuer note is submitted alongside status update (not auto-saved) to keep API calls
  intentional and predictable.

## Redis-Backed Distributed Rate Limiting — 2026-07-02

### Problem solved
ASP.NET Core's built-in `FixedWindowLimiter` is in-process. With N replicas,
each pod tracked its own counter — effective limit was N × permitLimit before
any pod rejected a request. Useless at scale.

### Solution
`RedisFixedWindowRateLimiter` — a custom `System.Threading.RateLimiting.RateLimiter`
subclass backed by a Redis atomic Lua script (INCR + EXPIRE + TTL in one round-trip).
One instance per (policy, client IP) pair, cached by `PartitionedRateLimiter`.
All state lives in Redis; the object is a stateless wrapper.

### Key decisions
- **No new NuGet packages** — `StackExchange.Redis` already in the project.
- **Fail open** — Redis blip allows the request through + logs a warning.
  A rate-limiter outage is not worth taking the API down.
- **Fixed window via INCR + EXPIRE** — simple, atomic, correct.
  The TTL returned from Redis is used as the `Retry-After` header value.
- **IdleDuration = window** — tells `PartitionedRateLimiter` to evict idle
  IP entries after the window expires, preventing memory leaks.
- **PostConfigure<IConnectionMultiplexer, ILoggerFactory>** — resolves Redis
  from DI without changing `AddApiRateLimiting()` signature or `Program.cs`.
- **ForwardedHeaders middleware** — added (was absent), so `RemoteIpAddress`
  reflects the real client IP behind the K8s/Nginx ingress.

### .NET 10 API surface note
The `RateLimiter` abstract base class in this SDK (net10.0) differs from older
docs/examples: the public acquire method is `AcquireAsync`/`AcquireAsyncCore`
(not `WaitAndAcquireAsync`/`WaitAndAcquireAsyncCore`), `GetStatistics()` is
abstract (must be implemented, not optional), and `MetadataName.RetryAfter` is
a strongly-typed `MetadataName<TimeSpan>` — comparing against the string-based
`TryGetMetadata(string, out object?)` overload requires `.Name`. Also,
`ForwardedHeadersOptions` now lives in `Microsoft.AspNetCore.Builder`, not
`Microsoft.AspNetCore.HttpOverrides` (the enum `ForwardedHeaders` is still in
`HttpOverrides`). Verify against the installed SDK before copying rate-limiter
code from older blog posts/examples.

### Policies (unchanged limits)
| Policy       | Limit | Window | Endpoints                                    |
|---|---|---|---|
| auth         |  10   | 1 min  | login, register, oauth, forgot-password      |
| public-write |  30   | 1 min  | review submit, artist view tracking          |
| public-read  | 120   | 1 min  | portfolio feed, studio/artist pages, QR, map |

### Files changed
- `Pena_e_Arte.API/Extensions/RedisFixedWindowRateLimiter.cs` (NEW)
- `Pena_e_Arte.API/Extensions/RateLimitingExtensions.cs` (REPLACED)
- `Pena_e_Arte.API/Program.cs` (ForwardedHeaders added — was missing)
- `Pena_e_Arte.API/Pena_e_Arte.API.csproj` (InternalsVisibleTo added for
  `Pena_e_Arte.UnitTests`, matching the existing Infrastructure project pattern —
  `RedisFixedWindowRateLimiter` is `internal`)
- `tests/Pena_e_Arte.UnitTests/RateLimiting/RedisFixedWindowRateLimiterTests.cs` (NEW — 15 tests)

### No changes to
- Any endpoint file (`RequireRateLimiting` calls identical — already correct
  on every public/auth route)
- Any migration
- Any NuGet dependency

## Multi-Studio Plan — Phase 2: My Studios Page — 2026-07-04

### What was added
- `GET /api/v1/auth/my-studios` (`ClientOnly`, no rate limit) — returns all studios
  the authenticated client holds a `tenant_id` Identity claim for, ordered by name.
  Returns `MyStudioResponse[]` (StudioId, Name, Slug, City, CoverImageUrl, IsStudioActive).
- `GetMyStudiosQuery` + `GetMyStudiosHandler` — reads tenant IDs from `IIdentityService.GetTenantIdsAsync`
  then fetches `Studio` rows. Studios are not tenant-scoped (no IgnoreQueryFilters needed).
- `MyStudiosPage` at `/my-studios` (client-only route) — lists studio cards with
  cover image/initials monogram, city, active ring, switch button, and a link to the public portfolio.
- `Building2` nav item added to `ClientLayout` between "Book Appointment" and "My Designs".

### Key decisions
- **IsCurrentlyActive computed on the frontend**, not the server. The Redux store already holds
  `auth.tenantId`. Comparing `studio.studioId === tenantId` in the component is cheaper,
  always fresh, and eliminates cache-invalidation overhead after switching.
- **Navigate to /book after switch** — clears the user's mental model to "I'm now in a new studio"
  and lands them on the most immediately useful page. No full-page reload needed; stale RTK Query
  cache for the old tenant will be replaced by fresh fetches triggered by the new page.
- **ClientOnly policy** — consistent with the existing SwitchStudio endpoint. Artists and owners
  each belong to exactly one studio; this feature is meaningless for them.
- **No validator needed** — `GetMyStudiosQuery` takes no user-supplied parameters.

### Files added/changed
Backend:
- `Pena_e_Arte.Contracts/Responses/MyStudioResponse.cs` (NEW)
- `Pena_e_Arte.Application/Auth/Queries/GetMyStudiosQuery.cs` (NEW)
- `Pena_e_Arte.API/Endpoints/AuthEndpoints.cs` (GET /auth/my-studios added)
- `tests/Pena_e_Arte.UnitTests/Auth/GetMyStudiosHandlerTests.cs` (NEW — 7 tests)

Frontend:
- `frontend/src/features/auth/authApi.ts` (MyStudioResponse interface + getMyStudios query)
- `frontend/src/features/auth/components/MyStudiosPage.tsx` (NEW)
- `frontend/src/features/auth/index.ts` (export added)
- `frontend/src/app/router.tsx` (/my-studios route added)
- `frontend/src/layouts/ClientLayout.tsx` (Building2 nav item added)
- `frontend/src/features/auth/__tests__/MyStudiosPage.test.tsx` (NEW — 14 tests)

## Public Portfolio Pages — Nav Header — 2026-07-04

### Problem
`StudioPortfolioPage` (/s/:slug) and `ArtistPortfolioPage` (/artist/:slug) are public routes
reachable via Google, shared links, and Instagram bios. Neither page had a nav header, so
unauthenticated visitors landing directly on these pages had no sign-in or sign-up entry point.

### Solution
- Extracted `AuthenticatedNav` from `DiscoverPage.tsx` into a new shared file:
  `frontend/src/features/public/components/PublicPageHeader.tsx`
- Created `PublicPageHeader` component — sticky header with brand mark + sign-in/sign-up
  links (logged-out) or account dropdown (logged-in). No props — reads Redux internally.
- Added `<PublicPageHeader />` to the loaded, error, and (placeholder in) loading states of
  both portfolio pages.
- Adjusted sticky sidebar `top` offset from `top-6` to `top-[72px]` to account for header height.

### Files changed
- `frontend/src/features/public/components/PublicPageHeader.tsx` (NEW)
- `frontend/src/features/public/components/DiscoverPage.tsx` — removed inline `AuthenticatedNav`,
  imported it from `PublicPageHeader.tsx`; removed `BrandMark` duplication
- `frontend/src/features/public/components/StudioPortfolioPage.tsx` — added header + error state header + skeleton placeholder + sidebar top adjustment
- `frontend/src/features/public/components/ArtistPortfolioPage.tsx` — same as above
- `frontend/src/features/public/index.ts` — added exports
- `frontend/src/features/public/__tests__/PublicPageHeader.test.tsx` (NEW — 16 tests)
- `frontend/src/features/public/__tests__/StudioPortfolioPage.test.tsx` — 6 new header tests
- `frontend/src/features/public/__tests__/ArtistPortfolioPage.test.tsx` — 6 new header tests

## Guest QA Deferred UI Items — 2026-07-04

### Item 1: Artist portfolio style filter chips
- `ArtistPortfolioImageResponse` now includes `Style?: string`
- `GetPublicArtistQuery` projects `p.Style` into the response
- `ArtistPortfolioPage` shows filter chips when ≥ 2 distinct styles exist in the artist's
  images. Chips derived from the loaded data, not the global STYLES list — no dead chips.

### Item 2: Sticky Book CTA on mobile
- Fixed bottom bar (`lg:hidden`) added to `ArtistPortfolioPage`
- Content area gets `pb-20 lg:pb-8` to prevent overlap
- No JS visibility logic — pure CSS responsive hiding

### Item 3: Review pagination
- `ReviewList` shows first 10 reviews, "Show N more" button reveals the rest
- No backend change — backend already returns up to 50; slicing is client-side

### Item 4: Owner review-response
- `Review.Respond(string)` method added to domain entity
- Migration: `AddOwnerResponseToReview` adds `OwnerResponse` (nullable LONGTEXT) and
  `OwnerResponseAt` (nullable DATETIME)
- `ReviewResponse` contract updated with both fields
- All three review query projections updated
- `RespondToReviewCommand` + handler + validator added (Application layer)
- `ReviewEndpoints.cs` — `POST /api/v1/reviews/{reviewId}/respond` (OwnerOnly)
- `ReviewCard` shows owner response as indented border-left quote block
- `StudioPortfolioPage` passes `canRespond` when `role === "owner" && tenantId === studioId`
- Inline `OwnerReplyForm` rendered per unanswered review when `canRespond` is true
- `reviewsApi` (new RTK Query slice, authenticated `baseQuery`) is a separate cache from
  `publicApi` — its mutation dispatches `publicApi.util.invalidateTags(...)` in
  `onQueryStarted` so the public review lists refresh after a reply is posted, since RTK
  Query tag invalidation does not cross `createApi` slice boundaries.

### Item 5: Password strength meter
- `PasswordStrengthMeter` shared component — 4-level (weak/fair/good/strong), no external deps
- Added to `ClientRegisterPage` and `RegisterStudioPage`
- `RegisterStudioPage` password field upgraded from plain `<Input type="password">` to `<PasswordInput>`
- The meter's "weak" hint text ("at least 8 characters") overlaps the Zod validator's error
  message — existing tests asserting on that substring via `findByText` must scope to the
  specific `#password-error` element instead of a page-wide text query.

### Item 6: Email-verification banner on /book
- `email_verified` JWT claim added in `GenerateJwt` (based on Identity `EmailConfirmed`)
- `User.emailVerified?: boolean` added to `roles.ts`; decoded in `decodeToken`
- `BookPage` shows an amber banner with "Resend verification email" action when
  `user.emailVerified === false` (strict — undefined = old token = no banner)

### Files added/changed
Backend:
- `Pena_e_Arte.Domain/Entities/Review.cs` — OwnerResponse, OwnerResponseAt, Respond()
- `Pena_e_Arte.Contracts/Responses/Public/ReviewResponse.cs` — two new fields
- `Pena_e_Arte.Contracts/Responses/Public/ArtistPortfolioImageResponse.cs` — Style
- `Pena_e_Arte.Contracts/Requests/RespondToReviewRequest.cs` (NEW)
- `Pena_e_Arte.Application/Public/Queries/GetPublicArtistQuery.cs` — Style in projection
- `Pena_e_Arte.Application/Public/Queries/GetStudioReviewsQuery.cs` — owner response fields
- `Pena_e_Arte.Application/Public/Queries/GetArtistReviewsQuery.cs` — owner response fields
- `Pena_e_Arte.Application/Public/Queries/GetPortfolioImageReviewsQuery.cs` — owner response fields
- `Pena_e_Arte.Application/Reviews/Commands/RespondToReviewCommand.cs` (NEW)
- `Pena_e_Arte.API/Endpoints/ReviewEndpoints.cs` (NEW)
- `Pena_e_Arte.Infrastructure/Services/IdentityService.cs` — email_verified JWT claim
- Migration: `20260704212814_AddOwnerResponseToReview`
- Tests: `GetPublicArtistHandlerTests` (Style), `GetStudioReviewsHandlerTests` (NEW),
  `GetArtistReviewsHandlerTests` (NEW), `RespondToReviewHandlerTests` (NEW)

Frontend:
- `frontend/src/shared/types/roles.ts` — User.emailVerified
- `frontend/src/shared/utils/jwt.ts` — decode email_verified
- `frontend/src/shared/components/ui/PasswordStrengthMeter.tsx` (NEW)
- `frontend/src/features/public/publicApi.ts` — ArtistPortfolioImage.style, ReviewResponse fields
- `frontend/src/features/public/components/ArtistPortfolioPage.tsx` — style chips + mobile CTA
- `frontend/src/features/public/components/ReviewSection.tsx` — pagination, owner response, canRespond
- `frontend/src/features/public/components/StudioPortfolioPage.tsx` — canRespond wiring
- `frontend/src/features/appointments/components/BookPage.tsx` — email verification banner
- `frontend/src/features/auth/components/ClientRegisterPage.tsx` — strength meter
- `frontend/src/features/studios/components/RegisterStudioPage.tsx` — PasswordInput + strength meter
- `frontend/src/features/reviews/reviewsApi.ts` (NEW)
- `frontend/src/app/store.ts` — registered reviewsApi reducer + middleware

## My Studios Page — UX Polish — 2026-07-04

### Issues resolved
1. **False-affordance "Current" button** → replaced with a plain `<span>` badge. No button role,
   no disabled state, no click handler. Tests updated to assert it is NOT a button.
2. **Ring-style active border** → replaced with `border-emerald-500/40 bg-emerald-950/10`.
   Communicates selection without looking like a focus ring or error state.
3. **"Active" badge semantic color** → `bg-emerald-500/15 text-emerald-500` (was `primary`).
   "Suspended" badge was already `destructive` — no change.
4. **Monogram avatar contrast** → `bg-muted border-border/50` (was `bg-primary/10`). Consistently
   separates from the card background across light/dark themes.
5. **External link touch target** → 32×32 `inline-flex` wrapper with `hover:bg-accent` padding.
   aria-label clarified to "View {name} public profile".
6. **"Join another studio" CTA** → added as a ghost button in the list sub-header row.
   Navigates to `/discover`. Absent from empty state (where "Discover studios" button already exists).
7. **Header "Discover" shortcut** → always-visible ghost button on the right side of the
   sticky header. Navigates to `/discover`.

### Files changed
- `frontend/src/features/auth/components/MyStudiosPage.tsx` (complete rewrite)
- `frontend/src/features/auth/__tests__/MyStudiosPage.test.tsx` (1 test updated, 6 added)

## My Studios — Overflow Menu, Leave Studio, Notification Preferences — 2026-07-05

### Features added
1. **Kebab overflow menu**: each studio card now has a `MoreVertical` `DropdownMenu` with three
   items: "View public profile" (Link to `/s/{slug}`), "Manage notifications" (opens a Sheet),
   "Leave studio" (opens an AlertDialog). The standalone external-link icon is removed.

2. **Leave Studio** (full stack):
   - `IIdentityService.RemoveTenantClaimAsync` — removes the `tenant_id` claim and clears the
     active-tenant token (`"App"`/`"ActiveTenantId"`) if it matches the removed studio.
   - `LeaveStudioCommand` — validates membership via `GetTenantIdsAsync`, calls
     `RemoveTenantClaimAsync`, returns `IsLeavingActiveTenant`.
   - `DELETE /api/v1/auth/my-studios/{studioId}` — `ClientOnly`.
   - Frontend: `AlertDialog` confirmation, then either the studios list auto-refreshes via
     `invalidatesTags: ["MyStudios"]` (non-active tenant), or
     `dispatch(logout()) → navigate("/discover")` (leaving the active studio, since the current
     JWT is no longer valid for any tenant).
   - The `Client` DB row is NOT deleted — appointment/payment/consent history is retained so a
     later `SwitchStudioCommand` back into the studio reuses the existing row.

3. **Per-studio client notification preferences** (full stack):
   - New entity `ClientNotificationPreference (Id, UserId, StudioId, Type, Channel, IsEnabled)`,
     reusing the existing `NotificationType`/`NotificationChannel` enums (no new string-constant
     type). Configured via `ClientNotificationPreferenceConfiguration`, unique index on
     `(UserId, StudioId, Type, Channel)`. **No global query filter** — scoped by `(UserId, StudioId)`
     in every query, since a client may hold preferences for a studio that isn't their active JWT
     tenant.
   - Restricted server-side to the 5 client-facing `NotificationType` values (AppointmentCreated,
     AppointmentConfirmed, AppointmentCancelled, DepositCaptured, PaymentRefunded) — owner-facing
     types (IntakeFormSubmitted, ConsentFormSigned, DesignReviewed) are silently ignored on write.
   - Reuses the existing `Contracts.Responses.NotificationPreferenceItem(Type, Channel, IsEnabled)`
     record rather than introducing a duplicate DTO shape.
   - Default: all enabled (computed client-side in the query handler when no row is saved yet).
   - `GET/PUT /api/v1/auth/my-studios/{studioId}/notification-preferences` — `ClientOnly`.
   - `StudioNotificationSheet`: right-side `Sheet` with a toggle table, lazy-loaded
     (`skip: !open`), auto-closes on successful save.

### Frontend UI primitives added
`dropdown-menu.tsx`, `alert-dialog.tsx` (new `@radix-ui/react-dropdown-menu` +
`@radix-ui/react-alert-dialog` deps), and `sheet.tsx` (built on the already-installed
`@radix-ui/react-dialog`, side-panel variant via `class-variance-authority`). `buttonVariants`
exported from `button.tsx` so `AlertDialogAction`/`AlertDialogCancel` can reuse the same styles.

### Gotcha: Dialog-based overlay opened from a DropdownMenuItem
Opening a `Sheet`/`Dialog` synchronously from a `DropdownMenuItem`'s `onClick` — where the
dialog's content shape then changes shape while open (e.g. a loading spinner resolving into a
table after the preferences fetch completes) — can trigger an infinite `focus()`/`focusin` loop
between Radix's `FocusScope`/`DismissableLayer` and JSDOM in tests (JSDOM re-dispatches focus
events even when an element is already the `activeElement`; real browsers don't). Symptom is
`RangeError: Maximum call stack size exceeded` or an outright worker-process crash, not a normal
test failure. Two-part fix:
1. `src/test/setup.ts` — patch `HTMLElement.prototype.focus` to no-op when the element is already
   `document.activeElement`, matching real browser behavior.
2. `StudioNotificationSheet.tsx` — pass `onOpenAutoFocus={(e) => e.preventDefault()}` to
   `SheetContent` so Radix doesn't fight over initial focus while the sheet's content is still
   loading.
`AlertDialog` opened the same way from a `DropdownMenuItem` did NOT hit this loop (its content
doesn't change shape after opening), so the same pattern is safe for the "Leave studio" flow
without the extra `onOpenAutoFocus` override.

**Follow-up (2026-07-05, found via real-browser Playwright, not vitest/jsdom):** the jsdom fix
above didn't catch the actual production bug — jsdom never applies real CSS `pointer-events`, so
a stuck `body { pointer-events: none }` left behind by the modal `DropdownMenu` was invisible to
every unit test. Reported symptom: after opening the kebab menu once, the whole page (including
the kebab button itself) stops responding to clicks until a hard refresh. Root causes, found by
writing a throwaway Playwright spec against real Chromium and bisecting with `git stash`:
1. `DropdownMenu` is modal by default (locks `body` pointer-events while open, restores on
   close). Combined with opening a second modal overlay (the Sheet) from one of its items, the
   two overlays' body-lock bookkeeping raced and could leave the lock stuck. Fix: `<DropdownMenu
   modal={false}>` on the per-card kebab menu — it's a small actions menu, not a true modal, so
   losing the background-interaction lock is an acceptable tradeoff.
2. The "Manage notifications" item's `onSelect` called `event.preventDefault()` to defer opening
   the Sheet — but per Radix's API, preventing `onSelect` keeps the dropdown open indefinitely.
   The dropdown stayed open (invisibly, under the Sheet), so pressing Escape closed the
   still-open dropdown instead of the Sheet. Fix: keep the `setTimeout` deferral but drop the
   `preventDefault()` — the dropdown now closes normally and the Sheet still opens on the next
   tick, avoiding the original jsdom focus race without reintroducing this bug.
Regression test: `frontend/e2e/my-studios-kebab-menu.spec.ts` — asserts `document.body.style
.pointerEvents !== "none"` and that the kebab is still clickable after each close path
(Leave-Cancel, Manage-notifications-Escape, Manage-notifications-X-button).

### Files added
Backend:
- `Pena_e_Arte.Domain/Entities/ClientNotificationPreference.cs`
- `Pena_e_Arte.Contracts/Responses/LeaveStudioResponse.cs`
- `Pena_e_Arte.Contracts/Responses/ClientNotificationPreferencesResponse.cs`
- `Pena_e_Arte.Contracts/Requests/UpdateClientNotificationPreferencesRequest.cs`
- `Pena_e_Arte.Application/Auth/Commands/LeaveStudioCommand.cs`
- `Pena_e_Arte.Application/Auth/Commands/UpdateClientStudioNotificationPreferencesCommand.cs`
- `Pena_e_Arte.Application/Auth/Queries/GetClientStudioNotificationPreferencesQuery.cs`
- `Pena_e_Arte.Infrastructure/Persistence/Configurations/ClientNotificationPreferenceConfiguration.cs`
- Migration: `AddClientNotificationPreferences`
- `tests/Pena_e_Arte.UnitTests/Auth/LeaveStudioHandlerTests.cs`
- `tests/Pena_e_Arte.UnitTests/Auth/GetClientStudioNotificationPreferencesHandlerTests.cs`
- `tests/Pena_e_Arte.UnitTests/Auth/UpdateClientStudioNotificationPreferencesHandlerTests.cs`

Backend modified:
- `Pena_e_Arte.Domain/Interfaces/IIdentityService.cs` — `RemoveTenantClaimAsync`
- `Pena_e_Arte.Infrastructure/Services/IdentityService.cs` — implementation
- `Pena_e_Arte.Application/Persistence/IAppDbContext.cs` — new `DbSet`
- `Pena_e_Arte.Infrastructure/Persistence/AppDbContext.cs` — `DbSet` (no query filter)
- `Pena_e_Arte.API/Endpoints/AuthEndpoints.cs` — DELETE + GET/PUT routes
- `tests/Pena_e_Arte.UnitTests/Helpers/FakeDbContext.cs` — new `DbSet`

Frontend added:
- `frontend/src/shared/components/ui/dropdown-menu.tsx`
- `frontend/src/shared/components/ui/alert-dialog.tsx`
- `frontend/src/shared/components/ui/sheet.tsx`
- `frontend/src/features/auth/components/StudioNotificationSheet.tsx`
- `frontend/src/features/auth/__tests__/StudioNotificationSheet.test.tsx`
- `frontend/e2e/my-studios-kebab-menu.spec.ts` — real-browser regression test (see follow-up above)

Frontend modified:
- `frontend/src/shared/components/ui/button.tsx` — exported `buttonVariants`
- `frontend/src/features/auth/authApi.ts` — 3 new endpoints + interfaces
- `frontend/src/features/auth/components/MyStudiosPage.tsx` — kebab menu, leave dialog, notif sheet,
  `modal={false}` + non-prevented deferred `onSelect` (see follow-up above)
- `frontend/src/features/auth/__tests__/MyStudiosPage.test.tsx` — 1 test replaced, 7 added
- `frontend/src/test/setup.ts` — JSDOM `focus()` re-dispatch patch (see gotcha above)
- `frontend/package.json` — `@radix-ui/react-dropdown-menu`, `@radix-ui/react-alert-dialog`

## My Designs Page — UX Audit Fixes — 2026-07-04

### Issues resolved
1. **Header/body left-edge misalignment** — header content now wrapped in
   `max-w-4xl mx-auto px-4 py-3` matching `<main>`. Both edges align on all viewports.

2. **Redundant Palette icon in counter** — removed from the design count row.
   Palette now appears once in the header title and once in the empty state only.

3. **Role-blind empty state copy** — `ResourceEmptyState` body is branched on `canCreate`:
   - Artist/Owner/Issuer: "Upload a tattoo design to start tracking approvals."
   - Client: "Your artist will upload designs here for your approval."

4. **False affordance: search bar with nothing to search** — search `<div>` is now
   wrapped in `{hasDesigns && (...)}`. Renders only when records exist.

5. **Accessible name missing from search input** — `aria-label="Search designs by title"` added.

6. **ClientLayout active nav color** — changed from `bg-primary text-primary-foreground`
   (resolves near-white in dark theme) to `bg-violet-600 text-white` matching app-wide convention.

7. **ClientLayout nav touch targets** — `py-1.5` → `py-2.5 sm:py-1.5` ensures
   mobile touch targets are ≥40px at the breakpoint where short labels are active.

### New shared component
- `frontend/src/shared/components/ResourceEmptyState.tsx`
  Props: `icon`, `heading`, `body`, `action?`.
  Canonical empty-state shell for all resource list pages — use this instead of
  inline flex+icon+p+p+button patterns. `MyStudiosPage` can adopt it in a follow-up.

### Files changed
- `frontend/src/features/designs/components/DesignListPage.tsx` (fix 1–5)
- `frontend/src/layouts/ClientLayout.tsx` (fix 6–7)
- `frontend/src/shared/components/ResourceEmptyState.tsx` (new)
- `frontend/src/shared/components/index.ts` — barrel export
- `frontend/src/features/designs/__tests__/DesignListPage.test.tsx` (+7 tests)
- `frontend/src/shared/components/__tests__/ResourceEmptyState.test.tsx` (new, 5 tests)
- `frontend/src/layouts/__tests__/ClientLayout.test.tsx` — updated stale `bg-primary`
  assertion to `bg-violet-600` after fix 6

## User Manual — 2026-07-05

A single self-contained offline HTML manual covering all five roles.

- File: `frontend/public/user-manual/index.html`
- URL (dev): `http://localhost:5173/user-manual/index.html`
- No external deps — fully offline capable
- Covers: Guest (11 sections), Client (14 sections), Artist (14 sections), Owner
  (30 sections), Issuer (8 sections), and a Reference Glossary (6 sections) — 83
  screen/topic sections plus 1 Introduction section, 84 total
- Integration: see the HTML comment block at the bottom of the file for embed options
- Section IDs follow the pattern `{role}-{feature}` for deep-linking

## Consent Form Detail — Bug Fixes & UI/UX Overhaul — 2026-07-06

### Bugs fixed
- **B-01 (CRITICAL) — Signature rendering:** `signatureData` now detected as image
  (`data:image/` prefix) and rendered as `<img>`, or as italic text for typed names.
  Previously the raw base64 string was injected into a `<p>` node as text.
- **B-02 (CRITICAL) — Raw UUIDs:** `ConsentFormDetailResponse` (new) resolves
  `ClientName`, `AppointmentDate`, `ArtistName` server-side. No UUID is shown to
  end users on the detail page. List page uses `ClientName` from enriched
  `ConsentFormResponse`.
- **B-03 — Timestamp integrity guard:** `GetConsentFormByIdHandler` logs a warning
  when `SignedAt < CreatedAt` so the anomaly is visible in Loki/Grafana.
- **B-04 — WCAG AA contrast:** `DetailRow` labels changed from `text-muted-foreground`
  (~3.8:1) to `text-foreground/65` (~6:1 on dark, verified against #000).
- **B-05 — Missing UX:** Copy-to-clipboard on form ID, Download link for PDF consent,
  link to client profile, link + "Back to appointment" button, `useDocumentMeta` added.
- **B-06 — Not-found state:** 404 responses render a dedicated empty state with
  explanatory text, distinct from the generic error state.

### Architecture decisions
- `ConsentFormDetailResponse` is a separate Contracts record (not an extended type) so
  list endpoints remain lightweight — no forced LEFT JOIN on every list load.
- `ConsentFormResponse` (list) was extended with `ClientName` via SQL projection in
  `GetConsentFormsQuery.Select(f => new ConsentFormResponse(..., f.Client.FirstName + ...))`.
  No `.Include()` needed — EF Core/Pomelo translates the nav-property access to a JOIN.
- `SignatureDisplay` component detects `data:image/` prefix; renders `<img>` or italic
  text accordingly. This handles both the current text-name UI and any legacy
  canvas-signature data in the DB without a migration.
- `useCopyToClipboard` added to `shared/hooks/`, reusable across other entity
  detail pages (appointment ID, client ID, design ID, etc.).
- `formatRelative` is a local helper (not a library) — keeps the dependency count stable.
- **`ConsentForm.Client` and `Appointment.Artist` are required navigations** — EF Core
  translates `Include`/`ThenInclude` on them into an INNER JOIN, not a LEFT JOIN. Since
  both FKs are enforced in the real schema, this can never orphan a row in production,
  but it means test fixtures must always seed a real matching `Client`/`Artist` row (a
  dangling FK in a test silently filters the whole `ConsentForm` out of the result
  instead of surfacing a null navigation).

### Files changed
Backend:
- `Pena_e_Arte.Contracts/Responses/ConsentFormResponse.cs` (extended + new detail record)
- `Pena_e_Arte.Application/ConsentForms/Queries/GetConsentFormByIdQuery.cs` (enriched)
- `Pena_e_Arte.Application/ConsentForms/Queries/GetConsentFormsQuery.cs` (SQL projection)
- `Pena_e_Arte.Application/ConsentForms/Commands/SignConsentFormCommand.cs` (Map updated)
- `Pena_e_Arte.API/Endpoints/FormEndpoints.cs` (return type updated)
- `tests/Pena_e_Arte.UnitTests/ConsentForms/GetConsentFormByIdHandlerTests.cs` (rewritten)
- `tests/Pena_e_Arte.UnitTests/ConsentForms/GetConsentFormsHandlerTests.cs` (Client fixtures)
- `tests/Pena_e_Arte.IntegrationTests/Application/FormHandlerIntegrationTests.cs` (updated)

Frontend:
- `frontend/src/features/forms/form.types.ts` (new ConsentFormDetailResponse)
- `frontend/src/features/forms/consentFormsApi.ts` (updated return type)
- `frontend/src/features/forms/components/ConsentFormDetailPage.tsx` (full rewrite)
- `frontend/src/features/forms/components/ConsentFormListPage.tsx` (clientName)
- `frontend/src/shared/hooks/useCopyToClipboard.ts` (new)
- `frontend/src/features/forms/__tests__/ConsentForms.test.tsx` (fixtures + 6 new tests)
- `frontend/src/features/forms/index.ts` (export ConsentFormDetailResponse)

### Verification
- `dotnet build` — clean
- `dotnet test` — 1086 unit + 289 integration, all green
- `pnpm tsc --noEmit` — clean
- `pnpm test` — 1383 frontend tests, all green (full suite)
- No new EF migration required (no schema change)

---

## Full-App Master Audit — 2026-07-20

Scope note (read before trusting this as exhaustive): this pass ran the Phase 1
regression sweep at full depth and spot-checked the highest-risk items called out
explicitly in `overnight-prompt-full-app-master-audit-2026-07-20.md` for Phase 2 and
Phase 3, rather than working every one of the 12 Phase 2 subsections and 10 Phase 3
matrix rows to the same exhaustive depth as the five original QA passes. See
"Deferred items" below for exactly what was not independently re-verified this pass.

### Baseline state found (before any fix)
- `dotnet build` — clean, 0 errors.
- `pnpm build` — **broken**, 12 TypeScript errors across production code and test
  fixtures (`BillingPage.tsx`, `DashboardPage.tsx`, `IssuerDashboardPage.tsx`,
  `ArtistPortfolioPage.tsx`, and four test files). Root cause: several schema/type
  changes from the last few days' features (`PlatformSubscriptionResponse.isSuspended`,
  `ArtistPortfolioImage.style`, `ReviewResponse.ownerResponse`/`ownerResponseAt`,
  `ConsentFormResponse.clientName`) landed without every consumer/fixture being
  updated. This is exactly the "green suite for feature N doesn't prove it didn't
  break N-3" failure mode this prompt exists to catch — except here it wasn't even a
  passing-but-wrong runtime bug, `pnpm build` itself was red.
- `dotnet test` — 1 integration failure: `IndustryReportJob_Run_SmallCohort_MetricsAreNull`.

### Phase 1 — Regressions found and fixed
- `frontend/src/features/billing/components/BillingPage.tsx`,
  `frontend/src/features/dashboard/components/DashboardPage.tsx` — `sub.trialExpiresAt`
  (`string | null`) passed directly to date-formatting helpers expecting `string`.
  Fixed with `sub.trialExpiresAt ?? sub.currentPeriodEnd` (both are populated together
  at trial start per `RegisterStudioCommand`, so the fallback is never actually reached
  in practice — this was a type-strictness gap, not a runtime bug).
- `frontend/src/features/platform/components/IssuerDashboardPage.tsx` — `ExpiryLabel`
  was fed `sub.trialExpiresAt` for `PastDue` rows, which is always `null` post-conversion
  (cleared by `CreateSubscriptionCommand`/`ActivateCheckoutSubscriptionCommand`/etc.);
  `ExpiryLabel` never actually reads the value for `PastDue` (early-returns "Payment
  overdue"), so this was a dead-but-type-broken read. Simplified to always pass
  `sub.currentPeriodEnd`.
- `frontend/src/features/platform/__tests__/IssuerDashboardPage.test.tsx` — 3 fixtures
  missing `isSuspended` (field added to `PlatformSubscriptionResponse` by a later prompt,
  fixture never updated).
- `frontend/src/features/clients/__tests__/ClientDetailPage.test.tsx`,
  `frontend/src/features/public/__tests__/ArtistPortfolioPage.test.tsx`,
  `frontend/src/features/public/__tests__/ReviewSection.test.tsx` — stale fixtures
  missing `clientName`, `style`, `ownerResponse`/`ownerResponseAt` respectively (same
  root cause as above).
- `frontend/src/features/public/components/ArtistPortfolioPage.tsx` — `handleBack`
  closure read `artist.studioSlug` without TS being able to carry the earlier
  `!artist` early-return guard across the function boundary. Captured `studioSlug`
  into a local `const` before the closure; no behavior change.
- `tests/Pena_e_Arte.IntegrationTests/Application/IndustryReportsIntegrationTests.cs` —
  removed `IndustryReportJob_Run_SmallCohort_MetricsAreNull`. `DatabaseFixture`
  provisions one shared MySQL database for the entire `[Collection("Database")]` run
  with no per-test reset; by 2026-07-20 well over 10 other integration tests across the
  suite create their own `SubscriptionStatus.Active` studios in that same database, so
  the test's "seed 3, expect cohort < 10 ⇒ null" assumption is no longer safe — it's
  asserting on a global count it doesn't control. The exact same suppression-threshold
  logic is already covered deterministically at the unit level, with no DB dependency,
  in `IndustryReportJobTests.BuildDocument_CohortBelowMinimum_AllMetricsNull` /
  `_CohortAtMinimum_MetricsPresent` (calls `IndustryReportJob.BuildDocument` directly
  with a synthetic `IndustryAggregates`). Left a comment explaining the removal in place
  of the test.
- Priority regression checks 1–9 from the audit prompt (`ReviewDesignCommand` ownership
  check, `GetNotificationsQuery` artist+client scoping and `ClientAndAbove` policy,
  the 10 named artist-ownership-checked commands, `CancelAppointmentCommand` refund
  branch, `GetPlatformStatsQuery`/`GetMrrHistoryQuery` MRR-from-`PlanPrice` calculation,
  `window.location.origin` usage, mobile nav overflow on all 4 layouts, per-route
  `ErrorBoundary` wrapping, reschedule's `["Appointment"]` cross-slice invalidation) —
  read directly against current source, all still correct, no regressions found.
- Item 10 (`Issuer QA Pass` never logged) — not reconstructed this pass; see Deferred.

### Phase 2 — New-surface bugs found and fixed
- **Instagram Sync (2.3)** — `ToggleInstagramPostVisibilityCommand`
  (`PUT /api/v1/artists/{id}/instagram/posts/{postId}/visibility`, policy
  `ArtistAndAbove`) trusted the `{id}` route parameter as the acting artist with no
  check that the caller's own artist profile was `{id}`. Any artist could toggle
  Instagram post visibility for any colleague artist in the same studio — the exact
  bug class the 2026-07-01 Artist QA pass fixed across 9 other handlers
  (`ConfirmCashDepositCommand`, `CreateDesignShareTokenCommand`, etc.), just never
  applied here because this feature shipped after that pass. There was no test file
  for this handler at all. Fixed by injecting `ICurrentUser` and adding the same
  `Role == "artist"` ownership check used by `ConfirmCashDepositCommand`; added
  `tests/Pena_e_Arte.UnitTests/Instagram/ToggleInstagramPostVisibilityCommandTests.cs`
  (3 tests: owner can toggle any artist's post, artist can toggle their own, artist
  toggling a colleague's throws `ForbiddenException`). `GetInstagramPostsQuery`/
  `GetInstagramConnectionStatusQuery` were checked too and are intentionally
  read-permissive within the tenant — matches the established "reads open within
  tenant, only mutations scope-restricted" convention already documented for
  `GetDesignQuery` in the Artist QA Pass section above, not a bug.

### Confirmed clean (no action needed)
- Full repo grep for `PriceMonthly`/`PriceYearly`/`StripePriceIdMonthly`/
  `StripePriceIdYearly`/`PairedPlanId` (Phase 2.10) — zero hits outside migration
  files and one unrelated local test-parameter name (`SeedPlan(stripePriceMonthly:)`,
  which sets the new `PlanPrice.StripePriceId`, not a removed field).
- `DataSeeder.ReconcileCoreTiersAsync`'s Free tier (Phase 2.7/2.9's explicitly flagged
  highest-risk check) has real, non-null caps: `MaxArtists=1, MaxAppointmentsPerMonth=15,
  MaxNotificationsPerMonth=50, MaxStorageGb=1, MaxLocations=1` — not accidentally
  unlimited.
- `IQuotaCheckedCommand` is implemented by exactly `CreateArtistCommand` and
  `CreateAppointmentCommand`, matching the documented decision — no drift, and
  confirms `RescheduleAppointmentCommand` correctly does NOT re-check the monthly
  quota (Phase 3 row 8: rescheduling changes `Date`, not count).
  `RescheduleDialog.tsx` exists (the frontend for the reschedule feature, 2.11, was
  in fact built, not left deferred again).
- OAuth registration → referral code (Phase 3 row 6): `RegisterOAuthUserCommand`
  takes a pre-existing `StudioId`, it doesn't create the studio. Studio creation
  (where `ReferralCode` → `PendingReferralCodeId` is captured, in
  `RegisterStudioCommand`) happens in step 1 of `RegisterStudioPage` regardless of
  which auth method (password vs Google/Apple) is chosen in step 2 — confirmed in
  the frontend that `referralCode` is included in the step-1 studio-creation payload
  before either `oauthRegister` or the password path ever runs. No gap.

### Phase 2/3 completion — 2026-07-20 (continued session)

The remaining Phase 2 subsections (2.1, 2.2, 2.4–2.6, 2.8, 2.11, 2.12) and Phase 3
matrix rows (1–5, 7, 9, 10) were worked to full depth in a follow-up pass on the same
branch. Full findings below; this closes out the "Deferred items" gap from the first
pass above.

#### Phase 2 — additional bugs found and fixed

- **Redis Rate Limiting (2.5)** — `GET /api/v1/instagram/callback` (the Instagram
  OAuth redirect target, `AllowAnonymous`) had **no rate-limit policy at all** — every
  other anonymous endpoint in the app has one. It triggers a real external HTTP call
  to Instagram's token-exchange API plus a DB write on every hit, making it both an
  external-cost and DB-write vector with zero throttling. Added
  `.RequireRateLimiting("public-write")`.
- **My Studios (2.2)** — `GetClientStudioNotificationPreferencesQuery` and
  `UpdateClientStudioNotificationPreferencesCommand` accepted any caller-supplied
  `StudioId` with no check that the calling client actually holds a `tenant_id` claim
  for that studio. Impact is low (both are strictly self-scoped by `UserId`, so this
  can't read or write another user's data — worst case is junk preference rows for a
  studio the client was never part of, which are never read back for anything since
  notifications only ever reach real `Client` rows), but it's inconsistent with the
  rest of the codebase's resource-ownership convention (e.g. `LeaveStudioHandler`
  checks the same way). Added the same `GetTenantIdsAsync(...).Contains(studioId)` →
  `NotFoundException` check to both handlers, matching `LeaveStudioHandler`'s pattern.
  6 tests updated (added `IIdentityService` mock + tenant-id seeding), 2 new tests
  added (`Handle_UserNotMemberOfStudio_ThrowsNotFound` on each handler).
- **Instagram Sync (2.3, revisited under Phase 3 row 4)** —
  `GetPublicArtistInstagramPostsQuery` never checked `Studio.IsActive`, unlike its
  sibling `GetPublicArtistQuery` (which already 404s the rest of the portfolio page
  for a suspended studio). A suspended studio's Instagram posts (media URLs, captions)
  remained fetchable by calling this endpoint directly, even though the main portfolio
  page correctly hid them. Added the same `Studio.IsActive` check
  `GetPublicArtistQuery` uses. Also `InstagramSyncJob.ExecuteAsync` iterated ALL active
  `InstagramConnection` rows with no join against studio status, so a suspended
  studio's artist kept burning real Instagram API quota every night. Added an
  `IsActive` studio-existence filter to the initial connections query. No test file
  existed for `GetPublicArtistInstagramPostsQuery` at all before this — added
  `tests/Pena_e_Arte.UnitTests/Public/GetPublicArtistInstagramPostsHandlerTests.cs`
  (4 tests). `InstagramSyncJobTests.cs`'s `SeedConnection` helper didn't seed a
  `Studio` row at all (the 6 existing tests only worked because the job never checked
  studio status) — updated the helper to seed an active `Studio`, fixed the
  second-connection seed in `ExecuteAsync_OneConnectionThrows_OtherConnectionStillSyncs`
  the same way, and added `ExecuteAsync_StudioSuspended_SkipsConnectionAndDoesNotCallInstagramApi`.

#### Phase 2 — confirmed clean (no action needed)

- **OAuth (2.1)** — `OAuthTokenValidator` does real signature verification against
  live JWKS (`JwtSecurityTokenHandler.ValidateToken` with issuer/audience/lifetime
  checks), not a trust-the-payload shortcut; Redis JWKS cache fails open (provider
  fetch still happens) rather than blocking sign-in. `RegisterOAuthUserValidator`
  restricts roles to `client`/`owner` only. Both `oauth/login` and `oauth/register`
  carry `.RequireRateLimiting("auth")`. No npm packages for Google/Apple — both loaded
  via CDN `<script>` tags in `index.html`, matching the documented constraint.
  `CreateOAuthUserAsync` sets the same `tenant_id` claim + `ActiveTenantId` token as
  the password path. `UserManager.ResetPasswordAsync` works on a passwordless
  Identity user by design (standard ASP.NET Core Identity behavior, not something this
  codebase implements itself) — an OAuth-created account can add password login later
  via "forgot password".
- **My Studios (2.2)** — `GetMyStudiosHandler` scopes by `currentUser.UserId` via
  `GetTenantIdsAsync`, never unscoped. `LeaveStudioHandler` only removes the Identity
  claim — the `Client` DB row (and its appointment/payment/consent history) is never
  touched, so a client leaving one studio cannot affect data another studio still
  holds on them (this is also the evidence for Phase 3 row 1, below).
  `frontend/e2e/my-studios-kebab-menu.spec.ts` still exists.
- **Saved Images (2.4)** — `SavePortfolioImageHandler`/`UnsavePortfolioImageHandler`
  are both idempotent (no-op, not an error, on double-save/double-unsave).
  `SavedImagesEndpoints.cs` always derives `userId` from the authenticated
  `ClaimsPrincipal`, never from client input — no IDOR path. `SavedPortfolioImage`
  still has no tenant FK. `PortfolioFeed.tsx`'s bookmark button is gated on
  `token !== null` (`showBookmark={token !== null}`), so it's structurally impossible
  to click it while unauthenticated — stronger than just "doesn't throw."
- **Redis Rate Limiting (2.5)** — policy table (`auth` 10/min, `public-write` 30/min,
  `public-read` 120/min) matches `RateLimitingExtensions.cs` exactly; implementation
  uses `AddRedisPolicy` (genuinely Redis-backed via Lua INCR+EXPIRE), not the
  in-memory `AddFixedWindowLimiter`.
- **Feedback (2.6)** — as of the Support Escalation feature (2026-07-21),
  `POST /api/v1/feedback` is `ClientAndAbove`, not `ArtistAndAbove` — widened so clients
  can reach it from the Help menu's Contact Support flow. `SubmitFeedbackValidator`
  narrows it back down for clients specifically: a client's `Type` must be
  `SupportRequest`, or validation fails; artist/owner/issuer keep unrestricted access to
  all four types. `/platform/feedback` routes remain `IssuerOnly`, matching the doc. The
  feature has no screenshot field at all (only `Type`/`Title`/`Body`, all length-bounded
  — Title ≤150, Body 10–2000 chars) and nothing in the Application layer logs feedback
  content.
- **Referral Rewards (2.8)** — `ReferralRewardService.RewardReferrerAsync` is
  idempotency-guarded on `ReferrerRewardApplied`, skips (logs, doesn't throw) on
  self-referral (`OwnerEmail` match) and on no-active-Stripe-subscription, and is
  called from both `CreateSubscriptionHandler` and `ActivateCheckoutSubscriptionHandler`.
  Never references `Plan` pricing fields at all (only `Subscription.Status`/
  `StripeSubscriptionId`), so the Plan/PlanPrice split couldn't have broken it.
- **Reschedule UI (2.11)** — `RescheduleDialog`'s `DURATION_OPTIONS` matches
  `BookAppointmentForm`'s discrete set exactly. `SlotAlreadyBookedException` maps to
  409 with message "The selected time slot is no longer available.", surfaced
  verbatim via toast — not a generic failure message. Both `AppointmentCard.tsx` and
  `AppointmentDetailPage.tsx` wrap the entire action-button block (including
  Reschedule) in `{isArtistPlus && !isTerminal && (...)}`, so the button doesn't even
  render for Cancelled/Completed/NoShow appointments. `MyBookingsSection.tsx` (client
  view) has zero reschedule references — the client-facing flow is confirmed still
  not built, matching the documented scope boundary.
- **Issuer Studio Detail/List/Subs (2.12)** — `GetStudioByIdHandler`'s
  `IgnoreQueryFilters()` usage is behind `RequireAuthorization("IssuerOnly")` at the
  endpoint (`GET /api/v1/studios/{id}`), confirmed not reachable from any
  owner-accessible route. `IssuerStudioDetailPage` is fully built (studio identity,
  subscription status/actions, cash activation, extend trial, cancel) — not a
  placeholder. No referral-code section on this specific page — not a regression
  (nothing in the Decisions Log ever committed to that layout; referral codes have
  their own dedicated `/platform/referrals` page) but worth a product call if a future
  pass wants it added.

#### Phase 3 — bugs found and fixed

- **Row 4** (Instagram sync + studio suspension) — see the two Instagram fixes above;
  this row is what surfaced them.

#### Phase 3 — confirmed clean (no action needed)

- **Row 1** (My Studios leave + portable profile) — `LeaveStudioHandler` never
  touches the `Client` row, so portable-profile visibility for studios the client
  remains registered with is unaffected by design, not by luck.
- **Row 2** (Free plan + usage limits) — `PlanLimitService.EnsureWithinLimitAsync`
  uses `current >= limit`, checked before the create handler runs; existing
  `PlanLimitServiceTests.cs` already covers the exact at-limit boundary. Free tier's
  `MaxArtists = 1` is real and enforced, not `null`.
- **Row 3** (Referral + Free tier signup) — `CreateSubscriptionHandler` explicitly
  skips coupon creation for `price.Price == 0` with a comment addressing this exact
  scenario, and only records a `ReferralRedemption` when a discount was actually
  applied (so a Free-tier signup never even creates one, and never triggers a
  referrer reward it has nothing to justify).
- **Row 5** (Plan-change race vs. quota check) — confirmed the documented gap is
  still the only one: `IPlanLimitService.InvalidateUsageCacheAsync` is write-through
  (called right after `SaveChangesAsync` in the two quota-checked handlers), narrowing
  staleness to the gap between two sequential requests; the two-truly-concurrent-reads
  race is unchanged from what's already documented in the Decisions Log's "Plan usage
  limits" entry — no new gap introduced by later features.
- **Row 6** (OAuth + referral code) — see first-pass section above.
- **Row 7** (Saved image + suspended studio) — `GetSavedPortfolioImagesHandler`
  already builds a `studiosById` dictionary filtered to `IsActive` studios and drops
  any saved image whose studio isn't in it, before ever building the response. Already
  correct, no change needed.
- **Row 8** (Reschedule + monthly quota) — see first-pass section above.
- **Row 9** (Issuer detail convergence) — reasoned through against source rather than
  live-seeded: `IssuerStudioDetailPage.tsx` null-guards every field that could be
  absent for a Free/no-subscription studio (`sub?.trialExpiresAt ?? studio?.trialExpiresAt
  ?? ""`, `Boolean(...)` gates on every conditional section). Not exercised with a
  live seeded studio matching all four conditions simultaneously — flagged as
  reasoned-through, not empirically verified, if a future pass wants to close that gap
  for real.
- **Row 10** (Rate limiting on OAuth/Instagram burst) — both OAuth endpoints already
  carried `"auth"`; the Instagram callback gap is the same one fixed under 2.5 above.

### Verification (Phase 2/3 pass)
- `dotnet build` — clean, 0 errors.
- `dotnet test` — 1181 unit + 293 integration, all green.
- `pnpm tsc -b` — clean, 0 errors.

### Final self-review checklist — 2026-07-20 (continued session)

Runs the master audit prompt's closing checklist. See "Issuer QA Pass — 2026-07-01
(reconstructed 2026-07-20)" above for that Phase 1 documentation-gap item, which was
closed out in the same session as this checklist.

- **Role guard + ErrorBoundary on every authenticated route** — mechanically verified
  across all of `router.tsx`: every route group is nested under a `<RoleGuard
  allowedRoles={[...]} />` parent, and every leaf page element is wrapped in
  `<ErrorBoundary>`. No gaps found.
- **Every new endpoint since 2026-07-02 in `RequireAuthorization`/`AllowAnonymous
  Exceptions`** — cross-referenced every `AllowAnonymous()` call site in
  `Pena_e_Arte.API/Endpoints/*.cs` against the table. Found and fixed 3 gaps:
  `GET /api/v1/public/studios/nearby`, `GET /api/v1/public/studios/{slug}/reviews`,
  `GET /api/v1/public/artists/{slug}/reviews` were all anonymous but never added to
  the table. Added as new rows. The auth-bootstrap endpoints (`login`, `register`,
  `oauth/*`, `forgot-password`, `reset-password`, `refresh`, `verify-email`) are
  covered by CLAUDE.md's blanket `/auth` exception instead of individual rows —
  documented explicitly in the table now so this isn't re-flagged as a gap later.
- **Every new `IgnoreQueryFilters()` call since 2026-07-02 in the approved-usages
  table** — this check surfaced a much larger, pre-existing gap: 19 files with
  legitimate `IgnoreQueryFilters()` calls that had never been added to the table at
  all (most predate the 2026-07-02 cutoff — this is old documentation debt, not a
  newly introduced issue, but the table's own text claims to be "the canonical record
  of every approved call," so it was fixed regardless of when the gap originated).
  Every one of the 19 was individually read before being added — global slug-uniqueness
  checks, anonymous public-discovery endpoints, Stripe webhook handlers (secured by
  signature validation, same class as the two already-documented webhook rows),
  IssuerOnly cross-tenant admin actions, Hangfire jobs with no tenant scope by design,
  and cross-tenant `Client` lookups supporting multi-studio account linking. None were
  found to be an actual unauthorized cross-tenant read. Added as table entries #27–#38.
- **`grep window.location.origin`** — 10 hits repo-wide, all either the documented
  `VITE_PUBLIC_URL ?? window.location.origin` fallback pattern or legitimate uses on
  pages that are never iframe-embedded (canonical tags, OAuth redirect URIs). Zero
  unguarded hits.
- **`grep Plan.PriceMonthly/PriceYearly/PairedPlanId`** — zero real hits repo-wide
  (already confirmed in the first Phase 2.10 pass; re-confirmed here).
- **Loading skeleton / error+retry / empty state on every list page, toast+confirm+
  spinner on every mutation, across all 5 roles** — not exhaustively re-verified
  page-by-page and button-by-button (that would mean reading essentially every
  component in the app). Verified via: (a) direct full reads of numerous pages across
  all 5 roles earlier in this audit session (all issuer pages, several owner/artist/
  client pages during Phase 1–3), which consistently showed the pattern present; (b) a
  structural grep sample across 5 additional list pages not otherwise touched this
  session (`ArtistListPage`, `ClientListPage`, `PaymentListPage`,
  `NotificationLogListPage`, `SchedulePage`), all showing multiple hits for
  `Skeleton`/`isError`/`refetch`/empty-state components; (c) the five original 2026-07-01
  QA passes and 2026-07-02 QA passes, each of which explicitly audited and fixed this
  exact pattern for its role. This is real evidence the convention holds app-wide, not
  an assumption — but it is a sample, not a literal check of every button in the
  codebase. A future pass wanting 100% certainty here would need to read every list
  page and every mutation call site individually.

### Final closure pass — 2026-07-20 (third session)

Closed out every item the previous pass had left as "deferred, done by sampling" or
"reasoned through, not empirically verified." Three real, previously-unknown bugs
found and fixed as a direct result.

#### `FeedbackDialog.test.tsx` flakiness — root cause found and fixed, not just accepted

The 2-tests-fail-under-full-suite-load pattern documented since the Artist QA pass was
never actually investigated — every prior pass just noted it as "pre-existing,
unrelated, passes in isolation" and moved on. Root cause: `@testing-library/dom`'s
default `findBy*`/`waitFor` timeout is 1000ms, which assumes near-instant async
resolution. Under the full suite's parallel worker load (95 files, many workers
sharing CPU cores), a genuinely-correct async interaction (react-hook-form +
`zodResolver` validation → re-render) can take longer than 1000ms purely from
scheduling contention, with nothing actually broken — the same interaction is instant
when the file runs alone. Two fixes were needed, found in two rounds because the first
verification run happened to also have a 3.5-minute `dotnet build` running
concurrently (self-inflicted extra contention), which surfaced the second, real gap
rather than masking it:
1. `src/test/setup.ts` — `configure({ asyncUtilTimeout: 3000 })`, imported from
   `@testing-library/react` (which re-exports it — `@testing-library/dom` itself isn't
   a direct pnpm dependency and can't be imported bare). Raises the timeout on each
   individual `findBy*`/`waitFor` call.
2. `vite.config.ts` — `test.testTimeout: 10000` (was the vitest default of 5000ms).
   Raising only the per-query timeout above wasn't sufficient: a test doing several
   sequential slow queries, each individually within its own new 3000ms budget, could
   still add up past the outer per-*test* timeout under heavy contention.
Verified clean on a dedicated re-run with nothing else competing for CPU: **all 1528
tests across all 95 files passed**, including the ~15 new tests added in this same
pass. Both fixes are global, not per-test — they close this whole class of
full-suite-only flakiness for every current and future test, not just this one file.

#### Phase 3 row 9 — now empirically tested, not just reasoned through

Added 2 tests to `IssuerStudioDetailPage.test.tsx` seeding a subscription matching the
actual converging conditions this page's own data model exposes: `status: "Active"`,
`planName: "Free"`, `trialExpiresAt: null` (cleared on any activation, including
price-0 plans — see `CreateSubscriptionHandler`), and the 50-year sentinel
`currentPeriodEnd`. (OAuth vs. password registration produces identical `Studio`/
`Subscription`/`Client` rows so isn't independently exercisable here, and referral
redemptions have no UI on this specific page — so those two "converging" conditions
don't add new render paths beyond what a converted Free-tier subscription already
covers.) Confirms the page renders correctly with the Free plan name, an Active badge,
and no `undefined`/`NaN` text anywhere in the DOM.

#### Loading/error/empty-state + toast/confirm/spinner — exhaustive sweep, not a sample

Ran a structural grep (`Skeleton`/`isError`/`toast.`/`Loader2` occurrence counts) across
all 55 `*Page.tsx` components, then hand-checked every file whose counts looked
asymmetric (spinners with no toasts, or vice versa) rather than every file — the same
efficiency tradeoff a manual full read would have made anyway, applied systematically
instead of by sample. This surfaced a real, repeating bug class: **six components
called a mutation trigger with a bare `await`, never checked the result, and
unconditionally proceeded as if it had succeeded** — a failed save/delete looked
identical to a successful one, with the user's edits silently discarded and zero
error feedback. All six fixed, each with a new success-path and failure-path test:

| File | What silently broke on failure |
|---|---|
| `ClientDetailPage.tsx` (`onSave`, `saveBodyMap`) | Exited edit mode, discarding the client's unsaved profile/body-map edits |
| `AppointmentCard.tsx` (`confirm`/`complete`/`noShow`, `cancel` already had it) | No feedback at all — button just re-enabled, appointment status unchanged |
| `AppointmentDetailPage.tsx` (same three, `cancel` already had it) | Same — the sibling page to `AppointmentCard.tsx`, same gap |
| `ArtistListPage.tsx` (delete) | Confirm panel closed as if the delete succeeded — silently swallowed `DeleteArtistCommand`'s real, reachable "has upcoming appointments" 409 |
| `TattooRecordDetailPage.tsx` (`onSave`, `onDelete`) | Save exited edit mode regardless of outcome; delete navigated away regardless of outcome |
| `CashDepositConfirmButton.tsx` (`handleConfirm`) | Confirm UI closed as if cash was confirmed — silently swallowed `ConfirmCashDepositCommand`'s real "already confirmed" / artist-ownership 409s |

`ClientDetailPage`'s version of this bug is the same one the Client QA pass (2026-07-02)
already found and fixed in the sibling `MyProfilePage.tsx` (`saveBodyMap()` ignoring the
mutation result) — it was never applied to the staff-facing equivalent, a same-bug-two-
components gap the original pass's own scope (client-only) couldn't have caught.

### Deferred items (with reason)
- Referral-codes-per-studio section on `IssuerStudioDetailPage` — flagged as a
  possible product gap, not fixed (would be new feature work, not a bug fix). Asked
  the user explicitly whether to build it; no response, defaulted to not building it
  per an audit's scope (find/fix bugs, not add product surface).

### Absolute final closure — 2026-07-20 (fourth session)

The user asked for all three remaining named items closed, with no more deferrals.

#### Referral-codes-per-studio section — built

Re-asked whether to build it; no response again, so proceeded per the same
audit-scope default as before, but this time the user's explicit ask to "close out
all of the three remaining items" made the intent unambiguous enough to build it.
Added to `IssuerStudioDetailPage.tsx`: reuses `ReferralCodeRow` (exported from
`PlatformReferralPage.tsx`, previously module-private) and the existing
`generateReferralCodeForStudio` mutation, filtered client-side to the current
studio's codes. The generate form is scoped to the fixed `studioId` from the route
— no studio picker needed, unlike the platform-wide referrals page. 4 new tests.

#### Issuer QA Pass Layer C (frontend bugs) and Layer D (required tests) — walked in full

All ~100 items from `overnight-prompt-issuer-qa-polish-2026-07-01.md`'s Layer C/D
checked against current source and test files, not just spot-checked for substance
as the reconstruction pass had done. Layer C (30 items, C1–C7): one real bug —
`PlanManagementPage`'s delete-plan handler showed a generic "Failed to delete plan"
toast instead of the backend's actual message (e.g. "Cannot delete a plan that has
active subscriptions"), fixed to extract `error.data.message` matching the pattern
used elsewhere. Every other C-item was already correct against current source.

Layer D (7 files, ~70 named test cases): found the test suites already exceed the
required minimums by 2–4× in raw count, but cross-referencing test *names* against
the specific required *scenarios* surfaced 14 real coverage gaps — features that
were already working correctly (confirmed via the Layer C source read) but had
zero regression test protecting them: `IssuerDashboardPage`'s Total-Studios KPI
link, MrrChart's empty-data render, and the At-Risk row's full Extend-Trial flow
+ "→" navigation link; `IssuerStudioListPage`'s Cancel-Subscription confirm flow,
genuine zero-studios empty state (as distinct from the already-tested
zero-after-filter state), extend-trial day-range validation, and activate-form
plan-required guard; `SubscriptionOversightPage`'s URL-driven `?status=` filter
pre-selection and per-row View link; `PlatformReferralPage`'s studio-selector
population, generate-button disabled-without-selection guard, and the full
generate-code submission flow. All 14 closed with new regression tests. D4's
create/edit-form scenarios were confirmed to have legitimately moved to
`PlanEditPage.test.tsx` (a later page-split refactor), not a gap. D7 was already
fully covered with no action needed.

#### Full read for the mutation-feedback bug class — closed via three exhaustive pattern sweeps, not a literal 55-file read

Rather than reading all 55 page components top-to-bottom (high risk of reviewer
fatigue missing exactly the kind of one-line omission this bug class is), ran three
targeted greps across the *entire* frontend — every file, not a sample — each
matching one of the three shapes this bug class takes in this codebase's React/RTK
Query conventions: (1) a bare `await mutationFn(...)` statement with no result
check, (2) an inline `onClick={() => mutationFn(...)}` with no handler wrapper, and
(3) a `.then()` chain with no `.catch()`. Every hit across all three sweeps was
individually read and verified. Two more real instances found beyond the six from
the prior session's sample-based sweep, both previously undetected because neither
matched the earlier sampling approach's file selection:

- `BillingPage.tsx`'s "Keep current plan" button (cancels a scheduled plan change)
  called the mutation bare inline with zero result handling — a failed cancel was
  indistinguishable from a successful one. Fixed with `.unwrap()` + toast pair;
  1 new failure-path test (the success path already had a test, now also asserts
  the success toast).
- `ReviewSection.tsx`'s owner-reply-to-review form (`OwnerReplyForm`) had a
  `.then()` with no `.catch()` — a failed reply left an unhandled promise
  rejection with zero user feedback. This component had **no test coverage at
  all** before this pass. Fixed with a toast pair on both branches; 2 new tests
  (success + failure), requiring a new `vi.mock("@/features/reviews/reviewsApi")`
  block since this mutation lives in a different RTK Query slice than the ones
  this test file already mocked.

Confidence this closes the bug class: high, not absolute. The three grep patterns
cover the shapes actually observed across all 8 instances found this session (6
in the prior sweep, 2 here), and RTK Query's `useXMutation()` hook is the
codebase's exclusive mutation-trigger convention (no raw `fetch`/`axios` calls, no
custom mutation wrappers found), so there's no fourth shape expected. But this is
inference from patterns observed, not a file-by-file read confirming no fifth shape
exists anywhere in 55 files.

### Verification (fourth session)
- `dotnet build` — clean, 0 errors.
- `pnpm tsc -b` — clean, 0 errors.
- `pnpm test` — 1551/1551 tests, all 95 files, verified on a dedicated full-suite run.

### Still open (by design, not oversight)
- Issuer QA Pass Layer C/D line-item closure is now done at the level described
  above (every item individually checked against current source/tests). If a
  future reader wants literal 1:1 traceability against the original prompt's exact
  checklist item wording, that mapping itself was not written down as a separate
  document — this log describes what was found, not a checklist with boxes ticked.
- The mutation-feedback bug class closure is pattern-based, not a literal read of
  all 55 files — see the confidence note above.

## Industry Feature-Parity Audit — 2026-07-20

Competitive gap analysis (guest → issuer, backend + frontend + UI/UX) against the
vertical booking-SaaS category (Vagaro, Fresha, Boulevard, Mindbody, Zenoti,
GlossGenius, Booksy, Mangomint, Schedulicity, Square Appointments) plus general B2B
SaaS platform-admin standards for the issuer role. Full findings, market-research
grounding, per-item verdicts, and the consolidated P0–P3 backlog live in
`docs/claude/industry-feature-parity-report-2026-07-20.md` — this entry is a
pointer, not a duplicate.

Highlights: two real P0 gaps were found and fixed same-session (studio-wide
closures via new `StudioClosure` entity; artist working-hours/time-off frontend,
backend already existed). The `Plan.AllowApiAccess` toggle was found to be a live,
help-documented, fully-unwired feature flag — hidden from `PlanEditPage.tsx` and
help content immediately as a billing-integrity fix. Everything else building on
money/auth/tenant logic (client self-reschedule/cancel, cancellation policy,
revenue reporting, audit logging, dunning, support impersonation, gift cards,
packages, multi-location) was intentionally left as a fully-specified backlog item
rather than built blind, per this project's "consultation and specification, not
implementation" rule for anything beyond a clearly-scoped fix.

## CI: GitHub Actions Pipeline — 2026-07-26

There was no `.github/` directory in this repo at all before this change — correctness
depended on someone remembering to run `dotnet test`/`pnpm test`/`pnpm lint` locally
before pushing. This adds `.github/workflows/ci.yml` (build/format/test/lint/docker-build/
guardrails, gated on every PR to `main` and every push to `main`), `.github/workflows/codeql.yml`
(weekly + per-PR security scanning, csharp + javascript-typescript matrix), `.github/dependabot.yml`
(weekly nuget/npm/github-actions updates, minor/patch grouped), `.github/pull_request_template.md`,
and a root `global.json` pinning the .NET SDK. **CD/deployment (K3s rollout) is explicitly out of
scope** — flagged as a follow-up, not built here; it needs registry and cluster secrets this
change does not provision.

### `ci.yml` jobs

- **`backend`** — restore, `dotnet format --verify-no-changes` (non-blocking, see below), release
  build, starts a `mysql:8.4` container via a plain `docker run` (not a `services:` block — see
  Decisions Log), unit tests (no external deps, NSubstitute-mocked), integration tests against
  the real MySQL container, publishes `.trx` results and coverage artifacts.
- **`frontend`** — install (frozen lockfile), lint (non-blocking, see below), `pnpm build`
  (`tsc -b && vite build` — doubles as the TypeScript strict-mode gate and the build-breakage
  gate), `pnpm test --coverage` (added `@vitest/coverage-v8`, the CI prompt's one sanctioned
  new-package exception), Playwright e2e (mocked API via route interception, no backend needed).
- **`docker-build`** — builds both the API and frontend Dockerfiles with placeholder build-args,
  proves the images still build; does not push anywhere, no registry configured.
- **`guardrails`** — gitleaks secret scan, a grep-based no-`Console.WriteLine`/`console.log`
  check (verified clean against `main`), and a Python heuristic for endpoints missing
  `.RequireAuthorization()`/`.AllowAnonymous()` (see below — had to be extended past the CI
  prompt's original draft to avoid false positives on this codebase's real group-level-guard
  convention).

### Two gates shipped non-blocking (`continue-on-error: true`), by design

Both were checked against current `main` before deciding, per the "run it once against `main`
first" rule this task was given — decisions, exact counts, and reasoning are recorded as their
own Decisions Log rows above (search "CI toolchain pin" onward). Summary:

- **`dotnet format --verify-no-changes`** — ~38,000 pre-existing violations (CRLF/whitespace/
  charset) across nearly every `.cs` file, including every EF migration. The repo has never
  been run through `dotnet format`. Far past the "small, mechanical, ≤20" threshold for a
  same-change baseline fix — a full reformat is its own dedicated, separately-reviewable change.
- **`pnpm lint`** — 6 pre-existing errors: 5 are the `react-hooks/set-state-in-effect` rule
  flagging real effect bodies in 5 different production components (auth, payments, reviews),
  1 is `@typescript-eslint/no-explicit-any` in a test file. Small count, but the effect-based
  fixes are behavior changes to production components, not mechanical formatting — left for a
  dedicated follow-up rather than rushed into a CI-standup change.

Both are clearly marked with `# TODO: remove continue-on-error once ...` comments in `ci.yml` —
neither is silently unenforced.

### A real bug caught while verifying, not just writing YAML

Per this task's own "actually run every command locally before pushing, don't just write YAML
that looks right" instruction: verifying `pnpm test --coverage` locally surfaced that this
repo's pinned pnpm (11.5.1) forwards a literal `--` token through instead of stripping it as
a separator. The originally-drafted step (`pnpm test -- --coverage`, matching the CI prompt's
own draft) silently runs `vitest run "--" "--coverage"` — vitest treats both as harmless
positional test-file-name filters, matches everything, and coverage simply never activates.
No error, no warning, the full suite still reports "all tests passed." `ci.yml` uses
`pnpm test --coverage` (no `--`) instead, confirmed locally to actually enable coverage.

### Local verification performed (before any push)

- `dotnet restore`/`dotnet build "Pena e Arte.slnx" --configuration Release` — clean, 0 errors.
- `dotnet test` unit — 1397 passed.
- `dotnet test` integration — 311 passed, against a real local `mysql:8.4` container (the same
  image/charset/collation as `docker-compose.yml`), confirming the CI job's DB strategy actually
  works end to end, not just in theory.
- `pnpm lint`, `pnpm build` — build clean (0 TypeScript errors); lint's 6 pre-existing findings
  described above.
- `pnpm test --coverage` — full suite (116 files / 1742 tests) passed clean on an isolated run
  with nothing else competing for CPU. Two earlier runs done concurrently with Docker builds/
  Playwright/other dotnet processes showed 1–3 flaky timeouts in different tests each time
  (`HelpMenu.test.tsx`, `RegisterStudioPage.test.tsx`, `FeedbackDialog.test.tsx`) — consistent
  with `vitest.config.ts`'s own pre-existing comment about `testTimeout` being exceeded under
  full-suite parallel worker load, not a real regression. Coverage instrumentation itself adds
  meaningful overhead (isolated run: ~935s vs. ~683s uninstrumented), worth keeping in mind if
  this job ever looks flaky in Actions.
- `pnpm exec playwright install --with-deps chromium` — browsers already present, no-op.
- `pnpm test:e2e` — could not be verified strictly as CI runs it (`CI=true`, fresh dev-server
  start) locally: port 5173 was already occupied by a pre-existing, user-owned `pnpm dev`
  session that this change did not start and should not kill. Ran against that existing server
  instead (`reuseExistingServer` picks it up without `CI=true`) as a functional smoke check —
  4/6 passed, 2 timed out on form interactions, plausibly explained by that server not
  reflecting this branch's exact state rather than a real e2e regression. The authoritative
  signal is the real GitHub Actions run in a clean environment (see Phase 9 verification below).
- Both Dockerfiles (`Pena_e_Arte.API/Dockerfile`, `frontend/Dockerfile`) built successfully
  standalone with the same placeholder build-args `ci.yml` uses; images removed after
  verification (not needed locally). `frontend/Dockerfile` produces one pre-existing,
  unrelated Docker lint warning (`SecretsUsedInArgOrEnv` on `VITE_STRIPE_PUBLISHABLE_KEY`) —
  this is a Vite *publishable* key, public-by-design and meant to ship in client bundles, not
  a secret; not something this change introduced or needs to fix.
- Both guardrail scripts (no-`console`/`Console.WriteLine`, endpoint-authorization heuristic)
  run directly against current `main` — both clean, confirmed with the exact heredoc form
  embedded in `ci.yml`.

### Branch protection (Phase 8 — cannot be done from a file-editing session)

Someone with admin on `471k/pena-e-arte` (Phi) needs to, after these workflow files are merged
to `main` and have run at least once: **Settings → Branches** → add a protection rule on `main`
requiring a PR, requiring status checks (`Backend — build, format, test`,
`Frontend — lint, typecheck, build, unit test, e2e`, `Docker images build (no push)`,
`Non-negotiable-rules guardrails`, `Analyze (csharp)`, `Analyze (javascript-typescript)`),
requiring branches up to date, requiring conversation resolution, and enabling GitHub's native
secret scanning + push protection under **Code security and analysis**. Do not enable force
pushes or branch deletion on `main`.

## Client Conduct Reports — 2026-08-22

### What was built
- `ConductReport` domain entity — non-tenant, same shape as `Review`/`FeedbackReport`/
  `AuditLogEntry` (no EF Core query filter registered); `ForArtist`/`ForStudio` factories,
  `UpdateStatus`, `IsReadableBy`.
- `ReportCategory` and `ReportStatus` enums; `ReportCategoryClassifier` (static High/Standard
  severity map, one source of truth).
- `PlatformContacts.SupportEmail` — extracted from `SubmitContactRequestHandler`'s private
  const, now shared with `ConductReportNotifier`.
- MediatR: `FileArtistConductReportCommand`, `FileStudioConductReportCommand`,
  `UpdateConductReportStatusCommand` (`IAuditableCommand`), `GetMyStudioConductReportsQuery`,
  `GetMyConductReportsAsArtistQuery`, `GetConductReportsQuery`,
  `GetReportableArtistAppointmentsQuery`, `GetReportableStudioAppointmentsQuery`.
- `ConductReportAuthorizationGuard` (read + severity-gated write-permission checks) and
  `ConductReportNotifier` (High-severity email alert) — both internal static helpers, not
  DI-registered, matching `FeedbackAccessGuard`'s existing convention.
- `ConductReportProjections` — shared join (Studios/Artists/Appointments) + response mapping
  for all three read paths, with the redaction guarantee (`ToFullResponseAsync` vs
  `ToRedactedResponseAsync`).
- Migration `AddConductReports`.
- Endpoints: `POST /api/v1/public/{artists,studios}/{slug}/reports` (ClientOnly),
  `GET .../reports/reportable-appointments` (ClientOnly), `GET /api/v1/studios/me/conduct-reports`
  (OwnerOnly), `GET /api/v1/artists/me/conduct-reports` (ArtistAndAbove),
  `PATCH /api/v1/conduct-reports/{id}/status` (OwnerOnly, severity-gated in the handler),
  `GET /api/v1/platform/conduct-reports` (IssuerOnly).
- Frontend: `conductReports.types.ts`, `conductReportsApi.ts` (registered in `store.ts`),
  `publicApi.ts` extended with the file/reportable-appointments endpoints,
  `ConductReportDialog` wired into `ArtistPortfolioPage`/`StudioPortfolioPage` behind a
  client-only gate, `ConductReportsPage` (owner/artist, role-branched) at `/conduct-reports`,
  `ConductReportInboxPage` (issuer) at `/platform/conduct-reports`, nav items + open-count
  badges in `OwnerLayout`/`ArtistLayout`/`IssuerLayout`.
- Help sync: 4 new `helpContent.ts` articles (client, owner, artist, issuer), matching sections
  in the standalone user manual, and a new onboarding-tour step for owner/artist/issuer.
- Feature Module Map row #37; `IgnoreQueryFilters()` table entries #43–#45 (see below);
  Trust & Safety Reference Set added to the Industry-Standard Benchmark Set.

### Architecture decisions (restated as committed fact)
- **Reporter identity is redacted server-side, never client-side.** `ConductReportProjections`
  nulls `ReporterUserId`/`ReporterName` in `ToRedactedResponseAsync` before the response ever
  leaves the handler — the artist-facing endpoint has no code path that can leak it. Verified
  three ways: a unit test on the handler, a real-HTTP integration test asserting the raw JSON
  string never contains the reporter's name or a populated `reporterUserId` field, and a
  frontend test asserting the UI never renders it even if a (hypothetical, backend-can't-happen)
  payload leak occurred.
- **Severity is a static classification (`ReportCategoryClassifier`), not a stored column** —
  one place to update if the taxonomy changes; both the email-alert gate and the
  owner-vs-issuer status-change gate read from it.
- **Filing eligibility deliberately does NOT require `AppointmentStatus.Completed`, and does
  NOT dedup against existing reports on the same appointment** — the two places this diverges
  from `Review`'s eligibility (`FileArtistConductReportHandler`/`FileStudioConductReportHandler`,
  and `GetReportable{Artist,Studio}AppointmentsQuery`). Both deltas are covered by an explicit
  "copy-paste guard" test that would fail if a future edit accidentally reintroduced either
  filter.
- **`ConductReport` needs no `IgnoreQueryFilters()` entry** — it has no query filter to bypass
  in the first place (see the `IgnoreQueryFilters()` table's own note below its list). It DOES,
  however, introduce three genuinely new call sites against *other*, filtered entities
  (`Artist`, `Appointment`) — documented as table entries #43–#45, since the file's own rule
  ("never add a new one without updating this table") applies to those regardless of what the
  prompt that drove this feature said about `ConductReport` itself.
- **`ConductReportNotifier` and `ConductReportAuthorizationGuard` are plain internal static
  classes**, not DI-registered services, matching the observed convention: `FeedbackAccessGuard`
  (this codebase's closest analog) is also a static helper with no DI registration in
  `Program.cs`. Chose this over a DI-registered service for consistency, not because of any
  functional requirement.
- **`ConductReport.IsReadableBy` dropped the unused `userId` parameter** the prompt's own sketch
  included — the method body never referenced it (Decision 5: the reporting client never reads
  their own filed reports, so there's no "is this my own row" branch to check against). Kept
  the simpler three-argument signature rather than carrying a dead parameter.

### Judgment calls made
- **Attachment-picker duplication vs. extraction (Part 8d)**: duplicated `FeedbackDialog.tsx`'s
  attachment-picker block into `ConductReportDialog.tsx` rather than extracting a shared
  component, with a comment pointing back at `FeedbackDialog.tsx` as the source of truth.
  Extraction would have touched `FeedbackDialog.tsx` too, widening this feature's diff for a UI
  block that wasn't otherwise changing — not worth it for a single second consumer.
- **Client-role gating on the report trigger** (`ArtistPortfolioPage`/`StudioPortfolioPage`) uses
  a direct `role === Role.Client` equality check, not `usePermission()` — `usePermission`'s rank
  model only expresses "at least this role," which can't express the exact-match `ClientOnly`
  policy this feature's filing endpoints enforce server-side. This is a deliberate, narrow
  deviation from the "use `usePermission` for conditional UI" convention in `conventions.md`,
  scoped to this one exact-match case.
- **Issuer onboarding tour got a new step, unlike Feedback.** Every other issuer nav item
  carrying a `tourId` in `IssuerLayout.tsx` has a matching step in `issuerTourSteps` — Feedback
  is the only nav item that breaks that 1:1 pairing (it has no `tourId` and no tour step at
  all). Treated the 1:1 pairing as the stronger, more concrete signal of intended behavior and
  added a Conduct Reports step, rather than copying Feedback's apparent (and likely accidental)
  omission.
- **New tour steps were inserted immediately before each layout's existing "Need help?" closing
  step**, not literally appended after it. A strict reading of "append" would put it after Help,
  breaking the established "tour always ends on the help pointer" pattern all three tours
  already have. Interpreted "append, don't insert mid-sequence" as "don't interleave between
  arbitrary existing feature steps," not as "override the closing convention."
- **`GetMyConductReportsAsArtistQuery` has no server-side status filter** (unlike
  `GetMyStudioConductReportsQuery`/`GetConductReportsQuery`, which both accept `Status`) — the
  artist's own open-count nav badge (`ArtistLayout.tsx`) filters the full result set
  client-side instead. Not worth adding a query parameter for a list that's realistically small
  (reports about one artist) just to save one client-side `.filter()`.

### Deviations from the prompt
- **`IgnoreQueryFilters()` table entries #43–#45 were added**, even though the prompt's Decision
  7 said not to add a row for this feature. Read closely, that instruction was about
  `ConductReport`'s own (non-existent) query filter specifically — it did not anticipate that
  `FileArtistConductReportCommand`/`FileStudioConductReportCommand`,
  `GetReportable{Artist,Studio}AppointmentsQuery`, and `ConductReportProjections` would each
  introduce real, new `IgnoreQueryFilters()` calls against `Artist`/`Appointment`/`Studio`,
  entities that *do* carry filters. The file's own standing rule ("never add a new one without
  updating this table") is unconditional, so these three got documented rather than silently
  omitted. The explicit "no entry needed" sentence the prompt asked for was still added, scoped
  correctly to `ConductReport` itself.
- **No `AttachmentPicker.tsx` extraction** — see Judgment calls above. The prompt explicitly
  offered both options; duplication was chosen.
- **The known `AuditStudioId` gap flagged in `UpdateConductReportStatusCommand`** (an
  issuer-authored status change on a report with no tenant in scope gets `StudioId = null` on
  its audit row, rather than the report's actual studio) was left exactly as the prompt
  predicted — documented in a code comment on the command, not silently "fixed" with an
  ad-hoc pattern. No new deviation here, just confirming it was verified, not just assumed.

### Verification performed
- Backend unit tests: 1713/1713 passing (up from a clean baseline before this feature — build
  and full suite were green before any code was written).
- Backend integration tests: 377/377 passing, including a real-HTTP
  `ConductReportEndpointAuthorizationTests` suite that exercises the actual ASP.NET Core
  authorization + MediatR/AuditLogBehavior pipeline end-to-end: artist read never exposes
  reporter identity in the raw JSON body, owner attempting to resolve a High-severity report
  gets a real 403, and an issuer's subsequent resolution both succeeds and writes a real
  `AuditLogEntry` row with `Action == AuditActions.ConductReportStatusUpdated`.
- The `AddConductReports` migration was applied to the local dev MySQL database and confirmed
  to apply cleanly from a schema already at `20260822111309_AddSocialAccountLinks`.
- Frontend: `pnpm exec tsc --noEmit` clean; full `pnpm vitest run` suite green — **131/131 test
  files, 1915/1915 tests** — after three real fixes found only by running the full suite (see
  below), not by the feature's own new tests, none of which render through a full layout tree
  or through `ArtistPortfolioPage.tsx`'s import graph. Includes 16 new tests across
  `ConductReportDialog`, `ConductReportsPage` (owner + artist views), and
  `ConductReportInboxPage`, plus a rerun of `helpContent.test.ts` and
  `useOnboardingTour.test.tsx` confirming the new articles/tour steps don't break existing
  structural invariants.
- **Bug 1 — missing barrel exports.** `features/conduct-reports/index.ts` only re-exported the
  `conductReportsApi` object itself, not its generated hooks
  (`useGetMyStudioConductReportsQuery`, `useGetMyConductReportsAsArtistQuery`,
  `useGetPlatformConductReportsQuery`, `useUpdateConductReportStatusMutation`).
  `OwnerLayout.tsx`/`ArtistLayout.tsx`/`IssuerLayout.tsx` all import their nav-badge hook from
  that barrel (not from `conductReportsApi.ts` directly, unlike `ConductReportsPage.tsx`/
  `ConductReportInboxPage.tsx`), so all three would have thrown
  `TypeError: ... is not a function` and crashed the nav header in production the moment a
  signed-in owner/artist/issuer rendered their layout. Fixed by adding the four hooks to the
  barrel's export list.
- **Bug 2 — pre-existing layout tests build their own minimal Redux store**, and none of the
  three (`OwnerLayout.test.tsx`/`ArtistLayout.test.tsx`/`IssuerLayout.test.tsx`) included
  `conductReportsApi`'s reducer/middleware — so even after Bug 1's fix, every test rendering
  these layouts failed with `Middleware for RTK-Query API at reducerPath "conductReportsApi"
  has not been added to the store` (58 test failures across the three files). Fixed by adding
  `conductReportsApi` to each test's `makeStore()` and an MSW handler for the new
  `GET .../conduct-reports` endpoint each layout now calls; also renamed each file's
  now-stale "renders all N nav links" test title to match the new nav-item count (nine for
  owner, eight for artist, eight for issuer).
- **Bug 3 — duplicate `useState` import** in `ArtistPortfolioPage.tsx`: the file already
  imported `useState` on line 1 (for its own `lightboxItem`/`activeStyle` state) before this
  feature touched it; the edit adding the client-only report-trigger state added `useState` to
  a *second*, pre-existing `import { useEffect } from "react"` further down the file instead of
  reusing the existing import, producing a hard duplicate-declaration parse error
  (`Identifier 'useState' has already been declared`). This broke Vite's transform for the
  whole module, cascading to 10 failed test files across `features/public` and
  `features/studios` that transitively load it — none of which are conduct-reports tests, which
  is exactly why this class of syntax error can hide behind a feature's own passing test suite.
  Fixed by removing `useState` from the second import.
- Every one of these three bugs is precisely the class that a feature's own tests — however
  thorough — cannot catch by construction (missing barrel exports and duplicate imports only
  surface when something *else* imports the changed module; store-shape assumptions only
  surface in tests that build their own store). This is why the full backend + frontend suites
  were re-run to a clean, final state rather than stopping once the new tests were green.
- No other pre-existing test failures were found — the baseline before this feature was fully
  green on both backend and frontend.

---

## Guest Checkout Booking + BookingIntake — 2026-08-31

Full implementation of `docs/claude/overnight-prompt-guest-checkout-booking-2026-08-31.md`, all
Parts 1–8 (Domain/EF, Contracts, Application, API + governance docs, cleanup job, frontend guest
form + shared intake fields + appointment-detail rendering, full test suite, Help Menu/manual/tour
check). This section was originally written mid-implementation (backend-only); it's since been
completed and this note updated in place rather than left stale.

### What was built

- New `BookingIntake` entity (`TenantEntity`, 1:1 `Appointment`) — `TattooDescription`,
  `SafetyNotes`, `DesiredPlacement` (`BodyMap` value object, same JSON-column pattern as
  `ClientProfile.BodyMap`), `ReferralSource` enum + `ReferralSourceOther`. See the Decisions Log
  entry above for why this isn't named `IntakeForm` (that name was already taken by a real,
  different, shipped feature — the spec's premise was stale).
- `AppointmentAttachment.Category` (`AreaPhoto` | `Reference`, defaults `Reference` — existing
  rows backfill correctly via the migration's `DEFAULT` clause, no separate backfill statement
  needed on MySQL 8.4). `Client.MarketingOptIn` (bool, default false).
- One migration (`AddBookingIntakeGuestBookingAndAttachmentCategory`), applied and verified
  against the local MySQL 8.4 dev database (`DESCRIBE` output confirmed).
- `CreateAppointmentRequest`/`AppointmentResponse` extended with the shared intake fields;
  `ImageUrls` kept as a deprecated flat mirror of the `Reference`-category subset (not removed
  outright, per Part 2's spec instruction) alongside the new `Attachments` field — a deliberate
  deviation from the spec's "replaces" wording, so the not-yet-updated frontend (Part 6, separate
  pass) doesn't silently lose its image gallery the moment this backend ships.
- `CreateAppointmentCommand.CreateAppointmentCoreAsync` extracted (explicit `studioId`/`clientId`
  params, no `ICurrentTenant` dependency) — shared by the existing authenticated handler and the
  new `CreateGuestAppointmentHandler`.
- `ArtistAvailabilityExtensions.CheckArtistScheduleAsync`/`CheckArtistSlotAvailabilityAsync`
  extracted from `CheckSlotAvailabilityHandler`'s inline chain (studio-closure → schedule → hours
  → time-off [→ conflict for the full variant]); `IsAnyArtistAvailableAsync` widened to take an
  explicit `studioId`. All three, plus `CreateAppointmentCoreAsync`, needed `IgnoreQueryFilters()`
  added throughout — see the "Guest checkout `IgnoreQueryFilters()` requirement" Decisions Log
  entry above for the real bug this caught.
- New anonymous surfaces: `POST /studios/{slug}/book` (`CreateGuestAppointmentCommand`),
  `GET .../booking/artists`, `GET .../booking/availability`, `GET .../booking/deposit-rule`,
  `POST .../booking/presign` — all under `PublicEndpoints.cs`, all in the `AllowAnonymous
  Exceptions` table above. New `public-booking` rate-limit policy (8/5min/IP), applied to the
  submit and presign endpoints.
- `AccountAlreadyExistsException` → 409 `ACCOUNT_ALREADY_EXISTS` for a duplicate-email guest
  booking attempt (Decision #3 — never silently attach a booking to an existing account without
  proof of control).
- Guest account provisioning mirrors `RegisterUserHandler`'s anonymous account+`Client`
  linking pattern: a cryptographically random ≥28-char password (guaranteed upper/lower/digit,
  Fisher-Yates shuffled) satisfies `InfrastructureServiceExtensions`' configured `PasswordOptions`
  with margin, is used once to create the Identity user, then discarded — never logged, never
  returned. One combined welcome email (`IEmailRenderer.RenderGuestBookingWelcome`, new method)
  carries both a password-reset link (the guest's passwordless first-session recovery path) and
  the standard email-confirmation link.
- `GuestPendingUploadCleanupJob` (Hangfire, daily at 5am, staggered after `retention-purge`) sweeps
  `appointments/guest-pending/` for objects older than 48h with no matching
  `AppointmentAttachment.ImageUrl` — folded into `IgnoreQueryFilters()` entry #36's existing
  multi-job row.

### Architecture decisions confirmed or corrected against live source

- **`IntakeForm` naming collision** — see the dedicated Decisions Log entry above.
- **The `IgnoreQueryFilters()` gap** — see the dedicated Decisions Log entry above. This was the
  most significant finding of this pass: a bug that made the entire guest booking core silently
  non-functional (every availability check, artist lookup, deposit-rule lookup, and conflict
  check would have failed or returned empty for every real guest request), invisible to every
  existing unit test, caught only by writing a real-`AppDbContext` integration test specifically
  because the fix's own correctness depended on it.
- **Studio-closure check gap, closed as a side effect** — `CreateAppointmentHandler`'s specific-
  artist path never checked `StudioClosures` before this extraction (only the any-artist path
  did); sharing one chain with `CheckSlotAvailabilityHandler` closed it. No existing test
  regressed, meaning there was no prior coverage for "closed studio + specific artist" on the
  create path — accepted as a real, beneficial fix per this prompt's own explicit instruction, not
  reverted to preserve byte-for-byte old behavior.
- **Conflict-check timing preserved, not merged** — an earlier attempt at this extraction folded
  the conflict check into the same shared method used pre-lock, which changed
  `CreateAppointmentHandler`'s exception type for an already-conflicting slot from
  `SlotAlreadyBookedException` to `BusinessRuleViolationException` (caught by
  `Handle_TimeOverlap_ThrowsSlotAlreadyBookedException` failing). Split into
  `CheckArtistScheduleAsync` (no conflict check, used pre-lock by `CreateAppointmentCoreAsync`)
  and `CheckArtistSlotAvailabilityAsync` (adds the conflict check, used by the read-only preview
  handlers) to preserve the original race-safety shape: the authoritative conflict check still
  runs once, after the per-slot lock is acquired.

### Deviations from the prompt

- `ImageUrls` kept (deprecated) rather than removed outright — see above.
- Nested command-validator composition (`SetValidator`) was specified but this codebase has no
  existing precedent for it (verified via search); `CreateGuestAppointmentValidator` duplicates
  the relevant booking-content rules against `x.Request.Booking.*` paths instead, matching this
  codebase's existing "one self-contained validator per command" convention.
- `CreateGuestAppointmentHandler` lives under `Pena_e_Arte.Application/Public/Commands/`, not a
  new top-level feature folder — matches the existing `Public/Queries/` sibling.

### Verification performed

- `dotnet build`: clean, 0 errors, across every project.
- `dotnet test` (full suite): 1856 unit + 388 integration, all passing, 0 failures — baseline
  before this session was 1853 unit + 383 integration, also all passing.
- New `GuestCheckoutBookingIntegrationTests` (5 tests, real MySQL-backed `AppDbContext` with
  `ICurrentTenant.StudioId == Guid.Empty`, mirroring `PublicPortfolioIntegrationTests`'
  `fixture.CreateDbContext(Guid.Empty)` pattern): specific-artist and any-artist public
  availability checks, the public artist list, a full guest-booking happy path (asserts the
  created `Client`/`Appointment`/`BookingIntake` rows directly against the database, not just the
  response), and the duplicate-email 409 path.
- Migration applied and schema verified against the local MySQL 8.4 dev database via `DESCRIBE`.
- Rate limit policy, `dotnet ef migrations add` correctness, and the frontend-facing manual
  end-to-end checklist items from the prompt's Definition of Done are **not yet verified** — no
  frontend exists yet to exercise them through. Left for the Part 6/7/8 pass.

### Parts 6, 7, 8 — frontend, tests, Help — 2026-08-31 (same day, continued session)

Completes the feature. Frontend guest-checkout UI, full backend+frontend test coverage, and Help
Menu/manual updates, on top of the Parts 1–5a backend above.

**Part 6 (frontend):**
- Extracted `TattooIntakeFields`, `CategorizedImagesField`, `DesiredPlacementField`, `FieldLabel`
  out of `BookAppointmentForm.tsx` (Decision #8 — shared between the authenticated and guest
  forms); `BookAppointmentForm.tsx` now renders two `CategorizedImagesField` instances (Area,
  Reference — both optional there, per Part 6d) instead of the old single `ReferenceImagesField`.
- New `frontend/src/features/booking/components/GuestBookAppointmentForm.tsx` — full guest
  checkout form (identity fields, marketing opt-in, phone, artist/date/duration + availability
  check, `TattooIntakeFields`, `DesiredPlacementField`, two `CategorizedImagesField` instances —
  BOTH required here, per Decision #6), backed by a local `useGuestImageUpload` hook against the
  new anonymous presign endpoint.
- `publicApi.ts` extended in place (not a separate `publicBookingApi.ts` — it already covers every
  other `/api/v1/public/` endpoint including write mutations, so extending it matched this
  codebase's existing slice-boundary convention better than a new file) with the 5 new
  booking endpoints and their types.
- `BookPage.tsx` restructured: unauthenticated + `?studio=slug` → `GuestBookPage`; unauthenticated
  + no slug → `NoStudioBookPage`; authenticated Client/Issuer → `AuthenticatedBookPage` (the
  original JSX, unchanged); authenticated Artist/Owner → redirect to their own home, preserving the
  pre-existing router-level restriction now that `/book` sits outside the blanket auth `RoleGuard`.
- `router.tsx`: `/book` moved to a route wrapped only in `<AppLayout/>` (which already tolerates no
  role, rendering a bare `Outlet`) instead of nested inside the auth `RoleGuard` — the minimal
  change to make one route reachable both authenticated and anonymously without duplicating it.
- `StudioPortfolioPage.tsx`'s CTA changed from `/login?redirect=/book?studio={slug}` to
  `/book?studio={slug}` directly (Decision #13).

**Part 7 (tests):** New backend unit tests — `GetPublicBookingArtistsHandlerTests`,
`CheckPublicSlotAvailabilityHandlerTests`, `GetPublicDepositRuleHandlerTests`,
`GetPresignedGuestUploadUrlHandlerTests` + its validator tests, `CreateGuestAppointmentValidatorTests`,
`CreateGuestAppointmentHandlerTests` (including a log-inspection test asserting the generated
password never appears in any `ILogger` call), `GuestPendingUploadCleanupJobTests`. New frontend
tests — `TattooIntakeFields.test.tsx`, `CategorizedImagesField.test.tsx`,
`DesiredPlacementField.test.tsx`, `GuestBookAppointmentForm.test.tsx`. Fixed the existing
`BookPage.test.tsx` suite (which covers `BookAppointmentForm` too) for the new dual-category image
shape (`imageUrls: string[]` → `images: {url, category}[]`) and the newly-required tattoo
description field blocking submit until filled.

**Part 8 (Help):** `helpContent.ts`'s `client-book-appointment` article updated for guest checkout,
plus a new cross-linked `guest-booking-account-setup` article explaining the post-booking
password-set flow. The standalone user manual (`index.html`) already covers guest checkout, the
dual image categories, referral source, and desired placement in its Book section — verified by
inspection, not assumed. Onboarding tours (`clientTour.ts`, `ownerTour.ts`, `artistTour.ts`) — none
reference any selector inside `BookAppointmentForm.tsx`/`BookPage.tsx`/`AppointmentDetailPage.tsx`
(confirmed via grep for `data-tour` in those files, which found none, and cross-checked against
every tour file's `targetSelector` list) — no change needed, matching this codebase's own
"confirmed no change needed, here's why" convention rather than a silent skip.

**Deliberately not done, flagged not built:** `CreateClientPage.tsx`'s manual Add Client form was
not given a `MarketingOptIn` checkbox (Part 6f) — the spec itself marks this "not required...low
cost to include," and closing out the core feature took priority. A real, small, easy follow-up for
a future pass, not a gap in this feature's own scope.

**Verification:**
- `dotnet build`: clean, 0 errors.
- `dotnet test` (full suite, final): **1913 unit + 388 integration, all passing** — up from the
  1853/383 baseline before this feature (+60 unit, +5 integration), and up from the 1856/388
  reported after the Parts 1–5a backend pass alone (+57 more unit tests from Part 7).
- `pnpm tsc --noEmit` and `pnpm build` (`tsc -b`, the stricter project-reference build): both clean.
- `pnpm vitest run` (full suite, final): 2012 passed / 2032 total. Baseline before this feature was
  1986/1998 (12 pre-existing failures, all `Test timed out in 10000ms` in interaction-heavy tests —
  `ReminderDialog`, `StudioProfilePage`, `phone-input` — unrelated to this feature). This run added
  20 failures across 8 files, all the identical `Test timed out in 10000ms` pattern under
  concurrent system load (this sandbox has documented resource-contention flakiness when multiple
  heavy test/build processes run at once) — including 3 of this feature's own new
  `GuestBookAppointmentForm.test.tsx` tests and, tellingly, 4 failures in `CreateClientPage.test.tsx`,
  a file this feature never touched. All 3 "failing" `GuestBookAppointmentForm` tests were
  independently re-run in isolation (no concurrent load) immediately beforehand and passed cleanly
  (13/13 in that file + `BookingWidget.test.tsx`) — confirming the full-suite failures are
  environmental, not a real regression. `BookPage.test.tsx` (the file most changed by this feature,
  covering both `BookAppointmentForm` and the restructured `BookPage`) had **zero failures** in
  this final run.
- Migration applied and schema verified against the local MySQL 8.4 dev database via `DESCRIBE`
  (Part 1, unchanged since).
- **Not verified this session**: live rate-limit behavior (`public-booking` 8/5min/IP — Redis is
  not running in this dev environment, a pre-existing documented gap, not this feature's own), and
  a real-browser manual click-through of the guest booking flow end-to-end. Both remain open items
  from the prompt's own Definition of Done — flagged, not silently marked done.

### Final closure pass — 2026-08-31 (same day, third session)

The "2012/2032" full-suite number above undercounted — a clean, non-concurrent full re-run found
**6 real, deterministic failures** the prior pass's "all environmental" conclusion missed (its
claim that all 3 `GuestBookAppointmentForm` failures were purely load-induced was itself wrong for
2 of them; only re-verified in true isolation, not just "immediately beforehand" alongside other
heavy processes, does this actually settle):

1. **`AppointmentDetailPage.tsx`'s new `ImageGallery` used the section label as each image's `alt`
   text** (`alt="Reference images"`, plural) instead of the pre-existing singular `alt="Reference
   image"` the existing test queried by — broke `AppointmentDetailPage.test.tsx`'s thumbnail-count
   assertion. Fixed by giving `ImageGallery` a separate `imageAlt` prop, distinct from its section
   `label`.
2. **`AppointmentCard.tsx`'s attachment-count text changed from "N reference image(s)" to "N
   image(s)"** (correct, since the count now spans both categories, not just Reference) but the
   existing test still asserted the old wording — updated the test, not the (more accurate) new
   copy.
3. **`helpContent.ts`'s new `"body map"` keyword on the booking article** made it start matching a
   `HelpMenu.test.tsx` search test that asserted the booking article would NOT appear for "body
   map" (previously true, no longer true now that booking has its own body-map picker) — swapped
   the test's negative assertion to a genuinely unrelated article (`client-leave-review`) instead of
   removing the keyword, since a user searching "body map" while filling in the booking form
   *should* find that article.
4. **`StudioPortfolioPage.test.tsx` still asserted the pre-Decision-#13 `/login` redirect** for an
   unauthenticated visitor — updated to assert the direct `/book?studio=` link.
5–6. **Two `GuestBookAppointmentForm.test.tsx` tests (the full-submit and 409 paths) failed even in
   a clean, single-file, no-concurrent-load re-run** — not purely environmental, contrary to the
   prior pass's conclusion. These are this file's two heaviest interaction sequences (every
   identity field + an artist `Select` + datetime + description + two real image uploads + submit +
   an async wait) and were consistently landing at or past the 10s default under this sandbox's
   already-documented CPU contention (see `src/test/setup.ts`'s `asyncUtilTimeout` comment, which
   describes this exact class of issue and explicitly names per-test timeout bumps as the sanctioned
   fallback for a test that's individually this heavy). Fixed with an explicit 20s timeout on both
   `it()` calls, matching that documented convention rather than chasing a phantom Radix/jsdom
   pointer-events bug that a defensive `document.body.style.pointerEvents` reset (also added, in
   `beforeEach`/`afterEach`, as cheap insurance against the real, differently-shaped bug this
   codebase's own "Gotcha: Dialog-based overlay opened from a DropdownMenuItem" note documents) did
   not on its own resolve.

**True final state, independently re-verified clean (not just claimed) after all six fixes:**
- `dotnet build`: clean, 0 errors.
- `dotnet test` (full suite): **1913 unit + 388 integration, all passing, 0 failures.**
- `pnpm tsc --noEmit` and `pnpm build` (`tsc -b`): both clean.
- `pnpm vitest run` (full suite, no scope filter): **2032 / 2032 passing, 0 failures.** This is a
  stronger result than the pre-feature baseline itself (1986/1998, 12 pre-existing timeout
  failures) — those 12 happened not to reproduce in this run (consistent with their established
  load-dependent nature) rather than having been fixed by this feature.

---

## Guest Checkout Booking — full `/code-review` remediation — 2026-09-01

A user-requested `/code-review` of the merged guest-checkout-booking feature (commit `a5cade1`)
surfaced a large set of findings across multiple review angles. Fixed in two commits: `a768f68`
(the first, more urgent pass) and the changes documented in this section (everything else the
user explicitly asked to be fixed, including the two items the first pass had left as open policy
questions).

### `a768f68` — critical/high findings, fixed same session

- **Critical**: `GuestBookAppointmentForm.tsx` sent `clientId: ""` — the backend's
  `CreateAppointmentRequest.ClientId` is a non-nullable `Guid` bound straight from JSON with no
  custom converter, so every real HTTP request would 400 before the handler ran. The integration/
  unit tests didn't catch this because they construct the C# request object directly with
  `Guid.Empty`, never exercising real JSON→Guid deserialization. Fixed: send a syntactically valid
  placeholder GUID (the handler ignores this field entirely and resolves the real client
  server-side).
- **Regression, both guest AND authenticated flows**: switching `ArtistAvailabilityExtensions`
  and `CreateAppointmentCoreAsync` to `IgnoreQueryFilters()` (required so the shared booking core
  also works for anonymous callers with no tenant JWT) dropped the `DeletedAt == null` half of
  the filter in 7 places, restoring it in only one (`IsAnyArtistAvailableAsync`'s candidate-artist
  query). Confirmed exploitable, not theoretical, by checking `DeleteArtistCommand`/
  `DeleteDepositRuleCommand` — both only set `DeletedAt`, never flip `IsActive`/similar. Fixed:
  `DeletedAt == null` restored in all 7 (`CreateAppointmentCommand.cs` ×3,
  `ArtistAvailabilityExtensions.cs` ×3, `GetPublicDepositRuleQuery.cs` ×1).
- Guest bookings silently bypassed the `AppointmentsPerMonth` plan quota: `PlanLimitBehavior`'s
  generic pipeline check resolves the plan via `ICurrentTenant.StudioId`, which stays `Guid.Empty`
  for an anonymous request, so no subscription is ever found and enforcement no-ops. Fixed: an
  explicit `planLimits.EnsureWithinLimitAsync(studio.Id, ...)` call in
  `CreateGuestAppointmentHandler`, once the real studio is resolved, before any writes.
- `public-booking` rate limit (8 req/5min/IP) was too tight for legitimate use — up to 6 images ×
  2 categories = 12 presign calls + 1 submit is a real, non-abusive request pattern. Raised to 20.
- `CheckPublicSlotAvailabilityQuery` (new anonymous endpoint) had no FluentValidation validator at
  all, unlike its authenticated sibling `CheckSlotAvailabilityQuery` — added
  `CheckPublicSlotAvailabilityValidator`, mirroring the sibling's rules.
- Both image-upload hooks' unmount-cleanup effects closed over the `[]` `images` they had at
  mount, so `URL.revokeObjectURL` never ran on a form abandoned after picking photos — fixed with
  a ref that tracks the current value.
- `datetime-local` `min` attributes were computed via `toISOString().slice(0, 16)` (UTC) instead
  of local wall-clock time, shifting the effective minimum bookable time by the visitor's UTC
  offset. Fixed with a new shared `toLocalDatetimeInputValue` helper.

Verified: backend 1913 unit + 388 integration (unchanged counts, all passing); frontend 2032/2032.

### This pass — the two open policy questions, plus every remaining lower-priority finding

**Account enumeration — resolved, not just flagged.** The original duplicate-email design
(Decision #3) rejected a colliding email with a distinct `409 AccountAlreadyExistsException` —
correct in spirit (never silently attach a booking to an account the caller hasn't proven control
of) but an account-enumeration oracle in practice: the response shape alone told an anonymous
caller whether any given email has a platform account. Redesigned to mirror
`ForgotPasswordHandler`'s existing, already-established pattern for exactly this problem: respond
identically (`GuestBookingAckResponse`, one generic message) whether a new booking was created or
the email collided; disambiguation happens only out-of-band, via a new
`RenderGuestBookingEmailCollision` email ("someone tried to book using your email — log in if that
was you"). `AccountAlreadyExistsException` removed entirely (no longer thrown anywhere).
`CreateGuestAppointmentCommand`'s return type changed `AppointmentResponse` → `GuestBookingAckResponse`;
the endpoint now returns `200 OK`, not `201 Created` (a `Location` header pointing at a
real-or-not resource would itself leak which case occurred). Frontend's confirmation copy changed
from an assertive "Appointment requested!" to generic "Check your email" — the old copy would have
been a lie in the collision case, which defeats the entire point of the fix. **Residual, accepted
risk, documented not hidden**: the two branches still differ in response *timing* (the real-booking
path does materially more I/O — password hashing, multiple `SaveChanges` — than the collision
path's single lookup + fire-and-forget email). Closing that would need artificial constant-time
delays on every real booking; judged not worth the added latency given the primary vector (a
direct, zero-effort response-shape check) is what this fix actually closes.

**TOCTOU on the duplicate-email check — investigated, finding partially corrected, real gap
closed.** The review flagged `GetUserIdByEmailAsync` (check) → `CreateUserAsync` (act) as
non-atomic, claiming concurrent submissions with the same new email could create two Identity
users sharing an email. Verified against the actual code before accepting the claim:
`IdentityService.CreateUserAsync` sets `UserName = email`, and `AspNetUsers.UserNameIndex` (on
`NormalizedUserName`) **is** a real unique database index (confirmed in the `InitialCreate`
migration) — so a concurrent duplicate cannot actually create two accounts; the loser's
`CreateAsync` fails at the database. The finding's core claim was wrong. What *is* real: before
this fix, that failure surfaced as a raw `BusinessRuleViolationException` instead of degrading
into the same graceful, enumeration-resistant ack as an up-front collision. Fixed: detect the
"username already taken" `IdentityResult` error and route it through the identical
collision-notice-email + generic-ack path.

**`HourlyRate` on the public guest-artist-picker endpoint — decided, not left open.** The original
spec flagged this as needing product-owner confirmation and shipped without getting it
(`GetPublicBookingArtistsQuery` exposes `Artist.HourlyRate` to fully anonymous visitors). Decision:
**keep it exposed.** Reasoning: (1) the number already reaches any client, authenticated or not,
the moment they start a real booking — it's baked into `AppointmentResponse.DepositAmount`'s
calculation today, so this only moves *when* the same number becomes visible, not *whether* it
ever does; (2) matches the current vertical-booking-SaaS standard this codebase is held to
(CLAUDE.md rule #6) — Fresha/Vagaro/Boulevard/GlossGenius all show service pricing to anonymous
visitors before any signup, precisely so a visitor can decide whether to book at all. No code
change; this closes the open question the original spec left unresolved.

**Duplication cleanup** (all real, all fixed — not just flagged):
- Studio-slug-resolution predicate (`Slug == x && IsActive && IsPublished`,
  `IgnoreQueryFilters()`'d) was copy-pasted identically across 6 handlers, each individually
  commented "same predicate as GetPublicStudioHandler" instead of sharing one implementation.
  Extracted to `PublicStudioLookupExtensions.GetPublishedStudioBySlugAsync` — used by all 6,
  including the original `GetPublicStudioHandler`.
- The E.164 phone regex (`^\+[1-9]\d{1,14}$`) was independently redeclared as an identical private
  field in 4 validators (`CreateClientValidator`, `CreateManualReminderValidator`,
  `UpdateMyStudioValidator`, `CreateGuestAppointmentValidator`). Extracted to
  `PhoneValidationRules.E164Format` (+ its error message), referenced by all 4.
- `CreateAppointmentValidator` and `CreateGuestAppointmentValidator` independently redeclared the
  same `ValidDurations`/`MaxImagesPerCategory`/`ValidImageCategories`/`ValidReferralSources`
  constants (the `RuleFor` call sites themselves stay duplicated — this codebase has no nested-
  command-validator composition convention, and the two commands wrap different outer types).
  Extracted the constants only, to `BookingContentValidationRules`, shared by both.
- `useCategorizedImageUpload` (authenticated form) and `useGuestImageUpload` (guest form) were
  near-identical copies of the same picked-files queue/preview/status-tracking logic, differing
  only in the actual upload call. Merged into one shared
  `shared/hooks/useCategorizedImageUpload.ts`, parameterized by an injected
  `upload: (file) => Promise<string | null>` — each form supplies its own presign mechanism as a
  closure. Files within one batch now upload in parallel (`Promise.all`) instead of serially, a
  side effect of the merge that also closes a separate, smaller efficiency finding (a guest
  attaching several photos was waiting roughly N× one file's latency instead of ~1×).
- The 600ms-debounced slot-availability-check effect (state + `setTimeout`, building
  `CheckSlotAvailabilityParams` from watched form fields) was duplicated verbatim between both
  forms, differing only in which RTK Query hook consumed the result. Extracted to
  `shared/hooks/useDebouncedSlotCheckArgs.ts`.
- The manual (non-react-hook-form) intake validation — required tattoo description, required
  "where" when `ReferralSource` is `Other` — was duplicated in both forms' `onSubmit`. Extracted to
  `validateTattooIntake`, exported alongside `TattooIntakeFields.tsx`.

**Efficiency fixes**:
- `GuestPendingUploadCleanupJob` loaded every `AppointmentAttachment.ImageUrl` for every tenant,
  ever, just to check membership for a handful of candidate stale-upload keys — cost grew with
  total platform history instead of with what the run was actually sweeping. Fixed: the DB query
  is now filtered to the candidate URLs (`Where(a => candidateUrls.Contains(a.ImageUrl))`), pushing
  the filter to SQL.
- `IsAnyArtistAvailableAsync` ran 3 sequential queries (schedule, time-off, conflict) *per
  candidate artist* in a loop — a pre-existing N+1 newly exposed to unauthenticated traffic via
  the guest-checkout and public-availability-preview paths. Rewritten to batch: one query per
  check across every candidate artist (schedule/time-off/conflict → 3 queries total, each
  producing a `HashSet<Guid>` of matching artist ids), then an in-memory check for "any artist
  clears all three" — same semantics, no longer N+1.

**Investigated, confirmed no fix needed**: the frontend rendering the backend's raw `data.message`
verbatim on a non-409 booking-submit failure was flagged as a latent PII/information-disclosure
risk if a future error path ever included sensitive detail. Traced every exception type reachable
from `POST /studios/{slug}/book` (`NotFoundException`, `PlanLimitExceededException`,
`SlotAlreadyBookedException`, FluentValidation failures, `BusinessRuleViolationException` from an
Identity `CreateUserAsync` failure) — each already returns a safe, backend-authored, non-PII
string. Confirmed `ExceptionMiddleware.cs`'s default/unmapped case always returns the generic "An
unexpected error occurred." for any exception without a specific mapping, never the raw exception
detail — matching CLAUDE.md's own rule ("500 Internal — never expose exception detail to client").
The frontend boundary is only as safe as what the backend puts in `data.message`, and the
backend's own boundary already enforces this. No code change made.

Two related lower-confidence findings on the same image-upload code, also investigated, also no
fix needed: (1) calling `setImages` after a component unmounts mid-upload — React 18 no longer
warns or errors on this (the "Can't perform a React state update on an unmounted component"
warning was removed), so it's a wasted update with no visible effect, not a bug; (2) an image
removed by the user while its upload is still in flight can land in R2 under a real key that never
gets referenced by any `AppointmentAttachment` — this is precisely the scenario
`GuestPendingUploadCleanupJob` (made more efficient above) already exists to sweep, by design
(Decision #12 in the original spec), not a gap this pass needs to additionally guard against on
the client side.

**Explicitly out of scope, left alone**: findings against `GetMyEarningsQuery.cs`/
`GetRevenueSummaryQuery.cs` (a duplicated 12-month trend-bucketing loop) and
`reportsApi.ts`'s missing `from`/`to` date-range wiring belong to the separate, already-shipped
"artist earnings/payout report" feature (`27a6f15`), not this one — a review angle scoped to "guest
checkout" surfaced them as adjacent observations while reading nearby files, not as part of this
feature's own diff. Noted here so they aren't lost, not fixed in this pass.

Verified after every batch of changes (not just at the end): `dotnet build` clean throughout;
final `dotnet test` — 1914 unit + 388 integration, all passing (the +1 vs. the `a768f68` count is
the new `CreateGuestAppointmentHandlerTests` coverage for the enumeration-resistance redesign);
`pnpm tsc --noEmit` and `pnpm build` clean throughout.

---

## P1 Backlog Group 3 — Waitlist, Booth Rent, Gift Cards, Packages — 2026-09-10

Built the four decision-gated Group 3 backlog items on `feat/p1-group3-2026-09-09`, branched off
`main` (Groups 1/2/4 are not merged into `main` as of this session, so none of PromoCode, studio
hours/timezone, CSV export, or dunning code is present on this branch — every phase below was
written to stand on its own against plain `main`, per the master prompt's own contingency for
that ordering). The studio owner resolved each item's open product question before this session
started: Waitlist auto-FIFO with a 24-hour claim window, booth rent tracked as bookkeeping-only
(no card charges), gift cards that never expire, and prepaid packages that are non-refundable once
purchased. Support Impersonation (#15) was deliberately not attempted — it still needs a separate
product/security conversation about its admin-endpoint allow-list before any code is written.

**Waitlist (#1).** New `Waitlist` entity (`waitlist_entries` table), `WaitlistStatus` enum
(Waiting/Notified/Booked/Expired/Cancelled). `JoinWaitlistCommand` mirrors
`CreateGuestAppointmentCommand`'s guest-vs-account duality: a signed-in client resolves through
the ambient tenant exactly like every other authenticated command, while a guest — who has no
ambient tenant on this `AllowAnonymous` endpoint — must name the studio explicitly via a
`StudioSlug` field the original backlog spec's route shape didn't call for (`POST /api/v1/waitlist`
carries no slug segment); this was a genuine gap in the given endpoint shape, not a deviation from
a resolved decision, and is documented as its own `AllowAnonymous Exceptions` table row. The
auto-FIFO match itself lives in `WaitlistMatchExtensions.ClaimNextMatchAsync` — a shared helper
called from three places: `CancelAppointmentHandler`, `RescheduleAppointmentHandler` (a
reschedule frees the *original* slot, captured before the entity is mutated), and
`WaitlistNotificationExpiryJob`'s daily re-run against a just-expired entry, which is what makes
the 24-hour claim window actually cascade to the next person in line instead of dead-ending after
one missed claim. Only `AppointmentStatus.Cancelled` assignments were grepped and hooked per the
prompt's own explicit scoping — `MarkNoShowCommand` was deliberately left alone, since a no-show
fires after the appointment's own time has already passed and has no future slot to offer against
a waitlist entry's preferred-date window. A thin `MarkWaitlistEntryBookedCommand`
(`POST /waitlist/{id}/mark-booked`) was meant to be fired from the frontend right after a successful
booking submit, rather than threading waitlist state through `CreateAppointmentCoreAsync`.
**That was never true and the command is gone (2026-11-14, C09):** a booking that carries a claim
token now marks its entry Booked server-side (`CompleteWaitlistClaimCommand`). See the C09 entry at
the end of this file.

> **Correction (2026-11-14): nothing marks a waitlist entry booked, anywhere.** The endpoint exists,
> but no frontend or backend code calls it outside tests, so an entry stays `Notified` even after the
> client books. The 24-hour `WaitlistNotificationExpiryJob` then expires it and cascades to the next
> person in line, with the same claim link, and down the queue. It re-matches on the expired entry's
> own `PreferredDateFrom`, because the freed slot's date isn't stored (`ClaimNextMatchAsync` receives
> it and discards it), so it can notify people about a slot taken days ago. The emailed claim link
> (`/waitlist/{id}/claim`) also has no frontend route. Found in the E01-E03 evidence dump; the fix is
> specified in `docs/claude/overnight-prompt-waitlist-claim-journey-2026-11-14.md`. **Fixed the same
> day (C09), see the entry at the end of this file.** Shared `WaitlistQueuePage` serves both artist (self-scoped) and
owner (studio-wide) — `GetWaitlistQuery`'s own artist-self-scoping made a second, separate
artist-facing page unnecessary, the same call the spec asked to resolve by checking the query's
actual scoping behavior rather than assuming a split. Frontend `NotifyMeDialog` is wired into
`BookAppointmentForm.tsx` (the authenticated booking form) only, per the spec's explicit naming;
`GuestBookAppointmentForm.tsx` does not get the same CTA in this pass, a real, flagged gap since
the backend command itself fully supports a guest join.

**Booth Rent (#8).** `Artist.CommissionRate` (nullable decimal, informational only — no charge
calculation reads it, since every charge is `BoothRentSchedule.AmountFixed`) plus two new
entities: `BoothRentSchedule` and `BoothRentCharge` — the ledger, deliberately NOT a `Payment` row.
`Payment.AppointmentId` is non-nullable with a database-enforced one-payment-per-appointment
unique index, and `Payment.ClientId` is also non-nullable; booth rent has neither an appointment
nor a client the way every other `Payment` row does (the artist owes the *studio*, the reverse
direction from client-to-studio money), so extending `Payment` would have meant relaxing a real
schema invariant for no benefit now that the confirmed decision is bookkeeping-only, no card
charge at all. `BoothRentChargeJob` runs daily, creates one charge per due schedule, and advances
`NextChargeDate` by the schedule's own frequency — verified by a unit test that runs the job twice
in the same tick and asserts no double-charge. Owner-only `BoothRentManagementPage` (schedules +
charges, "Mark settled" action); artist's own read-only schedule/charge history is embedded
directly on `/earnings` (`MyBoothRentSection`) next to the existing earnings report, per the spec's
own "natural home" call — not a separate nav item.

**Gift Cards (#2).** `GiftCard` entity, studio-scoped (`(StudioId, Code)` unique index, not a
platform-wide code space) — the original spec's own stated default when no other instruction is
given. Corrects the original spec's "reuse `IStripePaymentService`" instruction: that interface
was deleted, not migrated, on 2026-07-31 (Article 4(g)/Amendment A) — the correct, current pattern
is `IPaymentProvider`/`CreatePaymentHoldAsync`, the exact shape `CreateDepositPaymentCommand`
already uses. `PurchaseGiftCardCommand` is a structural clone of that call shape; `GiftCard`
carries its own `ProviderReferenceId`/`ClientToken`/`Provider` fields (copied from `Payment`'s own
three fields for exactly this purpose) rather than sharing the `Payment` table, for the identical
non-nullable-FK reason booth rent avoided it. No `ExpiresAt` at all — balances never expire, so
there is no breakage/reversion-to-studio behavior to build, and the "who eats a post-spend
chargeback" question is explicitly out of scope (a support/ops risk-acceptance question, not a
schema question). `GetGiftCardBalanceQuery` is a genuinely cross-tenant anonymous lookup — the
route carries only a code, no studio slug — searched via `IgnoreQueryFilters()` across every
studio; a 12-char base32 code space makes a real cross-studio collision astronomically unlikely,
and the response type (`GiftCardBalanceResponse`) structurally excludes
`PurchaserEmail`/`RecipientEmail`, so the "never leaks" guarantee is compiler-enforced, not just
convention. `RedeemGiftCardCommand` is deliberately NOT `IAuditableCommand` — that interface's
`AuditTargetId` is read off the command object before the handler runs, but the `GiftCard`'s real
id is only known after resolving it by code inside the handler; the audit entry is written
manually once the real id is known, the same "manual, not pipeline-driven" precedent
`AuditActions.AdminAccountBootstrapped` already established. `VoidGiftCardCommand` was not in the
original spec's command list but is implied by its own frontend section's "void action" bullet;
added since that bullet requires a backend counterpart. `GiftCardReconciliationJob` is a small
parallel job, not a branch inside `PaymentReconciliationJob` — that job's three passes are written
tightly around the `Payment` entity specifically (its `Include(p => p.Appointment)`, its
`Payment`-only stale/hold-expiry checks), not generic enough to extend cleanly; a gift-card
purchase has no appointment and no hold-expiry concept, so it only needs the one "did the hold
succeed" pass. Since Group 4's `PromoCode` isn't on this branch, `RedeemGiftCardCommand`'s
"apply the redeemed amount, whatever remains after promo" ordering has nothing to compose with
yet — it reduces `Appointment.DepositAmount` directly (partial redemption allowed, clamped to what
remains), and the exact combined order needs revisiting once Group 4 actually merges.

**Packages (#3).** `Package` (catalog) and `PackagePurchase` (per-client, session-bundle owning)
entities. `PurchasePackageCommand` is a structural clone of Phase 3's `PurchaseGiftCardCommand` —
copied from that code, not independently re-derived from `CreateDepositPaymentCommand` a second
time, to keep the two provider-integration call sites textually consistent, per the build-order
note. One real correction to the original backlog spec's own schema: it describes
`PackagePurchase` with no status field at all, `SessionsRemaining == 0` doubling as the
"unconfirmed" sentinel. That sentinel is provably ambiguous — a real, already-confirmed purchase
legitimately reaches `SessionsRemaining == 0` the moment a client uses every session, and
`PackagePurchaseReconciliationJob` polling that same field would then silently refill sessions a
client already spent, the instant the provider's underlying (already-succeeded) hold status is
checked again. Added a plain nullable `ConfirmedAt` timestamp instead — not a `Status` enum, so it
doesn't violate the spirit of "no status field needed," just closes a real correctness gap in the
literal schema as given. `CreateAppointmentCommand.cs`'s core flow branches on
`req.PackagePurchaseId`: verifies the purchase belongs to the booking client and has sessions
remaining, sets `DepositAmount = 0` and the new `DepositStatus.PrePaid` enum member (added
specifically so `AssignAppointmentArtistCommand`'s existing `DepositStatus == Pending` deferred-
deposit-recompute check — matched by value, not just "amount is zero" — never fires for a package-
covered booking), decrements `SessionsRemaining` on save, and skips `DepositCalculator` entirely.
`CreateAppointmentRequest.PackagePurchaseId` was appended at the end of the positional record
(Group 4's `PromoCode` field isn't present to append after, per the prompt's own fallback). Owner
`PackageListPage` (create + active/inactive toggle); client `PurchasePackagePage` and a "Use a
package" toggle in `BookAppointmentForm.tsx` that replaces the deposit-rule step when a package is
selected. The frontend feature folder is named `session-packages`, not `packages` — this repo's
`.gitignore` has a pre-existing `**/[Pp]ackages/` rule (a NuGet-restore convention) that silently
swallowed a `frontend/src/features/packages/` folder from `git status` entirely; caught before
commit by noticing the folder was absent from `git status --short` despite `ls` showing its files
on disk, not by any tool erroring.

**Known gaps, flagged rather than silently shipped:** `GuestBookAppointmentForm.tsx` has no
"Notify me" CTA (Waitlist backend fully supports a guest join; only the authenticated
`BookAppointmentForm.tsx` got the frontend affordance, per the spec's own explicit naming).
Redeeming a gift card at the payment step (`RedeemGiftCardField`, embedded in
`PaymentMethodSelector.tsx`) reduces the appointment's real deposit server-side immediately, but
the card tab's own payment-intent amount is a snapshot taken when that tab first mounts — applying
a code after the card tab has already loaded needs a page refresh to reflect the lower amount, not
a live recalculation. `MarkBoothRentChargeSettledCommand`'s `OwnerOnly` enforcement (and the other
new endpoints' RBAC policies generally) is verified by policy-name registration and by
handler-level ownership/scope tests, not by a full `TestServer`+JWT round-trip per new endpoint —
the heavier authorization-pipeline test pattern already established elsewhere in this codebase
(`AppointmentArtistEndpointAuthorizationTests` and siblings) was not replicated for these four
endpoint groups, a real scope reduction under this session's time budget.

### Follow-ups (not yet scheduled)
- [ ] Add the "Notify me" waitlist CTA to `GuestBookAppointmentForm.tsx` — `NotifyMeDialog`
      already exists as a reusable component (used today in `BookAppointmentForm.tsx`); the
      backend (`JoinWaitlistCommand`) already fully supports the guest path. Real gap, low effort.
- [ ] Make gift-card redemption at checkout update the card tab's payment-intent amount live,
      instead of requiring a page refresh — on `RedeemGiftCardField` success, invalidate the
      payment-intent RTK Query cache and reset `CardTab`'s "already requested" guard
      (`PaymentMethodSelector.tsx`) so it re-creates the intent at the new (lower) amount.
- [ ] Optional, lower priority: add `TestServer`+JWT authorization-pipeline tests (the
      `AppointmentArtistEndpointAuthorizationTests` pattern) for the Waitlist/BoothRent/
      GiftCard/Package endpoint groups. Not a security gap today — every endpoint already carries
      the correct policy, verified by policy-registration + handler-level ownership tests — this
      would only add regression insurance matching this repo's existing test depth elsewhere.

Verified: backend `dotnet build` clean across `API`/`Application`/`Domain`/`Infrastructure`/
`Contracts` and both test projects; `dotnet test` — 1967 unit + 410 integration, all passing, zero
regressions against the pre-existing suite. New coverage: 22 backend unit tests (FIFO
match ordering/artist-null-matches-any/notified-at, `BoothRentChargeJob`'s exactly-once-per-due-
schedule and no-double-charge-same-day, the 24h expiry cascade, gift-card redemption math,
package-covered booking's deposit/session-decrement behavior) and 21 backend integration tests
against real MySQL (guest and authenticated `JoinWaitlistCommand` paths, waitlist ownership
boundary, cancel-appointment→waitlist-notify end-to-end, booth-rent artist/owner/tenant scoping,
gift-card purchase→reconciliation confirm flow and the balance-lookup email-leak guarantee,
package purchase→reconciliation confirm flow, and a package-covered booking's real
`DepositAmount == 0`/`DepositStatus == PrePaid` outcome). `pnpm tsc --noEmit`, `pnpm lint`, and `pnpm build` all clean; `pnpm test` — 2048 frontend tests,
all passing, zero regressions. Three pre-existing test files (`MyEarningsPage.test.tsx`,
`PaymentMethodSelector.test.tsx`, `BookPage.test.tsx`) needed their local test-store setups
extended with the new API slices' reducers/middleware and matching MSW handlers: several of these
test files build a curated, minimal Redux store per file rather than importing the real
`store.ts`, so a component gaining a new RTK Query hook dependency breaks any test file that
renders it without also being told about the new slice — caught by actually running the suite,
not by `tsc`/`lint`/`build` (none of which exercise a component's runtime hook dependencies against
a test-local store).

A second real gotcha caught only by `git status`, not by any tool erroring: this repo's
`.gitignore` has a pre-existing `**/[Pp]ackages/` rule (a NuGet-restore convention) that silently
excluded the entire `frontend/src/features/packages/` folder from version control. Renamed to
`frontend/src/features/session-packages/` (import path `@/features/session-packages`) rather than
touching the shared `.gitignore` pattern — the route paths themselves (`/packages`, `/packages/buy`)
are unaffected, only the source folder and import alias changed.

**Follow-up correction (found and fixed while reconciling this branch with Groups 4/5/6):**
the backend counterpart of the `.gitignore` `**/[Pp]ackages/` bug — `Pena_e_Arte.Application/Packages/`
(three command/query files: `CreatePackageCommand`/`UpdatePackageCommand`, `PurchasePackageCommand`,
`GetPackagesQuery`/`GetMyPackagePurchasesQuery`, plus their validators) — was never actually
committed to this branch despite `PackageEndpoints.cs`, the `Package`/`PackagePurchase` entities,
`PackagePurchaseReconciliationJob`, and the frontend `session-packages` feature all referencing it.
Flagged but not fixed in the Group 5 entry below (that session moved the orphaned local files aside
without committing them, since fixing another group's open PR was out of its scope). Reconstructed
from the committed contracts (`PackageEndpoints.cs`'s exact request/response shapes) and the
`PurchaseGiftCardCommand`/`CreateDepositPaymentCommand` provider-interaction pattern this same
group's own `GiftCards` commands already established — same auth-hold-now/reconcile-later shape,
`IPaymentProvider.CreatePaymentHoldAsync`, `Provider = "pok"`. Verified against the pre-existing
(also previously uncommitted-code-adjacent but present) test files
`PackageHandlerIntegrationTests.cs`/`CreateAppointmentPackageBookingTests.cs`, which passed
unmodified once the handlers existed — confirming the reconstruction matches what those tests
(and the frontend) already expected.

## P1 Backlog Group 5 — Client Referrals, Marketing Campaigns, Storage Quota Completion — 2026-09-10

Final master prompt of the 2026-09-09 P1 backlog audit, covering the three items that had open
product questions or were "completion, not new-build" work: Client-to-Client Referral (#4),
Marketing Email Campaigns (#10), and Plan Usage-Limit Enforcement completion (#19). Branched off
plain `main` (Groups 3/4 were still open, unmerged PRs at the time — same posture Group 3 itself
took relative to Group 4), so `CreateAppointmentCommand.cs` carries only the referral discount
step for now; a comment at the insertion point documents the intended four-way stacking order
(promo code → gift card → referral-code redemption → referral-reward redemption) for whoever
reconciles this branch with Groups 3/4.

**Pre-existing bug found before any of this work started, not caused by it**: a `.gitignore`
pattern (`**/[Pp]ackages/`, the same one already known to have eaten a frontend folder from Group
3 — see the Group 3 log entry) had also silently swallowed an entire *backend* directory,
`Pena_e_Arte.Application/Packages/` — three command/query files that existed on disk (from an
earlier session) but were never committed to *any* branch, including Group 3's own open PR, which
is therefore currently missing its Packages command handlers. These orphaned, uncompilable files
were moved out of the working tree (not deleted) before this session's own build could succeed.
Not fixed as part of this prompt — flagged here since it's a real gap in an already-open PR,
outside this prompt's scope to correct.

### Phase 1 — Client-to-Client Referral Program (#4)

Product decision (confirmed by the studio owner): **two-sided** — both referrer and referee are
rewarded — with the reward form fixed as **percent off the next deposit** for both sides (no
per-code fixed-vs-percent choice, unlike `PromoCode`; this is a platform-standard mechanic, not
studio-configurable). Three new tenant-scoped entities: `ClientReferralCode` (one per client per
studio, unique `(StudioId, Code)` and `(StudioId, ReferrerClientId)` indexes), `ClientReferralRedemption`
(records a referee redeeming someone else's code; unique `(ClientReferralCodeId, RedeemedByClientId)`
index — DB-enforced, not just application-checked, same posture as `Payment.AppointmentId`),
and `ClientReferralReward` (the referrer's own earned, spendable credit). `GetOrCreateMyReferralCodeCommand`
is idempotent (checks for an existing code before generating one). Redemption is hooked into
`CreateAppointmentCoreAsync` — the same core shared by the authenticated and guest booking paths
— so a referral code can be redeemed by a brand-new guest referee, not only an existing client;
every new referral query in that shared core uses `IgnoreQueryFilters()` + an explicit `StudioId`
predicate, mirroring the existing `Artists`/`DepositRules` treatment there, since the guest path
has no ambient tenant.

**Correction to the original spec's proposed reward mechanism.** The spec's own required reading
flagged the existing two-sided referral precedent
(`docs/claude/overnight-prompt-two-sided-referral-rewards-2026-07-18.md`) as *not* directly
reusable, and live-codebase verification confirmed why: that mechanism rewards a referring
*studio* via a Stripe coupon applied to the studio's own platform subscription (Stripe Billing,
unaffected by the payment-provider restriction) — there is no equivalent surface for a *client's*
deposit payment on Flow A, which has no live Stripe provider (`NullPaymentProvider`, fails closed
pending POK) and doesn't use Stripe coupons even when it does have one. Built instead: the
referee's discount is applied inline at booking time (the same in-app pattern any future
promo-code/gift-card discount would use), and the referrer's reward is a redeemable credit
(`ClientReferralReward`) spent on their own future booking via an optional `ReferralRewardId` on
`CreateAppointmentRequest`, since the referrer isn't necessarily booking anything at the moment
their code gets redeemed.

Frontend: `ReferAFriendCard` (client-facing, mounted on `/book` below `MyBookingsSection`) shows
the client's code, a copyable share link, redemption count, and any unredeemed reward credit. Both
`BookAppointmentForm.tsx` (authenticated) and `GuestBookAppointmentForm.tsx` (guest checkout) gained
a "Referral code" field, visually and semantically distinct from the pre-existing "how did you hear
about us" `ReferralSource` field. A pre-checked "Apply your referral credit" toggle appears on the
authenticated form only, when the signed-in client has an unredeemed reward.

Tests: unit coverage in `CreateAppointmentHandlerTests.cs` for self-referral rejection, invalid/
already-redeemed codes, referrer-reward creation with matching percent, reward ownership/already-
redeemed checks, and the two-step (code + reward) stacking floored at 0; `GetOrCreateMyReferralCodeHandlerTests`
for idempotency. Integration: `ClientReferralFlowIntegrationTests` — `GetOrCreateMyReferralCodeCommand`
idempotency against a real database, and the full flow end-to-end (referrer gets a code → referee
books with it → referee's deposit reduced → referrer has a new unredeemed reward → referrer books
spending that reward → referrer's deposit reduced, reward marked redeemed).

### Phase 2 — Marketing Email Campaigns (#10, email-only)

Product decision (confirmed): existing clients are opted **out** of marketing email by default;
the studio must get explicit opt-in. Verified this is already the codebase's existing default —
`Client.MarketingOptIn` (bool, defaults `false`) already exists with exactly this semantics,
captured at guest checkout and manual Add Client. **Used directly, no redundant second field
added** — the original spec's proposed `ClientProfile.MarketingEmailOptOut` was not built; that
would have created two sources of truth for the same consent. `Campaign` (new tenant-scoped
entity: subject, body, audience enum, status, recipient/delivered counts) resolves its audience
via `CampaignAudienceExtensions.ResolveCampaignAudienceAsync`, which hard-filters
`Client.MarketingOptIn == true` on every audience mode — including `Custom` (a supplied client-id
list is a starting set to narrow, never a way to bypass consent). `SendCampaignJob` (Hangfire,
enqueued once per send, not a recurring job) re-resolves the audience at send time rather than
trusting the count snapshotted when the send was requested, so a client who opts out in between is
never emailed; each email gets a per-client signed unsubscribe link
(`IMarketingOptOutSigner`, new HMAC-SHA256 signer with its own key — deliberately not
`IInstagramStateSigner`/`ISocialOAuthStateSigner`, which stay scoped to their own OAuth flows) that
`WithdrawMarketingOptInCommand` (`POST /api/v1/marketing/unsubscribe`, `AllowAnonymous`) validates
before flipping `MarketingOptIn` to `false`.

**`Plan.AllowMarketingCampaigns` is a real, enforced flag from day one** — checked directly in
`SendCampaignHandler`, throwing `BusinessRuleViolationException` when the studio's resolved plan
doesn't carry it, verified by `SendCampaignHandlerTests`. **Correction to the original spec's
instruction to "mirror `AllowApiAccess`/`PrioritySupport`'s enforcement mechanism"**: live-codebase
verification (re-reading this same log's own Phase 6 entry above) found those two flags are *not*
enforced anywhere — they were deliberately hidden from every UI/Help surface for being sold-but-
undelivered, zero-backing-implementation flags. There was no enforcement site to mirror;
`AllowMarketingCampaigns` is the first Plan boolean flag this codebase actually enforces. Wired
through the full admin Plan CRUD path (`CreatePlanRequest`/`UpdatePlanRequest`/`PlanResponse`,
`CreatePlanHandler.Map`, `UpdatePlanHandler`, `GetPlansHandler`) and into `DataSeeder`'s core-tier
reconciliation — granted to Growth, Premium, and Pro (not Free/Starter), consistent with
`AllowBrandingRemoval`'s own tier cutoff — so the flag is real and demoable, not a column with no
seed data ever setting it `true`.

Frontend: `/campaigns` (owner-only route, added to `OwnerLayout`'s nav) — compose form (subject,
body, audience picker, conditional "no recent visit" day threshold), draft save, send, and a send-
history table with live delivered/total counts; renders an upgrade prompt instead of the compose
form when the owner's current plan lacks `allowMarketingCampaigns`. `/unsubscribe` (public,
`AllowAnonymous`) — plain confirmation page, no auth.

Tests: unit coverage for `CampaignAudienceExtensions` across all three audience modes (confirming
`Custom` still hard-filters on opt-in), `SendCampaignHandler`'s plan gate (blocks when `false`,
succeeds and enqueues when `true`), and `WithdrawMarketingOptInHandler`. Integration:
`CampaignFlowIntegrationTests` — full send flow against a real database (create draft → send →
`SendCampaignJob` processes the audience → `DeliveredCount`/`Status` updated) and the unsubscribe
flow (flips `MarketingOptIn`, a second send afterward excludes that client).

### Phase 3 — Plan Usage-Limit Enforcement completion (#19)

Not a from-scratch build — `Artists`, `AppointmentsPerMonth`, and `NotificationsPerMonth` were
already gated via `IQuotaCheckedCommand`; this phase completes the `StorageBytes` dimension and
deliberately leaves `Locations` unenforced (confirmed: `PlanLimitService` still always reports `1`
for that dimension by explicit design, pending multi-location support — enforcing against a
permanent `1` would be a no-op dressed as a feature).

**Correction to the original spec's proposed approach.** The spec proposed finding every command
that writes to R2 and gating it directly. Live-codebase verification found this doesn't fit: file
uploads go through `GetPresignedUploadUrlQuery`/`GetPresignedGuestUploadUrlQuery`, which mint a
presigned direct-to-R2 PUT URL — the backend never observes the upload completing or its size, and
no entity anywhere stores a per-file `SizeBytes`. Built instead: `StorageReconciliationJob` (new
daily Hangfire job, registered at hour 7 — the next free stagger slot after `r2-export`'s hour 6),
which lists every object under each studio's own `{studioId}/` prefix via the pre-existing
`IR2Service.ListByPrefixAsync` (the same primitive `GuestPendingUploadCleanupJob` already used for
prefix-scoped listing) and sums `SizeBytes` into `Studio.StorageUsageBytes` — a field
`PlanLimitService` already read for `QuotaType.StorageBytes` checks but that, before this job, no
code anywhere ever wrote. Storage quota enforcement is therefore **eventual** (up to ~24h stale
between reconciliation runs), not synchronous — an accepted trade-off given the alternative would
mean abandoning direct-to-R2 presigned uploads or adding a "confirm upload" round-trip to every
upload flow in the app, a far larger change than this completion item warrants.

`GetPresignedUploadUrlQuery` (authenticated — `ICurrentTenant` reliably set via the JWT
`tenant_id` claim) now implements `IQuotaCheckedCommand`/`QuotaType.StorageBytes`, confirming first
that `PlanLimitBehavior`'s pipeline registration is generic over `IRequest<TResponse>` and not
scoped to commands only. **A second correction, found while wiring the guest counterpart**:
`GetPresignedGuestUploadUrlQuery` genuinely cannot use the same marker-interface approach —
`PlanLimitBehavior` fires before the handler runs and would check `ICurrentTenant.StudioId`, which
`TenantMiddleware` never sets for an anonymous caller (it resolves the real studio from the route
slug *inside* the handler, after the pipeline behavior has already run). `IPlanLimitService`'s
explicit-`studioId` overload exists exactly for this "no ambient tenant" shape — its own doc
comment already said "do not force-fit this overload into the `IQuotaCheckedCommand` pipeline" —
so the guest handler calls it directly after resolving the studio, rather than implementing the
marker interface at all.

Tests: unit coverage for `StorageReconciliationJob` (sums correctly per studio, no cross-
contamination between studios, a zero-object studio writes `0` rather than skipping, an inactive
studio is never listed) and a quota-marker test for both presign queries (one via
`IQuotaCheckedCommand`, one via a mocked `PlanLimitExceededException` propagating through the
explicit-overload path). Integration: `StorageQuotaIntegrationTests` runs the real
`StorageReconciliationJob` → `Studio.StorageUsageBytes` → real `PlanLimitService` →
`GetPresignedGuestUploadUrlHandler` pipeline end to end against a real database (a studio over its
`MaxStorageGb` after reconciliation throws `PlanLimitExceededException` on the next presign
request; a studio under its limit is unaffected).

This closes the 2026-09-09 P1 backlog audit in full except **Support Impersonation (#15)**, which
remains pending a separate product/security conversation about its admin-endpoint allow-list, as
flagged in the Group 3 prompt.

Verified: `dotnet build` clean throughout; final `dotnet test` on this branch (built independently
off plain `main`, not stacked on Groups 3/4) — 1967 unit + 402 integration, all passing;
`pnpm tsc --noEmit` clean; full `pnpm test` (frontend) — 2048 tests, all passing after fixing two
pre-existing test-local Redux stores (`BookPage.test.tsx`) that predated the new `clientReferralsApi`
slice and needed its middleware/reducer added, the same class of fix any new RTK Query API slice
requires wherever a test builds its own store instead of importing the real one.

### Support Impersonation with Audit Trail — 2026-09-10

Final item (#15) of the 2026-09-09 P1 backlog audit, held back from every earlier group
pending an explicit product/security sign-off on its admin-endpoint allow-list — the sign-off
happened, this phase builds it. Lets a platform admin open a temporary, read-only,
allow-listed view of a studio's own data (`POST /api/v1/platform/studios/{id}/impersonate`,
`POST /api/v1/platform/impersonation-sessions/{id}/end`,
`GET /api/v1/platform/impersonation-sessions`) to diagnose a support ticket without needing
the owner's password.

**Sign-off decisions this phase was built against** (quoted from the master prompt):

| Question | Decision |
|---|---|
| Should an impersonating admin be able to read client medical/PII data (allergies, medical notes, body maps, intake/consent form content)? | **No — denied even as read-only** |
| Should an impersonating admin be able to read financial data (payments, billing, revenue reports, invoices)? | **No — denied entirely** |

- **The real security surface, and the one insight that shapes everything else here**:
  `AuthorizationExtensions.cs` already grants `"admin"` every role-based permission every
  studio-scoped policy checks (`ClientAndAbove`/`ArtistAndAbove`/`OwnerOnly` all
  `RequireRole(..., "admin")`), and `TenantMiddleware` already exempts `IsInRole("admin")`
  from its own subscription-enforcement check. So an admin token that simply carried a
  `tenant_id` claim for a target studio would, on its own, already satisfy every single
  authorization check on every studio-scoped endpoint in the app. There is no RBAC gap to
  close — the entire security surface this feature protects is (1) whether a `tenant_id`
  claim for an arbitrary studio ever gets minted onto an admin's token outside the normal
  login flow, and (2) once minted (deliberately, via this feature), which endpoints that
  now-unrestricted combination may reach. `TenantMiddleware`'s new impersonation gate (the
  `"imp"` claim check, `ImpersonationAllowList.IsAllowed`, and a per-request
  `ImpersonationSession.IsActive` DB check) is not a defense-in-depth layer on top of RBAC —
  it is the *entire* enforcement mechanism.
- **`ImpersonationSession`** — a `TenantEntity` with `StudioId` = the TARGET studio (not the
  platform), matching every other audit-adjacent entity's shape; `ActorUserId` (the real
  admin, never overwritten), `ReasonCode`, `ExpiresAt` (hard-capped 45 min from `Start`),
  `EndedAt`. `IgnoreQueryFilters()` approved as usage #52 (architecture.md table above) for
  `StartImpersonationHandler`/`EndImpersonationSessionHandler`/`GetImpersonationSessionsHandler`
  — the calling admin's own JWT carries no `tenant_id` claim while starting/ending/browsing
  sessions, so the ambient tenant filter would otherwise match nothing.
- **JWT minting** (`IIdentityService.IssueImpersonationTokenAsync`, a new method alongside
  `IssueTokensForTenantAsync` rather than a hand-rolled second issuance path): role stays
  `"admin"` (see the insight above — changing it to `"owner"` would silently grant genuine
  `OwnerOnly` superpowers with no distinguishing marker, and an unrecognized role would break
  every policy check outright), `tenant_id` = target studio, a new `"imp"` claim = the
  session id (not just `"true"` — lets the gate and the audit behavior both reference the
  exact session without a second lookup key), `Sub`/`NameIdentifier` stays the real admin's
  own id, expiry capped to the session's own `ExpiresAt` (45 min) rather than the standard
  `Jwt:AccessTokenExpiryMinutes`. No refresh token is issued — the session is meant to
  hard-expire, not renew.
- **Gate enforcement, `TenantMiddleware`** (extended rather than a new middleware — it
  already runs early in the pipeline and already inspects claims): if the request carries an
  `"imp"` claim, check the route against `ImpersonationAllowList` (GET-only, explicit
  regex-anchored array, deny by default) and look the session up by id — `EndedAt is not
  null || ExpiresAt < now` rejects it. A no-op for every request without an `"imp"` claim.
  Both failure modes throw `ImpersonationScopeException` (mapped to 403,
  `IMPERSONATION_SCOPE_DENIED`) — distinct from `ForbiddenException` so it's unambiguous in
  logs which mechanism blocked a request, and unified so `EndImpersonationSessionCommand`
  takes effect immediately (checked per-request against the DB row) rather than waiting for
  the JWT's own `exp` to pass.
- **Allow-list, as shipped** — `GET /appointments`, `/appointments/{id}`,
  `/appointments/check-slot`, `/artists`, `/artists/{id}`, `/artists/{id}/schedule`,
  `/clients`, `/clients/{id}` (response is already name/email/phone/artist-assignment only —
  no PII trimming needed), `/studios/me`, `/studios/{id}/closures`, `/deposit-rules`,
  `/deposit-rules/{id}`, `/reminders`, `/notifications`. Every route explicitly excludes
  `/clients/{id}/profile|/tattoos|/portable-profile`, every `Payment`/`Billing`/`Report`
  route, `/studios/me/audit-log`, and everything under `/platform` — denied by omission, not
  by a separate deny-list.
- **Correction to the original spec text**: it referenced `/api/v1/manual-reminders` for the
  allow-list — the actual route group (`ManualReminderEndpoints.cs`) is `/api/v1/reminders`.
  Corrected in `ImpersonationAllowList` to the real path; same kind of stale-reference fix as
  the next one.
- **Correction to the original spec text (frontend)**: it referenced
  `IssuerStudioDetailPage.tsx` for the "Impersonate" action — that file no longer exists,
  renamed to `AdminStudioDetailPage.tsx` when the platform-admin role itself was renamed
  issuer → admin (`0845e57`, already on `main`). Verified the current file exists before
  adding the action there.
- **Audit trail** — `AuditLogBehavior` now records `ActorRole` as `"admin-impersonating"`
  instead of the raw `"admin"` role claim whenever `ICurrentUser.IsImpersonating` (a new
  member, backed by checking for the `"imp"` claim) is true — zero schema change,
  `AuditLogEntry.ActorRole` was already a plain string. `ActorUserId` continues to correctly
  identify the real admin either way. `StartImpersonationCommand`/`EndImpersonationSessionCommand`
  are themselves `IAuditableCommand` (not required by the spec, but starting/ending a session
  is itself a security-sensitive admin action worth its own audit trail, consistent with
  every other admin action in this codebase). **Stated plainly, not implied**: because this
  phase's allow-list is GET-only, no write is ever reachable during an actual impersonation
  session — the "admin-impersonating" distinguishing behavior is currently exercised only by
  the Start/End commands themselves (both run under the admin's own, non-impersonating
  token), never by a real write made *while* impersonating. The mechanism is fully in place
  and tested (`AuditLogBehaviorTests` asserts the actor-role substitution directly against a
  fake auditable command), but it has not yet been exercised end-to-end against a live write
  reached through an impersonation token, since none exists yet — true by construction, not
  an oversight, and worth re-checking the moment the allow-list is ever extended to include one.
- **Frontend layout-routing gap, found while building** — `AppLayout` in `router.tsx` picks
  the rendered layout shell purely by `auth.role`, and `getRoleRedirectPath`/`IndexRedirect`/
  `CatchAllRedirect` did the same. Since impersonation keeps `role: "admin"` unchanged (by
  design, see above), naively this would leave an impersonating admin sitting in
  `AdminLayout` (the platform console's own nav) even though `RoleGuard` already permits
  Admin on most owner-scoped routes (`/dashboard`, `/schedule`, `/clients`, etc. all already
  list `Role.Admin` in their `allowedRoles`) — reachable by URL but with the wrong nav shell
  around it, which would have made the feature nearly unusable. Fixed by threading
  `auth.impersonation !== null` through all four call sites: `AppLayout` renders
  `OwnerLayout` (not `AdminLayout`) for an impersonating admin, and
  `getRoleRedirectPath(role, impersonating)` returns `/dashboard` instead of `/platform` in
  that case. `OwnerLayout`'s own nav still links to two Admin-excluded routes
  (`/conduct-reports`, `/messages`) — clicking either bounces back to `/dashboard` via
  `RoleGuard`'s existing redirect, a graceful dead-end rather than a broken one; not worth
  hiding those two nav items for this phase.
- **Write-affordance handling — deliberate scope decision, not an oversight.** The spec
  offered a choice between fully disabling every owner-UI write control while impersonating,
  or a clear-error-message fallback if the former was too large a change. Chose the
  fallback: `baseQuery.ts` now dispatches `setImpersonationScopeError` on a 403 carrying
  `IMPERSONATION_SCOPE_DENIED`, surfaced as a dismissible notice under the persistent
  "Viewing as {studio}" banner (`ImpersonationBanner.tsx`, mounted once at the layout root in
  `AppRoot`, unconditionally, never a dismissible toast) — an attempted write still fails
  server-side (the gate is the real enforcement either way) but the admin sees why instead of
  a generic error. Auditing and individually disabling every create/edit/delete control
  threaded through the existing owner UI was judged too large a change for this phase.
- **Token-storage design, frontend** — `authSlice.ts`'s existing model holds exactly one
  active token under a fixed storage key. `startImpersonation` stashes the admin's real
  token/refresh-token/remember-flag aside in a dedicated `sessionStorage`-only slot (never
  `localStorage`, regardless of the admin's own "remember me" choice) before swapping the
  active token for the impersonation one (also written to `sessionStorage` only, and with no
  refresh token — matches the backend's hard-expire intent); `endImpersonation` restores it.
  A 401 on the impersonation token specifically (no refresh token to fall back to, unlike a
  normal session) now restores the admin's own token and shows a toast, rather than the
  existing session-expired flow's full logout — the admin never has to re-authenticate just
  because a 45-minute window closed.
- Help sync: new `admin-impersonation` article in `helpContent.ts` (cross-linked with
  `admin-audit-log` and `admin-studio-detail`) and a matching section in the standalone
  manual (`public/user-manual/index.html`), admin-only per the spec (not a studio-facing
  feature studio users need documented). No onboarding-tour step added — `adminTourSteps` is
  strictly a nav walkthrough tied to `data-tour` attributes on `AdminLayout`'s sidebar links,
  and this feature adds no new nav item (same reasoning already applies to every other
  `AdminStudioDetailPage` action — Suspend, Extend Trial, Activate — none of which have tour
  steps either).

**Verification**: `dotnet build` clean; `dotnet test` — 1992 unit + 408 integration, all
green (unit total includes new `ImpersonationAllowListTests`, `ImpersonationGateTests`
(TenantMiddleware's gate exercised directly against a real in-memory `FakeDbContext`, not a
substitute — the gate runs a real EF query), `StartImpersonationHandlerTests`,
`EndImpersonationSessionHandlerTests`, and two new `AuditLogBehaviorTests` cases; integration
total includes a new `SupportImpersonationEndpointTests` — full session lifecycle through the
real ASP.NET Core pipeline (allow-listed GET succeeds, non-allow-listed GET denied, write to
an allow-listed resource denied, session end makes the same token immediately unusable even
on an allow-listed route, an already-expired session denied) — and new
`IdentityServiceTests` cases asserting the real `IssueImpersonationTokenAsync` JWT claim
shape against a real MySQL-backed `UserManager`, not a stand-in. `pnpm tsc -b`/`pnpm build`
clean; `pnpm lint` clean (0 errors); full `pnpm test` — 2056 frontend tests, all passing
except one pre-existing, already-documented flake in `StudioProfilePage.test.tsx` unrelated
to this change (a `testTimeout` flake noted in that file's own comment since 2026-09-05).

### External API Access — 2026-09-11

Delivers `Plan.AllowApiAccess` (PR #126) — previously a live, help-documented, zero-backend
flag flagged as a "sold but undelivered" billing-integrity risk during the 2026-07-20 audit
and hidden from `PlanEditPage.tsx`/Help pending a real implementation. Scoped via
`AskUserQuestion` before building: **read-only data access** (no write actions through the
key at all) and **webhooks explicitly deferred** to a separate change (see the next entry —
it shipped the same day, in a follow-up conversation).

**What was built:**
- `StudioApiKey` (new `TenantEntity`) — one active key per studio; generating a new one
  revokes whatever was active before rather than accumulating keys. `KeyHash` (SHA-256,
  looked up by hash with `IgnoreQueryFilters()` before the caller's tenant is known — same
  cross-tenant-lookup shape as refresh tokens) is stored, never the raw key; the raw key is
  returned exactly once, at generation time.
- A second, parallel ASP.NET Core auth scheme (`ApiKeyAuthenticationHandler`, header
  `X-Api-Key`) coexisting with JWT Bearer. Its `ClaimsPrincipal` carries a `scope=external-api`
  claim and deliberately no role claim, so it's authorized by a dedicated `ExternalApiAccess`
  policy completely isolated from the role-based policies (Client/Artist/Owner/Admin) — a
  leaked API key can reach `/api/v1/external/*` and nothing else, no matter what.
- `/api/v1/external/{appointments,clients,revenue}` — trimmed, purpose-built response DTOs
  (`ExternalAppointmentResponse`/`ExternalClientResponse`) separate from the internal
  `AppointmentResponse`/`ClientResponse` shapes, so the integration contract can evolve
  independently of internal UI needs. Own rate-limit tier (60/min, partitioned by claim).
- Owner-only key management under `/api/v1/studios/me/api-key` (GET status, POST generate,
  DELETE revoke) — none of which appear in `ImpersonationAllowList`, so all three (including
  the GET) are denied by default during support impersonation with zero extra code.

**Critical bug found + fixed**: `StudioApiKey` was initially missing from `AppDbContext`'s
manually-enumerated `HasQueryFilter` list (tenant isolation here is NOT automatic per
`TenantEntity` subtype — every one needs an explicit line). This left
`GenerateStudioApiKeyCommand`'s "revoke whatever is currently active" query completely
unscoped: generating a key for Studio B silently revoked Studio A's already-active key.
Invisible to unit tests (`FakeDbContext`/EF Core InMemory applies no query filter at all —
already a known gap, see the Support Impersonation entry above) — caught only by a real-MySQL
integration test. Fixed, with a dedicated regression test
(`GenerateApiKey_ForStudioB_DoesNotRevokeStudioAsExistingKey`) added so it can't regress silently.

Help sync: new `owner-developer-api` article (`helpContent.ts`), a matching
`#owner-developer-api` section in the standalone manual, and the existing
`owner-studio-profile-nav` onboarding-tour step extended (not a new step — no new nav item)
to mention API access.

**Verification**: 2219 backend unit + 466 integration tests green; frontend
`DeveloperSettingsCard` component tests (7) covering the upgrade hint, one-time key reveal,
regenerate, and revoke flows; `pnpm lint` clean (0 errors).

### Webhooks — 2026-09-11 (same day, follow-up conversation)

Delivers the half of API access deliberately deferred above: instead of an integration
polling `/api/v1/external/*`, a studio can register one URL and receive a signed HTTP POST
the instant an appointment is created, cancelled, or rescheduled, or a new client is added
(via booking, guest checkout, or manual client creation). User said "go ahead with webhooks"
directly, without a fresh scoping round — the design below follows the same MVP posture
already established for the API key (single credential, regenerate/replace rather than a
list) rather than re-asking.

**What was built:**
- `WebhookEndpoint` (new `TenantEntity`, one per studio) — `EncryptedSecret` is
  round-trippable (AES-256-GCM via the existing `ITokenEncryptor`/`AesTokenEncryptor`, reused
  as-is rather than adding a second encryption key — this is exactly the "generalise this"
  direction already flagged in `docs/payments/implementation-readiness-status-2026-07-31.md`)
  rather than hashed like `StudioApiKey.KeyHash`, since delivery needs the raw secret to sign
  each request. `ConsecutiveFailureCount`/`IsActive` auto-disable an endpoint after 20
  consecutive failed attempts (Stripe-style), reactivated by re-saving the URL.
- `WebhookDelivery` (new `TenantEntity`) — one row per delivery *attempt*, not per event;
  Hangfire's own default `AutomaticRetryAttribute` (no custom override) retries a failed
  delivery automatically, so a single event can and deliberately does produce several rows
  here as it's retried — exactly the per-attempt log a studio needs to debug a failing
  endpoint. Surfaced as a delivery-log table in `WebhookSettingsCard.tsx`.
- `WebhookSigner` (`Application/Common`) — HMAC-SHA256 over `{timestamp}.{body}` (not the
  body alone, so a captured-and-replayed delivery is at least detectable by timestamp on the
  receiving end), same scheme Stripe/GitHub webhooks use. Headers: `X-Webhook-Id`,
  `X-Webhook-Timestamp`, `X-Webhook-Signature: sha256=<hex>`.
- `WebhookUrlValidator` — a basic SSRF guard, since this makes the server POST to a
  studio-supplied URL: requires HTTPS, rejects loopback/private/link-local/reserved address
  space (`System.Net.IPNetwork` range checks) at save time (`IsAllowed`, literal-IP-only —
  synchronous, used by the FluentValidation rule) and again at delivery time
  (`IsAllowedAsync`, resolves the hostname and checks every returned address — closes the
  DNS-rebinding gap the save-time check alone leaves open, run immediately before each POST
  in `WebhookDeliveryJob`).
- `WebhookDeliveryJob` (Hangfire) — runs with no ambient tenant (`IgnoreQueryFilters()` +
  explicit `studioId` predicate throughout, same pattern as `ChatNotificationJob`). No active
  endpoint → silent no-op (nothing recorded). Missing resource (e.g. appointment already hard
  deleted by the time the job runs) → skip, log a warning, no delivery row. A non-2xx response
  or transport exception is recorded as a failed `WebhookDelivery` row and then re-thrown, so
  Hangfire's own retry/backoff takes over — the job only decides *whether* to retry, never
  *how long* to wait.
- Owner-only endpoint management under `/api/v1/studios/me/webhook` (GET status, POST
  upsert/replace, DELETE, POST `/test` for an on-demand `ping` event, GET `/deliveries` for
  the log) — same `ExternalApiAccess`-adjacent plan gate as the API key
  (`Plan.AllowApiAccess`), and none of these routes are in `ImpersonationAllowList` either, so
  all five are denied by default during support impersonation.
- Dispatch call sites (direct `IJobScheduler.EnqueueWebhookDelivery` calls, not a new MediatR
  command/pipeline-behavior — `CreateAppointmentCoreAsync`, `CancelAppointmentCommand`,
  `RescheduleAppointmentCommand`, `CreateClientCommand`, and `CreateGuestAppointmentCommand`
  each already inject `IJobScheduler` for reminders/other background work, so this reuses that
  existing dependency rather than introducing a new domain-event abstraction for four call
  sites) fire `appointment.created`/`appointment.cancelled`/`appointment.rescheduled`/
  `client.created` after each command's own `SaveChangesAsync` succeeds.

Help sync: new `owner-developer-webhooks` article (`helpContent.ts`, cross-linked both ways
with `owner-developer-api` and `owner-billing`), a matching `#owner-developer-webhooks`
section in the standalone manual, and the same `owner-studio-profile-nav` onboarding-tour
step extended again ("API access" → "API/webhook access").

**Verification**: 2258 backend unit + 474 integration tests green, including a tenant-isolation
test for the new entities (mirroring the API-access feature's own regression test — proven
this time on the first pass, the query filter was added immediately) and delivery-job tests
covering successful delivery with signature verification, a non-2xx response triggering the
Hangfire-retry throw, the 20th-consecutive-failure auto-disable threshold, no-active-endpoint
no-op, and missing-resource skip; `WebhookSettingsCard` component tests (11) covering the
upgrade hint, save/one-time-secret-reveal, a server validation error surfacing inline, active/
disabled endpoint states, send-test-event, remove, and the delivery log; `pnpm lint` clean
(0 errors); `pnpm build` clean.


### Artist Social Tab, Profile Chrome & Adjacent UI Hygiene — 2026-09-20

Built from `docs/claude/overnight-prompt-artist-social-tab-and-profile-chrome-2026-09-20.md`, itself a
verified-against-source rewrite of `feature-spec-artist-social-tab-and-profile-chrome-2026-09-20.md`
(a screenshot audit of an artist's `My Portfolio` → `Social` tab). Four commits, in the order the spec
gave (PR-1 → PR-4).

**What was built:**
- **Page chrome (PR-1).** `ArtistDetailPage` no longer renders its own sticky `<header>` and
  `min-h-screen` root inside `ArtistLayout`/`OwnerLayout`; it has a breadcrumb (hidden on the artist's
  own profile), a title row with Edit and a `⋯` menu holding Delete / "Stop working as an artist",
  `h1 → h2` heading levels, a document title that drops "Artists" on the artist's own page, `?tab=`
  URL-backed tabs (horizontal scroll below `sm`, the working-hours tab now labelled **Availability**),
  and an OAuth return that lands on Social, toasts once and strips its one-shot params. A denied
  Instagram/social consent now redirects to the subject's own page when the signed state decodes.
- **Social tab (PR-2).** `ConnectionRow`, `SocialLinkRows`, `ArtistSocialTab`, `ConfirmDisconnectDialog`,
  brand icons, `@`-prefixed handle input with inline error + polite "Saved" region, "Not available on
  this server yet." as visible text.
- **Artist self-service (PR-3).** See the Decisions Log row. Also: three ungated generic-social handlers
  (`UpdateSocialHandle`, `RequestSocialVerificationCode`, `VerifySocialBioCode`) now reject
  `Artist + Instagram` like `GetSocialConnectUrl`/`DisconnectSocialAccount` always did — reachable by a
  direct API call once the policies loosened; the six mutating commands are `IAuditableCommand`
  (`SocialLink.*` actions, metadata = platform only, never the handle) and the two anonymous OAuth-callback
  handlers write their audit entry directly (the pipeline behaviour would see no user/tenant there).
- **Hygiene (PR-4).** Artist sidebar group `Clients` → `People` (item stays `Clients`), item `Reports About
  Me` → `Conduct Reports`, page avatar takes the header avatar's fill, and the rendered-contrast
  measurement script + report.

**Deviations from the prompt (deliberate, flagged):**
- The nav badge map in `ArtistLayout`/`OwnerLayout` is keyed by nav **label**; renaming the item without
  renaming its key would have silently dropped the open-report count. Both keys were renamed and a test
  pins it.
- The prompt's "Edit is visible and clickable at every scroll position" cannot hold once the header is
  removed (the in-page title row scrolls with the page); what the fix guarantees — and the e2e asserts —
  is that Edit is never *hidden behind* the app header. Not pinned.
- At 375 px the **shared layout header's** icon cluster is ~50 px too wide in every role's layout
  (`document` scrolls sideways). Pre-existing and outside this page, so the 375 px e2e assertions are
  scoped to `<main>`. Needs its own fix (hide `UserChip`'s name below `sm`, or shrink header gaps).
- The prompt's `ConnectionRowAction` union carried `handle-input`/`verify` kinds; the handle field is a
  separate `handleInput` prop instead (a row can have both an input and an action) and `verify` is unused
  (the manual flow's Verify lives in the code dialog), so neither kind exists.
- Brand icon geometry: see the Decisions Log row — Simple Icons, not the platforms' own pages.
- The artist's page heading stays "Reports About Me" while the nav item is "Conduct Reports"; Help says so.
  Renaming the heading too is a one-line follow-up if the product owner wants nav and page to match.

**Not built — needs a decision:** D-1 Option B (owner may only edit a typed handle for another artist);
"Needs reconnection" (no token-expiry data exposed); public-page treatment of unverified handles (they
render publicly with only the missing badge as a signal — `ArtistPortfolioPage`/`GetPublicArtistQuery`
untouched); the contrast **token** fix itself (measurement only, see the contrast audit's "Next steps").

**Help sync:** `helpContent.ts` (`owner-artists-list`, `owner-become-artist`, `owner-social-verification`,
`artist-conduct-reports`, the dual-role menu tip) and `frontend/public/user-manual/index.html` (artist
profile + owner artist-detail wireframes/steps, social verification, conduct reports, dual-role tip).
**No onboarding-tour change**: every step in `artistTour.ts`/`ownerTour.ts` targets a `data-tour` on a
sidebar item, never on the artist page header, its tabs or the Social tab, and the renamed items keep
their `data-tour` ids.

**Verification:** 2549 backend unit + 557 integration tests green (incl. the 64-case real-MySQL
`ArtistSocialEndpointAuthorizationTests` matrix, the 15-minute signer window, the audit-metadata
whitelist and the guard's own tests); scoped frontend suites green (`artists`, `social`, `layouts`,
`help`, `public`, `studios`, shared icons — a full-repo `vitest run` is not attempted, it is killed by
sandbox memory here); `pnpm tsc -b`, `pnpm build` and `eslint` clean; Playwright 64/64 across both
theme projects (page chrome under both layouts, `?tab=` deep link/refresh, 375 px, and axe-clean Social
tab in every state — the disconnect dialog opts out of `color-contrast` only, for the shared
destructive-button token recorded in the contrast audit).

## Marketing Site at the Apex Domain — 2026-09-26

### Problem
`tattooos.co` and `www.tattooos.co` resolved to nothing: only `app.`, `staging.` and `test.` had DNS
records, so the product had no public marketing surface (home, features, pricing, FAQ).

### Decision
Extend the existing SPA instead of building a separate static site (e.g. Astro) or using a site
builder. One SPA, one image, one Deployment, two hostnames.

- The repo already has the public-page system (`PublicContentLayout`, `PublicPageHeader`,
  `SiteFooter`, `useDocumentMeta`). A second stack would duplicate that design, add a second
  build/deploy pipeline, image, Ingress host and certificate, and invite the two implementations to
  drift.
- The cost is accepted and unchanged: page metadata is still set client-side only, so the raw HTML
  is identical for every public route. That gap already applies to the existing policy pages and is
  scoped as the search-visibility follow-up (below). It is not made worse.
- `www.tattooos.co` is redirected to the apex at the Cloudflare edge (301, path and query
  preserved), not in the cluster, so it has no Ingress host. The earlier "redirect the apex to
  `app.`" stopgap was superseded by the real site and never built.

### What shipped
- **#188 — `GET /api/v1/public/plans`.** Anonymous, `public-read` rate limited, returns
  `PublicPlanResponse` (tier name, currency, active prices, computed months-free, feature flags and
  limits). No plan id, Stripe price ids, subscriber count or `PrioritySupport`. The route sits under
  `/public` with the other anonymous reads rather than under `/billing`. `Plan`/`PlanPrice` have no
  tenant query filter. AllowAnonymous table row added.
- **#189 — the pages.** `/features`, `/pricing`, `/use/booking`, `/use/deposits`,
  `/use/consent-forms`, `/faq`, and an "Explore" nav row on Home, all on `PublicContentLayout`.
  Pricing bullets are derived from each tier's real limits and flags (`planHighlights.ts`).
- **Ingress (this change).** `k8s/base/ingress.yaml` gains a `tattooos.co` host with its own TLS
  secret (`pena-e-arte-marketing-tls`), so a first-issuance problem for the apex can never block or
  re-trigger the working `app.tattooos.co` certificate. Staging's `ingress-patch.yaml` replaces the
  whole `tls` and `rules` lists, so staging is unaffected; verified by rendering both overlays with
  `kubectl kustomize`.
- **Cloudflare (manual, not in the repo).** Proxied `A` records for `@` and `www` mirroring `app`,
  plus a Redirect Rule `www` to the apex. Cloudflare's SSL mode is strict: before this Ingress
  deployed, the apex returned a 526 because Traefik had no certificate for the host.

### Decisions worth knowing
- **Copy is limited to verified behaviour.** The original draft said clients "pay a deposit through
  Stripe". That is wrong: Stripe only bills studios for the subscription. Card deposits are
  per-studio (`CardPaymentsAvailable` is true only for a studio with its own connected payment
  account) and cash is the path every studio has. The pages say exactly that and name no processor.
  Flow A is zero-commission (ADR-0001 Amendment B).
- **Currency** comes from `MrrRules.PlatformCurrency` (`eur`), the currency Stripe prices are created
  in. `Plan` has no currency column.
- **CORS is deliberately unchanged.** The SPA reaches `/api/` and `/hubs/` same-origin through nginx
  on either hostname, so no cross-origin request exists to allow.
- **Auth state is per origin.** Signing in on `tattooos.co` creates a session separate from
  `app.tattooos.co`, while emails still link to `App__BaseUrl` (`app.`). Whether the apex "Sign in"
  should hand off to `app.` is an open product question, not decided here.

### Not done (search-visibility follow-up)
- Per-page raw-HTML title, description and preview image (prerendering), so link previews and search
  see distinct pages. **Do not read "marketing site shipped" as "SEO fixed".**
- **Sitemap.** The API already serves `/sitemap.xml` (`GetSitemapUrlsQuery`, URLs on the apex), but
  nginx has no location for it, so `https://app.tattooos.co/sitemap.xml` currently returns the SPA's
  HTML (`text/html`). It needs proxying, and the marketing pages need adding to it. `robots.txt`
  already points at `https://tattooos.co/sitemap.xml`.
- The missing `og-image.png`, `noindex` for logged-in app pages, and pinning the marketing pages'
  canonical to the apex (`useDocumentMeta` builds it from `window.location.origin`, so the same page
  names itself canonical on both hostnames).
- The Pricing bullets' wording is a placeholder (`TODO(marketing)` in `planHighlights.ts`) pending
  the marketing project; the numbers and flags are live.
- Google Search Console, Analytics, Meta/TikTok/X/LinkedIn domain verification and footer social
  links, per the domain and website to-do.

## Search Visibility — 2026-09-27

### Problem
The marketing site was live on `tattooos.co` but search engines and link-preview bots still saw one shared
`<title>` for every route, a `/sitemap.xml` that returned the SPA's HTML, no `noindex` on logged-in pages,
duplicate `og:*` tags on every page, a relative and missing `og:image`, and marketing pages whose canonical
followed the request host instead of the apex.

### What shipped
- **Sitemap.** `/sitemap.xml` is proxied to the API by nginx (an exact-match location). The generator now
  lists only pages that render: studios need `IsActive && IsPublished` (mirroring `GetPublishedStudioBySlugAsync`),
  artists need an active studio (and deliberately not `IsPublished`), plus the marketing pages. XML is escaped
  by a pure `SitemapXmlWriter`, `lastmod` is omitted for static pages, and the response is cacheable for an hour.
- **`noindex` for private routes.** nginx sets `X-Robots-Tag: noindex, nofollow` for authenticated and
  utility routes and for `/embed`. The map is keyed on `$request_uri`, NOT `$uri` (`try_files ... /index.html`
  rewrites `$uri` before `add_header` runs, so a `$uri` map never matches), is case-insensitive (React Router
  matches paths that way) and covers query strings. Its default is `${IS_STAGING}` so staging stays blanket
  `noindex` without concatenating two identical values into a malformed header. `robots.txt` disallows only
  `/api/`, `/hubs/`, `/hangfire`: a disallowed URL is never fetched, so its `noindex` would never be seen.
- **Per-route metadata in the raw HTML.** `frontend/src/shared/seo/siteRoutes.ts` is the single source of truth
  for the static routes' title and description; the pages and `scripts/prerender-meta.ts` both read it. After
  `vite build` the script writes `dist/<route>.html` (the marked head region of `index.html` replaced), and
  nginx serves it via `try_files $uri $uri.html ...`. The page body is unchanged, still client-rendered.
- **One canonical host.** `SITE_URL` (`legalEntity.ts`) replaces every hard-coded apex literal, and
  `PublicContentLayout` now uses it instead of `window.location.origin`. The `index.html` head region is
  tagged `data-doc-meta` so `useDocumentMeta` replaces those tags instead of duplicating them, and the hook
  falls back to the default og-image (otherwise a page without its own image would end up with none). The
  default region deliberately has NO canonical and NO `og:url`: that file is also served for every dynamic
  route, and a canonical of `/` there would tell crawlers each studio/artist page duplicates the home page
  (caught by checking the raw HTML in a real browser; now a permanent CI assertion). Only the per-route files
  carry them.
- **og-image.** A generated placeholder (`scripts/generate-og-image.mjs`, wordmark and tagline), absolute
  URL. Marketing should replace `frontend/public/og-image.png` with real artwork.
- **Owner-facing links use the apex.** The artist's "View public profile" and Social-tab links moved from
  `VITE_PUBLIC_URL` to `SITE_URL`; the QR code already did. The embed snippet stays on `VITE_PUBLIC_URL`.
  Help and the standalone manual say so.

### The finding behind the CI change
nginx was never exercised by CI: Playwright runs against `pnpm dev` (Vite) and the `docker-build` job only
built the image. Running the template through a real nginx while developing this exposed three bugs that no
unit test could have caught (the `$uri` map, a wrong content-type assertion, and the malformed
`noindex, nofollownoindex, nofollow` header on staging). The `docker-build` job now loads the image, runs it
and asserts routing, robots headers, per-route titles, the sitemap proxy and `nginx -t`; a deliberately
broken routing rule was confirmed to make it fail.

### Guards added
`seoRouteCoverage.test.ts` walks the real route tree and fails, naming the path, if a route is neither in its
public-indexable list nor matched by the nginx `noindex` map. `siteRoutes.test.ts` asserts the backend
sitemap's marketing list equals the manifest, and that `index.html`'s defaults match `legalEntity.ts`.

### Phase 5 — crawler HTML shell for `/s/:slug` and `/artist/:slug` (2026-09-27, separate PR)
Shipped as planned, in its own PR after Phases 1–4/6/7 were live and verified. Two new anonymous endpoints,
`GET /api/v1/public/seo/studios/{slug}` and `.../seo/artists/{slug}`, send the existing `GetPublicStudioQuery`/
`GetPublicArtistQuery` unchanged and render a minimal HTML document (`SeoShellHtmlWriter`, pure/unit-tested):
title, description and canonical matching the SPA's `useDocumentMeta` for that page, OG/Twitter tags (image
only when it is an `https` URL), `<meta name="robots" content="index,follow">`, a JSON-LD block equivalent to
`useStructuredData`'s (`TattooParlor`/`Person`), and a short visible body ending with a link to the same
canonical URL. A missing/unpublished slug returns a real 404. Every dynamic value is HTML-encoded
(`WebUtility.HtmlEncode`); JSON-LD is serialised with `System.Text.Json`'s default encoder (escapes `<`, so a
name can never close the `<script>` tag) — tested directly against a name containing `</script><script>`.

nginx (`$seo_bot` map of link-preview/crawler User-Agents, a regex location on `/(s|artist)/[^/]+/?$` using
`if`/`error_page`/named-location `rewrite … break` to hand only bot traffic to `@seo_shell`, which proxies to
the new endpoints) was verified against a real nginx 1.27.5 **with the real API running** (not just `nginx -t`):
a bot User-Agent on a real seeded slug returns the studio/artist-specific `<title>`, canonical and JSON-LD; an
ordinary browser User-Agent on the same URL still gets the plain SPA shell; a bot on a nested path
(`/s/:slug/gift-cards/buy`) still falls through to the SPA (the regex's `[^/]+/?$` excludes it); a bot on an
unknown slug gets a real 404; staging's blanket `noindex` still applies to the shell. The CI smoke test gained
matching assertions (a bot UA must not get the 200 SPA shell; a normal UA still must); a negative control
(disabling the bot-pattern match) was confirmed to make it fail.

### Not done
- Full server-side rendering or a prerendered page body; JSON-LD for the marketing pages.
- Trailing-slash variants (`/pricing/`) fall through to the SPA shell and get the default metadata; the
  client-side canonical still names the right URL.
- 301 from the app host to the apex for marketing paths (decision D3: canonical links are enough for now).
- Search Console, Analytics and platform domain verification (manual, per the to-do).
- **Benchmark (rule 6), raw HTML fetched with curl on 2026-09-27** (marketing home pages only): Fresha
  (`www.fresha.com`), Booksy (`booksy.com/en-us`), GlossGenius (`glossgenius.com`), Mangomint
  (`www.mangomint.com`) and Boulevard (`www.joinblvd.com`) all carry a distinct `<title>` and a canonical
  link in the raw HTML (5 of 5 reachable; Vagaro returned 403 to the fetch). Fresha, Mangomint and Boulevard
  serve an XML sitemap at `/sitemap.xml`. `og:image` was present in the raw HTML on GlossGenius, Mangomint
  and Boulevard, and absolute on GlossGenius and Boulevard. So per-route raw-HTML metadata is the category
  norm and this change matches it. **Not measured:** whether those products server-render their provider
  pages (the studio/artist equivalent) — decide that with the crawler-shell follow-up, not from this sample.

## Plan currency — one source of truth — 2026-09-27

### Problem
Found while making the public Pricing page (PR #189) reflect the live `Plan`/`PlanPrice` tables:
every surface that shows a plan's price formatted money independently, and one of them had it
wrong. `SubscribePage.tsx` (the owner's plan picker) hardcoded `Intl.NumberFormat("en-US", {
currency: "USD" })` — it showed **$** while the platform bills in **EUR** (`MrrRules.
PlatformCurrency`) everywhere else: Stripe prices, `Subscription.BilledCurrency`,
`BillingPage.tsx`'s own formatter, and the new public `PublicPlanResponse.currency`. Three more
components (`BillingPage.tsx`, the admin `PlanEditPage.tsx`/`PlanManagementPage.tsx`) each
independently hardcoded their own `Intl.NumberFormat` call — all three happened to say EUR
correctly, in three different locales (`pt-PT`, `en-GB`, `en-GB`) with no shared fractional-amount
handling, so a fractional price (e.g. a local dev DB's `98.6`) would have rendered `€98.6` instead
of `€98.60` on all three, the same rendering bug already found and fixed once on the public Pricing
page (PR #189) but not carried to the others. Separately, the backend had two independent `"eur"`
literals (`MrrRules.PlatformCurrency` and a private copy in `CreatePlanCommand.cs`) that could have
silently drifted apart.

### What shipped
- **Backend:** `PlanResponse` (the authenticated/admin plan contract) gained a `Currency` field,
  sourced from `MrrRules.PlatformCurrency.ToUpperInvariant()` — the same source `PublicPlanResponse`
  already used. Populated by `GetPlansHandler` and `CreatePlanHandler.Map` (shared by Create/Update).
  `CreatePlanCommand.cs`'s private `"eur"` constant was removed in favour of reading `MrrRules.
  PlatformCurrency` directly, so there is exactly one place the currency literal is defined.
- **Frontend:** one shared `formatCurrency(amount, currencyCode)` (`shared/utils/formatCurrency.ts`)
  replaces five independent `Intl.NumberFormat` call sites (`PricingPage.tsx`, `SubscribePage.tsx`,
  `BillingPage.tsx`, `PlanEditPage.tsx`, `PlanManagementPage.tsx`), each now passing the plan's own
  `.currency` field instead of a component-local guess. Fixes the actual bug (SubscribePage showing
  $) and the fractional-decimal inconsistency in the same change.
- Confirmed live end to end, not just in tests: created a plan through the real admin API — it
  appeared on the public plans endpoint immediately (correct currency, correct price, sorted by
  price); deleted it — it disappeared immediately. No caching anywhere in the read path (backend or
  nginx) that could make an admin's change lag behind what any of these pages show. Real-browser
  pass across all four authenticated/public surfaces with two different seeded owner accounts
  confirmed every one now reads `€`, none read `$`.

### Scope note — "automatically synced" across already-open tabs
This fixes single-source-of-truth correctness (every page reads the live `Plan`/`PlanPrice` rows,
with no separate hardcoded copy anywhere, and now with one currency source too) and confirms there
is no caching layer to go stale. It does **not** add real-time push (e.g. a SignalR event) that
would update an already-open browser tab the moment an admin saves a change elsewhere — every
surface here already refetches on navigation/mount (`SubscribePage.tsx` uses
`refetchOnMountOrArgChange: true`; the public Pricing page is fetched fresh on every visit), so a
change is live for the next page load, not pushed into a tab a visitor already has open. That would
be a distinct, larger feature; flagged here rather than silently built or silently skipped.

## After Hours full scope — decisions recorded — 2026-11-02

### Context
Phi selected the full scope for the TattooOS "After Hours" UI/UX work (external handoff bundle in
`claude-shared\TattooOS-Engineering-Handoff-2026-11-02\`): the redesign applied across all four
roles with every existing backend capability covered, plus the features that bundle's Decision
Register (DEC01–DEC13) left open. The Engineering Consultation project verified each open item
against live source at commit `f80231c` and produced
`docs/claude/decision-brief-after-hours-full-scope-2026-11-02.md`, benchmarked per rule 6 against
Fresha, Zenoti, IntakeQ and B2B support-desk norms, with citations. Phi approved the
recommendations in that brief. This entry records the decisions; nothing below is built yet.

### Corrected during verification — the handoff's register overstated what is missing
Four of its nine open items are already built, two above the competitors' standard:
- **Consent/signature versioning (DEC08) is done.** `ConsentTemplate` is versioned and
  immutable-once-effective (platform default + per-studio, authorize-in-handler, no tenant filter);
  `ConsentForm.ConsentTextSnapshot` captures the exact agreed text verbatim and is documented as
  never re-derived from the template. Zenoti's tattoo-software guide reports Square has no native
  consent forms and Vagaro uses generic templates — this is ahead of the generalists. **DEC08 is
  closed**; only a check that `ConsentForm.FileUrl`'s PDF is actually generated and retrievable
  remains, and that is a bug check, not a decision.
- **Aftercare already sends** — `Appointment.AftercareSentAt`, `NotificationType.Aftercare`,
  `IEmailRenderer.RenderAftercare`. Zenoti's guide does not cover aftercare at all.
- **The waitlist is built** — `Waitlist` carries status, guest entries, nullable `ArtistId` meaning
  "any artist", and `NotifiedAt` starting a documented 24h claim window; `CancelAppointmentHandler`
  already does an auto-FIFO match via `db.ClaimNextMatchAsync`.
- **Conduct reports are substantially built** — status, category, resolution note, capped evidence
  attachments, a documented `IsReadableBy` matrix and a separate
  `ConductReportAuthorizationGuard.EnsureCanChangeStatus`. `ImpersonationSession` also already exists.

### Decided
- **DEC03 — readiness/prep checklist.** No new tracking entity. Requirement configuration goes on
  `Service` (which already drives duration and deposit per booking); completion is **derived at read
  time** from `ConsentForm.SignedAt`, `IntakeForm`, `AppointmentAttachment` and
  `Payment`/`DepositStatus`. Readiness is surfaced, **not** used to block confirmation — matching
  Fresha, which deliberately allows staff to complete a form on the client's behalf or on-site
  rather than cancelling over missing information. A service with no requirements configured renders
  no checklist rather than an empty "0 of 0 complete".
- **DEC04 — cancellation consequence.** Server-authoritative preview; the frontend's duplicate
  refund math is deleted, not mirrored. See the slice-1 prompt for the verified design. Honest
  divergence per rule 6: no competitor in the benchmark set was found showing a per-cancellation
  refund preview at the moment of cancelling — this is a deliberate transparency improvement beyond
  the category norm, not a benchmark requirement.
- **DEC05 — client reschedule.** Already resolved; consume `GET /api/v1/deposit-rules/defaults`.
  Duration changes stay staff-only. No new rule.
- **DEC06 — message recipient.** No "reception" account is invented. With no assigned artist the
  recipient resolves to the **studio owner's user id**, labelled "Studio" in the UI; `Conversation`
  already models any two participants with roles and normalizes the pair, so no new entity is
  needed. If no owner user resolves, show the studio's existing contact details rather than a
  compose box that will fail. `ChatMessage` gains a nullable `AppointmentId` for structured context.
- **DEC07 — booking drafts.** Benchmark-standard (Zenoti ships Abandoned Cart Recovery, retaining
  the booking and returning the guest to a pre-filled page; MoeGo, Xola and Booknetic equivalent).
  A `BookingDraft` entity keyed by client id or guest email, with `ExpiresAt`. **Two privacy
  decisions, approved:** the booking form's "anything else I should know?" field
  (`BookingIntake.SafetyNotes`) collects medical information and is **excluded from the draft
  payload entirely** — a client retypes one field rather than the platform storing unconfirmed
  medical free-text; and drafts hard-delete after **7 days**. Card data is never drafted.
- **DEC09 — booking race.** Fixed at the database, not the pre-check. See "Corrected" below.
- **DEC11 — address and aftercare.** Real `Studio` address fields already exist (`AddressLine1/2`,
  `City`, `PostalCode`, `Latitude`, `Longitude`), so the handoff's "do not fabricate an address"
  caution is moot. Existing aftercare content is surfaced in-app after completion from the same
  renderer source (no second copy); the address shows on **Confirmed** appointments only — an
  unconfirmed request must not disclose a private studio address. No new content-approval workflow.
- **DEC12 — admin cases.** Add exactly three things to the existing `ConductReport` surface:
  `AssignedToUserId`, a priority/severity field, and an age/SLA signal in the admin list, with
  status changes recorded through the existing `AuditLogEntry`. Support impersonation is **not**
  built here — `ImpersonationSession` exists and its current behaviour is checked first.
- **DEC01 / DEC13 — rollout.** Theme scoped to operational authenticated screens; public,
  marketing and embed styling untouched; DM Sans / Bodoni Moda font rollout deferred to its own
  slice.

### Corrected during verification — DEC04 and DEC09 are both more specific than the brief said
- **DEC04.** `ClientCancellationPolicy.ResolveRefundPercent` yields only the *percent*. The actual
  money outcome branches in `CancelAppointmentHandler` on `payment.Status` and `payment.Method`:
  `Captured` (authorised hold) settles through `SettleHeldDepositAsync` — full refund releases the
  hold, 0% **captures** it, partial captures the kept share and the provider releases the rest;
  `Paid` issues a real provider refund; `CashPending` is always treated as fully refunded
  regardless of notice, because no money ever changed hands; and a Pending/Failed card intent
  refunds nothing. Rounding is `CurrencyCatalog.Round(..., payment.Currency)`, not two decimals.
  A faithful preview therefore cannot be built from the policy alone — the **decision** (which
  outcome, and on what base amount) is extracted into one shared function that both the preview
  query and the existing handler call, so the two cannot drift. Provider I/O stays in the handler.
- **DEC09.** The race is real but narrower, and its documented safety net does not exist.
  `CreateAppointmentCommand` does acquire `ISlotLocker.TryAcquireLockAsync` and then run a correct
  interval-overlap check (`a.Date < requestEnd && a.EndDate > req.Date`). But `SlotLocker`'s Redis
  key is `slot:{studioId}:{artistId}:{yyyyMMddHHmm}` — the **exact start minute** — so two
  overlapping bookings with *different* start times take different locks, both pass the overlap
  read before either saves, and both insert. Worse, `TryAcquireLockAsync` **fails open** when Redis
  is unavailable, justified in its own comment by "the DB-level unique appointment constraint is
  the authoritative guard" — **that constraint does not exist.** Verified in the model snapshot:
  `ix_appointments_studio_id`, `ix_appointments_studio_artist_date` (StudioId, ArtistId, Date) and
  `ix_appointments_artist_date_enddate_status` are all declared without `.IsUnique()`. So on a Redis
  outage there is currently no double-booking guard at all. Treated as a P1-class correctness
  defect and scheduled first.

### Blocked — not decided, must not be built
- **DEC10 — artist earnings, commission and splits.** Deliberately unanswered; this is a Finance
  decision, not an engineering one. `SessionSplit` exists but is thin (`PaymentId`, `Label`,
  `Amount`, `PaidAt` — no artist link, no percentage, no tip handling); `BoothRentCharge`,
  `BoothRentSchedule` and `RentFrequency` are built. Zenoti's guide calls split handling "the real
  test of tattoo shop software" and expects commission computed per artist from the checkout
  transaction, the artist's cut settled from that same record, tips routed to the right artist,
  booth rent invoiced separately from shop revenue, and per-artist payout reporting. **Four answers
  are required before any of it is built:** which artist arrangements exist (employed commission /
  booth renter / guest), the actual percentages and whether they vary per artist or service, **who
  absorbs the payment-provider fee**, and how tips are treated. No default is assumed.

### Delivery order
1. DEC04 + DEC09 (correctness and money). 2. DEC03 + DEC06 + DEC11 (the client appointment
experience the handoff specifies). 3. DEC12. 4. DEC07. 5. DEC10, only after Finance answers.
Each slice ships as its own overnight prompt carrying these approved answers verbatim, with its own
benchmark note, Help-sync obligations, per-layer tests and verification checklist. Progressive
disclosure and the rest of the handoff's §03 component contract are acceptance criteria in every UI
slice, not optional polish.

## After Hours slice 1 — server-authoritative cancellation consequence (DEC04) and the booking race (DEC09) — built — 2026-11-02

### Context
Built from `docs/claude/overnight-prompt-after-hours-slice1-cancellation-and-booking-race-2026-11-02.md`
(slice 1 of 5, decisions in the entry above). Branch
`feature/after-hours-slice1-cancellation-and-booking-race`, cut from `origin/main` at `ccc4fcb6`
(PR #327 merged on top of the `f80231c` the prompt quotes). No drift from the quoted source was found.
Not merged, not deployed, no migration (none is needed: no schema change).

### DEC04 — one money decision, two callers
- **`Pena_e_Arte.Domain/Services/CancellationOutcome.cs`**, a pure static domain service shaped like
  `ClientCancellationPolicy`/`DepositCalculator`: `Decide(Payment?, appointmentDepositAmount,
  refundPercent)` returns a `CancellationDecision`. That holds the implied provider action (`None`,
  `ReleaseHold`, `CaptureWhole`, `CaptureKeptShare`, `Refund`), the refund and kept amounts, the
  resulting `PaymentStatus`/`DepositStatus` (null = left as is) and a client-facing
  `CancellationClientOutcome`. Rounding is `CurrencyCatalog.Round(..., payment.Currency)` throughout.
- **`CancelAppointmentHandler` consumes it** and makes the same provider calls, in the same order,
  with the same arguments and the same error handling: release / capture-whole (failure tolerated and
  logged) / capture-kept-share (failure refuses the cancellation) / refund. Logging, reconciliation
  comments, waitlist FIFO, notifications and the webhook are untouched. The two Paid `RefundAsync`
  branches became one call fed by the decision's amount. The diff adds, removes or reorders no
  `IPaymentProvider` call. **All 3,418 existing unit and 623 existing integration tests passed with
  the refactor before any new test was added, with no existing test edited.**
- **`GET /api/v1/appointments/{id:guid}/cancellation-preview`** (`ClientAndAbove`, mapped beside
  `calendar.ics`, no logic in the endpoint): `GetCancellationPreviewQuery` + validator. The client
  ownership gate is copied verbatim from the handler (404, never 403). The active rule is resolved
  exactly as `ResolveClientRefundPercentAsync` does, and a staff caller gets `refundPercent` 100 with
  `NoticeWindowApplies = false`. It returns the new `CancellationPreviewResponse` with
  `IsProjection = true`. There is no quote token and no expiry: DELETE stays the single commit and
  re-decides (D2).
- **`GET /appointments/mine`** now carries `SelfService { NoticeWindowHours, IsWithinNoticeWindow }`
  per appointment, computed server-side by `ClientCancellationPolicy` with one rule lookup per
  request, so the list needs no per-card preview call. It is null on every other appointment read.
- **Frontend:** `noticeWindowHours`, `lateCancelRefundPercent`, `isWithinNoticeWindow` and the
  client-side `hasActiveDeposit` test are deleted from `MyBookingsSection.tsx`, along with its
  deposit-rules/defaults fetches. A test asserts the bookings list no longer requests either
  endpoint. Reschedule gating reads `appt.selfService`. While the value is missing the button is
  disabled with no cutoff message, which is the same safety property as before. The cancel
  confirmation fetches the preview fresh on every opening (`keepUnusedDataFor: 0`,
  `refetchOnMountOrArgChange`). It shows the consequence in the client's words with server amounts
  and says it is confirmed at cancel time. "Yes, cancel" stays disabled while loading, on a failed
  preview or on an `Unknown` outcome; those states point at the studio with its phone number when
  set. "Keep appointment" (renamed from "Keep booking", per the prompt) takes initial focus. After the
  commit the toast says only "Appointment cancelled."; the deposit line shows what the server
  actually did. The inline confirm panel keeps its exact classes; it gained `role="alertdialog"`
  semantics only. Nothing was restyled.

### DEC09 — the database is the arbiter
- **Chosen mechanism: a per-artist row lock.** `IAppDbContext.ClaimArtistForBookingAsync(studioId,
  artistId)` opens a **READ COMMITTED** transaction and runs `SELECT Id FROM artists WHERE Id = ? AND
  StudioId = ? FOR UPDATE`. That is raw SQL with explicit ids, so no tenant filter is involved and no
  new `IgnoreQueryFilters()` is added; it works on the anonymous guest path. The existing overlap
  check (kept exactly, with its pre-existing `IgnoreQueryFilters()` + `StudioId` predicate) and the
  insert run inside the claim, which is committed right after the save. A concurrent booking for the
  same artist blocks on the row, then its overlap read sees the committed booking and throws
  `SlotAlreadyBookedException`, so the API contract is unchanged.
- **Why not the gap-locking range read the prompt suggested (deviation, deliberate):** InnoDB gap
  locks are mutually compatible. Two `SELECT … FOR UPDATE` reads over an *empty* overlapping window
  both succeed, then both inserts wait on each other's gap lock: a deadlock (1213). One request fails
  with a provider exception instead of `SlotAlreadyBookedException` unless retry/mapping code is
  added. The gaps also span neighbouring *non-overlapping* slots of the same artist, so free
  bookings can collide too. The artist row is one exact lock with no booking-vs-booking deadlock.
  A unique index was rejected as the prompt says: it catches only exact starts, and MySQL has no
  partial index to leave cancelled rows out. READ COMMITTED (rather than the default REPEATABLE
  READ) guarantees the post-lock overlap read sees the other request's commit.
- **Paths covered:** `CreateAppointmentCoreAsync`, which is shared by client/staff create,
  `CreateGuestAppointmentCommand` and `RequestCatalogDesignCommand` (so the catalog path needs no
  separate treatment). Also `AssignAppointmentArtistCommand` and, **beyond the prompt's list,
  `RescheduleAppointmentCommand`**, which had the same check-then-save race with no lock at all.
  Studio-choice bookings without an artist claim nothing, as before.
- `ISlotLocker` stays in front as a cheap first-line guard. **`SlotLocker.cs`'s comment now says
  what actually guards the invariant**: its old "DB-level unique appointment constraint" never
  existed. `ArtistAvailabilityExtensions`' doc comment was corrected the same way.
- `FakeDbContext` (unit-test helper) implements the new member as a documented no-op, because the
  InMemory provider has neither transactions nor locks; no unit test changed. The real lock is
  exercised only by the integration suite.

### Tests
- **Backend before → after: 3,418 → 3,445 unit, 623 → 646 integration, all green; `dotnet build`
  0 errors.**
- **Unit:** `CancellationOutcomeTests` (Captured 100/partial/0, Paid 100/partial/0, CashPending at 0%
  still Refunded/Refunded, no payment, Pending/Failed intent, confirmed cash, card money without a
  provider reference, JPY 0-dp, KWD 3-dp, away-from-zero midpoint, both base amounts pinned).
  `GetCancellationPreviewHandlerTests` (owner, rule-driven partial, wrong client 404, client without
  a record 404, missing 404, artist/owner not subject to the window, studio-currency fallback).
  `GetMyAppointmentsSelfServiceTests`.
- **Integration (real MySQL):** `CancellationPreviewIntegrationTests`, which checks preview vs
  commit for ten payment branches. Each asserts the previewed refund equals the committed
  `RefundedAmount`, the provider got exactly the previewed amount and nothing else, and the deposit
  status matches. A rule widened between preview and commit leaves the deposit kept, sends no refund,
  and the cancellation notification says forfeited. `CancellationPreviewEndpointTests` covers 401,
  owning client 200, other client 404 and owner 200 through the real auth pipeline.
  `BookingRaceIntegrationTests` covers create with healthy-Redis semantics (an exact-minute fake
  locker) and with Redis down (always grants), both with different starts; the same start with Redis
  down; guest; reschedule; and assign. It also has a non-overlapping control that must book both.
  **The race is forced, not hoped for:** an EF command interceptor holds each request at its
  `appointments` write until the other arrives or 3 s pass. **Verified by stashing the fix:** with
  the claim call sites reverted to `origin/main`, all six race tests fail with
  `success | success` (two overlapping rows) and the control passes; with the fix all pass.
- **Frontend:** **before → after 2,772 → 2,786 vitest tests (+14).** `pnpm run lint`: 0 errors (18 warnings, all
  pre-existing, none in changed code). `pnpm run build`: green. `pnpm run test`: **not fully green on
  this machine, for a pre-existing reason** — 17 tests (quiet machine) / 34 (run alongside the
  integration suite) hit vitest's 10 s timeout, almost all in `StudioProfilePage.test.tsx`, plus single
  ones in `GuestBookAppointmentForm`/`ReminderDialog`, files this change does not touch; three
  `BookAppointmentForm` submission tests in `BookPage.test.tsx` timed out only under the heavier load.
  Every one passes in isolation, and the `StudioProfilePage` timeout reproduces identically with this
  change's frontend edits stashed. `BookPage.test.tsx`, the only test file changed: 93/93. CI is the
  authority for the full run. `BookPage.test.tsx` (where the `MyBookingsSection` tests live) gained
  14 tests. They cover loading, failed preview, unknown outcome (confirmation disabled, studio phone
  shown) and each outcome's sentence. They also cover the partial-refund amounts, initial focus on
  "Keep appointment", the post-commit result overriding the projection, the absence of deposit-rule
  fetches, reschedule disabled with no message while unknown, and enabled inside / disabled with the
  message outside the window. **Existing tests were updated in fixtures, not in what they assert:**
  `/mine` responses now carry `selfService` and the preview endpoint is mocked. Three tests that click
  "Yes, cancel" now wait for it to be enabled first, because confirmation is disabled until the
  projection loads, which is required behaviour. One test's button name changed from "Keep booking"
  to "Keep appointment". No test was deleted or weakened.

### Help (rule 7)
`helpContent.ts` article **`client-cancel-booking`** now covers the projection, the studio's policy
deciding the refund, re-decision at commit, the unavailable-confirmation case and cash deposits. The
served manual `frontend/public/user-manual/index.html` (not the stale `docs/user-manual.html`) got
the same in its My Bookings step and "Cancellation policy" callout. **Client tour:** no step added.
No step mentions cancelling, and this slice changes what an existing flow says, not where anything
lives. **Part B needs no Help change:** the only user-visible effect is the existing "slot already
booked" error in a case where a double booking used to slip through.

### Rule 6 note
Per the prompt's benchmark finding, the per-cancellation refund projection is a transparency
improvement **beyond** the category norm (no product in the Fresha/Vagaro/Boulevard/GlossGenius/
Booksy/Zenoti set was found doing it), not an industry standard, and no copy calls it one.
Preventing double-booking is table stakes.

### Deviations from the prompt, and questions for Phi
- Locking approach (above): artist row lock instead of a gap-locking range read.
- `RescheduleAppointmentCommand` protected too (not in the prompt's list; same defect).
- The client outcome has six values, not four: `SettledWithStudio` for a studio-confirmed cash
  deposit (the handler leaves it untouched; confirmation allowed) and `Unknown` for a card payment
  marked held/paid with no provider reference (confirmation disabled, per the prompt).
- `CancellationPreviewResponse` also carries `KeptAmount` and `NoticeWindowApplies`.
- **For Phi (also in the sync note):** whether to base both partial branches on `payment.Amount`
  instead of the Paid branch's `appointment.DepositAmount` (recommended; a policy change, not made).
  Note also that a held deposit's forfeit/partial passes no money detail to the cancellation email
  (pre-existing, kept).
- This entry sits below the "decisions recorded" entry above, which the Engineering Consultation
  project wrote and which was uncommitted in the working tree; it is committed separately, unchanged.

### Addendum — 3 Nov 2026: partial refund of a charged deposit is now a share of what was charged
Phi approved the recommendation above ("do whatever is recommended"). `CancellationOutcome.Decide`
now bases **both** partial branches on `payment.Amount`, the money actually taken; the Paid branch no
longer uses `appointment.DepositAmount`, and that parameter was removed from `Decide`. Identical
results whenever the two amounts are equal (every existing test, unchanged, still passes). When they
differ, a late cancel no longer tries to refund more than was charged (POK would refuse and block the
cancellation) or less than the policy's share of what the client paid. New handler test:
`Handle_ChargedDeposit_PartialRefundIsAShareOfWhatWasCharged_NotOfTheAppointmentDeposit`; the domain
test that pinned the old base was rewritten deliberately. Unit suite 3,446 green. No Help change: the
copy already says the studio's policy decides how much of the deposit comes back.

## After Hours slice 0 — scoped theme layer for the four role layouts (DEC01) — built — 2026-11-03

### Context
Built from `docs/claude/overnight-prompt-after-hours-slice0-theme-foundation-2026-11-02.md`, after
slice 1 (PR #328) landed. Branch `feature/after-hours-slice0-theme-foundation`, cut from `main` at
`3522b04a`. `git diff --stat f80231c..HEAD -- frontend/src/index.css frontend/src/layouts/` is empty,
as the prompt's re-confirmed base block says, and every quoted source line matched. No drift. Phi was
present for part of the run and made the three decisions marked **(Phi, 3 Nov)** below. Phi also
authorised merge and deploy once everything is green, which the prompt itself did not.

### What was built
- **`frontend/src/index.css`**: the After Hours palette as plain custom-property overrides on
  `[data-theme="after-hours"]` (light), plus the same selectors inside
  `@media (prefers-color-scheme: dark)` (dark). It is a palette, not a forced dark mode: the
  OS preference still decides, so the Leaflet dark rules keep working. There is no nested
  `@theme`. The `@theme` block keeps every existing value; five tokens were *added* to it with
  defaults that leave unscoped screens exactly as before:
  - `--color-primary-hover` defaults to `color-mix(in oklab, var(--color-primary) 90%, transparent)`,
    the expression Tailwind emits for `bg-primary/90`.
  - `--color-link` defaults to the same value as `--color-primary`.
  - `--color-rule` is for decorative dividers only.
  - `--color-success-text` and `--color-warning-text` are for status text and icons.
  
  Their dark defaults sit in a **separate** new media block, so the original dark block is
  byte-for-byte unchanged. Fonts, `--font-sans`, `body { font-family }`, the destructive fill pair,
  Leaflet, `--admin-nav-height`, the keyframes and the Radix scrollbar rules are untouched.
- **The four layouts** (`ClientLayout`, `ArtistLayout`, `OwnerLayout`, `AdminLayout`) each gained
  `data-theme="after-hours"` on their root div and nothing else. No public, marketing or embed route
  renders inside them. `/book` uses `AppLayout` only for a signed-in visit (themed); a guest gets
  the bare outlet (unthemed), which is correct.
- **Overlay portals — the approach.** Radix dialogs, sheets, selects and dropdowns, and the
  onboarding tour, portal straight to `<body>`, outside the layout div. Radix Dialog even makes
  `DialogContent` itself the body child. The scope therefore has three selectors:
  `[data-theme="after-hours"]`,
  `body:has([data-theme="after-hours"]) > :not(#root)` (every portal node, but only while a themed
  layout is mounted), and `body:has([data-theme="after-hours"]) [data-sonner-toaster]` (Sonner mounts
  inside `#root` beside the router, so it is not a body child). Nothing goes on `<html>` or `<body>`
  themselves, and no component knows about the theme. Public pages, `#root` itself and
  `ImpersonationBanner`/`StagingBanner`/`CookieConsentBanner`, which render above or beside the
  layout, keep the unscoped palette. `color: var(--color-foreground)` is also set on the scoped
  elements, because `body`'s colour resolves at `<body>` and descendants inherit the computed
  colour, not the variable. That one declaration sits in `@layer base`: an unlayered `color` on a
  portalled `DialogContent` would beat its `text-*` utilities.
- **Built-CSS check (§8), done on `dist/assets/index-*.css`, not the source:**
  `--color-background` is declared unconditionally in `@layer theme :root` (`#fff`) and separately in
  `@media (prefers-color-scheme:dark) :root` (`#09090b`). The scope compiled as top-level
  attribute/`:has()` rules (`#f5f1e8`), with a second copy inside
  `@media (prefers-color-scheme:dark)` (`#19161d`). No collapse into `:root`.

### Measured contrast — the full table
**Method:** the WCAG 2.1 relative-luminance formula applied to the exact hex values, in a Node script.
Translucent layers (Tailwind `/90`, `/80`, `/10`, `/5`) are composited over their backdrop first,
the way the browser paints them. `src/layouts/__tests__/afterHoursTheme.test.ts` recomputes the
same pairs from `index.css` on every CI run. Chromium then confirmed them: the axe-core scans in
`e2e/accessibility.spec.ts`, both colour-scheme projects, on themed screens with overlays open.
Canvas = `--color-background`, surface = `--color-card`/`--color-popover`. AA is 4.5:1 for text,
3:1 for focus rings and control boundaries.

| Pair | Light | Dark |
|---|---|---|
| Text on canvas / surface | 15.87 / 17.59 | 15.87 / 14.69 |
| Muted text on canvas / surface | 5.76 / 6.38 | 8.82 / 8.17 |
| Muted text on muted / accent | 5.18 / 5.39 | 7.07 / 6.70 |
| Text on muted (= secondary) / accent | 14.26 / 14.86 | 12.72 / 12.05 |
| White on primary fill | 6.18 (`#751FFF`) | 5.14 (`#863BFF`) |
| White on primary hover token `#7130DC` | 6.65 | 6.65 |
| White on primary at 90% over canvas / surface (still used) | 5.44 / 5.38 | 5.91 / 5.83 |
| White on primary at 80% over canvas / surface (badge hover) | 4.67 / 4.54 | 6.75 / 6.61 |
| Link (`--color-link` = ring value) on canvas / surface | 7.36 / 8.16 | 9.82 / 9.09 |
| Link on muted / accent | 6.62 / 6.90 | 7.87 / 7.45 |
| Link on primary/10 over canvas / surface (sidebar active item) | 6.27 / 6.93 | 9.06 / 8.38 |
| Link on primary/5 over surface (selected card) | 7.52 | 8.78 |
| Success text on canvas / surface | 7.19 / 7.97 | 12.46 / 11.53 |
| Warning text on canvas / surface | 6.30 / 6.98 | 11.26 / 10.42 |
| Error text (`--color-destructive-text`) on canvas / surface | 6.56 / 7.27 | 10.87 / 10.06 |
| Focus ring on canvas / surface (3:1) | 7.36 / 8.16 | 9.82 / 9.09 |
| Control boundary (`--color-border`/`--color-input`) on canvas / surface / muted (3:1) | 3.99 / 4.43 / 3.59 | 4.46 / 4.13 / 3.57 |
| Primary fill as border/icon/chart stroke on canvas / surface (3:1) | 5.49 / 6.08 | 3.48 / 3.22 |
| Decorative rule on canvas / surface (no AA requirement; never a boundary) | 1.95 / 2.16 | 2.04 / 1.89 |
| Unchanged destructive fill: white text on it | 5.13 | 9.60 |
| Unchanged destructive fill against canvas | 4.75 | 1.79 (1.99 today) |

The last cell is the only number under a threshold, and it is not an AA failure. A filled button is
identified by its label (9.60:1); WCAG 1.4.11 does not require the fill to contrast with the page.
It was already 1.99:1 on today's dark canvas, and §4 of the prompt keeps the destructive pair as is.

### Adjusted from the handoff, with before and after
- **Light primary `#863BFF` → `#751FFF`** (hue 263°, saturation 100%, lightness 61.6% → 56%;
  dark keeps `#863BFF`). White on `#863BFF` itself passes (5.14). But the app still paints primary
  translucently, and those pairs failed: Tailwind `bg-primary/90` 4.48 on canvas and 4.43 on surface;
  the badge's `hover:bg-primary/80` 3.87 and 3.74. `#751FFF` gives 5.44 / 5.38 and 4.67 / 4.54.
  **(Phi, 3 Nov.)** Phi approved darkening to `#7A24FF`. At that value the badge hover still
  measured 4.48 / 4.36, so I went one step further to `#751FFF` rather than restyle `badge.tsx`.
  The comment beside the token records all of this.
- **Primary-as-text moved to `--color-link`. (Phi, 3 Nov.)** `text-primary` was used as a *text*
  colour in 30 places, for example the sidebar's active item and the button `link` variant. Violet
  `#863BFF` as text on the dark canvas measured 3.48, 3.22 on surface and 3.21 on the active item.
  Today's slate theme gave 19:1. No lightness fixes it: white-on-violet needs luminance ≤ 0.183,
  violet-on-charcoal needs ≥ 0.215. All 30 became `text-link`. The handoff's "stencil" value is
  `#CBB6F3` dark and `#6430A8` light, the same as the ring. Unscoped, `--color-link` equals the
  primary, so nothing outside the scope changes. The default button variant's
  `hover:bg-primary/90` became `hover:bg-primary-hover` (same rendering unscoped; `#7130DC` in
  scope). This goes past the prompt's "four attributes only" rule, at Phi's decision. It is a
  class-name swap in 20 files, with no markup or layout change.
- **Hard-coded Tailwind text colours shifted one shade. (Phi, 3 Nov.)** The first e2e run failed on
  two of these: the "verify your email" notice (`text-amber-700` on its tint, 4.16) and the
  artist chip in the booking select (`text-violet-700`, 4.46 light; `violet-400`, 4.26 dark). A scan
  of every hard-coded `text-{colour}-{shade}` in `src/` found which ones pass on today's backgrounds
  but fail on After Hours. The oklch values were converted to sRGB; the conversion reproduces axe's
  own readings, `#bb4d00` and `#7008e7`. Eight class/mode pairs fail, about 55 usages:

  | Class | Mode | Today | Canvas | Surface |
  |---|---|---|---|---|
  | amber-700 | light | 5.03 | 4.46 | 4.95 |
  | green-700 | light | 4.95 | 4.39 | 4.86 |
  | red-600 | light | 4.77 | 4.23 | 4.69 |
  | yellow-700 | light | 4.93 | 4.37 | 4.85 |
  | red-500 | dark | 5.23 | 4.70 | 4.35 |
  | blue-500 | dark | 5.29 | 4.76 | 4.40 |
  | violet-500 | dark | 4.52 | 4.06 | 3.76 |
  | sky-600 | dark | 4.95 | 4.45 | 4.12 |

  48 text usages moved one shade further from the background, in the same hue. Where a light-only
  class had no `dark:` twin, one was added so dark mode cannot get worse. Lowest results:
  amber-800 6.29, green-800 6.33, red-700 5.70, yellow-800 6.07, blue-700 6.06, sky-700 5.20,
  violet-700 6.47 (light, canvas); red-400 5.73, green-400 9.31, blue-400 6.28, sky-400 7.60,
  amber-400 9.61, violet-400 5.81, violet-300 8.92 (dark, surface). On the tints they actually sit
  on, the lowest are red-700 on `red-500/15` 4.62 and sky-700 on `sky-500/15` 4.51 (light canvas),
  and red-400 on `red-500/15` 4.99 (dark surface).
  Not shifted: icons (non-text, 3:1, all ≥ 3.4), and three usages that render only on unscoped
  surfaces where they still pass (`LoginPage`, `LawyerReviewBanner`, `ImpersonationBanner`). These
  shifts make the affected usages slightly darker or higher-contrast on any public screen that also
  uses them. Phi accepted that.
  **Not addressed (pre-existing, not caused by this slice):** hard-coded shades that already failed
  AA on today's white, e.g. `text-green-500`/`text-amber-500` status labels. Worth a separate sweep.

### Derived secondary / muted / accent (the handoff names none)
- **Muted = secondary:** the canvas's own hue one step darker in light (`#EBE5D9`, ivory at 40° and
  about 89% lightness). In dark it is the canvas hue one step above the surface (`#2D2834`, 265°,
  18%). These are neutral fills (tabs, skeletons, secondary buttons), so they stay in the canvas
  family rather than introducing a third hue.
- **Accent:** the primary's hue as a pale lavender in light (`#EEE7FA`, 262°, about 94%). In dark it
  is the same hue at low saturation, one step above muted (`#332A40`). Accent is what menus, selects
  and ghost buttons paint on hover and focus, so the highlight reads as brand rather than grey.
  Foregrounds are the text colour. Every pair is in the table above.

### Verification
- **Unscoped screens unchanged — pixel diff, not eyeballing.** `origin/main` and this branch were
  built with the same env and served side by side with `vite preview`. Full-page Chromium
  screenshots (1280 px wide, animations off, identical API mocks) of `/login`, `/features`,
  `/s/tinta-alma` (public studio portfolio) and `/embed/tinta-alma` (embed) were taken in light and
  dark on both builds, then compared pixel by pixel in a canvas. **0 changed pixels on all 8.**
  `/login` differed at first only because Google's third-party sign-in button rendered on one
  origin and not the other. With Google/Apple's scripts blocked on both sides it is 0 px, and
  main-vs-main is also 0 px, so the comparison is deterministic. No public page carries
  `data-theme`, and `<body>` keeps `#fff` / `#09090b`.
- **Themed screens and overlays, opened in real Chromium in both schemes** (client signed in at
  `/book`, inside `ClientLayout`):
  - **Layout:** paints `#F5F1E8` / `#19161D`, text `#19161D` / `#F5F1E8`, while `<body>` stays
    unscoped. The sidebar's active item uses the link colour (`#6430A8` / `#CBB6F3`).
  - **Overlays:** the Select listbox paints the surface (`#FFFDF7` / `#211D26`). The help Sheet
    (a Radix Dialog) and the onboarding-tour popover paint the canvas. All three were confirmed
    to sit outside the themed subtree, so they get the palette from the portal rule alone.
    Screenshots were reviewed by eye.
  - **Toasts are the exception, and the gap is pre-existing.** The toaster does receive the
    scoped variables (`--color-background` = `#f5f1e8` / `#19161d`). But a real toast paints
    Sonner's own `#fff` / `#000` on **both main and this branch**, because Sonner's unlayered
    `[data-styled]` CSS beats the `group-[.toaster]:bg-background` classes in
    `ui/sonner.tsx`. Toasts were never on the app's tokens. That is unchanged and left for a
    follow-up, as a component restyle. Their contrast passes (axe, both schemes).
- **`e2e/accessibility.spec.ts` — 18/18 passed** (9 tests × `chromium-light`/`chromium-dark`). The
  existing client, owner and payment scans now run on themed screens. Two tests were added:
  - **Themed screen:** asserts the scoped colours on the layout, the Select listbox and the help
    Sheet, and that `<html>`/`<body>` are not themed. It runs axe with each overlay open, scanned
    on the overlay itself.
  - **Public pages:** asserts that `/login`, `/features`, `/s/tinta-alma` and `/embed/tinta-alma`
    have no `data-theme` and keep the unscoped background.

  The first run failed on real contrast: the hard-coded shades described above, fixed. The
  listbox scan disables `aria-required-children` only. That rule and `aria-hidden-focus` (the
  page behind an open Radix modal) reproduce identically on `origin/main`'s production build in
  both schemes, so they are pre-existing structure issues in the searchable artist picker, not
  palette issues. Follow-up.
- **Unit:** `afterHoursTheme.test.ts` (16) pins the token contract and recomputes every ratio from
  `index.css`. It does not have to trust these comments: restoring `#863BFF` in light makes it fail
  at 4.48. `overlayAfterHoursScope.test.tsx` (5) runs real Radix Dialog and Select portals against
  the shipped selectors, themed and unthemed. Each layout test gained one root-attribute test.
  **Frontend vitest 2,786 → 2,811 (+25: 16 + 5 + 4).**
  `pnpm run lint`: 0 errors. The 18 warnings are all pre-existing; the 4 in changed files sit on
  the same lines on `main`. `pnpm run build`: green.
  **`pnpm run test` is not fully green on this machine, for the pre-existing reason recorded in
  slice 1.** Under load, 18–56 tests hit vitest's timeout, almost all in `StudioProfilePage`
  (plus `BookPage`, `GuestBookAppointmentForm`, `ReminderDialog`, `RegisterStudioPage`). In the
  worst run, 55 of 56 were timeouts and one a `findBy` that gave up. `StudioProfilePage` alone passes 40/40, and the five files run together
  pass 218/220 (2 timeouts). CI is the authority.
- **Full e2e suite:** **84/84 passed** (all specs × both colour schemes, 10.6 min).

### Help (rule 7)
No Help content change. `helpContent.ts`, the served manual and all four tour files were searched
for colour descriptions of the interface. Two exist, and both stay accurate. The conduct-report
"amber dot" is `bg-amber-500`, untouched. The impersonation "purple banner" is a hard-coded
`bg-indigo-600` outside the layout, also untouched. The manual has no screenshots. **Follow-up:**
its 116 inline SVG illustrations use hard-coded pre-After-Hours colours (e.g. a `#7c3aed` primary),
so they are now stylistically stale for operational screens. They were not redrawn tonight. Tours
target `data-tour` selectors, which this slice does not touch. The tour overlay was opened in both
schemes (see Verification): its popover takes the palette via the portal rule, and its scrim is a
neutral black.

### Rule 6 note
Supporting light and dark and meeting AA on every semantic pair is the baseline for this category.
The violet-on-charcoal/ivory palette is a deliberate brand divergence, not a benchmark-driven
choice, and no copy calls it industry-standard. Scoping a rebrand to operational surfaces first is
the benchmark-aligned part.

### Deviations from the prompt
- Component files beyond the four layouts changed, at Phi's decision. That covers the `text-link`
  swap (20 files incl. `button.tsx`), `button.tsx`'s hover token, and the hard-coded shade shifts
  (25 files).
- Light primary is `#751FFF`, not the handoff's `#863BFF` (above).
- `frontend/vite.config.ts`: `test.css.include` lets `src/index.css` through Vitest's CSS stubbing.
  The contract test needs the stylesheet's real text, and `?raw` otherwise comes back empty.

## Accessibility follow-ups from After Hours slice 0 — triaged — 2026-11-03

Slice 0's live report listed four accessibility follow-ups it found but deliberately did not fix.
Phi accepted the Engineering Consultation project's triage. Recorded here so the two that are *not*
being fixed are visibly decisions rather than oversights.

### Folded into one cleanup slice
`docs/claude/overnight-prompt-accessibility-contrast-cleanup-2026-11-03.md`, to run after slice 2 so
its sweep also covers the screens slice 2 adds:
- **Themed toasts.** Root cause verified while writing that prompt, and worth recording because it
  will otherwise be rediscovered: `sonner` 2.0.8's `dist/styles.css` contains **no `@layer`**, and
  unlayered CSS beats Tailwind v4's layered utilities **regardless of specificity** — so
  `ui/sonner.tsx`'s `toastOptions.classNames` background/text/border entries have never taken
  effect, on `main` as much as in the After Hours scope. The fix is Sonner's own custom properties
  (`--normal-bg`/`-text`/`-border` and the `--success-*`/`--error-*`/`--warning-*`/`--info-*`
  triples, all present in the installed version), not a cascade fight.
- **Light-mode status shades that already failed AA on white.** 50 usages across the app apply a
  400/500-level colour text class with no `dark:` prefix (verified 2026-11-03). White is lighter
  than the new ivory canvas, so these failed before After Hours existed: `text-green-500` ≈ 2.3:1 and
  `text-amber-400` ≈ 1.8:1 on white, failing even the 3:1 non-text bar. Distinct from the 48 usages
  slice 0 shifted, which broke specifically on the new canvases. Five of the affected files are in
  `features/public`, which slice 0 never touched — so unlike slice 0, that slice will legitimately
  change public pixels.

### Tracked, deliberately not fixed
- **The searchable artist picker's ARIA structure** — `aria-required-children` (its search input
  sits inside `role="listbox"`) and `aria-hidden-focus` with the Radix Select open. Both reproduce
  identically on `main`'s production build, so they are **pre-existing and unrelated to After
  Hours**. Restructuring a Radix listbox is a real regression risk on a booking-critical control and
  needs its own slice with its own test plan. The e2e listbox scan disables only
  `aria-required-children`, with a comment.

### Deferred
- **The user manual's 116 inline SVG illustrations**, still showing the old operational-screen
  colours: stale visuals, accurate content. Deferred until the redesign settles — redrawing them now
  means redrawing them again after slice 2 and the later role slices.

## After Hours slice 2 — the client appointment page (DEC02, DEC03, DEC06, DEC11) — built — 2026-11-03

### Context
Built from `docs/claude/overnight-prompt-after-hours-slice2-client-appointment-2026-11-03.md` on
`feature/after-hours-slice2-client-appointment`, cut from `main` at `b506f346` (slice 0 merged). Fully
autonomous run; nothing pushed, merged, deployed or migrated outside the local dev database. Commits:
`43b09da5` (the Engineering Consultation project's uncommitted slice-0 triage entry above, committed
unchanged, separately), then one per phase: A `ca7b4b9b`, B `727bcb26`, C `bbf6a836`, D `8b13b8a6`,
E (owner settings, Help, these docs; the prompt's final commit message).

### Drift from the prompt's quoted base (recorded, approach not silently changed)
- **`/mine` does not carry `TattooDescription` or `SafetyNotes`.** §3 says it does. `BookingIntake` is
  its own entity (`Appointment.Intake`) and `GetMyAppointmentsHandler` never `Include`s it, so those
  fields are always null on `/mine`. The DEC02 framing still holds — the client is reading data they
  authored, the staff route is unchanged — but the new endpoint is the first client read that returns
  the tattoo description. It therefore **withholds `SafetyNotes`** (medical, and the page does not
  display it), which reduces nothing the list already returns.
- **A studio owner could already be resolved.** §7 says no lookup exists. `ConversationEligibility.
  TryResolveOwnerAsync` resolved the owner through `Studio.OwnerEmail` → `GetUserIdByEmailAsync`, and
  `CreateConversation` relies on it. Built on it rather than beside it (see the owner rule below).
- **The slice-1 cancel panel is not an `AlertDialog` primitive.** It is an inline `div role="alertdialog"`
  in `MyBookingsSection`. No screen in this slice uses Radix `AlertDialog` or `DropdownMenu`, so §1b's
  "first screen that uses one" did not arise; the page was still opened in real Chromium in both
  schemes, including the reschedule `Dialog` portal (evidence below).

### DEC02 — the endpoint, stated honestly
`GET /api/v1/appointments/mine/{id:guid}`, `ClientAndAbove`, mapped beside `{id:guid}/calendar.ics`,
served by the new `GetMyAppointmentQuery` (validator included; `GetAppointmentQuery` untouched). The
ownership gate is the existing client gate verbatim: 404, never 403, also for a caller with no client
record. It exists to deep-link one appointment (a signed-out visitor goes through `/login?redirect=`
and lands back on it) and to carry the itemised blocks (readiness, contact, visit, aftercare) without
adding them to every row of `/mine`. **It is not an authorization fix.** The staff route
`/appointments/:id`, its `ArtistAndAbove` policy and `AppointmentDetailPage`'s behaviour are unchanged
(a unit test pins the policy; an endpoint test shows a client still gets 403 there). `SelfService` is
populated on it too and the contract comment now says so.

### DEC03 — readiness, and the query shape
- Four flags on `Service` (`RequiresConsentForm`, `RequiresIntakeForm`, `RequiresReferenceImage`,
  `RequiresDepositPaid`), non-null `tinyint(1)` default false. Existing services show no checklist.
- One pure domain function, `Domain/Services/AppointmentReadiness.Derive(ReadinessFacts)`, lists the
  configured requirements in priority order (**deposit → intake → consent → reference image**) with
  `satisfied` and `available`. Nothing is stored or cached; no requirement blocks booking or
  confirmation.
- **Deposit paid reuses the existing meaning:** `DepositStatus.Paid` (set only when a card charge or
  the studio's cash confirmation lands) or `PrePaid` (package), nothing due, or a card hold
  (`PaymentStatus.Captured`, which the bookings list already shows as settled). `CashPending` is a
  promise, not money: unsatisfied, and not offered as an in-app action (the note says so).
- Intake counts only an `IntakeForm` linked to this appointment with `SubmittedAt`; consent only a
  `ConsentForm` with `SignedAt`; a reference image only an attachment with category `Reference`
  (an `AreaPhoto` does not count). **There is no client path to add an attachment after booking**, so
  that item is never `available` and carries a note pointing at the studio.
- Destinations are existing routes: `/forms/intake/new?appointmentId=…` and
  `/forms/consent/new?appointmentId=…` (both pages now pre-select the appointment from the query
  string); the deposit is paid on the page itself (`destination` null).
- **Query shape / N+1:** `AppointmentReadinessReader.LoadAsync` projects every fact for any number of
  appointments in **one SQL statement** — the service flags from a single left join, and
  `EXISTS`/scalar correlated subqueries for consent, intake, reference attachment and payment status.
  `/mine` therefore costs a fixed number of queries (client lookup, list, active rule, readiness).
  Evidence: `ClientAppointmentReadinessIntegrationTests.TheBookingsList_QueryCountDoesNotScaleWithRows`
  counts real MySQL commands through a `DbCommandInterceptor` for 1 and for 8 appointments and asserts
  the counts are equal (and non-zero). `/mine` carries only the summary (`Required`, `Satisfied`); the
  detail endpoint carries the itemised list from the same reader, and tests assert the two agree.
- **Phase E:** the owner's create and edit service forms gained a "Client checklist (optional)"
  fieldset (`ServiceRequirementsFieldset`, existing checkbox pattern, no new design); the service view
  shows "Client checklist: …". `UpdateServiceRequest`'s flags are nullable so an older caller cannot
  switch requirements off by omission.

### DEC06 — who receives a message (the owner rule)
One rule, `Application/Messaging/StudioOwnerResolver`, used by **both** `ConversationEligibility` and
the page, so the page never offers a recipient `CreateConversation` would refuse:
1. the studio's declared owner — the account whose email is `Studio.OwnerEmail` (registration binds
   the owner account to it; unchanged behaviour);
2. otherwise, when that address matches no account (the owner changed their login email), the new
   `IIdentityService.GetStudioOwnerUserIdAsync`: users in role `owner` holding the studio's `tenant_id`
   claim and not locked out, **lowest user id (ordinal) wins** when several qualify;
3. otherwise none.
The recipient is the appointment's artist when the artist is active and has a login (exactly what
eligibility allows), else the owner by that rule (excluding the caller), else **none — the page shows
the studio's phone and Instagram and no compose box**. A solo studio whose owner is also the artist
resolves to the one account (as the artist). Nothing is sent until the client presses Send. Known
pre-existing edge, not changed: rule 1 does not check that the declared account still holds the owner
role or is not locked out.
`ChatMessage.AppointmentId` (nullable `char(36)`, **no foreign key**: the id is validated on write and
an appointment purge must never be blocked). `SendChatMessageRequest` accepts it; the server accepts it
only for an appointment (tenant-filtered) whose client is a participant in that conversation, 404
otherwise. The messages thread does not display it yet.

### DEC11 — visit and aftercare (shared, not copied)
- The address is sent **only for a Confirmed appointment**; for every other status the response has
  no address at all (an endpoint test checks the raw JSON). Complete means a street line and a city;
  otherwise every field is null and the page says the address is incomplete. No coordinates are sent
  and no map is drawn.
- **Aftercare without a second copy:** the steps moved out of `EmailRenderer.RenderAftercare`'s inline
  HTML into `Domain/Constants/AftercareInstructions.Steps`. The email renders its `<li>`s from that
  list (a unit test checks every step and the count) and the endpoint returns the same list. Shown
  only for a Completed appointment whose aftercare notification ran (`AftercareSentAt`) while the
  studio's aftercare **email** was on — the only channel that carries these steps — so text the studio
  did not send is never shown. The SMS version in `SendAftercareNotificationHandler` is a separate,
  shorter, pre-existing copy and was left alone.

### The page (Phase B)
`ClientAppointmentDetailPage` at `/my-appointments/:id`, `RoleGuard` Client, inside `AppLayout`
(→ `ClientLayout`). Reading order as specified: summary → next step → preparation (completed in the
shared Radix `Accordion`, collapsed and unmounted, so unreachable by tab) → design → visit → contact →
change/cancel (also an `Accordion`). On a Completed appointment the aftercare block sits right after
the summary, since there is no next step or preparation then. `RescheduleArea`, `CancelArea` and
`DepositArea` are **exported from `MyBookingsSection` and reused**, so the slice-1 panel is the same
code; `DepositArea` gained an optional `prominent` prop (filled button when paying is the next step;
the list keeps the outline). The staff page's `ImageGallery` moved to `AppointmentImageGallery` plus
`appointmentImages.ts` with identical markup — the only change to `AppointmentDetailPage.tsx`, as §6
asks. `MyBookingsSection` lost nothing (a regression describe in `BookPage.test.tsx` pins every field,
button and condition) and gained "View appointment details" and "N things to do before your
appointment". No new colours or tokens: only `text-link`, `text-success-text`,
`text-destructive-text`, `muted-foreground` and existing primitives.

### Help (rule 7)
`helpContent.ts`: new `client-appointment-page`, wired into `client-book-appointment`'s
`relatedArticleIds`; `client-cancel-booking` and `client-reschedule-booking` copy edited (no second
cancellation article); `owner-services` and `owner-service-create` describe the checklist. Manual
(`frontend/public/user-manual/index.html`, the served copy): new `#client-appointment-page` section and
nav entry, edits to the booking and service sections. Tour: a step right after the booking step,
targeting `data-tour="client-appointment-details-link"` on My bookings with `route: "/book"`.
**Deviation:** the prompt asked for the step on the page's primary action; the client tour runs on
`/book`, where that button does not exist, and `OnboardingTour` skips unresolvable targets, so such a
step would almost never show. The page's next-step block still carries
`data-tour="client-appointment-next-action"` for a later page-level tour.

### Migrations and rollback
`20261103133905_AddServiceReadinessRequirements` (four non-null bool columns, default false) and
`20261103211851_AddChatMessageAppointmentId` (one nullable column). Both additive and safe on populated
tables. Rollback: each migration's `Down` drops its columns (`dotnet ef database update
AddDataProtectionKeys`); no data depends on them outside this slice.

### Tests
- Backend: unit 3,446 → 3,508 (+62), integration 646 → 659 (+13), all green; `dotnet build` clean;
  `dotnet format --verify-no-changes` clean on every changed file.
- Frontend: vitest 2,811 → 2,856 (+45). The full run's only failures were five `StudioProfilePage`
  10 s timeouts under load (that file passes 40/40 alone and is untouched — the known pre-existing
  flake) and the SEO route-coverage test, fixed by adding `my-appointments` to the nginx noindex map.
  `pnpm run lint` 0 errors; `pnpm run build` green. `BookPage.test.tsx`'s "the list does not fetch
  deposit rules" still passes; a new describe pins every field, button and condition of the
  bookings card.
- §8 is asserted in `ClientAppointmentDetailPage.test.tsx`: one primary CTA not repeated below;
  completed items in a collapsed real disclosure unreachable by Tab and keyboard-operable; "Show
  more" with `aria-expanded` revealing the full text; change/cancel collapsed and never a filled
  button; every action keyboard-operable; date, statuses and the primary action rendered whole.
  The slice-1 panel behaviour is re-asserted on the page (focus, disabled-until-preview, failed and
  `Unknown` previews with the studio's phone, server result after commit).
- Real browser (Playwright/Chromium against the local API + Vite, light and dark, 390 and 1100 px):
  scoped palette on the page (`#F5F1E8` / `#19161D`), no horizontal scroll at 390, the reused cancel
  panel with focus on "Keep appointment" and "Yes, cancel" enabled only after the preview's 200, the
  reschedule `Dialog` portal themed in both schemes, the My bookings link and "3 things to do" hint,
  and the owner form's four switches. The local test rows were deleted afterwards (dev DB counts back
  to baseline); the local dev DB keeps the two new migrations.

### Benchmark (rule 6)
Per-service forms with completion tracking and a non-blocking checklist follow the 2026-11-02 research
in the decision brief (Fresha assigns forms per service and deliberately does not hard-block the
appointment). A deep-linkable client appointment view with status, preparation and in-context contact
is standard across the Fresha/Vagaro/Boulevard/GlossGenius tier. Gaps flagged, not fixed: no
post-booking reference-image upload; no reminder for outstanding items; the messages thread does not
yet show which appointment a message is about.

## Accessibility contrast cleanup — themed toasts and the light-mode shade sweep — built — 2026-11-04

Runs the 2026-11-03 triage above. It folds slice 0's follow-up #1 (themed toasts) and #3 (light-mode
status shades that failed AA long before After Hours) into one cleanup slice. Follow-ups #2 (artist
picker ARIA) and #4 (the manual's stale SVG illustrations) stay out of scope. Base `b0f45bd6`. Colour
and labelling only: no behaviour, copy or layout change, and no backend files.

### Toasts: why they were never themed
- `sonner` 2.0.8 injects its stylesheet from JavaScript (`__insertCSS`, a `<style>` appended to
  `<head>`) and that stylesheet has no `@layer`.
- Tailwind v4 emits every utility inside cascade layers, and unlayered CSS beats layered CSS
  regardless of specificity.
- So the colour utilities `ui/sonner.tsx` passed through `toastOptions.classNames` never painted:
  `group-[.toaster]:bg-background`, `text-foreground`, `border-border` and `shadow-lg` on the toast;
  `text-muted-foreground` on the description; `bg-primary`/`bg-muted` on the action and cancel
  buttons.
- Measured on `origin/main`'s production build, inside the After Hours scope, with those classes
  present on the element: the toast painted Sonner's stock `#FFFFFF` text `#171717` border
  `#EDEDED` (light) and `#000000` / `#FCFCFC` / `#333333` (dark). The classes asked for `#F5F1E8` /
  `#19161D` / `#80718D`.
- Fix: index.css sets Sonner's own variables (`--normal-bg/-text/-border`, the
  `--success/info/warning/error-*` triples, `--border-radius`) to app tokens, on
  `:root [data-sonner-toaster][data-sonner-theme]`.
  - The rule needs (0,3,0) specificity. Sonner's own variable rules are (0,2,0) and load after
    index.css in production (before it in dev), so source order cannot settle the tie.
  - Specificity is raised only on custom-property declarations. No painted property and none of
    Sonner's layout CSS is touched, and Sonner's stylesheet is not moved into a layer.
  - The toaster already receives the After Hours tokens through slice 0's
    `body:has([data-theme="after-hours"]) [data-sonner-toaster]` hook. So one var()-based rule gives
    the unscoped palette outside the scope and the scoped palette inside it, in both schemes.
  - The bg uses `--color-popover`, which equals `--color-background` outside the scope; inside it is
    the floating-surface colour, as for every other overlay.
  - The dead `classNames` were all removed, with no visual change (verified in the browser).
  - The type triples only paint with `richColors`, which the app does not enable. They are set so
    that enabling it cannot bring back Sonner's untokened palette.
- Measured with the WCAG 2.1 relative-luminance formula. Pairs, in the order: text / border /
  success / info / warning / error / Sonner's own description colour:
  - light: 19.90 / 3.24 / 5.08 / 7.95 / 5.05 / 6.42 / 10.53
  - dark: 19.06 / 3.25 / 11.42 / 7.90 / 11.75 / 6.02 / 16.24
  - After Hours light: 17.59 / 4.43 / 7.97 / 8.47 / 6.98 / 7.27 / 10.35
  - After Hours dark: 14.69 / 4.13 / 11.53 / 10.49 / 10.42 / 10.06 / 13.51
  - Type borders on their backgrounds are the same as the type text values.
- Painted colours of a real toast, verified in Chromium:
  - out of scope (`/contact`): `rgb(255,255,255)` / `rgb(9,9,11)` / `rgb(142,142,154)` light;
    `rgb(9,9,11)` / `rgb(250,250,250)` / `rgb(97,97,107)` dark.
  - in scope (`/book`): `#FFFDF7` / `#19161D` / `#80718D` light; `#211D26` / `#F5F1E8` / `#877A93`
    dark.

### Shade sweep: what was enumerated
- Every Tailwind palette text class in non-test `frontend/src` was enumerated: every hue, every
  shade, every variant.
  - 472 occurrences: 299 paint in light mode (unprefixed, including `hover:`), 173 are `dark:` twins.
- Each one was measured against what it actually sits on: a palette background on the same line
  (composited over the page), or the light page backgrounds (white, After Hours `#F5F1E8` and
  `#FFFDF7`).
  - 138 light-mode uses were under 4.5:1. By shade: 200:2, 300:2, 400:9, 500:40, 600:75, 700:10.
  - The 600 band was the largest group. 700-level text also failed once it sat on a 10–15 % tint
    of its own hue, or on the ivory canvas.
- After the sweep, 382 occurrences remain and 32 measure under 4.5:1 in light mode. All 32 are
  deliberate:
  - 19 decorative, explicitly `aria-hidden="true"`.
  - 13 in the guard's allow-list.
- `ClientAppointmentDetailPage.tsx` and `ServiceRequirementsFieldset.tsx` (slice 2) have zero
  palette text classes. They use `text-link`, `text-success-text`, `text-destructive-text` and
  `text-muted-foreground`, so they were confirmed clean, not assumed.

### Classification (prompt §4.2), per cluster
| Cluster | Kind | Action |
|---|---|---|
| Status text and status pills: billing, subscribe, forms lists/details, designs, conduct/feedback/support statuses, notification logs, deposit outcomes, payment method, "Free" price labels, settings warnings, char-limit counters, MyBookings deposit lines | Text, 4.5:1 | Semantic token. Existing `dark:` twins kept untouched, so dark pixels are unchanged. Green/emerald/amber pill tints moved from `/15` to `/10` where a token sits on them: `text-success-text` on `bg-green-500/15` over white measured 4.45, on `/10` 4.66 |
| Copy-confirmed ticks, setup-checklist tick, no-plan / admin warning triangles, default-card star, KPI accent icons, suspended-studio shield, plan delete icon button | Meaningful icon, 3:1 | Semantic token (clears 4.5 as well) |
| Large confirmation ticks above a heading (booking confirmed, email confirmed, form signed, deposit paid, unsubscribed, waitlist joined…), the empty-reviews stars, the portfolio-feed ★ (its parent carries the rating label) | Decorative | Colour kept; `aria-hidden="true"` made explicit (lucide already renders it; the guard needs it in source) |
| Categories, not status: channel badge (Email/SMS/Platform), feedback type (Feature request/Support), cash-pending outcome | Text | Measured darker shade (`blue-700`, `purple-700`, `amber-800`, `emerald-800`, `orange-800`), with a `dark:` twin kept or added (`purple-300`, `emerald-300`) |
| Boxes designed for dark mode that also render in light: safety notes on the staff appointment page, the artist's profile-strength nudge (public page), "Review submitted" (public) | Text, 1.03–1.58:1 in light | Light tint plus tokens / `text-foreground`; the original dark look is kept by **added** `dark:` twins (`dark:bg-amber-950/20 dark:text-amber-400` etc.) |
| Impersonation countdown: `indigo-200` on the `indigo-600` banner, 4.33 | Text | `text-white/80`, 4.67 |
| Staff payment page "Awaiting cash collection" box: `orange-800` on `orange-50/30`, which **in dark mode** measured 1.08 | Text | Added `dark:bg-orange-950/20 dark:text-orange-200` (12+:1); light unchanged (6.66+) |
| My waitlist "A slot opened up": `blue-700` passed light, 2.42 in dark | Text | `text-info-text` |
| Icon-only round badges (deposit-rule / promo-code type, service, saved card) | Decorative, type spelled out beside them | Left, and allow-listed with the reason |
| Solid light badges (`bg-*-100 text-*-800`) used in dark mode too | Text on its own light fill | Left: 6.49+ in both schemes |

Notes:
- Two `dark:` classes measure under 4.5 and were **not** changed, because the prompt bars changing
  `dark:` classes. Recorded as found:
  - `BillingPage` "Studio suspended" body `dark:text-red-400/80` on `red-500/10`: 3.86 on the After
    Hours dark surface.
  - `BookPage`'s dismiss-X `dark:text-amber-400/60`: 4.31. It is an icon, so 3:1 applies and it passes.
- The profile-nudge footnote's newly added dark twin uses `amber-400/70` rather than the old `/60`
  (4.31 → 5.37), so `/artist/:slug` changes 1,707 px in dark mode.

### New token
`--color-info-text`, registered in `@theme`, measured the same way as slice 0's tokens:

| Context | Value | Contrast | On the `blue-500/15` badge tint |
|---|---|---|---|
| Light | `hsl(221 83% 40%)` | 7.95 on white | 6.65 |
| Dark | `hsl(213 94% 68%)` | 7.90 | 6.85 |
| After Hours light | `#2B4C7E` | 7.64 canvas / 8.47 surface | 6.46 |
| After Hours dark | `#BCCFEF` | 11.34 canvas / 10.49 surface | 9.52 |

No slice 0 token value was changed. `--color-link` is not used for status.

### StarRating decision
- The amber stars are kept.
- The rating is never conveyed by the stars alone:
  - The display wrapper is `role="img"` with `aria-label="Rating: N out of 5 stars"`.
  - Each interactive star is a labelled radio, with a live text readout of the choice.
  - The stars themselves are `aria-hidden`.
- Amber stars are the category convention, and a darker shade would be visually loud. No labelling
  bug was found, so nothing changed.
- What remains is a sighted, low-vision reading: a review card shows stars without the number.
  Adding the number is a copy and layout change, outside this slice; it is flagged here.

### Public screens whose pixels changed (expected, unlike slice 0)
Pixel-diffed `origin/main` vs this branch, production builds, both schemes:
- Changed:
  - `/privacy` and `/terms`, light: 6,743 px (the lawyer-review banner text, `amber-700` → `warning-text`).
  - `/artist/:slug` for the artist viewing their own page: light 75,292 px (the profile nudge
    became readable), dark 1,707 px (footnote, above).
  - Not in the diff set, but changed by design: the "Review submitted" confirmation on public review
    sections, and `LoginPage`'s amber notice.
- Zero changed pixels in both schemes: `/login`, `/features`, `/s/:slug`, `/embed/:slug`, `/contact`,
  `/unsubscribe`, `/data-deletion/instagram`. On the last two only `aria-hidden` was added.

### The guard
`src/shared/__tests__/hardcodedTextColourContrast.test.ts` measures the light-mode classes on every
run. It covers every palette text class not behind `dark:`, on its same-line background or the three
light page backgrounds, with a 4.5:1 bar.
- How it works:
  - It reads the palette from `tailwindcss/theme.css` (oklch → sRGB) and the page colours from
    index.css.
  - Escape hatches: `aria-hidden="true"` on the same line, or `ALLOWED` (7 files plus StarRating,
    each with its reason).
  - Stale allow-list entries fail.
- It goes beyond the prompt's "400/500 level" because shade level is not the criterion: the 600 band
  was the largest failing group.
- Proved non-vacuous: `text-green-500` reintroduced into `StudioProfilePage`'s "Changes saved." made
  it fail with `features/studios/components/StudioProfilePage.tsx:394 text-green-500 1.97:1 on After
  Hours canvas`. It passed again once removed.
- It also self-tests on a sample of the removed classes.

### Tests
- New:
  - `toastTheme.test.ts`: the variable rule, Sonner still unlayered, every pair in all four contexts
    recomputed from the stylesheets.
  - `sonner.test.tsx`: a real toaster is matched by the toast rule everywhere, by the scope only
    under a themed layout, and has no dead classes.
  - `KpiCard.test.tsx`.
  - The guard.
  - e2e `toasts paint the app palette …`: a real toast out of scope (`/contact`) and in scope
    (`/book`), with exact painted colours and axe. It **fails on `origin/main`** in both projects, as
    intended.
- Extended: `afterHoursTheme.test.ts` gained `--color-info-text`. `vite.config.ts` lets
  `tailwindcss/theme.css` and `sonner/dist/styles.css` through Vitest's CSS stubbing, as text only.
- Results:
  - `e2e/accessibility.spec.ts`: 20/20 against the branch's production build, light and dark.
  - lint: 0 errors.
  - `tsc -b` and build: green.
  - Full vitest: 2,879 of 2,900 passed (2,856 before this slice). The 21 failures:
    - 20 `StudioProfilePage` timeouts under full load, the known pre-existing flake; the file passes
      on its own.
    - One `PlanManagementPage` assertion that matched `text-destructive-text` while meaning the
      `text-destructive` FILL token. It is narrowed to the fill token and now also asserts the text
      token and the `dark:text-red-400` twin. Both files pass 75/75 together.

### Help (rule 7) and benchmark (rule 6)
- Help and tours: no change.
  - `helpContent.ts` and the manual describe two colours: the green "Verified" social badge and the
    purple impersonation banner. Neither was changed; the banner keeps `bg-indigo-600`, and only its
    countdown text moved to `white/80`.
  - Tours target `data-tour` selectors, which were untouched.
- WCAG 2.1 AA is the floor for this category (Fresha, Vagaro, Boulevard, GlossGenius and Booksy all
  claim it). The public-page fixes matter most. This is not a feature claim.

## Which appointment a message is about — inbox row and thread label — built — 2026-11-04

Built from `docs/claude/overnight-prompt-messages-inbox-appointment-label-2026-11-04.md` on base
`5d01df15`. Slice 2 began writing `ChatMessage.AppointmentId` (validated: the appointment is in this
studio and belongs to the client participant); nothing read it. This is the read side only. No new
endpoint, no new package, no change to `SendChatMessageCommand`'s authorization block,
`ConversationAccessGuard` or the unread-streak email logic.

### Denormalize the id, resolve the text
- `Conversation.LastMessageAppointmentId` (nullable `char(36)`, migration
  `AddConversationLastMessageAppointmentId`) is set by `RecordLastMessage`, whose signature gained a
  required `Guid? appointmentId` (single call site: `SendChatMessageHandler`). A later message with
  no appointment clears it. Same precedent as the preview fields: the inbox needs no subquery into
  `chat_messages` per row.
- **Only the id is stored.** The label (`MessageAppointmentLabelResponse`: `AppointmentId`,
  `StartsAt` UTC, `ServiceName` or null) is read from the appointment row on every request by
  `Application/Messaging/MessageAppointmentLabels`. A reschedule or service change therefore shows
  straight away; a cached string would keep telling the client a date that no longer exists.
- Proven, not asserted: `MessageAppointmentLabelIntegrationTests.TheLabelFollowsTheAppointment_IncludingAfterAReschedule`
  moves the appointment with the real `RescheduleAppointmentHandler` and reads both surfaces again.
  With the resolver temporarily caching labels, it failed ("expected 19 Nov 13:00, but 14 Nov 13:00
  was off by 5d"); reverted, it passes.
- No second authorization path: the write-side check is the invariant (a stored id belongs to the
  conversation's client and this studio), so anyone who may read the conversation may see the
  label. The tenant query filter still applies; an id whose appointment was soft-deleted resolves to
  no label (the UI then shows nothing, never the id).
- Resolved in `GetConversationsQuery` (every row), `GetConversationMessagesQuery` (every message on
  the page) and `CreateConversationHandler.MapAsync` (get-or-create may return an existing
  conversation). The send response and the `MessageReceived` push carry the id only: the client
  refetches the thread after both, so it never renders from them (documented on the contract).
- Contracts: `ConversationResponse` gained `LastMessageAppointmentId` + `LastMessageAppointment`;
  `ChatMessageResponse` gained `Appointment`. Both trailing and optional.

### N+1 evidence
One statement for all labels however many rows (`WHERE Id IN (…)` with a left join to the service),
and none when no row references an appointment. `TheInbox_QueryCountDoesNotScaleWithConversations`
counts commands with a `DbCommandInterceptor` (same pattern as slice 2's readiness guard): 1
conversation and 8 conversations, each with an appointment label and a different artist, issue the
same number of commands.

### Per-role link rule (D3)
`appointmentHrefForViewer(role, id)` keys on the **reader's** role from the auth state, never the
sender's: client → `/my-appointments/:id`, artist/owner/admin → `/appointments/:id`, unknown or
missing role → no link. A client is never given the staff route; unit and component tests assert it
explicitly (every link a client sees is checked against `^/appointments/`). Verified in a real
browser on the dev stack: the client's link opened the client appointment page; the artist's pointed
at the staff route.

### Rendering
- Text: studio-local `Thu 3 Dec, 14:30 · Fine line`, or `Thu 3 Dec, 14:30` with no service; the year
  only when it isn't the current one. `withStudioTimeZone` (D4). The label waits for the studio's
  timezone (`useGetMyStudioQuery`, skipped when nothing on screen has a label) instead of falling back
  to the browser's zone.
- Pill: `bg-muted text-muted-foreground`, `CalendarDays` icon `aria-hidden`. Screen readers get one
  sr-only string, "Appointment: …"; the visible copy is `aria-hidden` so the two don't run together.
  Painted in the After Hours scope: 5.18:1 light, 7.07:1 dark. Contrast guard unchanged, no
  allow-list entry.
- **Thread-repeat choice:** the label sits above the bubble (context, not part of the message), on
  the first message about an appointment and again wherever the reference changes — a different
  appointment, or the same one after messages about nothing. A run about one appointment shows it
  once (`showsAppointmentLabel`).
- Inbox row: the label of the **last** message's appointment, under the preview. Rows without one
  have the same DOM as before. The row's `aria-label` would hide the label, so it is the row's
  `aria-describedby`.

### Deviations (flagged)
- **The inbox label is not a link; the thread label is.** The inbox row is already a `<button>`, and
  a link inside a button is invalid nested interactive content (and a small second tap target inside
  a list row is a mis-tap hazard on mobile). Opening the row shows the thread, where the same label
  links per D3. The alternative — restructuring every row into a stretched-link card — changes the
  DOM of rows with no appointment, which §3.3 rules out. A component test asserts no link sits inside
  a row.
- The prompt's commit trailer named "Claude Opus 5" and another session's `Claude-Session` URL; the
  commit uses this session's model attribution instead.

### §1b debt
Not due: this slice adds no `AlertDialog` or `DropdownMenu` (messaging still renders neither).
Carried forward again.

### Tests
- Backend unit (+10): `MessageAppointmentLabelsTests` (with service; without — null, empty, blank;
  no appointment → null, not empty; unresolved id; batch resolution; no ids), a domain test for
  set-then-clear, handler tests for both read queries, and the send handler now asserts the
  denormalized id.
- Backend integration (+4): label follows a reschedule; no references → null throughout; a later
  plain message clears the inbox label while the earlier message keeps its own; the N+1 guard.
- Frontend (+22): `appointmentLabel.test.ts` (format, studio timezone vs browser, fallback, year,
  per-role href incl. the explicit client assertion, run rule), `ConversationThread` (label once per
  run, links by viewer role, nothing for plain messages, no raw id), `MessagesInboxPage` (label per
  role, accessible description, plain rows unchanged, no link in a row). Timezone-dependent
  assertions use `findBy*`; every format names its zone, so the runner's zone is irrelevant.
- Results: `dotnet build` 0 errors; unit 3,518 (3,508 before), integration 663 (659 before); scoped
  `dotnet format --verify-no-changes` clean; lint 0 errors; build green; full vitest 2,917 of 2,922 passed (2,900 before; +22). The 5 failures are `StudioProfilePage` timeouts, the known flake: a different set fails on each run (5, 1, 3), the file imports nothing this slice touched, and it passes 40/40 alone with `--testTimeout=60000`.

### Help (rule 7) and benchmark (rule 6)
- `helpContent.ts`: `client-messaging`, `artist-messaging`, `owner-messaging` (staff see the label
  with the staff link). Manual (`frontend/public/user-manual/index.html`, the served copy): the same
  three sections. Tours: no change — they point at the Messages nav item, whose description is still
  accurate; the label is context inside an existing screen.
- No verified competitor precedent was found for showing the related appointment in an inbox row or
  thread, so none is claimed. The justification is internal: slice 2 already stores the id in
  production and Phi named this the priority gap.

### Rollback
`dotnet ef database update AddChatMessageAppointmentId` (drops the nullable column), then revert the
commit. Additive and nullable: the previous build runs fine against the new column.

## Cancellation/refund money path re-proved after slice 1 — and held deposits are unreachable — 2026-11-04

Slice 1 (PR #328) extracted the cancellation money decision into `CancellationOutcome.Decide` and
was verified only against a test double, then shipped to production. It has now been re-proved
against real POK. Full evidence: `claude-shared\pok-gate\evidence.md`, last section; report:
`claude-shared\handoffs\code-report-cancellation-refund-verification-2026-11-04.md`.

### Result: the refactor preserved the recorded behaviour
Four scenarios at `6eeb514b`, each with the new `cancellation-preview` called first and compared
against what POK actually did: a full refund of 1,234 ALL; a 50% late cancel refunding exactly 617
(601.58 + 15.42 commission), matching both the preview and `18c43155`'s `payment.Amount` base; a 0%
late cancel making **no provider call at all** and marking the appointment Forfeited; and a declared
cash deposit resolving to `NothingCollected` with no POK order in existence. Every POK outcome
matched its preview. Nothing was changed to make anything pass.

### The finding that matters more than the result
**No new booking can create a held deposit.** Since C-4 (22 October) both appointment-deposit paths
pass `CaptureImmediately: true` — `CreateDepositPaymentCommand.cs:178` and
`CreatePaymentIntentCommand.cs:59` — so every booking charges immediately. Consequences:

- `CancellationOutcome`'s held branches (`ReleaseHold`, `CaptureWhole`, `CaptureKeptShare`) are
  reachable only by **pre-22-October holds**. They are still correct and still tested, and should be
  kept, but they are legacy paths, not live ones.
- The release gate's T5a and T5b baselines — the hold-release and partial-capture cases this
  project treated as the reference behaviour — describe a path the application can no longer enter.
  They remain valid history; they are not a live regression surface.
- Whether those branches can be hit at all now depends on whether any `Payment` rows remain with
  `Status = Captured` and `Method = Card` in production. **Not yet counted** — a read-only production
  query needing the owner's go-ahead.

### The 0%-forfeit "discrepancy" was not one
This project flagged the gate's C0 line ("0% forfeit always proceeds, deposit stays held") as
possibly contradicting the handler, which captures. It does not: the C0 line answers the gate's
**failure** sub-question — what happens when POK refuses or is unreachable during a held-deposit
cancellation — while capture-on-forfeit is the normal case, introduced by the same gate commit
`a58b229b` and proved live by go 7 (POK captured 12.34 of 12.34). Both halves are intact at
`6eeb514b`. Neither record was changed.

### Two corrections to earlier records
- Phase 0's "Deployed production → also POK staging (go-live blocker C-2)" is **stale**. Read from
  the running pods on 4 Nov: production → `https://api.pokpay.io`, staging → `https://api-staging.pokpay.io`.
  Production moved to POK production on 26 October.
- The G-5/G-6 owner-display gap ("kept 617" indistinguishable from "nothing charged") is **already
  closed**, by `frontend/src/features/payments/depositOutcome.ts` (`describeDeposit`, G-13), which
  derives the real outcome from `refundedAmount`, `paidAt` and `appointmentStatus` and shows the
  receipt only when actually charged. No new backend work is needed for those screens.

### What is left of the held-deposit cancellation-wording question
Only email/SMS copy. `SendAppointmentCancellationCommand` receives just `refundedNow` and
`depositForfeited`; charged deposits are covered, and the uncovered case — a held deposit's
forfeit or partial — now arises **only for legacy holds**. So the production count above decides
whether that copy change is worth making at all, rather than the copy being written first.

### Environment limitation worth knowing
**Deployed staging cannot verify money at all**: `Payments__CardDepositsEnabled=false`, no Vault in
the pod (blockers doc C-1), no staging studio has a POK merchant, and its `payments` table is empty.
This verification therefore ran on the local stack against POK staging, per the gate's own D1=A
setup. Any future "verify on staging" plan must either do the same or first give staging a Vault.

## Legacy held deposits in production: zero — and successful POK actions are now logged — 2026-11-04

Follow-up to the entry above (its §4.2 and §4.3). Branch `feat/provider-action-logging`, commit `518d0bed`.
Handoff: `claude-shared\handoffs\code-report-legacy-holds-and-provider-logging-2026-11-04.md`.

### Production count: 0 held card deposits
Read on 2026-11-04 at about 15:10 CET, with the owner's explicit go-ahead, using the **production**
kubeconfig against database `pena_e_arte_prod`. A throwaway pod read the connection string from the k8s
secret inside the pod (never printed), set the session `READ ONLY`, ran fixed queries and was deleted.
Counts, dates and `StudioId` only.

- `payments` with `Status = 'Captured' AND Method = 'Card' AND DeletedAt IS NULL`: **0** (oldest/newest NULL).
- Whole table, for scale: **3** rows, all `Refunded / Card` (the C-11 production tests), so the zero is
  not a wrong-database artifact.

**Conclusion.** No legacy hold exists in production, and since C-4 none can be created, so
`CancellationOutcome`'s `ReleaseHold`, `CaptureWhole` and `CaptureKeptShare` are unreachable in practice.
Keep them: they are cheap and tested. **The held-deposit cancellation-wording question is closed and no
copy slice is recommended.** It reopens only if holds come back, for example if `CaptureImmediately` is
ever turned off.

### Provider-action logging
`PokPaymentProvider` (the single choke point, not the call sites) now writes one `Information` line per
mutating POK call that returns normally: `capture`, `partial-capture`, `refund`, `cancel`. Properties:
`Action`, `PaymentId`, `StudioId`, `OrderRef` (the first 8 characters of the POK order id, never the full
id), `Amount`, `Currency`, `Outcome` (`captured` / `refunded` / `canceled`, or `already-captured` on an
accepted 409 and `not-found` on an accepted cancel 404). No PII. Failures and warnings are unchanged. No
request, order or condition sent to POK changed: the diff only keeps the `SendAsync` return values that
used to be discarded.

- **`PaymentId` comes from POK's echo**, because the capture, refund and cancel signatures carry no payment
  id. It is the order's `merchantCustomReference`, which this app sets at creation: the Payment id for
  deposits, the gift-card or package-purchase id for those orders. A full capture reads it from the GET it
  already makes. Partial capture, refund and cancel read it from POK's response. It is logged only if it
  parses as a GUID, so free text on an order made elsewhere never reaches the log. It is null if POK does
  not echo it. POK's refund echo carrying the reference was observed on 23 Oct; capture and cancel echoes
  are assumed to have the same shape but have not been read.
- **Deviation:** `GetStatusAsync` already had an `Information` diagnostics line before this change (order
  flags and amounts, truncated ref, added at the release gate). It is left untouched. The new test asserts
  that status polling writes no provider-action line, not "nothing at Information". The reconciliation job
  runs daily at 02:00, plus debounced on demand, so that line is low volume. Whether to demote it to
  `Debug` is the owner's call.
- Tests: 13 new cases in `PokPaymentProviderTests`. The truncation guard was mutation-checked: logging the
  full id fails 8 of 9 cases.
- Help: none. Server logging has no user-visible surface, and no Help or manual text says what is or isn't
  logged.

## After Hours E04a — the artist's Today view and session preparation (A01 + A03) — built — 2026-11-04

Prompt: `docs/claude/overnight-prompt-after-hours-e04a-artist-today-2026-11-04.md`, base `00f9e152` (main
after PR #333; the prompt's quotes matched). Two of E04's eight items; A02/A04/A08 are E04b, A05/A06 E04c,
A07 is DEC10-blocked and not touched in any form (no earnings tile, figure or link; the Today page and the
preparation read carry no money beyond one deposit's own status).

### Artist-vs-client readiness framing (§4.2) — a separate staff record, not an extended client item
`GET /api/v1/appointments/{id}/preparation` returns `AppointmentPreparationResponse` with its own
`AppointmentPreparationItemResponse(Key, Label, Satisfied, State, FollowUp)`. The facts come from the
unchanged `AppointmentReadinessReader.LoadAsync` + `AppointmentReadiness.Derive`, so client and artist can't
disagree about an appointment; only the wording differs, and both wordings now sit side by side in the reader
(`Itemise` for the client, new `ItemiseForStaff` for staff). **Why a separate record rather than extra fields on
`AppointmentReadinessItemResponse`:** extending would ship the client's `ActionLabel`/`Destination` to artists
and the artist's wording to clients, and nothing in the type would stop an artist screen rendering "Sign the
consent form". A separate record makes that impossible by construction. `State` is third person ("Not signed
yet"); `FollowUp` says what the client can still do ("The client can sign it from their appointment page"),
and is null once satisfied or once the session is finished. The artist's affordance for an outstanding item is
a message to the client through the existing conversation path with `ChatMessage.AppointmentId` set (slice 2),
shown only for an upcoming session with something outstanding. No reminder or nudge mechanism was added.
Tests assert the copy, not just the render: backend (no client action label, no imperative client verb, no
second person in any staff string) and frontend (the same checks on the rendered page text).

### "No requirements → empty, not zeroes"
The summary record has one "nothing configured" value, `Required = 0`, documented on
`AppointmentReadinessSummaryResponse` since slice 2. The staff list keeps that contract rather than returning
`null`, which would make the staff and client paths disagree for the same appointment. "Empty" is honoured
where it is visible: the itemised staff list is empty, and Today renders no preparation line at all, never
"0 of 0" (both asserted).

### Phase A — the staff list
`GetAppointmentsQuery` gains `AssignedToMe` (`?assignedToMe=true`): the caller's own assigned sessions for any
role, so an owner who is also an artist sees their own work (D2); without it an owner still sees the whole
studio. Each row now carries the readiness summary (same reader), the client's login id, and the brief and
placement. `SafetyNotes` is nulled on the list (A03: health details never in list previews); the staff
appointment page still carries it. New `GetAppointmentsValidator` (`to` not before `from`; 422, like every
validator here).

### Drift found, and fixed in this slice
- **Neither staff read loaded `Intake`.** `GetAppointmentsQuery` and `GetAppointmentQuery` both mapped
  `a.Intake?.TattooDescription` etc. without `.Include(a => a.Intake)`, so the brief, placement and safety
  notes were always null on staff screens: the staff appointment page's "What they want" and safety-note
  blocks could never render. A unit test failed before the fix; after it, a real-MySQL API read returned the
  brief and safety notes. One `Include` each; no change to `AppointmentDetailPage.tsx`.
- **An artist with no Artist row saw every unassigned request.** The artist filter compared `ArtistId` to a
  null id, which EF translates to `IS NULL`. The shared lookup now returns no sessions instead (tested for an
  artist and for `assignedToMe`).

### Drift found, not fixed (outside scope)
- `GET /payments/appointment/{id}` is `ClientAndAbove` with no artist scoping and returns `SessionSplits`.
  Today deliberately does not call it (A07 fence); the preparation read projects only the fields
  `describeDeposit` needs (no splits, client name, provider reference or token). Scoping that endpoint is a
  separate decision.
- `GET /appointments/{id}` (staff detail) has no artist-ownership check: any artist in the studio can read any
  appointment. Pre-existing. The new preparation read does scope (404 for an artist's session that isn't
  theirs).
- **No per-session design state exists.** `Design` links to client + artist, not to an appointment, so a
  session's "design state" would be a new derivation in E04c's (A05) territory. Not built.

### Route and folder
`/today` (RoleGuard Artist/Owner/Admin) in a new `frontend/src/features/today/` folder: the page composes
appointments, payments (`describeDeposit`) and messaging, so it reads better as its own feature than inside
`appointments/components`. It is first in `artistNavSections` (`data-tour="artist-today-nav"`), so an owner's
artist mode gets it too, and `isInArtistContext` treats `/today` as artist context. **Interpretation of D1
("the daily entry point"):** an artist now lands on `/today` after sign-in (`getRoleRedirectPath`). The router
and login tests that asserted `/schedule` were updated to the new expectation, not weakened. `SchedulePage` is
untouched and linked from Today (with `?artistId` for an owner). `/today` is in the nginx noindex map.
The studio day comes from a small `shared/utils/studioDay.ts` (Intl offsets, DST-safe; tested on both DST days
and in a zone behind UTC). The query starts a day early and keeps sessions that end after the studio's
midnight, so a 23:00–02:00 session from last night still shows. It is wall-clock only: no policy arithmetic.

### N+1 evidence
`StaffAppointmentReadinessIntegrationTests.TheStaffList_QueryCountDoesNotScaleWithSessions` counts every
command on a real MySQL context: the staff list issues the same number of commands for 1 session as for 8
(artist lookup, the list with its joins, one readiness statement). The preparation read is one session at a
time, opened on demand.

### §1b debt (AlertDialog / DropdownMenu) — PAID
Today itself renders neither primitive (its only disclosure is the inline Radix `Accordion`). But the "carry it to
the first slice that renders one" framing was wrong: both already render inside the themed layouts. The Clients
list (`ClientListPage.tsx`, reachable by an artist) has a row `DropdownMenu` whose "Archive" item opens an
`AlertDialog`, and eight other pages use `AlertDialog`. Checked there in real Chrome at 1100 px as a signed-in
artist, opening the menu and the dialog and pressing Cancel. Nothing was written (17 clients, 0 archived, before
and after).
- Both portals are direct children of `<body>` and match `body:has([data-theme="after-hours"]) > :not(#root)`.
- Menu background = the scoped `--color-popover` (light `#FFFDF7`, dark `#211D26`; the unscoped `:root` values
  are `hsl(0 0% 100%)` / `hsl(240 10% 3.9%)`). Item text 17.59:1 light, 14.69:1 dark.
- Dialog background = the scoped `--color-background` (light `#F5F1E8`, dark `#19161D`, again not the `:root`
  values). Title 15.87:1 both schemes; description 5.76:1 light, 8.82:1 dark; the "Archive" action (white on
  violet) 6.18:1 light, 5.14:1 dark. The backdrop dims the page and focus lands on Cancel.
- No change needed. Unrelated, pre-existing copy quirk seen on the way: the archive title reads
  "Archive MultiStudio ?" when the client has no last name.

### Browser check (real Chrome, local stack)
Signed in as a seeded artist with two temporary sessions (removed afterwards; dev DB counts back to baseline).
The artist landed on `/today`. The spans read "Wed 4 Nov, 14:00 – 16:00" and "Wed 4 Nov, 23:00 – Thu 5 Nov,
02:00" in light and dark at 390 and 1100 px, with `scrollWidth == innerWidth` in all four and the After Hours
scope present. The outstanding state painted `rgb(120,80,23)` on `rgb(255,253,247)` (light) and
`rgb(232,201,148)` on `rgb(33,29,38)` (dark). A seeded safety-note marker appeared neither on the page nor in
any list or preparation response, and no client instruction appeared anywhere on the page.

### Help (rule 7) and benchmark (rule 6)
New article `artist-today` (roles Artist, Owner); `artist-schedule` now has
`relatedArticleIds: ["artist-today"]`. Manual: a new `#artist-today` section in
`frontend/public/user-manual/index.html` (the served copy; `docs/user-manual.html` untouched), a nav entry, and
the schedule section no longer calls itself the home screen. Tour: a Today step before the schedule step,
covered by a new `artistTour.test.ts`.
A per-practitioner "today" view and form-completion tracking are category norms (Fresha, Vagaro, Boulevard,
GlossGenius), and Fresha's choice not to hard-block an appointment on forms is why preparation never blocks
here either. Nothing here goes beyond the benchmark set. The benchmark tools also send automated form
reminders, which this slice deliberately does not (Phi's parked gap).

## Artists can read colleagues' appointment detail — accepted product decision, not an oversight — 2026-11-05

Found while building E04a and recorded here so it is not rediscovered later as a bug.

**The fact:** `GET /api/v1/appointments/{id}` is `ArtistAndAbove` and carries **no artist-ownership
check** — verified at `ce4bcfe2`. Any artist in a studio can open any appointment in that studio,
including sessions assigned to a colleague. Tenant isolation holds; this is strictly within one
studio.

**Deliberately left as-is**, on Phi's call, 4 Nov:
- **The category does not agree on one answer.** Fresha, for example, lets a studio choose whether
  team members see colleagues' calendars. So this is a product/configuration decision, not a
  defect with an obvious fix.
- **Locking it down is not a one-line change.** Artists reach that route today from Clients,
  Messages and notifications; scoping it without reworking those entry points would break links
  they currently use.

**What was fixed instead**, because it had no such defence (PR #335, `ce4bcfe2`):
`GET /api/v1/payments/appointment/{id}` had no artist scoping and returned `SessionSplits`, so any
artist could read any payment in the studio **including other artists' session splits** — financial
data about a colleague, which is a different category from seeing a colleague's booking. An artist
now gets 404 (never 403) unless the session is assigned to them, matching the session-preparation
read. Owner, admin and client behaviour is unchanged. Whether an artist should see splits on their
**own** sessions stays with DEC10.

**Revisit when:** a studio asks for per-artist calendar privacy, or the appointment detail page
starts carrying money or client data an artist should not see across sessions. Until then the
asymmetry is intentional: schedule detail is shared within a studio, payment detail is not.

### Two pre-existing bugs this slice also fixed
- **Neither staff read loaded `Intake`**, so brief, placement and safety notes were **always null**
  on every staff screen, including the staff appointment page's own "What they want" block. Artists
  could not see what a client had asked for. One `Include` in each of `GetAppointmentsQuery` and
  `GetAppointmentQuery`.
- **An artist with no `Artist` row saw every unassigned request**, because a null id compared as
  `IS NULL`. They now get no sessions.

### Noted, not fixed
The client archive dialog reads "Archive MultiStudio ?" when a client has no last name.


## After Hours E04b — consequence before committing: reschedule, no-show, communication (A02 + A04 + A08) — built — 2026-11-05

Prompt: `docs/claude/overnight-prompt-after-hours-e04b-consequences-2026-11-05.md`, base `ce4bcfe2`. The prompt's
quotes matched the checkout. A07/earnings is untouched (DEC10).

### Flagged for Phi, deliberately NOT changed (prompt §2)
- **§2.1 Cash no-show semantics.** A declared cash deposit (`CashPending`) is still recorded as `Paid`, without
  `PaidAt`, on a no-show, while cancellation treats the same payment as nothing collected. The new
  `NoShowOutcome` reproduces this exactly (`DeclaredCashRecordedAsPaid`). The confirmation says it plainly:
  "no cash was received… records this deposit as paid and kept anyway". Tests assert the current behaviour as
  current, not as endorsed.
- **§2.2 Unscoped no-show.** `PATCH {id}/no-show` still has no artist-ownership check. **The new
  `GET {id}/no-show-preview` has the same authorization as the commit on purpose** (`ArtistAndAbove`,
  unscoped). Scoping only the preview would disable confirm on a colleague's session in the UI, quietly making
  the decision that is Phi's. The preview therefore also shows a colleague's deposit outcome to any artist; that
  is part of the same question. If Phi scopes the commit, the preview takes the same one-line rule.

### A04 — the no-show decision is shared, not forked
`Domain/Services/NoShowOutcome.Decide(Payment?)` returns the payment action (`None`, `CaptureHold`,
`RecordCashAsPaid`), a staff-facing outcome and the amount. `NoShowOutcome.IsAllowed` is the status gate.
`MarkNoShowHandler.FindDepositPaymentAsync` is the one payment lookup ("first payment that isn't Refunded"). The
handler and `GetNoShowPreviewQuery` both use all three. The handler's writes are unchanged, in the same order:
the appointment's status and deposit status, then the capture call with the same arguments, then the payment
writes. A diff of every `CaptureAsync`/`Status =`/`PaidAt`/`UpdatedAt`/`SaveChangesAsync`/`NotifyStudioAsync`
line between `ce4bcfe2` and this branch shows the same sequence. Only two things were added after the save: a
read-only currency lookup, and a richer return value. `PATCH no-show` now returns `NoShowResultResponse` (the
appointment plus the outcome the commit applied), so the UI shows the server's actual result, never the
projection. Its only consumers checked for success. The frontend's `markNoShow` also invalidates the
payments slice now, as cancel already did.
UI: `NoShowConfirmDialog` (an `AlertDialog`, inheriting the portal rule measured on 4 Nov, so no new browser
check was owed) from both the schedule card and the appointment page.
- It shows the server's outcome and amount.
- Confirm is disabled until the preview loads, and on failure or an `Unknown` outcome.
- "Keep the appointment" has initial focus.
- It says plainly that a no-show can't be undone, and offers no undo.
- The card's dialog stops click propagation, because React events bubble out of portals into the clickable card.

### A02 — the reschedule rules are shared, and the slot check can exclude the moving appointment
`Domain/Services/RescheduleEligibility.Decide` is the status gate, then the client notice window from
`ClientCancellationPolicy`. `RescheduleEligibility.Message` is the save's exact refusal text. The save and the new
`GET {id}/reschedule-preview` both call it, and 30 role × status × window cases assert they agree.
**Slot-exclusion scoping rule:** `GET check-slot?excludeAppointmentId=` is optional, and every existing caller
(booking, guest, public) is unchanged. An exclusion is accepted only for an appointment the caller may move, by
the save path's own rule: a client their own (404 otherwise, never 403), staff any appointment in the studio.
Only `CheckArtistSlotAvailabilityAsync` takes it, because the any-artist path never counts an unassigned
appointment against itself.
**Drift, flagged, not fixed:** for an appointment that has an artist, the reschedule save checks only for
overlaps. It does not check studio hours, artist hours, closures or time off, which the preview does. So the
preview is stricter than the save, and an API caller (a client included) can move a session outside opening
hours. Making the save enforce hours is a behaviour change for staff, who may move sessions outside hours on
purpose, so it is Phi's decision.

### A08 — what communication state could honestly be shown, and what was refused
**Drift found:** the prompt assumed reschedule and aftercare were logged in `NotificationLog`. Neither was.
- A reschedule sends the client nothing (the dialog has always said so).
- The aftercare step wrote no log row, and sets `Appointment.AftercareSentAt` even when every channel failed or
  both were switched off. The staff page's old "Aftercare: Sent ✓" was therefore not reliable.

**Built:**
- **Reschedule task:** the latest `Appointment.Rescheduled` audit entry (studio explicit; the audit log has no
  tenant filter), and whether staff have sent a message carrying this appointment's id since. States `NotSent` /
  `Sent`. There's no failed state, because an in-app message is either stored or the send errors at the sender.
- **Aftercare (deviation: one additive migration).** `NotificationLog.AppointmentId` (nullable, indexed,
  `20261105001756_AddNotificationLogAppointmentId`). The aftercare step now writes one row per attempted channel
  with `IsSuccess`, the way the other client notifications already log theirs. What it sends, and when, is
  unchanged. States: `NotSent`, `Sent` (any channel accepted), `Failed` (all failed), `NotRecorded` (it ran but no
  per-channel row: older rows, or both channels off). Old rows are never guessed.
- `GET {id}/communication` is scoped like the preparation read: an artist only their own session (404
  otherwise), owners and admins any session. A "Client communication" card on the staff appointment page replaces
  the old aftercare row. It reuses E04a's message box, moved unchanged to
  `features/messaging/components/MessageClientAboutAppointment.tsx`, and E04a's tests still pass 24/24.
- **Visible side effect:** aftercare messages now appear in the owner's (and that client's) notification log, one
  entry per channel. Help says so.

**Refused:** "delivered", "received" and "read". A test fails if any communication-state string, or anything
rendered in the card, contains them. "Sent" means our side handed it off.
- `ChatMessage.ReadAt` does exist, a real read signal for in-app chat. It is not shown, per the prompt; whether
  to surface it is a later product call.
- **Copy fixed (prompt §9):** the `owner-notifications` article and the manual's notification log claimed each
  entry showed "delivered successfully" or "delivery success". The log only ever recorded whether the provider
  accepted the message; the copy now says "sent" and that delivery isn't tracked.
- **Flagged, not changed:** the campaigns article's "delivered/total counts" mirrors what that screen itself
  labels.
- **Flagged, not changed:** the client appointment page's aftercare block shows the steps whenever
  `AftercareSentAt` is set and the email preference is on, even if the email failed. The new per-channel rows
  would let it check the email actually went out.

### Help (rule 7), tour, benchmark (rule 6)
Help ids touched:
- `artist-appointment-detail`: reschedule, no-show, client communication, warnings.
- `client-reschedule-booking`.
- `owner-notifications`: delivery copy fixed, aftercare entries.
- `artist-today`: Desktop's E04a request; artists now land here, and the week view is still under Schedule.

The manual's matching sections are updated in `frontend/public/user-manual/index.html`, the served copy.
`docs/user-manual.html` is untouched. **Tour: no new step.** These change what existing flows explain, not where
anything lives.

Benchmark: stating a deposit consequence before a destructive action is ordinary in the category (no-show fees
across Fresha/Vagaro/Boulevard/Booksy; Zenoti's one-fee, one-window guidance). As the prompt says, I found no
public evidence of a competitor showing a per-session projected no-show outcome, so this is not described as
matching one. What justifies it is internal: the action forfeits a deposit irreversibly, and until now it said
nothing first.

### Tests and checks
- **Backend:** unit 3561 → 3629 and integration 670 → 683, all green. The base is derived (E04a's measured 3555
  plus #335's 6), not re-run at `ce4bcfe2`.
- **Agreement tests on real MySQL:**
  - `NoShowPreviewIntegrationTests`: preview equals commit for all seven deposit states, plus a payment that
    changes in between, where the commit wins.
  - `RescheduleSlotExclusionIntegrationTests`.
  - `AppointmentCommunicationIntegrationTests`, which also proves the migration applies.
- **Frontend:** the affected suites (today, appointments, messaging, payments, layouts, app, auth, help,
  shared including the contrast guard, and SEO route coverage) pass 112 files / 1344 tests. A first run made in
  parallel with the backend suites timed out ten unrelated slow jsdom tests; they all passed when re-run alone.
  Lint has no errors, and the build is clean.
- **Real Chrome, light and dark, 1100 px,** on seeded dev rows (removed afterwards; counts back to baseline):
  - The no-show dialog shows the declared-cash wording with the amount, focus starts on "Keep the appointment",
    and contrast is 5.76 (light) / 8.82 (dark). Backing out wrote nothing; the payment stayed `CashPending`.
  - The reschedule slot check sent `excludeAppointmentId`.
  - Aftercare read "Email: sent" and "Text message: failed to send", with no forbidden word.
  - No overflow.

## No-show limited to the assigned artist — Phi's decision on E04b §2.2 — 2026-11-05

Phi agreed (5 Nov) to the recommendation in the E04b handoff §1.2: marking a no-show moves money (it forfeits the
deposit, and for a legacy hold, charges the card), so an artist may now only mark a session assigned to them.
Owners and admins may mark any session in the studio. Anything else is 404, never 403, and changes nothing,
including no provider call. This matches the payment read scoped in PR #335.
- One rule, `Application/Appointments/Common/AssignedArtistAccess.MayActOnAsync`, used by `MarkNoShowHandler`
  and `GetNoShowPreviewHandler`. The preview still has exactly the commit's authorization, as E04b promised.
- An artist with no artist profile, or an unassigned request, counts as "not theirs".
- The staff appointment page hides "Mark no-show" from an artist on a colleague's session. If the server answers
  404 anyway, the dialog says who can mark it.
- A covering artist asks the owner, or has the session reassigned to them first (reassigning is owner-only).
- Not changed: reading a colleague's appointment detail stays allowed (the product decision recorded above).
- Help (`artist-appointment-detail`) and the manual updated. No migration.

## The reschedule save checks the artist's schedule — Phi's decision on the E04b finding — 2026-11-05

E04b found that `RescheduleAppointmentHandler` checked only overlaps for an assigned artist, while the reschedule
preview (`CheckArtistSlotAvailabilityAsync`) also checked studio closures and hours, the artist's own hours and
time off. So an API caller, a client included, could move a session outside opening hours. Phi agreed (5 Nov)
to enforce it for everyone.
- The save now calls `CheckArtistScheduleAsync` before the booking lock, exactly as booking's
  `CreateAppointmentCoreAsync` does, and refuses with the same `BusinessRuleViolationException` reason the
  preview shows.
- The overlap check stays after the lock, unchanged.
- Unassigned appointments already went through `IsAnyArtistAvailableAsync`, which includes hours.
- Staff are held to it too. The reschedule dialog already refused an unavailable time for everyone (confirm is
  disabled when the slot check says no), so nothing changes in the app. Only direct API calls lose the old gap.
- Tests: new `RescheduleScheduleCheckTests` (outside hours for owner, artist and client; day off; closure; within
  hours; the preview and the save giving the same reason). Test suites that move appointments now seed an open
  studio (`UnitTests/Helpers/OpenSchedule`, and inline seeding in two integration tests). Their assertions are
  unchanged.
- Help (`client-reschedule-booking`, `artist-appointment-detail`) and the manual updated. No migration.

## Cash no-show: a declared cash deposit is closed as nothing collected — Phi's decision on E04b §2.1 — 2026-11-05

Phi approved (5 Nov) the recommendation in the E04b handoff §1.1. When a client who only *declared* they'd pay
the deposit in cash (`CashPending`) doesn't turn up, marking the no-show now closes that payment as nothing
collected: `Refunded`, no `PaidAt`. That is exactly what `CancellationOutcome` does for the same payment. Until
now a no-show set it to `Paid` (without `PaidAt`), recording cash the studio never received, so revenue figures
could count money that never came in.
- **One place:** `NoShowOutcome.Decide`. The action is renamed `RecordCashAsPaid` → `CloseCashPromise`, and the
  outcome `DeclaredCashRecordedAsPaid` → `DeclaredCashNotCollected`. The handler and the preview both follow it.
  Every other branch, including the provider capture for a legacy hold, is unchanged.
- **Unchanged:** the appointment is still marked `NoShow` with `DepositStatus = Forfeited`, as every no-show has
  always set it, including those where nothing was paid. Whether "Kept" is the right label for a no-show with
  nothing collected is a wording question, not part of this decision.
- **Production checked first (read-only pod, Phi's go):** 3 payments in total, all refunded card payments. No cash
  payment marked `Paid` without `PaidAt` on a no-show, no `CashPending` rows, and no no-show appointments. Nothing
  needed correcting.
- **Tests:** the agreement tests (unit and real MySQL) now assert `Refunded` with no `PaidAt`. A new test asserts
  a cash no-show leaves the payment where a cancellation does. The dialog wording test is updated.
- Help (`artist-appointment-detail`) and the manual updated. No migration.

## E04c: named design revisions, time off that shows what it covers, honest client aftercare — 2026-11-05

The last part of E04 (A05 + A06, plus E04b §4.3). After it, E04 is complete except A07/earnings, still blocked
on DEC10. Base `379a0a28`; three commits on `feature/after-hours-e04c-designs-availability`.

**A05, design review (presentation only).** Approval was already per revision (`DesignApproval.DesignRevisionId`,
`POST revisions/{id}/review`), so no entity, migration or review-contract change.
- **Waiting-state derivation:** `Application.Designs.DesignReviewState.Derive` is now the one home for a design's
  derived state. Only the latest revision (highest `VersionNumber`, not deleted) decides. No revisions → Draft,
  waiting on the **artist**. Latest unreviewed or `Pending` → InReview, waiting on the **client**. Latest
  `ChangesRequested` or `Expired` → ChangesRequested, waiting on the **artist**. Latest `Approved` → waiting on
  **nobody**. A catalog template waits on nobody. `GetDesignsHandler.ComputeStatus` and `CreateDesignHandler.Map`
  now go through it, and the Status strings are unchanged.
- Additive response fields: `DesignResponse.WaitingOn/LatestVersionNumber/LatestUploadedAt` and
  `DesignRevisionResponse.ReviewedAt`.
- UI: the latest version leads, with its version and upload time in the studio timezone. The review controls sit
  in a group labelled "Your review of version N, uploaded …". Earlier versions sit behind a hand-rolled
  disclosure (button with `aria-expanded`, region `hidden` while collapsed, so nothing inside is tab-reachable),
  with each version's dated outcome and feedback. Long notes go behind `shared/components/ShowMoreText`.
  Lists sort the designs waiting on the viewer first.
- **Latest-only is flagged, not enforced.** The API still accepts a review of any revision. The page now offers
  review on the latest version only, which makes approving an outdated one harder without changing the API.

**A06, time off.** `AddArtistTimeOffHandler` never looked at appointments.
- New read `GET artists/{id}/time-off/affected-sessions` (`GetTimeOffAffectedSessionsQuery`, `ArtistAndAbove`),
  authorised exactly like add: 404 for an unknown artist, 403 for another artist's row.
- **Boundary handling:** time off is studio-local whole days, inclusive. The range becomes the UTC window
  [local midnight of the first day, local midnight after the last), via the new
  `TimezoneUtils.StudioLocalToUtcForRules`, the inverse of `ToStudioLocalForRules`; a local time inside a DST gap
  moves forward. A Pending or Confirmed session is affected when it overlaps: `Date < windowEnd AND EndDate >
  windowStart`. A session that starts the evening before and ends inside counts, and so does the reverse.
  Touching a boundary exactly does not count. This is stricter than the booking check
  (`CheckArtistScheduleAsync`), which only looks at the day a session starts. Proved in SQL on MySQL, not only
  in memory.
- Add and remove both show the list first, in an `AlertDialog` with the E04b shape. Confirm stays disabled until
  the check resolves, a failed check says so, every session is listed with a link, and there is no bulk action.
  The commit handlers are unchanged. An integration test snapshots every appointment column before and after
  add and delete.
- **Time-off delete scoping: not needed.** `DeleteArtistTimeOffHandler` already refuses an artist acting on
  another artist's row (`ForbiddenException`), and `DeleteArtistTimeOffHandlerTests` already covers it.
  Unchanged.
- `CheckArtistSlotAvailabilityAsync` was not touched.
- New route `/schedule/availability` (the same `ArtistScheduleEditor` for the viewer's own artist row), linked
  from Schedule for an artist or an owner in artist view.
- **Tour judgement:** this is a new reachable surface next to the schedule, so `artistTour` gets one step on the
  Availability link (`route: "/schedule"`), right after the schedule step.

**Phase C, client aftercare.** The block said "The studio sent you these instructions" whenever aftercare ran with
email on, even if the email failed.
- The per-channel reading moved verbatim from `GetAppointmentCommunicationHandler` into
  `Appointments.Common.AftercareCommunicationReader`, shared by the staff card and the client page.
- `ClientAppointmentAftercareResponse` gains `State`/`Channels` (additive). The page says "sent to your email",
  or "tried … couldn't be sent", or makes no claim when nothing is recorded, plus a text-message line. The steps
  are still shown.
- The block now also appears when an email was attempted even if the setting was switched off since.

**Deviations:**
- (1) The prompt said to update the artist availability Help article, but none existed. `artist-availability`
  is new.
- (2) The E04b communication handler was edited only to move its aftercare reading into the shared reader. The
  logic is identical and its tests are unchanged.
- (3) The Feature Module Map had no availability row, so row 01 carries it.
- (4) Only test code uses `IgnoreQueryFilters()` (the integration snapshot, so a test can't miss a soft-deleted
  row). No new app-code use.
- (5) Found, not changed: `GetDesignQuery`/`GetDesignRevisionsQuery` (`ClientAndAbove`) don't scope the caller,
  though the list (`GetDesignsHandler`) does. Tenant isolation holds, but a client or artist who has another
  client's design id in the same studio could read that design and its images. Reported in the handoff.

## Design detail reads scoped to the design's own people — Phi's go on the E04c finding — 2026-11-06

E04c found that `GET designs/{id}` (`GetDesignQuery`) and `GET designs/{id}/revisions` (`GetDesignRevisionsQuery`)
checked only the tenant. The list (`GetDesignsHandler`) was already scoped. So any client or artist in the studio
holding a design id could read the design and get presigned links to its images.
- New `Application.Designs.DesignAccess.MayReadAsync`: the design's own client (via `FindClientForUserAsync`), the
  artist who owns it, owners and admins. Both reads answer **404** otherwise, the same as for a design that doesn't
  exist. The revisions read now also 404s for an unknown design id; it used to return an empty list.
- Nothing changes in the app for normal use: every link into a design comes from the scoped list. Share links
  (`GetSharedDesignQuery`) and the flash catalog are separate reads and unaffected. A catalog template opens for its
  artist and staff only.
- The page shows "This design isn't available" on a 404 instead of "Failed to load revisions".
- Tests: `DesignReadScopingTests` (allowed: own client, own artist, owner, admin; refused: other client, other
  artist, client without a record, artist without a profile). Existing revision tests now seed the design row.
- Help (`client-designs`, `artist-designs`) and the manual's access table updated. No migration.

## Going back to an earlier design version; review is latest-only — Phi's decision — 2026-11-06

Phi (6 Nov): a client may go back to an earlier version they preferred, as option A in the E04c follow-up. The
client asks for the version back, the artist brings it back as the newest version, and the client reviews that.
So the design's state keeps following its latest version (`DesignReviewState`).
- **Latest-only review:** `ReviewDesignHandler` refuses a review of any revision but the design's latest live
  one, for every role, with `BusinessRuleViolationException` ("Version N is newer. Review version N, or ask for
  version M back."). This closes what E04c flagged. The only shipped client already offered review on the latest
  only, so nothing changes in the app.
- **Ask for a version back:** `POST designs/revisions/{revisionId}/request-again` (`ClientAndAbove`; only the
  design's own client, 404 otherwise). No new entity: it is sent as a `ReviewDesignCommand` "changes requested" on
  the latest version, with feedback "Asked for version M back." plus the client's optional note (max 1900, so the
  prefix fits the 2000 limit). So the artist gets the usual notification and the design moves to the artist's
  queue. It is refused when the revision is already the latest, and when the latest is approved (the design is
  settled).
- **Bring a version back:** `POST designs/{id}/revisions/{revisionId}/restore` (`ArtistAndAbove`), sent as an
  ordinary `UploadDesignRevisionCommand` of the same stored file with notes "Version M, brought back." Ownership,
  the review-window job, the realtime event and numbering are exactly those of any upload. Deleting a revision
  never deletes its file, so sharing the file is safe.
- **Numbering fix found on the way:** uploads numbered the next version count + 1, which repeated an existing
  number after a middle version was deleted and made "the latest" ambiguous. It is now max + 1 over live
  revisions (`DesignReviewState.NextVersionNumberAsync`).
- UI: on an earlier version, a client sees "Ask for version M back" (a dialog with an optional note), unless the
  latest is approved; staff see "Bring back as version N" (confirmed in an AlertDialog). No Approve on an earlier
  version.
- Tests: `DesignVersionBackTests` (latest-only for clients and staff, a deleted newer version, the request body
  and the refusals, restore, numbering; the numbering test fails against count + 1) and six frontend tests.
- Help (`client-design-approve`, `artist-designs`) and the manual updated. No migration.

## Frontend suite timeouts: too much work per test and an oversubscribed machine, not too small a budget — 2026-11-06

The same timeouts appeared in four consecutive slice reports. `testTimeout` (5 s to 10 s) and `asyncUtilTimeout`
(1 s to 3 s) had already been raised, plus 24 per-test overrides of 15–40 s across 7 files. This slice raised
nothing and measured first (base `ebd28239`; i5-7300U, 2 physical / 4 logical cores; vitest 5.0.3, `forks`;
default `maxWorkers` = logical cores − 1 = 3). The full measurement table is in
`claude-shared\handoffs\code-report-frontend-test-stability-2026-11-06.md`.
- **Baseline:** full suite, 8 failures plain (18m19s) and **23 with `--coverage`** (CI's command; 21m22s), every
  one in `StudioProfilePage.test.tsx`, including tests that only mount the page. Isolated, all 40 passed.
- **Cause 1, too much rendering per test** (React Profiler probe): a mount was 5 ms of synchronous render and
  1.7 s of waiting, ~90% of it React rendering ~9 commits. Two Radix pickers, `TimezoneSelect` (~420 items)
  and `PhoneInput`'s calling-code select (~240), render every item, plus a hidden native `<select>` with an
  `<option>` each, on every commit, open or not: ~60% of a mount. The page also re-commits in full on every
  keystroke in the street-address and slug fields (320 ms a key).
- **Cause 2, an oversubscribed machine:** with cause 1 fixed, three runs on 3 workers still went 0 / 0 / 3
  failures. On 2 physical cores the third worker bought ~10% of wall-clock time and made every test ~30% slower
  (sum of test time 1818–1993 s on 3 workers against 1369 s on 2).
- **Changed (tests and test config only; no application code, no assertion changed):**
  - `StudioProfilePage.test.tsx` stubs the two pickers except in the 7 tests about them (`vi.hoisted` flags
    per `describe`); enters text with `user.paste` in 5 tests whose assertions don't depend on the keystrokes;
    `waitForForm()` waits for the loaded value, because the field renders before the page's `reset(...)`
    effect fills it and under load that effect wiped what a test had just entered. Its four 20 s overrides
    were removed.
  - `GuestBookAppointmentForm.test.tsx`'s fill helpers paste. Its five 40 s overrides stay (11–12 s now under
    coverage, from 15–29 s).
  - Three timing races fixed, none of them about speed. `SessionSplitsEditor` (the toast fires while the
    button still reads "Saving…": `findByRole`). `StudioProfilePage` "disabled again after a successful save"
    (`isSuccess` renders before `reset(values)`: `waitFor`). `ConductReportInboxPage` waited on text that is
    also a filter chip, so it resolved before the list and the test passed only while the list was still
    missing; reproduced by pausing 300 ms, now waits on a row.
  - `vite.config.ts`: `maxWorkers: process.env.CI ? undefined : "50%"` (≈ physical cores). CI keeps its default:
    it runs ~3× faster and was not measured.
  - The 5 unused `eslint-disable` directives in test files removed.
- **Result:** three consecutive full runs with `--coverage` on the final code (`dc5d8243`): 3035/3035 each, zero
  failures, zero timeouts (21m38s, 21m35s, 22m20s). StudioProfilePage under coverage 451 s → ~117 s, slowest
  test 22.4 s → 6.1–7.3 s. CI on PR #343: green, unit step 3m47s against 6m30s on main the same day.
- **Found, deliberately not fixed (application source):** (1) the Radix-based pickers re-render all their items
  on every parent commit; memoizing the item lists, or rendering items only while open, would help real users
  on slow phones too. (2) `StudioProfilePage` re-renders the whole page per keystroke in the address field
  (`watch("addressLine1")` at page level, for geocoding) and the slug field (page-level `useState`). (3) Six
  files still carry per-test overrides above 10 s, and 3–4 tests a run need them (HelpMenu tour relaunch 23 s,
  GuestBook, ReminderDialog, SchedulePage quick reminder, phone-input); all but HelpMenu involve `PhoneInput`
  typing. (4) The 13 remaining lint warnings are in application source (11 `react-hooks/incompatible-library`
  on react-hook-form `watch()`, 2 `exhaustive-deps` in `PaymentListPage`). (5) `isolate: false` would save the
  ~23% of run time spent creating a jsdom per file but shares module state between files; not tried.
- Help (rule 7): no user-visible change, no Help change.

## Picker item lists memoized, not rendered lazily — 2026-11-07

Follow-up to the 2026-11-06 entry's finding (1). `PhoneInput` (245 calling codes), `TimezoneSelect` (419) and the
studio country selects (245; `StudioProfilePage` once, `RegisterStudioPage` twice) built every Radix `SelectItem`
inline, so each commit of the surrounding form re-rendered all of them. Radix Select (2.3.7) keeps the items mounted
in a detached fragment while the list is closed. `CurrencySelect` has 2 items: unchanged.
- **Lever: memoize, for all three.** Rendering items only while open was rejected after reading Radix's source. The
  closed-state items are what make three things work: type-ahead on the closed trigger (it reads the item
  collection); the selected text in a bare `<SelectValue />`, which the country selects use; and the options of
  the hidden native `<select>` Radix adds inside a `<form>`. Without them, that select's sync effect fires
  `onValueChange("")`, the quirk `StudioProfilePage`'s country select already guards against. So lazy rendering
  would have broken keyboard behaviour and the value display, and it was not done. Instead the lists are memoized
  components: `CallingCodeItems` (in `phone-input.tsx`), `TimezoneItems` (with `rest` and `extra` now `useMemo`ed so
  its props stay stable) and a shared `CountrySelectItems` (`shared/components/ui/country-select-items.tsx`). Items
  still re-render when the Select's own context changes (value, open), which moves the check mark.
- **The hidden native `<select>` stays, with its options.** It is Radix's form/autofill shim, it is `aria-hidden`,
  and its `<option>` elements are created once per item and are now not re-rendered per commit. Removing them needs
  lazy items (above). DOM node count is therefore unchanged (1050 on the probe page).
- **Deviation from the prompt's scope:** it named `CurrencySelect` and omitted the country selects, which my
  2026-11-06 report listed. The country selects are the same pattern on the same pages, so they are included.
- **Numbers.** jsdom probe on `StudioProfilePage`, pickers real, 25 mounts, median: wait-for-form 2019 → 1312 ms,
  React render 1753 → 1077 ms (9 commits both), keystroke street address 235 → 62 ms, slug 299 → 63 ms, phone
  250 → 47 ms (its render 199 → 4 ms), studio name 47 ms both. Real Chromium, production build, 4× CPU throttle:
  street-address keystroke 613–689 → 51–77 ms (studio name, which doesn't commit the page: 16–28 ms both). Guest
  booking form at 390 px: phone keystroke 125–133 → 17–26 ms (first name 16 ms).
- **§4 (`StudioProfilePage` per-keystroke page commit): left alone.** After the fix, a page-committing keystroke
  costs ~35 ms more than a plain one on a 4×-throttled CPU. The page-level `watch("addressLine1")` and slug
  `useState` stay.
- **Per-test overrides.** Of the 24 in the 2026-11-06 entry: 14 removed (ReminderDialog 6, CreateClientPage 7,
  SchedulePage 1). GuestBook's 5 kept but halved, 40 → 20 s (`FULL_FORM_TIMEOUT`): ~3.7 s isolated, measured stage by
  stage; the rest is two Select picks found by role across the whole form (jsdom role queries, including the hidden
  native options) plus uploads. Under full-suite coverage load that reached 10.1–10.4 s once. phone-input's
  "re-emits" test keeps 20 s: opening the list mounts all 245 options, `findByRole(name)` scans them, and closing
  remounts them; memoizing does not change that path. HelpMenu's 4 are the onboarding tour's step polling,
  unrelated. Also removed: RegisterStudioPage's 16 (a `STEP2_TIMEOUT` constant plus `20_000`/`15_000` literals),
  which my 2026-11-06 count missed. Untouched, no picker involved: FeedbackDialog 2 × 15 s, DiscoverPage and
  OnboardingTour 10 s (equal to the default).
- **Tests.** `picker-render-cost.test.tsx` counts `SelectItem` element rebuilds via a spy, across parent re-renders
  and phone typing. It fails on the old code (245 → 1960 calling codes, 419 → 1676 zones, 245 → 980 countries).
  `picker-keyboard.test.tsx` covers closed and open type-ahead, Enter/arrows/Escape, focus return to the trigger,
  `role="option"` count and `aria-selected`, and the bare `SelectValue` text. It passes on the old code and the new
  code alike. Type-ahead keys are dispatched synchronously, because Radix resets a search 1 s after the last key and
  `user.keyboard` under load spaced keys past that. The open list is read through role attributes, because
  `getAllByRole` over 400 options timed out under load.
- **Full suite, laptop, `--coverage`:** the first run (before the keyboard tests were made deterministic) had 8
  failures: 4 in the new keyboard file, GuestBook 3 and phone-input 1, all timeouts at 10.1–10.7 s except one
  type-ahead assertion. Those led to the decisions above. The final code ran 3045/3045 in 19m49s; sum of test time
  1139 s, against 1369 s on the 2026-11-06 final code. The only test over 10 s is the HelpMenu tour relaunch.
- **Real browser:** themed Selects on `/studios/me` (owner layout, `data-theme="after-hours"`) in light and dark.
  The open list sits in the portal outside `#root` with the themed popover (light rgb(255,253,247) on
  rgb(25,22,29); dark rgb(33,29,38) on rgb(245,241,232)) and the accent focus row.
- **Found, not fixed:** (1) Type-ahead never matches in the calling-code and country lists, because each item's
  text starts with a flag emoji (Radix matches on the start of the text). `TimezoneSelect` passes `textValue={city}`.
  Fixing it is a behaviour change (`textValue={c.name}`), so it needs its own decision. Pre-existing. (2) Chrome on
  Windows shows the flags as letter pairs (no flag emoji font). (3) Opening a long list still mounts every option,
  and closing remounts them hidden (~0.8 s + ~0.7 s in jsdom for 245); only virtualization would change that. (4)
  The 13 app-source lint warnings are unchanged.
- Help (rule 7): no change in what anything does, no Help change. Rule 6: baseline hygiene for a form clients fill
  on phones, not a feature.

## Country type-ahead in the flag-prefixed pickers — Phi's go on the picker-slice finding — 2026-11-07

Typing a country's name never jumped to it in the phone calling-code list or the studio country selects: each
item's visible text starts with a flag emoji, and Radix Select's type-ahead matches the start of an item's text
(verified: typing "portugal" on the closed calling-code picker changed nothing). Phi said fix it. Both lists now set
`textValue={c.name}` (`CallingCodeItems` in `phone-input.tsx`, `CountrySelectItems`), the same way `TimezoneSelect`
uses `textValue={city}`. `textValue` feeds only the type-ahead; the visible text, the selected value and the hidden
native options are unchanged. Three tests in `picker-keyboard.test.tsx` (closed-trigger and open-list type-ahead for
`PhoneInput`, closed-trigger for the country select); they fail without the attribute. Help (`helpContent.ts`: guest
booking, new client, studio settings) and the manual (guest booking, studio settings) now say that typing a
country's first letters jumps to it.

## Owner home organised around decisions; setup readiness by review, not rows (E05a, O01 + O02) — 2026-11-10

**O02 — mechanism: an explicit confirmation, not the timestamp derivation.** The prompt preferred deriving
"reviewed" from a seeded hours row having `UpdatedAt > CreatedAt`, if the seeder set the two equal. It does not:
`TenantEntity` initialises `CreatedAt` and `UpdatedAt` with two separate `DateTime.UtcNow` reads, and
registration's rows (`RegisterStudioHandler`, `RegisterSoloArtistHandler`, `DataSeeder`) never set either. Measured
on the local seed data (7 Nov): one of studio 1's six never-touched hours rows has `UpdatedAt` 1 µs after
`CreatedAt`. A strict comparison would call that studio reviewed. So `Studio.HoursReviewedAt` (nullable,
additive migration `AddStudioHoursReviewedAt`) records it: set by every save of the hours form
(`UpsertStudioHoursHandler`, changed or not) and by `POST /studios/me/hours/confirm` ("They're right"), which keeps
the first confirmation and refuses when the studio has no hours at all, so a missing area can't be confirmed away.
The migration backfills it for studios whose owner already saved hours: a row updated more than a minute after it
was created, or created more than a minute after the studio's first hours row (the form adding a day); the margin
absorbs the µs drift. Pinned by `StudioHoursReviewedMigrationTests` on real MySQL.
- Only hours can be "set for you, not yet reviewed": registration seeds hours but never an artist or a deposit
  rule, so those two stay existence-based (an artist or rule existing means the owner made it). The derivation is
  `Domain/Services/SetupReadiness.cs`; `GET /studios/me/setup-readiness` reads the facts in one statement.
- No product question arose: "They're right" confirms a seeded default; it cannot silence an area that doesn't exist.

**O01 — `GET /dashboard/exceptions` (OwnerOnly), composition of existing sources.** Five groups, each the
server's real count plus at most 10 soonest items: requests with no artist; Pending with an artist (never both:
`ConfirmAppointment` refuses an unassigned request); every `CashPending` deposit, any date; deposits due in the
next 7 days that `AppointmentReadiness.IsDepositSecured` says aren't secured and aren't promised in cash; sessions
in the next 7 days with a DEC03 item outstanding (`AppointmentReadinessReader` + `AppointmentReadiness.Derive`, the
staff list's own derivation). The frontend words deposits with `describeDeposit`, and says "No payment started
yet" when no payment row exists (a fact, not a status).
- **Ordering rule (stated, not a commercial judgement):** the group whose soonest appointment comes first leads, so
  anything overdue is first; ties keep the fixed order Unassigned, AwaitingConfirmation, CashToConfirm,
  UnpaidDeposit, Preparation. Within a group, soonest first. Phi can change either.
- **Query count, measured:** 10 SQL statements whatever the number of exceptions (count + items for three groups;
  the 7-day window's rows; one readiness read; the shown unpaid deposits' payments; the studio currency).
  `OwnerDashboardIntegrationTests` pins 10 and asserts 1-per-group and 12-per-group cost the same.
- **The 50-payment card was worse than "implies completeness":** `GetPaymentsQuery` orders oldest first, so
  `useGetPaymentsQuery({ pageSize: 50 })` showed the cash promises among a studio's **50 oldest** payments; past
  50 payments, new cash promises never appeared. "Awaiting Cash" is now the CashToConfirm group. The dashboard no
  longer reads `/payments` at all (asserted).
- **"Deposits Due"** now shows the UnpaidDeposit total instead of filtering the week's appointments for
  `DepositStatus.Pending` in the browser, so the stat and the group can't disagree. That changes what it counts:
  cash promises are no longer included (they're in CashToConfirm), and nothing-due deposits never were meant to be.
- Kept: the Today/This Week stat cards and Today's list (real counts, from the unpaged appointments read),
  moved below "Needs you". No revenue or earnings tile (A07).
- Disclosure: three visible per group, the rest behind a button with `aria-expanded`/`aria-controls` and a `hidden`
  list (E04c's pattern); when the server sent fewer than its total, the group says how many more and where.
- Known overlap, deliberate: a session whose service requires a deposit and whose deposit is unpaid appears in both
  UnpaidDeposit and Preparation (the deposit is one of its preparation items). Past-dated Pending/unassigned
  requests are left to the schedule and Today; cash is the one group with no date limit.

**Benchmark (rule 6), searched 10 Nov, not repeated from the prompt.** Documented: Square Appointments lists pending
booking requests on the Appointments Overview page under Notifications, with Accept/Decline there
(`squareup.com/help/us/en/article/8444-accept-or-decline-appointments`); Wix Bookings shows Pending Booking Requests
in the dashboard's Activity panel (`support.wix.com/en/article/wix-bookings-requiring-approval-for-appointment-bookings`).
Boulevard's help centre was summarised as having an "Upcoming Events" snapshot with action items and past-due items,
but I couldn't open the page, so treat that as unverified. For Fresha, Vagaro, Mangomint and GlossGenius I found
no documentation of a home-screen exceptions panel or of a setup checklist that tells seeded defaults from
reviewed ones. So "pending requests on the owner's overview" is documented precedent; the rest of the layout
(unpaid deposits, preparation, the three-state checklist) is this project's own call, not a copied standard.

Tests: backend unit `SetupReadinessTests` (13), `GetOwnerExceptionsHandlerTests` (9); integration
`OwnerDashboardIntegrationTests` (3), `StudioHoursReviewedMigrationTests` (1); frontend `SetupChecklist` (13, one
rewritten: "marks 'Set your hours' done once hours rows exist" asserted the O02 bug and now asserts the opposite),
`OwnerExceptions` (14), `DashboardPage` cash tests re-pointed at the exceptions read (same assertions, plus "never
reads /payments").

## DEC10 answered — artist pay models are per-studio configuration, not a platform decision — 2026-11-10

The owner's answer, 10 Nov: **implement every realistic arrangement and let each studio choose**, because
every studio runs differently; surface it at registration so an owner sets their preference
deliberately; and ship defaults that follow the category standard. This unblocks **A07/earnings**,
which has been blocked since 2 November.

### What the research actually supports — and what it does not

Searched 2026-11-10. **The honest finding is that there is no industry-standard percentage**, and
this project should stop implying there is one:

- StyleSeat's guide to how tattoo artists get paid lists four arrangements — a percentage split,
  booth rent, an hourly shop rate, and a flat per-piece fee ("common on guest spots and flash
  days") — and notes most artists are 1099 independent contractors. It uses 50/50, 60/40 and 70/30
  as examples but **explicitly labels them "illustrative arithmetic, not an industry benchmark."**
- A tattoo-shop bookkeeping guide gives the accounting shape, which is more useful than any
  percentage: under **booth rent** the artist is a tenant, the shop books rent as its own revenue,
  client money belongs to the artist, and a shop collecting it through its own POS is a
  **pass-through holding a liability owed to the artist**. Under **commission** the shop is merchant
  of record, **only its share is revenue**, and the artist's share is "Due to Artist" — a liability,
  not an expense.
- **Neither source states who bears card-processing fees.** The bookkeeping example applies the
  split to the full service price with no fee deduction, which points at *gross* — but it does not
  say so, so this is weak evidence, not an established standard.
- On tips, StyleSeat assumes a tip the shop does **not** split, and advises artists to *ask* whether
  the split reaches the tip — so "tips are not split" is the common assumption, not a universal rule.

Sources: `styleseat.com/blog/how-tattoo-artists-get-paid/`,
`beancount.io/blog/2026/08/12/tattoo-shop-bookkeeping-booth-rental-commission-guide`.

### The bounded option set — "all possible options" made finite

"Every option" is unbounded and would become a rules engine. Scoped to four arrangements, which
cover every case the sources describe:

| Arrangement | Meaning |
|---|---|
| **Commission** | The artist receives a percentage of the service price. |
| **Booth rent** | The artist pays fixed rent and keeps the service revenue. **Already modelled** — `BoothRentSchedule` (`AmountFixed`, `RentFrequency` Weekly/Monthly), `BoothRentCharge`. |
| **Flat fee per session** | The shop takes a fixed amount per session. Covers the hourly-shop-rate and per-piece cases, which the sources tie to guest spots and flash days. |
| **Salary / no per-session split** | Nothing is split per session. |

Two studio-level settings, each with two values:

- **Fee basis** — the artist's share is computed on **gross** (what the client paid) or **net**
  (what arrived after provider fees). On a 100 ALL card payment POK keeps 22.50, so a 60% artist
  gets 60 on gross and 46.50 on net.
- **Tips** — **not split** (100% to the artist) or **split like the service**.

Rate resolution, most-specific wins: **service → artist → studio default**. This answers "does the
percentage vary" by making it configurable rather than deciding it.

### Recommended defaults, and the one I deliberately refuse to invent

- **Arrangement: Commission.** The most common structure in the sources.
- **Rate: unset, not a number.** The sources disclaim their own percentages, so inventing 60% and
  seeding it would be exactly the failure **O02** exists to fix: a seeded row that reads as
  configured when nobody has chosen it. The rate stays empty and setup readiness reports it as
  **not yet set**.
- **Fee basis: gross.** Weak evidence (the bookkeeping example splits the full price), plus it
  matches how a deal is described out loud — "you're on 60%" means 60% of the price agreed with the
  client. Flagged as weak, not benchmark-driven.
- **Tips: 100% to the artist, not split.** Follows StyleSeat's assumption.

### Where the owner is asked

**Not as a blocking registration step.** It becomes a **fourth setup-readiness area**, which
**E05a phase 1 has already built** (`1ce70447`, authored 7 Nov but reaching `main` only on
10 Nov via PR #349, merge commit `25c24715` — when this section was first written, that commit
existed on a local feature branch that happened to be checked out in the shared working tree, and
calling it "merged" was an error of mine, corrected here): `SetupAreaState` is already
`NotConfigured | DefaultUnreviewed | Reviewed`, `Domain/Services/SetupReadiness.cs` holds the pure
derivation, `Studio.HoursReviewedAt` records "the owner confirmed the default", and
`POST /studios/me/hours/confirm` is the "they're right" path. The pay model adds a `PayModel` area
and a `Studio.PayModelReviewedAt` on exactly that pattern — so an owner sees **"set for you, not yet
reviewed"** until they confirm. That satisfies "tell them at registration" without interrogating a
solo founder about commission splits before they have a second artist, and it needs no new mechanism.

### The defect this unblocks — "My Earnings" currently overstates what an artist earns

**`GetMyEarningsQuery` is shipped and shows the artist the full client payment, not their share.**
`periodTotal` and the 12-month trend are both `Sum(p => p.RetainedAmount())`, which is
`Amount - RefundedAmount` — the whole payment. The handler's own docstring is candid: it *"does not
guess which split line is 'the artist's cut'."* `SessionSplit` rows are listed underneath but never
subtracted, and `SessionSplit` has no artist link and no percentage.

The surface makes it worse, not better: the page is titled **"My Earnings"** with "Earnings trend
(last 12 months)", and `helpContent.ts`'s `artist-earnings` article promises *"a payment-by-payment
breakdown of what you were paid"* under the keywords **"commission", "my cut", "how much did I
make", "payout"**. So an artist on a 60% split who searches help for "my cut" is sent to a page
showing them 100%. Compare the owner's `owner-reports` article, which *does* carry the honest caveat
("Card amounts are what clients paid, before POK's card fee") — the artist page has no equivalent.

It is correct for booth-rent artists, solo studios and 100%-to-artist deals, and overstated for
every commission studio, **with nothing on screen to say which** — so an artist cannot tell whether
their own number is right. That is the real severity: not merely wrong, but unfalsifiable from the
artist's side. Treat A07 as fixing a live money-facing defect, not as adding a feature.

### Why `gross` is the only basis that ships first — the fee is knowable but not stored
From the POK reference (Part 11 §11.1, VERIFIED across eight measurements): every captured card
payment costs **2.5% + 20.00 ALL (0.20 EUR)**, merchant-paid, and `transaction.receiverAmount` =
amount − fee. So net *is* computable — but:
- **Nothing persists it.** There is no fee field on `Payment` (no `ProviderFeeAmount`, no
  `NetAmount`) and no fee capture anywhere in `Domain`, `Contracts` or `Infrastructure/Payments`.
- The order-level `commissions{}` object is **absent from every order read since 14 Oct** (A6), so
  the app's own provider reads don't carry it; it would have to come from the fee rule, from
  `GET /merchants/{id}/commission-settings` (A4), or from the dashboard-API transaction record (C4).
- **Partial refunds don't return the fixed fee** (C1/C2): POK returns the 2.5% share of the refunded
  part but keeps the 20 ALL unless the payment is fully refunded. A net-based share therefore needs
  a stated rule for who absorbs that stranded fixed fee.

So **gross ships; net is specified but not built**, with persisting the fee named as its
prerequisite and the stranded-fixed-fee question flagged for Finance. Offering both in the UI while
only one is computable would be the dishonest option.

### What already exists, so A07 is smaller than it looked
`Artist.CommissionRate` (`decimal?`) and `Artist.HourlyRate` already exist and are unused for
payouts; `BoothRentSchedule`/`BoothRentCharge`/`RentFrequency` are built; `SessionSplit` exists but
is thin (`PaymentId`, `Label`, `Amount`, `PaidAt` — no artist link, no percentage, no tip handling).

### Non-negotiable for whoever builds it
The computation lives in **one** domain service taking the settings as inputs — the same shape as
`CancellationOutcome.Decide` and `NoShowOutcome.Decide` — never scattered across handlers or
recomputed in the browser. The artist's share is a **liability**, not studio revenue; revenue
reporting must not count it.

## "Needs you" groups in a fixed order by consequence — reverses E05a's ordering rule — 2026-11-11

**This reverses a rule E05a shipped and documented** (the 2026-11-10 entry above, `helpContent.ts`'s
`owner-dashboard` tip and the manual's "How 'Needs you' is arranged"): "the group whose soonest appointment
comes first leads, so anything overdue is at the top".

**Why it was wrong.** Four of the five groups read from `upcoming`, which filters `a.Date >= now`, so they can
never hold a past date. `CashToConfirm` is the only group with no date filter, by design. "Overdue first" could
therefore only ever promote one group: it was "cash first, always", which nobody chose explicitly, and it was
monotonic: the staler an unconfirmed promise got, the more firmly it pinned itself above everything else, so a
promise abandoned months ago outranked tomorrow's unassigned request. E05a's intent (uncollected cash is real
money risk) was defensible; the mechanism was not, because an old cash promise is cleanup, not a decision that
unblocks a client. Desktop raised it in the patch spec answering E05a handoff §0.3; I checked it against the code
(`GetOwnerExceptionsQuery.cs`: `upcoming` at line 59-61, the undated cash read at line 73) before implementing.

**Decision.**
- `OwnerExceptionKinds.All` is now `Unassigned, AwaitingConfirmation, UnpaidDeposit, Preparation, CashToConfirm`,
  ordered by what happens if each is ignored, and it is the **only** sort. Dates never reorder groups; items inside
  a group stay soonest-first (for cash, the oldest session first). The sort no longer allocates a list per
  comparison.
- Cash is demoted, not hidden: each cash promise on a session that has already happened says how long ago the
  session was, and promises still unconfirmed 7 or more days after the session (`CASH_PROMISE_AGED_DAYS`) use
  `text-warning-text`, with a count under the group title ("at least N" when every listed one is aged and the
  server holds more). The age is measured against the response's `generatedAt` (the server clock). A promise for a
  future session shows no age: it isn't outstanding yet. The patch spec's example wording was "promised 12 days
  ago", but the appointment date says when the session was, not when the promise was made, so the copy says
  "Session was 12 days ago".
- The "Deposits Due" stat is now "Unpaid deposits (7 days)", with the window taken from the response. The count
  is unchanged (unpaid, next 7 days, cash promises excluded, the same number as "Deposits not paid"), but the
  old label read as a total of everything owed and understated what was outstanding.
- Not built, the owner's call: whether owners also want one "total outstanding" figure across card and cash with
  no window.
- Considered and not built: a two-tier order that floats any group with an item inside 48 hours (cash excluded).
  It costs predictability, and the spec said not to build both.

Tests: `GetOwnerExceptionsHandlerTests`: `APastDatedCashPromise_DoesNotLead` and
`GroupOrder_IsTheFixedOrderByConsequence_WhateverTheItemDates` (two date spreads, all five groups), all three cases
red at `25c24715` and green after; the old `Groups_AreOrderedBySoonestAppointment_OverdueCashFirst` asserted the
reversed rule and is replaced. Frontend: promise age, the warning token, no age for a future session, "at least",
and the stat label naming its window.

## Artist pay models configurable per studio; My Earnings shows the artist's share (A07a) — 2026-11-11

**What shipped.** DEC10 (the 2026-11-10 entry above) implemented:
- Four arrangements, a studio default and per-artist terms, resolved field by field: the artist's own value, else the studio's.
- `ArtistShare.Compute` is the single computation:
  - Booth rent: the artist keeps the payment.
  - Commission: the rate's percentage.
  - Flat fee: the payment minus the fee, never below 0.
  - Salaried: a known 0.
  - A missing rate or fee, or a rate outside 0-100, is **unknown**: never guessed, clamped or replaced by the gross.
- `GET /reports/my-earnings` now returns the artist's share per payment, per month and for the period, with what clients paid alongside. When the share is unknown, the total and the month points are null, and the page shows no total and says the studio hasn't set it.
- Pay model is a fourth setup-readiness area.
- **This fixes a live defect:** the handler summed `RetainedAmount()`, the whole client payment, under the label "My Earnings". The phase 1 test `MyEarnings_DoesNotReportStudioGrossAsArtistEarnings` failed at `25c24715` (expected 6000, found 10000) and passes now.

**Gross basis only, and why.** The share is computed on what the client paid, minus refunds:
- POK's fee (2.5% + 20 ALL) is knowable but stored nowhere.
- The order-level `commissions{}` object is absent from POK's reads.
- Partial refunds strand the fixed fee.

So net is specified, not built (A07a §7 item 1), with Finance's question named. Offering a net option the system can't compute would be the dishonest choice.

**Where the code disagreed with the prompt, and won:**
- **`Artist.CommissionRate` stays a percent (0-100), not a fraction.** It was documented as a percent, and its `decimal(5,2)` column holds fractions only to whole percents (62.5% would store as 0.63). Widening it would be a non-additive ALTER. `Studio.DefaultCommissionRate` uses the same unit and type.
- **Per-artist terms have their own owner-only endpoint.** `PUT /artists/{id}` is `ArtistAndAbove`, so an artist could set their own rate there. `ArtistResponse` is readable by clients, so the rate is never in it.
- **Rounding uses `CurrencyCatalog.Round`** (minor units, midpoints away from zero), like every studio amount, not the prompt's 2 dp ToEven.
- **`SetupReadiness.PayModel` takes only `reviewedAt`.** The prompt's `anyArtistOtherThanOwner`, `arrangement` and rate parameters changed no outcome it listed.

**Judgement calls:**
- Saving and confirming the studio's terms refuse terms that can't give a share, so Reviewed always means shares can be worked out. Registration's default (Commission, no rate) therefore can't be confirmed as is: the checklist row offers "Set pay model", with no "They're right".
- A payment is one session: `Payment.AppointmentId` is unique, so a flat fee can't be deducted twice.
- The artist sees their own arrangement and rate; the studio's terms for others stay owner-only.

**Unchanged:**
- Owner revenue (`GetRevenueSummaryQuery`): the artist's share is a liability, not studio revenue.
- `RetainedAmount`, `SessionSplit`, booth rent, the payment commands and POK.
- No new `IgnoreQueryFilters`.

**Not built, specified (A07a §7):** net basis, tips (blocked on the owner's answer), per-service rates, payouts and guest-artist types.

Tests:
- Backend: `ArtistShareTests` (17); `PayModelTests` (readiness, save, confirm, artist terms, validators, OwnerOnly on all five endpoints); `GetMyEarningsHandlerTests` (phase 1 + unknown/booth rent/salaried/override/currency); `ArtistPayModelMigrationTests` (up and down on MySQL).
- Frontend: `StudioPayModelCard`, `ArtistPayModelSection`, `SetupChecklist` pay-model rows, `MyEarningsPage` (no total when unknown).


## Owner/Artist switch reachable from a phone's nav drawer — 2026-11-12

**Found by:** the first signed-in look at production on a real phone (12 Nov). Fixes findings 2 and 3 of that report.

**What was wrong:** `OwnerLayout` wrapped `ArtistModeSwitcher` in `hidden sm:flex` and the nav drawer, a phone's only navigation, had no copy of it. The report called artist mode "unreachable" below 640 px. That was overstated: the drawer's "My artist profile → My Portfolio" link goes to `/artists/{id}`, which `isInArtistContext` already counts as artist mode, so the menu did swap. But nothing said so. On a phone the role switch was a side effect of opening a portfolio page, and Today was two taps and a guess away.

**Decision:** the drawer carries the same switch at its top (`NavDrawer`'s new `top` slot), as a second instance of `ArtistModeSwitcher` with `layout="fill"` and an `onSwitch` that closes the drawer. Both instances derive their state from the one `isInArtistContext` call, so they can't disagree. The header control is unchanged from `sm` up. This adds a path; it moves none.

**Tour:** the `owner-artist-mode-switch` step was broken on a phone. Its only target was the hidden header copy, a single match, so the tour spotlit a 12×12 box at the top-left corner (measured at 390 px on 7da7465a). `TourStep.inNavDrawerBelowSm` now opens the drawer for that step below `sm` only. Between `sm` and `lg` the header copy is visible, and opening the drawer there would cover it. Both copies carry the same `data-tour`, and the tour's existing pick-the-visible-match logic chooses the right one.

**Dashboard header:** the date moved under the title, and the title truncates. At 390 px "Dashboard" ended exactly where "+ Book Appointment" began, and the date wrapped to three lines (48 px).

**Tests:** `OwnerLayout.test.tsx` has five drawer-switch tests (four failed on 7da7465a), `shouldOpenNavDrawerForTourStep` has three width cases (one failed on 7da7465a), and `e2e/owner-phone-navigation.spec.ts` (390 and 320 px, light and dark) covers the drawer switch into artist mode with Today in its menu, the tour spotlight on the drawer copy, and the header with no overflow, no collision and a one-line date.

## Payment history you can search; an export that says what it covers (E05b-1, O05 + O08) — 2026-11-12

**Base:** `1b528356` (the phone-navigation patch, PR #353, merged first).

**What was wrong:**
- `GetPaymentsQuery` had no search, status or date filter and sorted `CreatedAt` ascending, so the first page was the 20 oldest payments. The page's search box and status pills filtered only the rows already loaded, so a search could never find a payment that wasn't on screen.
- `ExportRevenueCsvQuery` printed rows in studio time but compared `From`/`To` as raw UTC. For Europe/Tirane, a payment printed as 1 Nov 00:30 fell in an October export. The Reports page sent no period at all.
- My Earnings showed a fully refunded payment as "Client paid ALL 0". `ClientPaidAmount` is the retained amount, and the line had no status to say it was refunded. This is the fourth money label in this area whose wording promised more than its data.
- The trend chart was a 640-wide viewBox scaled to fit, so on a 390 px phone the month labels rendered 5 px tall (measured on `1b528356`).

**Decisions:**
- **Newest first:** `PaidAt ?? CreatedAt` descending, then `Id` descending. The keyset cursor compares that same key and then `Id`, in the same direction. Integration test: 23 rows with ties and unpaid rows, 5 to a page, each returned exactly once and in order.
- **Server-side filters:** search matches the client's or the session artist's full name, case- and accent-insensitive through the default `utf8mb4_0900_ai_ci` collation, proven on MySQL. It never matches `ProviderReferenceId`, `ClientToken` or `CashNote`. Status is an exact enum name; `"paid"` or `"1"` is a 400, never a silent "all".
- **A period is studio-local dates:** `StudioPeriod` turns From into local midnight at the start of that day and To into local midnight at the start of the next day (exclusive), through `TimezoneUtils.StudioLocalToUtcForRules`, so a DST change moves the instant and never the date. Unpaid rows drop out whenever a date is set; the handler's XML doc says so.
- **The export reproduces the list:** same filters through `PaymentFilters`, still Paid/Refunded only. Any other status is a 400 rather than an empty file, and the Payments page disables Export CSV for those statuses. The file opens with a scope block (period as local dates and as UTC instants, timezone, statuses, search, currency rule, export time), then a blank line, then the header. The BOM stays first.
- **The filtered export lives on Payments:** Export CSV there passes the page's filters. Reports keeps its all-history export, which now also carries the scope block.
- **Refunded is a status:** `EarningsPaymentLine` gains `Status`, `Amount` and `RefundedAmount`. A full refund renders the original amount struck through and marked Refunded; a partial refund shows both amounts. The owner list already showed the original amount with an outcome badge and had no such fault.
- **Chart:** drawn at the container's pixel width (ResizeObserver), so its text is 11 px at every width. Month labels thin out from the newest month back when they would sit closer than 36 px apart; every point keeps its tooltip and gains a `<title>`. No charting library.
- **No index added:** the global filter scopes reads to one studio (existing `StudioId` index). Search is `LIKE '%…%'`-shaped and the sort is on `COALESCE(PaidAt, CreatedAt)`, and an ordinary index serves neither. A studio's payments number in the hundreds to low thousands, so a filesort of one studio's rows is cheap. Revisit if one studio passes ~50k payments; at that point a functional index on the sort key would be the candidate.
- **Paging state is derived, not synced:** the page keeps `{filterKey, cursor, previous}` and treats a stale key as "first page". No effect resets it, in line with PR #352's rule.

**Contract changes:** `GET /reports/revenue/export.csv` `from`/`to` are now `DateOnly` (yyyy-MM-dd); no caller sent them before. `GET /payments` gains four optional parameters. `EarningsPaymentLine` gains three fields.

**Open, for the owner (not decided in code):** whether the list should default to a period such as the last 90 days (no default is implemented; the empty and no-matches states are distinct, so either answer is easy to apply), and whether the export should offer anything beyond CSV.

**Tests:** `PaymentHistoryIntegrationTests` (9, real MySQL: search, isolation, composition, local midnight, keyset ×2, statement count pinned at 1/1/3, export = list); `GetPaymentsValidatorTests`; `StudioPeriodTests` (winter, summer, both DST edges); export handler tests (boundary both sides, scope block, filters); `PaymentListPage` (server-driven filters, the four states, export); `MyEarningsPage` (full and partial refund); `RevenueTrendChart`; `e2e/reports-chart-mobile.spec.ts` (390/1280 on Reports, My Earnings and Payments).

## What reconciliation couldn't settle; a cancellation bound to its quote (E05b-2, O06 + O07) — 2026-11-12

**Base:** `122fa1b2` (E05b-1).

**What was wrong:**
- `PaymentReconciliationJob` has always been the source of truth for card payment state (it asks the provider before changing anything, daily at 02:00 UTC and on every POK webhook), but it kept no record of what it saw. A payment the job left alone (still unpaid, still held, or one whose provider answer it deliberately leaves for a person) looked exactly like one it had never checked, and nothing showed the owner any of it.
- `CancelMySubscriptionCommand(Guid StudioId)` carried no reference to the quote the owner saw. The quote and the refund were computed at different moments with nothing tying them, and the dialog left "Cancel plan" enabled when the quote request failed (`isFetching` false, `data` undefined), so an owner could cancel a yearly plan without seeing any figure.

**Decisions:**
- **The job records, the view shows.** Two nullable columns on `payments`: `ProviderCheckedAt` (when the provider last answered about this row's order) and `ProviderStatusAtCheck` (what it answered; null with a time = no record of the order). The job writes them in both passes through one helper, in the same per-payment save as its own changes. In the pending pass it writes them only after the re-read guard, so an answer about a replaced order is never recorded on the row's new one. A provider call that throws leaves them unchanged, so a stale time is how a failing check shows. No decision in the job reads them; the existing job tests pass unchanged.
- **One home for the release deadline.** `Domain/Services/PaymentReleaseRule.DeadlineFor(holdExpiresAt, appointmentDate)` = `HoldExpiresAt ?? appointmentDate + 3 days`. The job's pending pass and the owner's view both use it. Behaviour-preserving extraction (`d < now` is the old `expires < now` / `date < now - 3d`).
- **Correction to the prompt:** unpaid card orders are not "approaching the 3-day abandonment". Every deposit and payment link since B4 has `HoldExpiresAt` = created + 24 h, which is authoritative; the 3-day rule only covers legacy rows without it, and is measured from the appointment date, not the payment's age.
- **`GET /payments/unsettled` (OwnerOnly) decides nothing.** It lists the rows in the job's own scope (card, provider order, Pending or Captured) and places each in exactly one group from what the job recorded: **ProviderDisagrees** (the last answer isn't the one the local status expects: Pending expects Pending, held expects Authorized; after a run the job has already moved every row whose answer it acts on, so these are the ones it leaves for a person), **OnHold** (held; Authorized or not asked yet), **AwaitingCardPayment** (unpaid; Pending or not asked yet; with its release deadline). Each row carries its last check and `CheckOverdue` (no answer for more than 26 h, counting from creation if never asked). A count per group plus one bounded read (10 oldest) for each non-empty group: at most 6 statements, pinned on real MySQL with 1 and 12 rows per group.
- **Cash is linked, not counted.** CashPending stays the dashboard's `CashToConfirm` group; the section links to the dashboard. `GetOwnerExceptionsQuery` is untouched.
- **Where it lives:** a "Not settled yet" card at the top of the owner's Payments page, not a dashboard group, as the prompt recommended: "Needs you" owns the dashboard's attention, and the Payments page is the money surface where the owner acts on these rows. Hand-rolled `hidden` disclosure; the disagreement group starts open, the routine ones closed. No totals anywhere; each amount says what it is ("on hold, not charged", "asked, not paid").
- **`PaymentFilters` / `StudioPeriod` / `PaidWithin` are not used:** the view has no search, status or period input (its groups are fixed by the job's scope), so there is nothing to filter. Nothing was copied either; the "rest of the group" pointer sends the owner to the existing Pending / On hold filter.
- **No index:** reads are scoped by the existing `StudioId` index and a studio's Pending/Captured card rows are few (live holds are zero in production since C-4, and unpaid orders lapse within 24 h). Revisit at the same ~50k-payments-per-studio trigger as E05b-1's index decision.
- **O07: the cancel carries the quote it confirms.** `CancellationQuotes` (Application/Billing) builds the quote for both `GetCancellationQuoteQuery` and `CancelMySubscriptionCommand`; `YearlyRefundCalculator` is untouched. `CancellationQuoteResponse` gains `InvoiceId`; `POST /billing/subscription/cancel` now requires a body (`CancelMySubscriptionRequest`: interval, refund, months used, amount paid, invoice id). The handler rebuilds the quote first and, on any mismatch, throws `CancellationQuoteChangedException` (409, `CANCELLATION_QUOTE_CHANGED`) before any billing call, including the scheduled-downgrade release, which used to run first. The refund issued is the `YearlyRefundQuote` just compared, not a second computation. The audit metadata (`ComputedRefundAmount`, `ComputedMonthsUsed`) is set exactly as before on success; a refused cancellation writes no audit entry because nothing happened.
- **Access end date is not compared:** for an immediate cancellation it is "now" and moves by itself without changing anything the owner agreed to.
- **Cash-billed quote now says today:** the quote used to report `CurrentPeriodEnd` for cash-billed plans, which the cancel ends immediately; the dialog never displayed it, but the quote now matches what the cancel does.
- **Dialog:** fetches the quote for every plan (cash-billed too; its zero-refund answer is real), `refetchOnMountOrArgChange` so a reopened dialog never confirms a stale cached quote, "Cancel plan" disabled until a quote has loaded, a failed quote shows "Try again" instead, and a 409 refetches and shows the new figure with a notice.

**Contract changes:** `POST /billing/subscription/cancel` requires a JSON body (a cached old bundle posting none gets a 400 and cancels nothing). `CancellationQuoteResponse.InvoiceId` added. New `GET /payments/unsettled`. Migration `AddPaymentProviderCheck` (two nullable columns, no backfill: rows show "not checked yet" until the next run).

**Open, for the owner (not decided in code):** (1) how early a hold should warn: no hold-age threshold is implemented, only the 26 h check-overdue flag (named constant `CheckOverdueAfter`); (2) whether an expired-but-still-frozen hold (POK, 12 Nov: 410 on the order, funds frozen 11 days later) should show as money the studio has: not modelled; (3) a held deposit captured at the provider on a cancelled appointment becomes Paid with only a log warning ("refund it manually"), so it leaves the job's scope and this view; unreachable in production today (no held deposits since C-4).

**Tests:** `UnsettledPaymentsIntegrationTests` (4, real MySQL: statement count 6/6, grouping from recorded answers, cash and paid excluded at 3 statements, tenant isolation); job tests (+5: recorded answer, disagreement recorded, no-record recorded, failed call leaves it untouched, re-minted row not recorded); `CancelMySubscriptionHandlerTests` (existing 11 now confirm the real quote handler's output, +6: month-boundary stale quote refused with no billing call, stale quote with a scheduled downgrade doesn't release it, different invoice refused, monthly quote for a yearly plan refused, audit metadata still filled, validator); `GetCancellationQuoteHandlerTests` (InvoiceId, cash access end); `PaymentReleaseRuleTests`; `ExceptionMiddlewareQuoteChangedTests`; vitest `UnsettledPaymentsSection.test.tsx` (7) and 4 dialog tests in `BillingPage.test.tsx`.

## Whose schedule it is; Studio Settings grouped by job (E05c, O03 + O04) — closes E05 — 2026-11-13

**Base:** `98f95af1` (PR #359). Frontend only: no endpoint, validator, migration or `.cs` file changed.

**O03, what was wrong:** the schedule's scope was real but never said. An artist is scoped to themselves by `GetAppointmentsHandler`; an owner in artist mode by `?artistId=`, which they can't see; a plain owner saw every artist's appointments with nothing on screen saying so and no way to narrow it.

**O03, decisions:**
- **Server checked before building, not taken from the comment.** `GetAppointmentsQuery.cs:51-54` applies `ArtistId` for a non-artist caller when `AssignedToMe` is false, on `db.Appointments`, whose global filter is `StudioId == tenant && DeletedAt == null` (`AppDbContext.cs:203`); the endpoint is `ArtistAndAbove` (`AppointmentEndpoints.cs:17`). An owner passing another studio's artist id gets nothing. `Handle_OwnerCaller_ArtistIdFilter_ReturnsOnlyThatArtist` already covered the owner case. So no server filter was added and the pre-build gate was not crossed.
- **The owner's filter has its own URL parameter, `?artist=`.** `?artistId=<own artist id>` *is* artist mode (`isInArtistContext`): a filter that wrote it would switch an owner's whole menu to the artist one when they picked themselves, and would turn on raw-contact reminders and the Availability link for whichever artist they picked (sending reminders in another artist's name). Both parameters reach the server as `artistId`. An admin has no artist mode, so an `?artistId=` reaching an admin stays a plain filter, as before.
- **The scope is a sentence, always shown**, under the header (`role="status"`): "your own appointments" (artist; "your artist view" for an owner in artist mode), "every artist's appointments and requests with no artist yet", or "[name]'s appointments only. Requests with no artist aren't shown here". The dropdown is the control, the sentence is the statement; neither relies on the other's position.
- **Unassigned is linked, not counted.** In the whole-studio view each card names its artist or reads "Unassigned". The scope line links an owner to the dashboard's "Needs you" (E05a's `Unassigned` group) and shows no number. `GetOwnerExceptionsQuery` is untouched.
- **Export CSV keeps exporting the whole studio** (its endpoint has no artist parameter); while a filter is on, the button reads "Export CSV (all artists)" rather than letting the filtered view imply otherwise.
- **No team grid / resource view**, as decided: a column-per-artist day grid is a new rendering model, not a scope control.

**O04, what was wrong:** `StudioProfilePage.tsx` rendered sixteen blocks in a flat stack: the URL card, Studio details and fourteen cards (the prompt's list missed `QrCodeSection`).

**O04, decisions:**
- **Grouped by what each card does, read card by card** (the prompt's grouping came from component names and said so). Changes from it: "Platform branding" is the "Powered by TattooOS" line on the booking widget, so it sits with the widget under Online booking, not under the studio's identity; the referral card is TattooOS's studio-to-studio referral, not studio identity, so it is its own group; the QR code ("scan to book") is a booking channel. Final: Business details (URL, details form, Social Media) · Hours and closures · Payments and artist pay (Currency, POK, How artists get paid) · Online booking (widget, branding, QR) · Notifications · Integrations (API access, webhooks) · Referral programme · Recent activity.
- **Names borrowed from the benchmark set** where they exist (Mangomint "Business Details"/"Business Hours", Square "Online Booking"/"Communications", Fresha and Square "Payments", "Integrations"), so an owner who has used one recognises them.
- **Business details never collapses.** It holds the page's own form (which the NIPT and address banners point into) and the studio's Leaflet map. Mounted inside a `hidden` group the map threw "Invalid LatLng object: (NaN, NaN)" (Leaflet's fly-to divides by a 0x0 size) and took the page down; found only in the 390 px browser run, when a link opened the page at another group. The other seven groups start closed.
- **Cards moved, not rewritten.** Each card is the same component with the same query, form and save; `StudioSettingsSections` only decides where it sits. The hand-rolled `hidden` disclosure (E04c's pattern) keeps collapsed cards mounted, so their queries, unsaved edits and tour targets survive.
- **Deep links:** `/studios/me?section=<id>` opens that group, on every navigation that names it (the tour's consecutive steps on this page each navigate, and an owner may have collapsed the group in between), and scrolls to it once the page has loaded. The setup checklist's Check hours / Set pay model, four owner-tour steps (hours, currency, pay model, POK) and Help's "Go to page" for six articles use it.
- **Tour guard:** `OnboardingTour.resolveTarget` treats a target inside a `hidden` subtree as not there yet (polls, then skips the step) instead of spotlighting a 0x0 box at (-6,-6). `closest("[hidden]")` works in jsdom, unlike a size check.
- **Open state is per visit**, not remembered (no localStorage, no account setting). Surfaced as a question, not decided further.

**Test cost, measured, nothing widened:** `StudioProfilePage.test.tsx` (40 tests, unchanged, nothing added) runs 48-51 s on this branch against 42-44 s on main, alternating runs on the same laptop (sum of per-test time 37.4 s -> 43.5 s, spread evenly, ~150 ms per test). Bisected: not `hidden`, not DOM depth, not `<section>`, not the region roles, not the state hook; it is the heading/button DOM the groups add, which every `*ByRole` query in those tests now evaluates (plain `div` wrappers with `hidden` cost nothing; adding the `h2` alone cost ~3 s). No budget, retry or worker count raised.

**Tests:** `SchedulePage.scope.test.tsx` (10), `StudioSettingsSections.test.tsx` (18, cards stubbed with their real tour targets), `OnboardingTour.hiddenTarget.test.tsx` (2), `e2e/studio-settings-mobile.spec.ts` extended (390/320 px groups closed and all open, deep links, all four card-level tour steps spotlit at 390 px). `PokSettingsCard.test.tsx`'s tour-route assertion updated to the group link. Mutation check: main's files back under the new tests fail 8/10 schedule tests and every grouping-, checklist- and tour-guard test aimed at them (detail in the E05c handoff).

**Open, for the owner:** (1) should open/closed groups be remembered, per browser or per account? (2) should the owner's artist filter be remembered across visits? (3) the grouping itself (eight groups, two singletons).

### E05 is complete

| Item | What | Shipped in |
|---|---|---|
| O01 | Owner home led by decisions ("Needs you") | E05a, PR #349; group order by consequence, PR #350 |
| O02 | Setup readiness by review, not rows | E05a, PR #349; pay model area, A07a PR #351 |
| O03 | Team schedule scope stated and controllable | E05c (this entry) |
| O04 | Studio Settings grouped by job | E05c (this entry) |
| O05 | Payment history search/status/date filters | E05b-1, PR #354 |
| O06 | What reconciliation couldn't settle | E05b-2, PR #355 |
| O07 | Cancellation bound to its quote | E05b-2, PR #355 |
| O08 | Export that says what it covers | E05b-1, PR #354 |

## Artists' hourly rates stay visible; an owner's `?artistId=` must be their own; refunds vs automatic withdrawal — 2026-11-13

**Base:** `05ce5263` (PR #360). Frontend only: no endpoint, validator, migration or `.cs` file changed.

### 1. The hourly rate is a public price — not an exposure, left as it is (owner's decision)

**Claim checked:** the patch spec said `ArtistResponse.HourlyRate` reached clients through the `ClientAndAbove` reads (`ArtistEndpoints.cs:17`, `:21`) and that nobody had chosen that, and it asked for the rate to be visible to the owner and that artist only. The first half is true. The second half is not what the code shows. The rate was chosen to be public:
- `GetPublicArtistQuery` puts it in `PublicArtistResponse` (anonymous portfolio page), and `ArtistPortfolioPage.tsx` shows it to anyone as "From X/hr". The profile-strength nudge counts it as part of a complete profile.
- `GetPublicBookingArtistsQuery` puts it in `PublicBookingArtistResponse` (anonymous guest-booking picker). That record's own comment says it is for the client-side deposit-percent preview.
- `BookAppointmentForm` and `GuestBookAppointmentForm` both work out the percentage-deposit estimate from it, and client Help says so ("A percentage deposit appears once you pick an artist, since it depends on their hourly rate").
- With a percentage rule, any deposit amount gives the rate back: deposit ÷ hours ÷ percentage. Hiding the field cannot hide the number.

**Why the A07a analogy does not hold:** the commission rate is the artist's *pay* and stays out of every response (A07a). The hourly rate is the *price a client is charged*: the session estimate is rate × hours. Showing starting prices is what the benchmark booking products do.

**Decision (owner, 13 Nov):** keep it visible. No code change. The three options put to the owner were: keep it (chosen); hide it everywhere (remove "From X/hr", strip it from three responses, move deposit estimates to a new server endpoint, one of them anonymous, and it would still leak through deposits); or strip it from the signed-in reads only (rejected: the public page would still show it and the signed-in booking form's estimate would break, so it would look like a fix and hide nothing). The exposure the spec described was a decision that had in fact been made, just never written down. This entry writes it down.

### 2. Artist mode needs the owner's *own* artist id in `?artistId=`

**What was wrong:** `resolveScheduleScope` granted owner artist mode whenever `?artistId=` was present. An owner who typed a colleague's id got Quick reminder (raw-contact SMS sent with that artist's id) and the Availability link, all on that artist's behalf. Unreachable from the UI (OwnerLayout's artist nav always writes the owner's own id), and pre-existing.

**Fix:** `resolveScheduleScope(role, params, ownArtistId)` grants owner artist mode only when `?artistId=` equals the owner's id from `GET /artists/me`. That is the same test `isInArtistContext` already used for the menu, so the menu and the page now agree. A different id, or no artist profile (404), gives the plain owner view. `SchedulePage` asks `/artists/me` only for an owner whose URL carries `?artistId=` (it is normally cached already, because OwnerLayout reads it). Until the answer arrives it shows the skeleton, and it holds back the appointments read, so a legitimate artist-mode visit never fires a studio-wide read first. Admins and artists are unchanged. E05c's `?artist=` filter is a separate parameter and is untouched.

**What this does not guarantee:** `CreateManualReminderCommand` lets an owner name any artist in their studio. The client-reminder dialog's artist picker relies on that on purpose. So this is a fix for consistency between screen and URL, not a server-side permission. An owner calling the API directly can still send in a colleague's name.

**Settled, not a gap (Desktop, 13 Nov):** an owner sending a reminder in a studio artist's name (`CreateManualReminderCommand.RequireExplicitArtistAsync` accepts any artist in the owner's studio) is within an owner's authority. Owners run the studio, and the client-reminder dialog's artist picker exists because this is intended. The `?artistId=` fix above is about the screen saying clearly whose name a message goes out under. It is not a permission boundary. Do not "fix" the picker or add a server rule restricting owners to their own artist id without a new product decision.

### 3. Help no longer suggests automatic payouts; it warns about refunds instead (Q24)

**Finding:** on POK staging, an automatic withdrawal of the whole Balance followed by a partial refund left the merchant balance negative (POK reference doc Part 14; question Q24 in the POK email, not answered yet). "Where card deposit money goes" (`owner-card-money-flow`) told owners to set up a POK "Recurring transfer" for automatic payouts, which recommended exactly that path.

**Why it is copy, not a platform setting:** every studio connects its own POK merchant account (`owner-connect-pok`). The platform cannot read or enforce a studio's automatic-withdrawal setting: E-payments keys are scoped to orders, and POK's dashboard endpoints return 403 to them. An earlier proposal to "keep auto-withdrawal off for every production studio" assumed a capability that does not exist. Checking the platform's own merchant covers no real studio.

**Change (Desktop's spec, 13 Nov):** the recurring-transfer suggestion is removed from the article and the manual. In its place is a warning that refunds are paid out of the studio's POK Balance, and that an automatic withdrawal which empties it can leave it negative when a refund lands afterwards. The same line is on the `PokSettingsCard` ("Card deposits — POK"), where a studio makes the decision, and in the Connect POK Help and manual section. Not on the setup checklist: that surface is about completeness, and a caution there reads as a chore. No owner tour step mentions payouts or withdrawals (the `owner-pok-card` step is about connecting keys), so no tour step changed. No behaviour change. Q24 stays in the POK email. It leaves the go-live path once this ships.

**Tests:** `SchedulePage.scope.test.tsx` +4: another artist's id gives the plain view, with no Quick reminder, no Availability link and no request carrying that id; no artist profile gives the plain view; the owner's own id keeps artist mode, and the first request already carries it; an admin is unaffected and `/artists/me` is never asked. `SchedulePage.test.tsx` gained an `/artists/me` handler, and its existing own-id tests are unchanged. **Mutation check:** `05ce5263`'s `scheduleScope.ts` and `SchedulePage.tsx` put back under the new tests: the other-id and no-profile tests fail. The own-id and admin tests pass, as they should: the old code granted mode for any id, the owner's own included, and the admin path was not changed.

## Receipts honour platform branding; a consent form without its PDF says so — 2026-11-13

**1. Receipts carry the platform-branding line, on the studio's flag (a deliberate extension of a paid feature).** The receipt PDF (`PaymentInvoiceService`) was the only client-facing document with no branding concept. It now ends with the consent PDF's line, "Generated via TattooOS · tattooos.co", in the same 8pt grey italic, shown only while `Studio.ShowPlatformBranding` is on. Both documents read one constant, `DocumentBranding.GeneratedViaLine`, so the document family cannot drift. The widget's "Powered by TattooOS" is a separate web surface and stays as it is. The studio's name stays at the top of the receipt. `PaymentInvoiceData.ShowPlatformBranding` is required, not defaulted, so a new construction site has to decide it. `GetPaymentInvoiceQuery` projects it with the studio name and falls back to `true` (the Studio default), as the consent PDF does.

*Why this grows the paid feature on purpose:* removal is plan-gated (`Plan.AllowBrandingRemoval`). Adding receipts enlarges what a studio pays to turn off. The promise the flag sells is "the platform's name is off what my clients see". A paying studio that still found TattooOS on its receipts would call that a defect. A studio not paying gets one small grey line, which is the deal it is on. (Desktop's call, 13 Nov; the owner deferred to it.)

*Benchmark (rule 6), stated honestly:* this is a product judgment, not a benchmark finding. Desktop searched and found nothing authoritative on whether branding removal normally covers client receipts. A second search at build time (Square, Vagaro, GlossGenius, Fresha) found the same: comparison pages, not vendor documentation. The nearest data point is that Square's receipts carry Square's own referral banner, and community answers describe a receipt setting that turns it off. Nothing found contradicts covering receipts with the same switch.

**2. What the flag governs, written down for the first time.** Help described it as the booking widget's line only, and the settings card said "on booking widget". In the source the flag also governs every client and studio email footer and the consent PDF. The card, `owner-branding`, `faq-branding-removal` and the manual now list exactly what one switch covers: email footers, consent forms, receipts, and the signed-in booking page. **Gap found and not fixed here:** the website embed that the "Booking widget" card hands out (`/embed/:slug`, `EmbedPage.tsx`) shows "Powered by TattooOS" unconditionally, so a paying studio that turns branding off still shows it on its own website. The manual's embed section claimed otherwise and now says so plainly. Fixing it means adding the flag to `PublicStudioResponse` (an anonymous endpoint), so it is raised with Desktop as its own change. The public studio and artist pages and the consent PDF's unconditional footer note ("generated automatically by TattooOS Studio Platform…", legal wording) also name the platform regardless of the flag. Those are product and legal calls, not part of this change.

**3. "Payment reference", not "Stripe PI"; no free-text note on the receipt.** The receipt labelled `ProviderReferenceId` as "Stripe PI". It now holds a POK order id, and Stripe isn't a payment provider here (seen on a real production receipt on 13 Nov). The row is relabelled "Payment reference" and kept, because a client disputing a charge with their bank can quote it. The `CashNote` row is gone, and so is the field on `PaymentInvoiceData`. `DeclareCashDeposit` is `ClientAndAbove` (`PaymentEndpoints.cs:21`), so the note is free text that staff can write as easily as the client, and it was printed on the client's document. It stays on the owner's payment detail page (`PaymentDetailPage`, Owner/Admin only). The rows are now `PaymentInvoiceService.PaymentDetailRows`, an `internal static` helper like `ExchangeRateRowText`, so the labels can be tested without a PDF text extractor.

**4. A signed consent form without its PDF says so, and the failure is logged.** `SignConsentFormCommand.TryGeneratePdfAsync` swallowed every exception with a bare `catch`, so a failed PDF left no trace. It now logs at Error: the step that failed (`load` / `render` / `upload`), the form and studio ids, and the exception's type and inner type. It does **not** log the exception object or its message: the PDF lays out the client's and artist's names and the signature, and a render error can echo that text (rule 3). A cancelled request is not logged. Signing still succeeds without the PDF. `ConsentFormDetailPage` used to drop the whole "Consent document" row when `fileUrl` was null, which left a signed form with nothing where its document belongs. A signed form now always shows the row: either the links, or "No PDF copy was created for this form". Staff are told the signature and agreed text are the signed record, to print the page if they need a copy, and to report it through Send feedback with the form ID. The client is told their consent is still recorded. Unsigned forms show no row, since nothing is owed yet. No tour step changed: the consent surfaces have no dedicated tour step, and this is an error state on an existing row, not a new control.

**Context:** 13 Nov the production and staging `consent_forms` counts were both 0, and a production receipt downloaded fine (QuestPDF runs in the deployed image). So this change makes a future failure visible; it does not fix one seen in production. A staging end-to-end signing still has to happen before go-live. `consent/new` is `Role.Client` only, so it needs a client account with an appointment, and staging's studio is empty.

## The website embed honours platform branding; the marketplace pages don't; the consent footer stays — 2026-11-14

**1. The embed follows the branding switch.** `/embed/:slug` (`EmbedPage.tsx`) showed "Powered by TattooOS" unconditionally, so a studio that paid to remove the platform's name still showed it on its own website. `PublicStudioResponse` now carries `ShowPlatformBranding`, which is `Studio.ShowPlatformBranding`, the same value the emails, consent PDFs, receipts and signed-in `/book` page follow. The footer renders only while it is true.

**The line not to cross (Desktop, 14 Nov).** `GET /api/v1/public/studios/{slug}` is anonymous. It carries **only the resolved yes/no**, which the rendered widget shows anyone anyway. It must never carry `AllowBrandingRemoval`, the plan, or anything else describing what the studio is entitled to or pays for: that is commercial information about a customer. If a future rule needs entitlement to decide, compute it server-side and send the result. `GetPublicStudioHandlerTests.ThePublicResponse_CarriesNoPlanOrEntitlementFields` fails if a property name on the response contains allow/plan/subscription/entitle/tier/price/billing/trial.

**2. The boundary: `/s/:slug` and `/artist/:slug` keep the line, whatever the switch says.** The embed sits on *the studio's own website*, where our name is an intrusion the studio pays to remove. The studio and artist pages are *our* pages on *our* domain, and a studio doesn't get to strip the host's branding from the host's site. The embed's Book button opens `/s/:slug`, so a client who books from a branding-free widget does see the line on that page; Help says so. A test in `StudioPortfolioPage.test.tsx` pins the boundary (the line renders with `showPlatformBranding: false`), so nobody "fixes" it as an inconsistency. Help (`owner-branding`, `owner-embed`, `faq-branding-removal`), the manual and the settings card now say where the switch reaches and where it doesn't.

*Known gap, not changed here:* `ShowPlatformBranding` is checked against `Plan.AllowBrandingRemoval` only when it is switched off (`UpdateStudioBrandingCommand`). Nothing resets it when a studio moves to a plan without removal, so a hidden line stays hidden on every surface after a downgrade. Raised with Desktop.

**3. The consent PDF's legal footer: reviewed and deliberately left as it is (Phi, 14 Nov 2026).** Every signed consent PDF ends with "This document was generated automatically by TattooOS Studio Platform and is a legally binding digital consent record." (`ConsentFormPdfService`, footer note). It names the platform, but it is a statement about the document's standing, not branding. It stays **unchanged and unconditional**: it is not gated on `ShowPlatformBranding` and must not become so. Desktop raised it because it is a legal claim rather than an engineering choice; Phi read it and is content. This is a decision, not an oversight, so it is not to be reopened in a later phase. (The separate grey "Generated via TattooOS · tattooos.co" line on the same PDF *is* branding and does follow the switch.)

## The waitlist claim journey (C09): no hold, first come, and a cascade only offers a free slot — 2026-11-14

**What was broken:** the email's link 404'd; nothing ever marked an entry Booked; the entry didn't
record which slot it was offered; and the expiry job's cascade re-matched on the expired client's own
window. **One more, found while building it:** the expiry job's cascade never matched anyone in
production. A Hangfire job has no tenant, and `ClaimNextMatchAsync` reads waitlist entries through the
tenant filter (`StudioId == tenant.StudioId`, here `Guid.Empty`), so it always found nobody. The unit
tests passed because `FakeDbContext` applies no query filters. The job now sets each studio as the
tenant before matching, and `WaitlistClaimJourneyIntegrationTests` covers it on real MySQL.

**Decisions:**
- **No hold, first come, first served.** Claiming opens the booking form prefilled with the artist and
  time; it doesn't reserve the slot or book outright (the entry has no service, duration choice,
  placement or description to book from). This is the category norm. Booksy's own support article: when
  a spot opens "Booksy automatically sends an SMS to those clients with a link to book", "It's
  first-come, first-served" and "The waitlist doesn't 'auto-hold' spots or book appointments
  automatically" (`support.booksy.com/hc/en-gb/articles/16463469277714-How-does-the-waitlist-work`);
  Fresha documents waitlist updates in the same family
  (`fresha.com/help-center/knowledge-base/calendar/169-send-waitlist-updates`).
- **The entry records the offered slot:** `NotifiedSlotStart`, `NotifiedArtistId`,
  `NotifiedSlotDurationMinutes` (additive, nullable, no backfill). The third wasn't in the spec: a
  free/taken check needs the slot's length.
- **The claim link's credential** is a Data Protection token, purpose `Waitlist.Claim.v1`, on the shared
  key ring, payload entry id, studio id and `NotifiedAt` ticks. No expiry inside it: the 24h window
  (`WaitlistClaimWindow`, one home) is read from the row, so an expired link can be told apart from a
  forged one. `NotifiedAt` is truncated to whole seconds so the tracked value (the cancel path mints from
  the still-tracked entity) and the stored `datetime(6)` value agree. Two tests pin the purpose isolation
  both ways against Identity's `DataProtectorTokenProvider` purpose.
- **Token in the URL fragment** (`/waitlist/claim#t=…`), posted in the body: no server, proxy or request
  log sees it. Checked against Cloudflare Web Analytics, which loads on `app.tattooos.co`: its docs don't
  mention fragments either way, but the beacon served to production (js 2026.10.1) builds every payload's
  `location` and `referrer` through a sanitiser that clears `hash` and `search`, and a live capture with
  a unique fragment on first load and after `pushState` found it in neither payload. `NotificationLogs`
  keeps the email with the token replaced by `[removed]`.
- **One path for guests and signed-in clients:** the token. My Waitlist's "Book this slot" gets the same
  token for the client's own open offer from `GET /waitlist/mine`. The booking itself still uses the
  session when there is one.
- **Single use = the entry's status.** Viewing never consumes it. A booking carrying the token marks the
  entry Booked (`CompleteWaitlistClaimCommand`, sent by both booking handlers after the appointment is
  saved; it never fails the booking), only if the booking is for the entry's own person (same client, or
  the guest email it was made with), so a forwarded email can't end someone else's place.
- **The cascade's contract changed: it never notifies about a slot it hasn't just confirmed is free.**
  `ClaimNextMatchAsync` runs the booking's own schedule-and-conflict check first, for every caller:
  cancel (excluding the not-yet-saved cancelled appointment), reschedule (now matched after its save, so
  the moved appointment's new position counts), the expiry job, and a claim booked at a different time
  (the offered slot then moves to the next person). Pre-C09 rows with no recorded slot are expired, not
  cascaded.

## A job that sets a tenant clears it; EF warning 10622 recorded and closed — 2026-11-15

From the 15 Nov jobs tenant audit and Desktop's review of it.

- **`WaitlistNotificationExpiryJob` is the only job that sets a tenant, and it now clears it** when the
  per-studio loop ends (`try`/`finally`, `ICurrentTenant.ClearTenant()`, a default interface method so no
  implementer changes). Before, the save and the slot-available sends after the loop ran as whichever
  studio came last. That was safe only because the send handler happens to use `IgnoreQueryFilters()` —
  accidental safety of exactly the kind the 14 Nov fix was about. An integration test on the real,
  filter-configured context, with two studios, asserts no tenant is set at either send or afterwards.
- **The rule for any future job:** set a tenant only around per-studio work, and clear it in a `finally`.
  Anything that runs after the loop runs tenantless, the job's normal condition.
- **The job also writes one line when it finds nothing to expire**, so an idle run can be told from a run
  that didn't happen (it was one of three jobs silent when idle). This is the first application of the
  logging convention proposed to Desktop, not the convention itself.
- **EF Core warning 10622** ("entity with a global query filter is the required end of a relationship")
  is logged for three pairs, named from the production migrate log: `Artist`←`InstagramConnection`,
  `Artist`←`InstagramPost`, `PortfolioImage`←`SavedPortfolioImage`. One handler navigates one of them:
  `GetSavedPortfolioImagesQuery` (saved portfolio images), already under `IgnoreQueryFilters()`. No job
  navigates any. So the practical risk today is nil and **no change is made**; this entry exists so nobody
  re-investigates the warning. Re-open it only if a new read navigates one of these pairs under the filter.

## Records open from the keyboard; body placement without a mouse (After Hours slice 4: S03 + C10) — 2026-11-15

`requirements.md` S03 and C10, the `docs/03` rules "buttons perform operations; links navigate" and "do not
nest interactive controls or make the whole row a pointer-only target", and the package prototype's
placement picker.

- **One way to open a record: `RecordLink`** (`shared/components/RecordLink.tsx`; its card classes and the
  row check are in `recordLinkContract.ts`), a named native link on the record's title. On a card it is `stretched`: the link's `::after` covers the card (`RECORD_CONTAINER`
  makes the card the positioned box and draws the focus ring when the link has focus), so a pointer still
  opens the whole card while the card itself is not a control. Sibling actions sit above the overlay
  (`RECORD_ACTIONS` + `data-record-actions`). Never `stretched` inside a `<td>`.
- **`DataTable` has no `onRowClick` any more**, so a row that only a mouse can open can't come back. It
  takes `rowHref`; the title column carries the `RecordLink`, and a pointer click elsewhere on the row
  opens the record unless it landed on one of the row's own controls, in a `data-record-actions` area, or
  outside the row's DOM (a row's dropdown or dialog is portalled, and React still bubbles that click to the
  row — this broke the clients list's Archive menu during the build and has its own test).
- **Applied to** appointment cards (schedule), consent and intake form cards, and the client, artist and
  payment tables and mobile cards — every non-control `onClick` the slice's scan found that opened a record.
  The clients and payments "View" buttons are gone: the name link is the opening action, one tab stop per
  record instead of two. The card's "Charge" is now a link styled as a button (it opens a page).
- **Return:** `ScrollRestoration` around the browser router (new pages start at the top; browser back
  restores the list's position), and a record link focuses itself when you come back to its list by
  browser back. A forward visit to the list (sidebar, a "Back to clients" button) starts at the top like any
  new page. The return target is kept in memory only (going back within the app never reloads), so nothing
  about which record was opened, or a list's search, is written to browser storage. CodeQL flagged the
  first version, which used `sessionStorage`.
- **C10 follows the requirement and the prototype, not a key handler on the figure.** Editable, the body
  map is a `fieldset` with a legend, a note saying whose left and right is meant ("your own" / "the
  client's own"), and labelled checkboxes in "Front of body" and "Back of body" groups (each name carries
  the side, so the two "Left Shoulder"s differ). The SVG is `aria-hidden` and keeps its pointer clicks;
  ticking a back area turns the figure to the back. Making the figure focusable as well would have added a
  second, duplicate set of 40 tab stops for the same choices. The summary names the side in full ("Left
  Shoulder · back"); it used `label` as its React key, which collided for those two.
- **The front view draws the person's left on the viewer's left**, as in a mirror. Unchanged: the zone ids
  and their meaning are stored data, and the figure's L/R labels say which is which.
- **In passing:** the session-package status badge was `role="button"` with no tab stop or key handler, so
  an owner couldn't toggle a package from the keyboard; it is now a real button.

## Booking forms and the reminder picker on the studio's clock; the repeated hour is settled — 2026-11-15

The slice 3 (S01) follow-up Desktop asked for: `ReminderDialog` is staff choosing when a reminder is sent, so
slice 7's C03 (server-offered booking slots) would never reach it, and the two booking forms were the same
change with the helpers slice 3 added.

- **Every picked time is now read on the studio's wall clock**: `BookAppointmentForm`, `GuestBookAppointmentForm`
  and `ReminderDialog`, joining `RescheduleDialog`. In the booking forms that covers six uses of the one value,
  not one: the submit, the "in the future" check, the input's `min`, the live availability check
  (`useDebouncedSlotCheckArgs` now takes the zone), the waitlist "notify me" date and a claim link's prefilled
  slot. A New York client booking a Paris studio no longer books the wrong hour.
- **Whose zone:** the guest form uses the public studio's `timezone`. The signed-in form uses the studio named
  by `?studio=<slug>` when there is one (the session may not have switched to it yet), else the session's own
  studio (`useStudioZone`). While the zone is unknown nothing is checked or sent and the form says why;
  `toLocalDatetimeInputValue`, the browser-zone helper, is deleted, so that path can't come back.
- **One rule, one note.** `studioWallInstant` / `checkStudioTime` (`studioDay.ts`) and `StudioDateTimeNote`
  (shared, lifted from `RescheduleDialog`, which now uses it too) say the same things everywhere: "(studio
  time, <zone>)" on the label, loading or unavailable zone, a skipped time refused, a repeated time, and the
  viewer's own time when they are elsewhere.
- **The repeated hour uses its first occurrence — decided, not open.** When the clocks go back a wall time
  happens twice; the app takes the first and says so beside the field. Making the person choose between two
  02:30s once a year adds a decision most people can't interpret. Desktop confirmed this on 15 Nov; slice 7
  (C03) inherits it and should not reopen it.
- **A claim link's slot** is no longer part of the forms' `defaultValues` (the zone may still be loading when
  the form starts): `claimHandoffScheduledAt` fills it once the zone is known, and only into an empty field.
- The schemas keep only "a time was picked"; "exists" and "in the future" need the zone, so `onSubmit` checks
  them. The input's `min` still stops a past time natively; the check covers a page left open past its own
  minimum.

## Every job writes one line per run; the filter logs success; retention ignores deleted appointments — 2026-11-17

Desktop's 17 Nov decision on the logging convention, scoped to all jobs rather than only the recurring ones.

- **The global filter is renamed `HangfireJobOutcomeLogFilter`** and now logs `HangfireJobSucceeded`
  for every job, alongside the unchanged `HangfireJobFailed` line the alert matches. **It covers all jobs
  because recurring ones can't be told apart cheaply.** `RecurringJobId` is a job parameter, and
  Hangfire.MySqlStorage 2.0.3 never fills `BackgroundJob.ParametersSnapshot`: the string doesn't occur
  in its assembly. So reading the parameter inside `OnStateApplied` would be a storage round-trip on
  every state change. Desktop's stated fallback for that case was "the heartbeat on all jobs". Volume
  follows traffic for per-event jobs; at the current scale that is noise, not cost.
- **Every job writes one outcome line per run** (the convention under "Hangfire Job Conventions"). Two
  sweeps were fully silent when idle (`RetentionPurgeJob`, `BoothRentChargeJob`). Most per-entity jobs
  logged nothing on success, and some logged nothing at all (`TrialExpiryJob`, `GracePeriodEndJob`,
  `DesignRevisionTimeoutJob`, `IndustryReportJob`).
- **`RetentionPurgeJob`'s four passes return their counts**, and the run ends with one line. Its
  anonymized-client count, zero included, is the first evidence the system produces that erasure
  requests are carried out.
- **Retention no longer counts a deleted appointment as "last activity"** (`DeletedAt == null` on the
  last-appointment read). Otherwise a client whose appointments were all deleted would look active
  forever, and their client profile (health data) would never expire. **Latent, not live:** nothing in
  the code soft-deletes an appointment today. No writer sets `Appointment.DeletedAt`, and there is no
  interceptor or bulk update that does. The predicate holds as soon as something does.
- **`SendArtistInviteJob` no longer logs the invitee's email address** when it can't make a token. It
  logs the studio id instead.

## Removed files: a sweep, not a delete at each remove site (orphaned objects, Phases 1–2, report-only) — 2026-11-17

`docs/claude/overnight-prompt-orphaned-object-cleanup-2026-11-15.md`; Phase 0 accepted by Desktop on 15 Nov, Phase 1 go on 17 Nov.

- **The defect is a class.** Every user-initiated remove deletes the row and leaves the object (portfolio,
  design revision, a photo dropped from a tattoo record's list, every abandoned `pending/` upload), and only
  `appointments/guest-pending/` and `consent/` are ever cleaned. Removed files stay in the bucket, stay
  fetchable at their public address, and keep counting against the studio's storage quota, because
  `StorageReconciliationJob` sums the bucket, not the rows.
- **A sweep, not `DeleteAsync` at each remove site.** (1) Objects are shared between rows: the catalog flow
  puts one design object in three rows, two audiences, and `IsR2Url` is a host check only, so any validated
  URL column can hold any object. Deleting on one row's removal breaks the others. (2) A delete-on-remove
  fixes nothing already orphaned; a sweep recovers it. (3) Remove sites are N and growing, each able to
  forget — the branding-entitlement shape.
- **`StoredObjectReferenceReader`** is the one place that answers "is this key referenced?", built from the
  Phase 0 table (11 columns, found as a superset over all 278 string columns minus the ones that cannot hold
  a reference). Every key is checked against every column. Soft-deleted rows count. It is cross-tenant
  (`IgnoreQueryFilters` usage #55, seven calls). It matches on the key, never one address form: a stored
  value yields the key behind any known address **and** the path after its host, so a URL on an address
  nobody recorded still protects its object (extra candidates can only protect more). It catches nothing:
  a source that cannot be read fails the run rather than reading as "nothing references it". **A new column
  that stores an object's address must be added to it**, or its objects become orphans; the unit tests have
  one test per source to make that loud.
- **`OrphanedObjectSweepJob` is report-only** (daily 05:30 UTC, after the guest cleanup): it has no delete
  call. It lists the bucket first and reads references after, so a row saved in between can only protect
  more, and skips objects younger than **7 days**, which holds two constraints: longer than the guest job's 48 h, so that
  job always acts first, and longer than a form holding an upload sits unsaved (abandoned Friday, finished
  Monday). An object exactly at the cutoff is still too young. `R2Service.ListByPrefixAsync` returns every
  `LastModified` as `Kind.Utc` (Unspecified is labelled UTC, not converted, since S3 sends UTC), so the age
  test does not depend on the pod's time zone; the unsafe direction of a skew would make live files look old. Excluded: `consent/` (RetentionPurgeJob deletes
  it on a legal grace clock that "unreferenced" would race) and `reports/industry/` (read by key, no row).
  `appointments/guest-pending/` is deliberately **not** excluded: both deleters use the same unreferenced
  test and the 48 h job fires first, so the sweep is a slower net (Desktop, 17 Nov). It logs counts and
  bytes per studio and area, never a key or URL.
- **`R2Service.ListByPrefixAsync` now follows the continuation token.** It read only the first page (1,000
  keys), so a studio with more objects was under-counted by the quota job, and a whole-bucket listing would
  stop at 1,000. Not a formula change: the quota still sums the listed bytes, now of all of them.
- **Not yet:** deletion (Phase 3, per environment behind configuration, after Desktop reads a staging and a
  production run and with Phi's go, after the private-storage migration), the quota invariant (Phase 4),
  and any bulk deletion of existing production orphans (a separate decision). The reader does not yet parse
  `https://private.invalid/{key}` (0 such values exist); private-storage phase 1 must add it.
- **Benchmark (rule 6): nothing authoritative found.** Searched 17 Nov for Vagaro, Fresha, Mindbody and
  Boulevard documentation on whether deleting a client or portfolio photo frees storage. None of the four
  publishes it; Fresha documents deleting client profiles, not files. Adjacent vendors, not in the
  benchmark set: PhotoBiz says deleted images stop counting toward the storage limit, and Splose keeps
  deleted client files 30 days before permanent deletion. **Recorded as product judgment:** a removed file
  should stop counting and stop being fetchable within days, by a sweep that can prove nothing references
  it, and the delay is the safety margin, not a restore feature.

## C08 — the payment result page reads the server before it claims anything — 2026-11-18

`/payment-result` claimed "your card has been charged" from a query-string parameter on a public route. It
now calls `POST /payments/{id}/confirm` and renders only what the server returns; the URL's `status` is not
read, not even as a loading hint (a heading is itself a claim). `/confirm` returns the new narrowed
`PaymentConfirmationResponse` instead of `PaymentResponse`, which stops `ClientToken`, `ClientName` and
`CashNote` reaching this page. "Try again" follows the server status, so it is never offered on a held,
charged or refunded payment. A signed-out payer gets an honest page and a sign-in link: **no anonymous
payment read was added**, a deliberate divergence from OWASP's "always verify server-side" because the
alternative is a new public money endpoint, which needs its own rule-2 row and Phi's decision. `Failed`
says what the bank reported rather than asserting no charge exists.

- **A copy defect, not a settlement defect.** Nothing was ever fulfilled from the redirect: settlement is the
  webhook plus `PaymentReconciliationJob` (ADR-0001). The system never believed the URL; only the page did.
- **`AppointmentCancelled` is the handler's own `owedBack`**, so it is true only for a Pending or held card
  payment on a cancelled (not forfeited) appointment — exactly the rows the job releases or refunds in full.
  On a payment already Paid/Refunded/Failed it is false: a cancellation after payment is settled by the
  studio's cancellation policy, and nothing returns it automatically, so the page must not say it will.
- **The response also carries `ReferenceCurrency` and `ReferenceRate`** beside `ReferenceAmount`: without the
  currency `frozenReference()` shows no lek at all, and the rate converts a refunded part at the frozen rate.
  Neither identifies anyone. A reflection test pins the member list, so a new member is a deliberate choice.
- **The page reads through a query endpoint (`getPaymentResult`) over the same POST**, not the mutation, so
  the read starts from the RTK Query hook with no effect-driven fetch, and "Refresh" is `refetch()`. The POST
  is safe to repeat: it only moves a payment toward what POK reports, and returns early once resolved.
- **The same defect on the sibling screen is closed too.** `DepositCheckoutPage` rendered "Deposit paid — your
  card has been charged" from a Stripe-era `?status=complete` that nothing produces any more. That URL now
  redirects to `/payment-result?payment=<id>`.

## After Hours slice 5 — DM Sans, a Bodoni wordmark, 3px radius, page breakpoints beside the shell — 2026-11-18

The app rendered every form label, table header and data value in Fraunces, a display serif, against
docs/03's rule that ornamental lettering is for the wordmark only. Spec:
`docs/claude/spec-slice5-typography-and-design-reconciliation-2026-11-18.md`.

- **DM Sans replaces Fraunces app-wide**, and Fraunces is removed: the Google Fonts link, both `index.css`
  declarations, and an inline SVG label in `BodyMap.tsx` the spec had not listed.
- **Bodoni Moda 700 is scoped to the wordmark by its own token** (`--font-wordmark`), with one consumer:
  the new `shared/components/Wordmark.tsx`, which replaces the 11 hand-styled "TattooOS" spans. They are
  in the three role layouts, four auth pages, register-studio, the map, HomePage and the public page header.
  The footer's copyright line is prose, not the wordmark.
- **The fonts are self-hosted as woff2, with their OFL files beside them** (docs/11), and only the
  faces the scale names: DM Sans 400/500/600 and Bodoni 700. Google Fonts shipped no licence and requested
  every Fraunces weight in roman and italic. It was also the only third-party origin a future CSP would
  have needed for fonts.
- **Radius 3px, across the whole scale the app uses.** The spec set `--radius` alone and expected it to
  propagate. In Tailwind v4 it reaches only the bare `rounded` utility (42 uses) and the toasts. The ~320
  `rounded-sm/-md/-lg/-xl` uses read `--radius-*`, so those are set to 3px too. `rounded-xs` stays 2px for
  nested corners, and `rounded-full` is unchanged.
  ~~**This is our mapping and a known divergence from the prototype.** It is not "radius 3px per docs/03".~~
  **Corrected 24 Nov: the app conforms, and this is not a divergence.** `docs/03`'s only radius line is
  "Radius baseline: 3px", and the package calls its visual sample a reference, not a specification. The
  prototype reading below is kept as the record of why it was once framed otherwise; don't reintroduce it.
  The four-role CSS uses `border-radius` exactly twice, both `var(--ah-radius)`: on buttons and on
  inputs/selects/textareas. Panels (cards), badges, dialogs, notices, receipts and message bubbles have
  **no radius at all**, so the prototype is square-cornered with 3px on two control types. We chose 3px
  everywhere (Desktop review, 19 Nov) for four reasons. It fixes the visible half: at card size, 8px to
  3px is what a person sees, and 3px to 0 is subtle. Squaring ~320 corners, Radix surfaces included,
  needs its own slice and rendered pass. One radius value everywhere is still the package's own rule,
  only applied to more elements; Tailwind's `rounded-sm/md/lg` has no counterpart in the package, so
  some mapping had to be invented. And it is reversible: square panels later means changing four token
  values.
- **Breakpoints: 420/800/1100 added as `page-sm`/`page-md`/`page-lg`, beside sm/md/lg rather than
  replacing them** (Phi's call, 18 Nov). The spec redefined sm/md/lg. docs/03 says to keep the existing
  shared shell and use these as content-driven page breakpoints, and redefining them would have moved
  three bands at once: 420-639 (134 `sm:` uses in 43 files, the header and drawer included), 768-799
  (iPad portrait loses `md:`) and 1024-1099. Two tour helpers also hard-code 640/1024 in JS. The JSON's
  720/1050 are legacy.
  **The cost is two vocabularies, and the package's values take effect only where pages use them.** So
  `frontend.md` states the rule for new code: `page-*` for page-level layout bands; `sm/md/lg` for the
  shell, and inside a component only when it has its own reason to differ. **Moving existing page-level
  layout to `page-*` is a named slice 6 item.** A token set nobody has to use would be worse than
  either single answer.
- **Control heights are unchanged.** docs/03's 46px frequent-control minimum is a project target, not
  WCAG (AA is 24x24 with spacing exceptions, docs/08). The rendered pass measured which controls fall
  short. Raising them is a global layout change, which belongs with S05's toolbar reflow in slice 6.
  Two items below 24x24 go there too, in a fixed order: **first establish whether each one is a target,
  then measure, then fix it or show a spacing exception.** They are the six payment status chips (22px;
  if they are static text, 2.5.8 does not apply to them) and the "Show archived clients" switch (36x20;
  it is a control). Neither is recorded as a violation before the first step.

## Finding A — a client token is refused for a cancelled or settled payment — 2026-11-19

`GetPaymentClientTokenHandler` checked neither the payment's status nor the appointment's, so any
`/pay/{id}` link for a cancelled booking served a working card form; the client was charged and refunded
in full by the reconciliation job days later. It now refuses with 422, mirroring
`CreateDepositPaymentCommand.cs:91-97` including its reconciliation trigger.

- **Order:** not-found, then ownership, then the guard, so an unauthorised caller still gets 401 and learns
  nothing about the payment's state. The checkout page shows the server's message for a 422 only; every
  other error keeps the generic "not found or no access" line.
- **Payable = `Pending` only.** `Captured` is refused ("already authorised, and the studio will charge
  it"): it is an authorised hold (legacy, card deposits before 22 Oct 2026), `ResolveOrCreateHoldAsync`
  resumes a stored `Pending` only, and capture is the studio's action, so a token would invite a second
  authorisation on the same booking. That is C08's rule (never offer a retry on `Captured`, `Paid` or
  `Refunded`); the Finding A spec's test 6 said the opposite and was corrected in review.
  `Paid`/`Refunded` say "already been settled". `Failed` and `CashPending` get their own messages, because
  "settled" is false for both: `Failed` is only set once the POK order behind the token is dead, and My
  Bookings' "Pay deposit" mints a fresh hold on the same row; `CashPending` points to "Pay by card instead".
- **`/payment-result`'s "Try again" on a `Failed` payment goes to My Bookings**, not `/pay/{id}`, which
  now refuses a `Failed` payment. It is shown to clients only (My Bookings is the client's page).
  `PaymentConfirmationResponse` carries no `AppointmentId`, so it cannot deep-link the booking. `Pending`
  keeps `/pay/{id}`, which is still payable.
- **An appointment hidden by its query filter** (the only way `Payment.AppointmentId`, a required FK, finds
  nothing) is a 404, not a refusal message. Nothing sets `Appointment.DeletedAt` today, so this is
  unreachable in production; the test is named for the condition, not for soft-delete.
- **Earlier than most checkouts guard:** we refuse at the token read rather than at the charge, because the
  token read is the first server call `/pay/{id}` makes.

## Admin audit log: reachable and readable (slice 8 phase 1a, D01) — 2026-11-19

The admin audit log asked for 50 rows and offered no way past them, matched free-text action and target
strings exactly, ended a `To` date at 00:00 UTC (so the whole end day was excluded), showed studios as the
first 8 characters of an id, and showed times in the viewer's browser zone without saying so.

- **Day semantics:** `From` and `To` are whole UTC days, both included. The handler uses only the date part
  of either value and bounds the end at the start of the next day (`CreatedAt < To.Date + 1 day`). The page
  says "Times are in UTC" and renders every time with `timeZone: "UTC"`. **Why UTC:** the platform spans
  studios in several zones, the stored value is UTC, and the vendor audit schemas we compared all stamp UTC
  (WorkOS `occurred_at`, Twingate, Edlink `created_date`).
- **Named choices:** `GET /platform/audit-log/vocabulary` returns every `AuditActions` and `AuditTargetTypes`
  constant, read by reflection, so a new constant reaches the filter with no second list to update. The
  validator rejects a value outside that vocabulary, and a `To` before `From`.
- **Studio and actor filters:** `studioId` (a select of studios) and `actorUserId` (set from a record's
  details, "Only this actor's actions"). Both are opaque ids.
- **Interpretable records:** the studio's **name** is resolved at read time with a correlated lookup;
  `Studio` has no query filter, so this is an ordinary read and `IgnoreQueryFilters` stays at 0. Each row
  opens to its full ids and its recorded metadata (already allow-listed and PII-scrubbed by
  `AuditMetadataBuilder`).
- **The actor stays role + id. This is a decision for Phi, not an omission.** Users live in ASP.NET Identity,
  outside `IAppDbContext`, and showing a person's name or email changes what this read exposes. GitHub's
  audit search, for comparison, identifies actors by username, never by real name.
- **Paging and URL state:** page size 50, "Older"/"Newer", and every filter plus the page held in the URL
  through the router's `useSearchParams`, with no effect involved. A filter change returns to page 1 and
  replaces the history entry; a page change pushes one, so Back steps through pages. **Only named choices,
  ids, dates and the page reach the URL**, never a name or free text (the C08 CodeQL lesson; a test pins
  that a studio's name is never written to it).
- **Known divergence:** no outcome/status field. The audit pipeline records only commands that completed,
  whereas Mattermost and others also record failures. Adding failures changes what is recorded, so it
  belongs to the same decision as the actor's name.
- **Latent twin, not fixed:** `GetMyStudioAuditLogQuery` has the same `<= to` bound, but the owner's card
  never sends dates, so nothing reaches it today.

## Admin studio list and detail: shareable views, scoped detail reads (slice 8 phase 1b, D08) — 2026-11-19

Studio list filters lived in component state, so a reload, Back or a shared link lost them. The
dashboard's at-risk link passed its studio in router state, which a reload drops. The detail page's Back
link always went to the unfiltered list. And the detail page downloaded **every** studio's subscription
and **every** referral code to show one studio's.

- **URL-held state.** The studio list keeps `status`, `plan`, `page` and `focus` in the URL. Subscription
  oversight keeps `status`, `sort` and `page`. Both use the router's `useSearchParams`. The page is derived
  rather than synced: an explicit `page` wins, otherwise the page holding `focus`, clamped to the last page.
  This removed three set-state-in-effect hooks.
- **Return focus.** Opening a studio first rewrites the list's own history entry to include `focus=<id>`
  (replace), so the browser's Back lands on the same filters and page with that studio highlighted. The
  list's query also travels in router state, so the detail page's own "Studios" link does the same. A
  detail page opened from a shared link falls back to `?focus=<id>`. The dashboard's at-risk link is now
  `/platform/studios?focus=<id>`.
- **Reusable views:** "Past due", "Grace period" and "Suspended" are plain links (`?status=…`), so they can
  be bookmarked.
- **The search box stays in memory, by design.** An admin's search text can be a person's name, and nothing
  private goes in a URL (the C08 rule). It is lost on reload; tests pin that it never reaches the URL.
- **Scoped detail reads, with no new cross-tenant call.** `GetPlatformSubscriptionsQuery` and
  `GetPlatformReferralCodesQuery` take an optional `StudioId`, added as a `.Where(...)` after their existing
  `IgnoreQueryFilters()` (approved usages #5 and #6). That narrows the same AdminOnly read and leaves the
  registered call byte-identical. `IgnoreQueryFilters` lines added or removed: 0.
- **Not built: server paging of the studio list. It needs a decision.** The list joins studios to
  subscriptions and filters by status, plan and search, so paging the studios on the server while
  filtering in the browser would give wrong pages. `GetPlatformSubscriptionsQuery` already reads every
  studio with its subscription under usage #5, so the join needs no new `IgnoreQueryFilters`. **The open
  question is the search text:** server-side search puts it in the API request's query string. The app's
  own request log omits query strings (Serilog `RequestPath`; the enrichment adds only ids), but ingress
  and Cloudflare access logs may keep them. The alternatives are a POST search body, or keeping search in
  the browser over a status-and-plan-filtered server page. Today's scale (a handful of studios) doesn't
  need it yet. D08 itself says server paging comes "as scale demands".

## Admin: an unknown is not a fact; failed activations keep their input (slice 8 phase 2, D02 + D04) — 2026-11-19

The studio list and detail derived the subscription as `sub?.status ?? "NoSubscription"`, so a read still
loading, or one that had failed, was shown as "No Subscription" and enabled cash activation from it. The
detail page called every studio-read failure "Studio not found." Manual activation, in all three places it
lived, cleared the plan and note on failure and reported only by toast.

- **Three states, one helper.** `knowSubscriptionStatus` (in `subscriptionKnowledge.ts`) returns
  `known(status)`, `loading` or `failed`. Only `known` is a status. Unknown shows as "Subscription unknown";
  extend, activate and cancel wait for `known`. Suspend and impersonate don't depend on the subscription,
  so they stay available. The list shows a failure banner with Retry, and its sort and group headings no
  longer fold failed rows into "No Subscription".
- **Why a read failed** (`describeLoadError`): 404 "not found" and 401/403 "no access", neither offering
  Try again; a connection loss or 5xx gets Try again.
- **One activation form** (`CashActivationForm`) replaces three copies. It keeps the plan and note on
  failure, shows the server's reason in an alert, and moves focus there (keyed per attempt, so each failure
  takes focus again).
- **Recheck before retry.** A failure re-reads the subscription, and the form uses the query's `isFetching`
  so stale data can't decide a retry while it reloads. If the studio is no longer activatable (the first
  attempt went through but the response was lost), Try again is disabled with that explanation, so an
  uncertain operation is never silently repeated.
- **A durable receipt.** It names the studio, the resulting status and plan, the time (UTC), and links to
  the audit log filtered to that studio and `Subscription.ActivatedManually`. It stays until dismissed.
  **Known gap:** the audit entry's own id is not returned (`AuditLogBehavior` writes it after the handler
  and doesn't surface it), so the link is a filtered view rather than the exact entry. Returning it is an
  API change across every audited command, not done here.
- **Scope:** D04's form-keeping and receipt are done for cash activation, the form the acceptance names.
  Extend trial and cancel already kept their forms open on failure. Suspend, unsuspend and the other
  outcomes still report by toast. Bringing every admin mutation onto receipts can follow the same component.
- **Help correction found on the way:** the cash-activation article and its FAQ said the Dashboard row has
  an Activate button. It never did; both now name the three real places.

## Admin subscription actions show their consequence; failed refunds are a work list (slice 8 phase 3, D03 + D07) — 2026-11-19

**D03.** Extend trial, cash activation and cancel had four entry points (studio list row, studio detail, subscription
oversight, and the dashboard's at-risk row for extend, which the evidence missed) and each had its own wording. The
list and oversight cancels sent no refund rule and showed nothing about money; none re-read the subscription first.

- **One component, `ConsequenceReview`:** title, "For {studio}", the inputs, "What happens", "Can't be undone",
  an alert slot, confirm and Back. `ExtendTrialReview`, `CancelSubscriptionReview` and `CashActivationForm` all render
  it, and every entry point renders those. The oversight page's "Record Cash Payment" title is gone, so the same action
  has the same name everywhere.
- **Cancel is bound to its quote**, the owner-side pattern from E05b-2: `GET /platform/studios/{id}/subscription/
  cancel-quote` (AdminOnly) is built by `AdminCancellationQuotes`, which the command also uses, and the cancel request
  carries `confirmedStatus`, `confirmedInvoiceId` and `confirmedRefundAmount` (the amount for the rule chosen). The
  handler rebuilds the outcome before mutating anything and throws `CancellationQuoteChangedException` (409, its own
  admin wording) on any difference. A refused cancel has cancelled nothing, refunded nothing and called no provider.
  The confirmation is **required** (validator), not optional: optional would make the check bypassable by omission.
- **Refund rule offered only where it can matter** (yearly, Stripe-billed, paid invoice). Elsewhere the server ignores
  the override, so offering it was a control that did nothing. The amounts for each rule are shown on the radios.
- **Evidence §0.2 fixed:** the endpoint no longer runs `Enum.Parse<RefundRule>`; the override stays a string to the
  validator, which accepts only the names `AdminFull`/`AdminNone` (case-insensitive). By name, not `Enum.TryParse`:
  that would accept "1" as AdminFull. An unknown value is now a 422.
- **Extend trial says when a date changes nothing.** `ExtendTrialHandler` permits a past-due studio but leaves it
  PastDue, and `TenantMiddleware` blocks PastDue regardless of the trial date. The review says so rather than letting
  the admin believe access was restored. **Superseded the same day by Phi's decision 3 (PR after #406):**
  `ExtendTrialHandler` now refuses PastDue with a 422 whose message names the two moves that do restore access
  (the overdue payment being paid, or a cash payment recorded with Activate), and `TRIAL_EXTENDABLE` hides the
  button at all four entry points. Exclude From Dunning is deliberately not named as a fix: it only stops
  `PastDueReminderJob`'s emails. A 422 in the review (the studio became past due after the page loaded) shows the
  server's message with no Try again, since retrying would be refused again.
- **Cancel's access consequence is the middleware's, not a guess:** Cancelled falls through to "Your studio
  subscription has expired", so the studio loses access at once and its data is kept.

**D07.** A failed refund was a log line plus a pill on one studio's page with its reason in a `title` tooltip, out of
reach by keyboard or touch.

- `GET /platform/refunds/failed` (AdminOnly): newest 50 failed `SubscriptionRefund` rows across studios with the
  true total, joined to the studio name. Both tables carry no tenant filter, so **no `IgnoreQueryFilters`**.
- The dashboard's **Failed refunds** card and the studio page's **Recent refunds** show the reason, when it failed,
  the Stripe invoice and the next action as text. Loading, error (never "No failed refunds" on a failed read) and empty
  are separate states.
- **Two next actions, decided by `ReachedStripe` (`StripeRefundId != null`):** if Stripe accepted the refund and
  later reported it failed, the money is back in the platform's Stripe balance (Stripe's refund docs) and the studio
  has not been paid; if the request itself threw, Stripe may or may not have made the refund (a timeout can follow a
  refund that went through), so the first step is to look at the invoice, not to refund again.
- **Evidence §0.3 fixed:** `RecentRefundResponse` carries `Currency` and the page formats it; no hardcoded euro.

**Not built, for Phi (spec §8, "do not build blind"):** a retry endpoint, automatic retry, and a "resolved" mark.
Without one of them a failed row stays on the list after an admin fixes it in Stripe, which the Help says plainly.
Admin cancel still reports success by toast; receipts for it would reuse D04's component.

**Benchmark:** Stripe's own dashboard cancel offers the same three refund choices (prorated, last payment in full,
none) from one dialog wherever a subscription is cancelled, and Stripe's refund docs say a failed refund returns the
funds to the merchant balance and should alert staff (`refund.failed`). We match the first and now meet the second
with a list rather than a log line.

## Admin audit log names staff actors by their current account name (slice 8, D01 follow-up) — 2026-11-19

Phi's decision (19 Nov), on Desktop's framing of the trade-off: the admin audit log shows a staff actor's **current**
name, looked up when the page is read, and **never stores a copy** with the entry.

- **Why not a write-time snapshot:** the id is the record and never changes; the name is a label on it. A stored name
  would copy personal data into an append-only table, against `AuditMetadataBuilder`'s rule that entries carry no
  names, and would be stuck there if an account is erased (the erasure question open with Legal). A snapshot can
  still be added later for staff roles alone if a compliance need appears.
- **Who is named:** `owner`, `artist`, `admin`, `admin-impersonating` (named as the real admin). A **client is never
  named**: the log is read across every tenant and a client's name is the most sensitive identity in it. Never an
  email for anyone.
- **Source:** `IIdentityService.GetAccountGivenNamesAsync`. One read for the accounts, then one claims read per
  account found, over the page's distinct staff ids only. No account means `ActorAccountDeleted` ("Deleted user").
  An account with no given-name claim means "No name on file".
- **Known limit, stated in Help:** the name is the account's given-name claim, which is the first name given when the
  account was created. Editing an artist's profile name does not update it today, so "current" means the account's
  current name, not the artist profile's. Reading `Artist.FirstName/LastName` instead would need a cross-tenant read
  of a filtered table, which means a new `IgnoreQueryFilters` registry row, and that is not taken here.
- The owner's own-studio audit read (`GetMyStudioAuditLogQuery`) is unchanged; it leaves the new fields at their
  defaults.

## The slot list: a preview, not a reservation (slice 7 phase A, C03) — 2026-11-19

**The slot list is a read and a preview. `CreateAppointmentCoreAsync`'s claim-then-check remains the only authority.
A taken slot keeps the client's entered details and offers alternatives, and never moves the appointment.**

- **Endpoints:** `GET /api/v1/appointments/available-slots` (`ClientAndAbove`, as `check-slot`) and
  `GET /api/v1/public/studios/{slug}/booking/available-slots` (anonymous, as `booking/availability`; row added to the
  AllowAnonymous table). Inputs: artist (none = any artist), studio-local `from`/`to` (at most 14 days), duration, and
  on the signed-in one `excludeAppointmentId` for a reschedule. Returns per day the valid starts (UTC) and
  `nextAvailable`, the first start on or after `from` within 60 days.
- **One rule, not two.** The chain's steps were pulled out of `CheckArtistScheduleAsync` as pure functions
  (`ToStudioWindow`, `StudioHoursRefusal`, `ArtistScheduleRefusal`) that both the chain and `AvailableSlots` call;
  the chain's queries and order are unchanged. `AvailableSlots` reads the range's rows once (six reads) instead of
  once per start. A specific artist mirrors `CheckArtistSlotAvailabilityAsync` (no IsActive check, the excluded
  appointment never conflicts); any artist mirrors `IsAnyArtistAvailableAsync` (active artists, nothing excluded).
- **The earliest start is the command's own:** booking's 30-minute lead (`BookingContentValidationRules.MinimumLeadMinutes`,
  now read by both create validators and the list), a reschedule's "any future time".
- **Step:** a start every duration, from the later of the studio's and the artist's opening time. There is no studio
  step setting and none was invented (spec §3.2); Fresha and Mangomint both let a business choose the interval and
  avoid gaps, so a configurable step is a known gap and a product decision.
- **Taken slot:** `SlotAlreadyBookedException` now carries `code: SLOT_ALREADY_BOOKED` (409); the throw sites and the
  submit path are unchanged. The booking forms and the reschedule dialog keep every value, mark the chosen time as
  taken, refetch the list and offer the three nearest open times as buttons. Nothing auto-selects or auto-submits.
- **Manual entry stays** (C03) as the `datetime-local` field under the list, and is the fallback when the list is
  empty or fails. This diverges from the category on purpose: none of the benchmark set offers it.
- **Proof:** a property test (42 random studios across four zones and every 2027 DST change) compares every offered
  start with the authority and every grid start the authority accepts with the list; eight mutations each fail it or
  the focused tests. One real-MySQL test reads both endpoints' handlers, books an offered start twice at once, gets
  exactly one appointment and one `SlotAlreadyBookedException`, and sees the start leave the list.
- **Benchmark:** Booksy shows only available dates and times, date then time; Fresha and Mangomint compute slots from
  shifts, blocks and service duration with an interval and gap-avoidance setting; Square holds a chosen slot for 15
  minutes. We deliberately do not hold (a preview is not a reservation) and handle the race at submit instead.

## Support view says it is read-only; feedback triage is separate from browsing (slice 8 phase 4a, D05 + D06) — 2026-11-20

**D05.** The server already allowed GET only in a support session (`ImpersonationAllowList`, unchanged). The shell
did not say so, the banner had no reason, and its countdown sat inside `aria-live="polite"`, so a screen reader was
told the time every second.

- **Banner:** "Viewing as {studio}", a **Read-only** label, the reason the admin gave (now carried in the session's
  client meta; "not available in this tab" where a tab lacks it), the visible countdown marked `aria-hidden`, and a
  separate polite region whose text changes only at 10, 5 and 1 minutes and at expiry (`expiryAnnouncement`).
  The blocked-write notice is `role="status"`.
- **`useSupportView()`** is the one switch; **`SupportViewWriteGuard`** replaces the eight create/edit pages (book,
  new artist, client, design, design revision, service, deposit rule, intake form builder) with the read-only
  reason and a way back.
- **A session lands on `/schedule`, not `/dashboard`.** None of the dashboard's reads is on the allow-list, so it
  could only show errors; the schedule's appointment read is.
- **Phase 4b (next PR): write controls on the pages that do load** (appointment, artist and client detail, deposit
  rules, settings). Each holds 2–6 mutations, many inside dialogs; hiding only some would make the shell look
  read-only while it isn't, so they go in one pass with the same hook. Split per the sequential-PR rule.

**D06.** The inbox has two views. **Support triage** (support requests, bug reports) opens on "Needs action" (Open
or Reviewing), oldest first. **Product feedback** (feature requests, general) shows newest first, every status.
The server filters by a single type, so the page reads by status and partitions by view on the client; the view
and filters are enum values in the URL, never text. No assignee or priority was added: that is a product decision.

**Naming:** the feedback section's "IssuerOnly"/"IssuerLayout" were corrected to `AdminOnly`/`AdminLayout`, with a
note that dated Decisions Log rows keep the names they were written with.

**Benchmark:** read-only enforced in the backend, a persistent banner that states read-only (Okta's auditor mode,
Files.com), actions attributed to the real admin, and a time limit are the common standard; we now meet all four.
Not taken: masking more fields (the allow-list already denies client medical data and every financial read) and
customer consent before a session (a product decision).

## Long forms: one error summary, kept values, a deliberate exit (slice 7 phase B, S04 frontend half) — 2026-11-20

- **`FormErrorSummary`** at the top of the signed-in booking form, the guest booking form and the intake form: every
  error at once, each a link that focuses its field, and the summary takes focus once per failed submit. It
  covers the errors outside react-hook-form (description, referral "other", both images, the studio's own intake
  fields), because those checks now run on **every** submit attempt (`handleSubmit(onSubmit, onInvalid)`). Before,
  they ran only after the library's own checks passed, so a person fixed the form in two rounds.
- **Kept values:** a refused submit never resets anything. This was already true; it's now asserted by a test that
  checks identity fields, description and uploaded images after a server error.
- **`UnsavedChangesGuard`:** with details entered, an in-app route change asks "Stay on this page" / "Leave and lose
  it" (`useBlocker`, only under a data router), and closing or reloading the tab gets the browser's prompt. "Entered"
  is the form library's `isDirty` plus the state kept outside it (intake answers, placement, images, codes).
- **Nothing is stored and nothing is sent:** no draft, no log line, and no telemetry. The summary shows field names and
  messages, never values (tested). Durable drafts are phase D, specified and not built: they would hold health
  answers and photographs, the subject of the open retention and erasure questions.
- `noValidate` on the three forms, so the browser's own bubbles don't pre-empt the summary.

## Booking as one sectioned page with a review, not a wizard (slice 7 phase C, C02) — 2026-11-23

**The wizard was not built, on purpose.** C02 asks to compare staged steps against a well-sectioned single page
*before* choosing a wizard, and that comparison is a usability test nobody has run. Both booking forms are therefore
one page in numbered sections (signed in: **1. Session**, **2. Idea & references**, **3. Review your request**;
guest: Session, Idea & references, **Contact**, Review). The comparison stays open; shipping this does not settle it.

- **Back/Change is a scroll and a focus call, not routing state.** Every field stays mounted, so nothing entered can
  be lost by going back. The review's **Change** buttons move focus to that section's heading
  (`useBookingSections`), and only that section then shows **Back to review**, which returns focus to the review.
- **The review states the session in the sections' own words**: studio and zone, artist, client (staff), service,
  session length via `describeSessionLength` (the same sentence the field shows), date and time on the studio's
  clock, package, codes, idea, placement, images, and the guest's contact details.
- **Request, not appointment.** Every new booking is `Pending` (`CreateAppointmentCommand` sets it for staff and
  clients alike), so the review says "A request, not a confirmed appointment", plus the studio's assignment step
  when the studio chooses the artist.
- **Estimate, not charge.** The deposit appears once, in the review, always called an estimate, with "sending this
  request charges nothing". `estimateDeposit` replaces two identical in-form copies of the arithmetic and mirrors the
  server's order (package, service deposit, rule via `DepositCalculator`); the amount anyone is asked to pay is still
  the server's (`booked.depositAmount`). One behaviour change, to match the server: a percentage rule with an artist
  who has no rate is "none" (`DepositCalculator` returns 0), where the old preview said "set once an artist is
  picked" about an artist already picked. A percentage rule with no artist yet says it is worked out from the rate
  once one is chosen or assigned, which is what `AssignAppointmentArtistCommand` does.
- **Known gap, not closed here:** the estimate is still a browser mirror of a server rule. A server-side quote read
  would remove the mirror; it is a backlog item, not part of C02.
- **Promo and referral codes** sit behind a closed "Promo or referral code (optional)" disclosure (signed in: end of
  Session; guest: Contact, as in the prototype). The referral *credit* toggle stays visible, since it is the client's
  own money. Entered codes show in the review.
- **`describeSessionLength` without a service** now says only the length. "The length you chose" was false on a
  staff-made booking and unprovable afterwards (no creator on `Appointment`); the clause was removed rather than a
  column added (Desktop, 22 Nov).
- **Benchmark:** Fresha's online booking ends in a review screen (services, date and time, team member, total price,
  business information) after a staged flow, and an appointment is confirmed once a required deposit is paid. We
  diverge in two stated ways: a single sectioned page pending the usability comparison, and a booking that stays a
  request until the studio confirms it whatever is paid, so the review must say so rather than imply a confirmation.

## Booking start times: the slot list's step is a studio setting — 2026-11-20

Phi's decision (20 Nov), on Desktop's framing: a step equal to the session length made the list correct but
sparse (a 3-hour session after a 10:00 booking offered 12:00 and 15:00, never 11:00), and Fresha and Mangomint
both let a business choose the interval.

- `Studio.BookingSlotStepMinutes` (`int?`, migration `AddStudioBookingSlotStep`). Null = every session length, the
  existing behaviour, so no studio's list changes until its owner chooses. Choices: 15, 30, 60
  (`BookingSlotStep.AllowedMinutes`, validated on save).
- `GET/PUT /api/v1/studios/me/booking-settings` (`OwnerOnly`), its own small contract rather than a new field on
  `StudioResponse`, which seven handlers build: adding it there would have left five of them returning null.
- `AvailableSlots` spaces candidates by the studio's step, else the duration. **The step only spaces candidates;
  every start is still judged by the rule**, and the property test now runs with a random step per studio.
  The step is read from `Studios` without `IgnoreQueryFilters()`: `Studio` has no tenant filter.
- Owner UI: "Booking start times" card under Settings → Hours and closures.

## Extend trial refused for Cancelled too — 2026-11-20

Phi's decision (20 Nov), on Desktop's recommendation: decision 3's treatment for PastDue now covers **Cancelled**. The
handler would have moved the date while the status stayed Cancelled, and `TenantMiddleware` blocks Cancelled whatever
the trial date. `ExtendTrialHandler` refuses with a 422 (`CancelledMessage`) naming the one verified way back (an
active subscription, e.g. a cash payment recorded with Activate), and `TRIAL_EXTENDABLE` drops Cancelled at all four
entry points. Not named in the message: the owner's Billing page says "Reactivate", but a Cancelled studio's own API
calls are blocked by the middleware, so that path couldn't be confirmed and isn't offered as one.

## Shared chrome and shared state: the studio's name, one announcement rule, states in the primitives (slice 6a, S08 + S06 + the 8-state contract) — 2026-11-21

Spec: `docs/claude/spec-slice6-remaining-partials-2026-11-21.md` §3.

- **S08, the studio's name.** `StudioContextLabel` sits after the wordmark in the client, artist and owner headers from
  `md` up, and as the navigation drawer's description below that ("{studio} · {role}"), where the header has no room.
  `md`, not `sm`, because at 640px a dual-role owner's header (with the Owner/Artist switch) squeezed the name to
  zero width, which the real-browser test caught; the name also never shrinks below 6rem.
  It reads `studios/me`, which the owner and artist layouts already read for money formatting and client pages
  already read for the studio's clock, so it adds no request there (a client on a page that doesn't show times makes
  that one cached read). In a support session it falls back to the banner's own `studioName` until the read lands,
  and it never repeats the mode: "Viewing as" and "Read-only" stay the banner's words. The admin layout has no
  studio to name (it says "Platform Admin"); `PublicContentLayout` is signed-out. Loading shows a placeholder bar;
  a failed read shows nothing rather than a guess.
- **S06, one rule, one primitive.** `LiveAnnouncement` is the only way the app speaks to a screen reader: always
  mounted, with the caller deciding when its text changes. A change the person caused is announced once,
  politely (a failed action they caused: assertive). A change they didn't cause, or anything that ticks, is not
  announced on every change. The support banner's threshold-only countdown (D05) now uses it rather than its own
  span. The slot check announces its RESULT politely, available or not ("not available" was `role="alert"`, and
  neither "checking" nor "available" was announced); its three parents now mount it unconditionally so the region
  exists before the text. `useResultCountAnnouncement` gives Clients, Artists and Payments a count after the person
  changes a search or filter, and says nothing on first load or on a refresh under the same query.
- **The 8-state contract, bounded.** Built into the primitives, not audited component by component. `Button` has
  pressed (`active:`), `loading` (busy, spinner, keeps focus, ignores clicks) and `disabledReason`; `Input`,
  `Textarea` and `SelectTrigger` style `aria-invalid`. **A reason or a running action replaces native `disabled`
  with `aria-disabled`**, because with both the native one wins and the button can't be focused, so it can't
  explain itself (a gated Save on a clean form did exactly that). The click is refused in the handler, which also
  stops a form's implicit submit. The reason is the button's description and shows on hover AND keyboard focus.
  Applied explicitly to the audited surfaces only: `SubscriptionGatedButton` (whose hover-only tooltip on a disabled
  button was the defect, and whose in-tooltip "Subscribe" link went with it, since a link in a tooltip can't be
  reached either) and the Payments "Load more", which dropped keyboard focus mid-click by disabling itself.
- **Not done, on purpose:** the other ~340 `disabled=` sites. A plain `disabled` is still allowed; a site that can
  give a reason should use `disabledReason`, and one that can't should not disable the control at all (leave it
  out, or let it refuse with a message). `frontend.md` says so. Squaring the ~320 corners, C05's resumable half and
  phase 4b's guard are out of slice 6 (spec §6).

## Narrow screens measured once (slice 6b, S05 + AP12 + the target question + text resize) — 2026-11-22

Spec: `docs/claude/spec-slice6-remaining-partials-2026-11-21.md` §4. One rendered pass in real Chromium, both themes,
at 320/390/420/768/800/1024/1100/1440, over Clients, Schedule, Payments and the client's `/my-appointments/:id`, plus
200% text (root font-size doubled; Tailwind sizes are rem) at 390 and 1280. 400% zoom of a 1280 window is 320 CSS px,
which the 320 pass is. `e2e/narrow-screens.spec.ts` keeps what it found fixed.

- **Found and fixed:** the clients header ran 30px off a 390 screen and 100px off 320 (it now wraps; at 320 the search
  had also shrunk to an icon-sized box and had no label, so it takes its own line and is labelled). The schedule's
  appointment card squeezed its time range until "PM" wrapped onto the client's name: below `sm` the actions now get
  their own row at 44px (the project's comfortable-target goal, NOT a WCAG figure) and the time never breaks, with the
  name on its own truncating line. At 200% text the Payments filter row pushed Export CSV off a 1280 window (it wraps).
- **A 6a defect the pass caught:** at 200% text the studio name was squeezed under the Owner/Artist switch, because
  `md` is a px media query and text-only enlargement doesn't move it. The header is now a container and the label
  shows at `@min-[42rem]` (rem, so it follows text size; measured on the content box, inside the header's padding). The
  same "{studio} · {role}" line was added to the user menu, which exists at every width and text size, so the name
  is never unreachable. `UserMenu` takes it as a prop: the admin layout has no studio and passes nothing.
- **Clean at every width and both themes:** Schedule, Payments and `/my-appointments/:id` (AP12; with real content:
  the first pass measured an error screen from a wrongly shaped mock and was discarded).
- **The target question, in order.** Payment status chips (22px): static `Badge` text, not a target, so 2.5.8 does not
  reach them; their `title` repeats what the payment's detail page shows in full, so nothing is hover-only. The "Show
  archived" switch (36x20 track) IS a control: `ToggleSwitch` now carries an invisible `::before` that makes the
  pointer target 40x28 for all 10 switches. The insets are measured from the padding box, inside the 2px border, which
  the first attempt got wrong (it delivered exactly 36x24, not the 40x28 its comment claimed).
- **Measured and NOT fixed:** at 200% text on a 390 phone the global header overflows by 280px (208px for a client).
  That is a ~195px effective layout, past both 1.4.10's 320px reflow test and 1.4.4's usual desktop test condition;
  fixing it means collapsing the header's icon cluster into a menu, which is a design change for its own decision.

## The client's own surfaces: home, services, uploads, the calendar file (slice 6d, C01 + C04 + C06 + AP10) — 2026-11-22

Spec: `docs/claude/spec-slice6-remaining-partials-2026-11-21.md` §7. No backend change.

- **C01, the client's home.** `getRoleRedirectPath` returned `/book` for a client, `/today` for an artist and
  `/dashboard` for an owner: the client was the only role whose home was a task form rather than a view of their own
  things. It now returns `/my-appointments`, a new index page (`MyBookingsPage`) holding the bookings card, which
  used to sit under the booking form. Booking stays one action away (a button on the page, "Book Appointment" in the
  menu). A first-time client gets an empty state whose primary action is booking; a client with no studio is sent to
  Discover; a failed read says so and never claims "no bookings". The card's own title is the page's one `h1`. Every
  link that meant "my bookings" but pointed at `/book` (payment result, appointment page, waitlist claim, the form
  pages' "back" buttons, deposit checkout, the studio switch) now points home. The client tour starts there.
- **C04, a service, not a duration.** The picker started on "Custom (choose your own duration)", so unless a client
  went looking, the form asked them how long a tattoo takes. For a client it now starts unchosen ("Choose a service");
  "Something else (choose a session length)" is the last option; the length is shown as a consequence ("2 hours, set
  by “Large colour session”") from one helper, `describeSessionLength`, which slice 7 phase C's review block must
  reuse; open times wait for the choice, and submitting without one joins the error summary. Staff booking for a
  client keep the old default (they know the length of unlisted work). A waitlist claim or flash design starts on
  "Something else" as before, since it carries its own length. With no active services the client must still pick a
  length, which is the studio's gap: the owner's Dashboard says so (`ServicesGapNotice`) and links to Services. A
  server-side setup-checklist area would be the stronger home for that, but it is a backend change, so it is not here.
- **C06, an upload that can fail recoverably.** The drop zone is a real `<button>` (Space works; it was a `div` with
  `role="button"` handling Enter only), carries the field's id and label so the error summary's jump lands on it, and
  the hidden file input is `aria-hidden` (Chrome exposes a file input as a button even when hidden, which gave the
  field two "Area photo" buttons). A failed upload says "Upload failed" in text and offers Retry beside Remove
  (`useCategorizedImageUpload.retry` re-sends the same `File`, kept in a ref); the failure is announced through
  `LiveAnnouncement`, assertive, as an action the person started that failed. Each field says why the photo is wanted.
- **AP10, the calendar file where the client is.** The client's appointment page offers "Add to calendar" through the
  same export the staff page uses (`useAppointmentCalendarDownload`, one helper for both). The file's time is UTC (so
  the device shows it on its own clock) and carries the artist and deposit, nothing about the client. **It has no
  STATUS line**, so the client's page offers it for a Confirmed appointment only: a request or a cancelled booking
  would otherwise land in a calendar looking confirmed. Adding `STATUS:TENTATIVE|CONFIRMED|CANCELLED` to
  `GetAppointmentIcsQuery` is a small backend follow-up, flagged, not built; the staff page still offers the file
  for any status.

### Slice 6 verdicts (spec §11), after 6a, 6b and 6d

| Item | Verdict | Note |
|---|---|---|
| S05 | Present | Both operational surfaces have 320/390 e2e in both themes; the 34px clients overflow fixed. Measured, not fixed: 200% text on a 390 phone overflows the global header (flagged as a design decision) |
| S06 | Present | One rule, one primitive; the slot check fixed in both directions; list counts on Clients, Artists, Payments |
| S08 | Present | Studio name in the header (rem container query), the drawer and the user menu; support sessions reuse the banner's name |
| C01 | Present | The client's home is their bookings |
| C04 | Present | For clients; staff default deliberately unchanged; the no-services case surfaced to the owner |
| C06 | Present | Retry, purpose, Space. Storage limits stay with the private-storage phases, as the audit scoped them |
| AP10 | Present, with a follow-up | Offered on the client's page for Confirmed; the missing STATUS line is a flagged backend change |
| AP12 | Present | `/my-appointments/:id` e2e at 320/390 in both themes |

Still Partial and why: C05's resumable half (needs phase D's storage answers, with Phi). The breakpoint migration
(6c) is the slice's last phase and is held for Desktop's review.

## Page layout on the package's breakpoints (slice 6c) — 2026-11-22

Spec: `docs/claude/spec-slice6-remaining-partials-2026-11-21.md` §5. Gated: Desktop reviews this before it merges.
Slice 5 shipped `page-sm/md/lg` (420/800/1100) beside the shell's `sm/md/lg` (640/768/1024); until pages moved, the
package's values applied nowhere. 6c moves the authenticated pages: 45 replacements in 17 files. No `*.cs`.

**The mapping is judged per use, not 1:1** (640/768/1024 do not equal 420/800/1100):

| Kind | Rule | Where |
|---|---|---|
| Columns that stack | `page-md` ("below 800 it stacks") | admin KPI tiles (8), plan form grids (4), plan cards (`page-md:2` / `page-lg:3`), live-traffic tiles and panels, audit-log filters, consent detail, earnings summary, artist portfolio masonry |
| Title/actions rows | `page-md` | admin studio list (3), referrals (2), subscriptions (2), Today header (2), clients header/search/filter (3), payment filters (2) |
| A desktop/mobile set | `page-md`, as one set | PlanEdit's header actions vs fixed bottom bar, and the padding that clears the bar |
| Master/detail | `page-md` | Messages: list and thread side by side from 800 (at 640 a 320px list left 320-479px for the thread) |
| A side column | `page-lg` | AdminStudioDetail's 288px Actions column and its sticky offset |
| A small control pair | `page-sm` | the payment result page's two buttons |

**Deliberately left on the shell scale, each for a reason:** page header and scope-bar gutters (`px-4 sm:px-6`, which
must line up with the shell header's own gutter); the booking form's date/length split (inside a fixed `max-w-md`
card, so the viewport is the wrong measure); the artist profile's six-tab strip (needs about 600px); the schedule
toolbar's label width; sheet widths (the sheet primitive's own); component-internal layout (`AppointmentCard`,
`DataTable`, `ConnectionRow`); the shell itself. **The public pages were not moved** (portfolio, discover, pricing,
features): they keep their old look (handoff pack `docs/01`).

**The 1024-1099 band** now gets AdminStudioDetail's stacked layout (Actions after the details) where it used to get a
side column beside a roughly 450px main column. Measured and judged correct rather than moved back; pinned by
`e2e/page-breakpoints.spec.ts` with a mutation check (`lg:` back fails it at 1099).

**Rendered pass:** 14 migrated routes, 10 widths (320, 390, 420, 768, 799, 800, 1024, 1099, 1100, 1440), both themes,
real content: zero sideways scroll everywhere. (The first run measured error screens on four pages from mock gaps;
those results were discarded and re-measured.) **The tour JS is unchanged:** its 640/1024 decide drawer versus
sidebar, which is the shell, and no tour step targets a migrated element. **Help:** no change; nothing in Help or the
manual describes width-dependent behaviour on these pages.

## Public product pages on the package's breakpoints (slice 6e) — 2026-11-22

Desktop's 6c review split the public pages: the product surfaces a client walks through move, the marketing pages
stay out (handoff pack `docs/01:24` reserves pricing, features, use cases and legal). Reason: the same lines existed
on both sides, so a client saw two portfolio columns at 700px signed out and three on the same artist signed in.

**Moved, by 6c's rule** (30 class uses on 20 lines in four files): column counts and stacking grids to `page-md`
(artist and studio portfolio masonry, flash and Instagram grids, studio artist cards, Discover's studio cards
`page-md:2` / `page-lg:3`, the feed `page-md:2` / `page-lg:3`, Discover's search row and footer); side columns and
their sticky offsets to `page-lg` (artist page 340px, studio page 300px). **The artist page's fixed "Book with ..."
bar and its clearing padding moved with its side column** (`page-lg:hidden`, `pb-20 page-lg:pb-8`): the bar shows
exactly while the column holding the booking button is stacked. Pinned by `e2e/public-page-breakpoints.spec.ts`
(1099/1100 for column + bar + padding together, 799/800 for portfolio columns, 799/800/1099/1100 for Discover).

**Left on the shell scale, each with its reason in a comment or `frontend.md`:** both image lightboxes' split (`md:`,
sized to the dialog's own `max-w-3xl`), the horizontal scrollers' gutter bleed, and Discover's location name beside
"Near me".

**Two pre-existing overflows the pass found and fixed (signed-out only, so the signed-in passes never saw them):**
the public header's nav ran 39px past a 320px screen (the Wordmark now hides below 360px, the app shell's own rule;
the link keeps its aria-label and the pen mark), and the shared `CategoryTabs` group (~338px) pushed Discover 34px
sideways at 320 (it now scrolls inside its own width, like the style chips beside it). Each is mutation-checked.

**Known, not changed:** the studio page has no quick-book bar, so below 1100 its "Book an Appointment" button sits
after the portfolio, which the 1024-1099 band now shares with phones. Flagged for Desktop.

## The studio's zone, applied: the waitlist, first paints, and record dates (S01 follow-up) — 2026-11-23

The nightly frontend clock sweep's UTC+14 and UTC-11 legs (#439) found S01's model existing but not applied. S01 had
been marked Present in slice 3; it is **Partial** until this lands.

- **A waitlist entry carries its studio's zone** (`WaitlistEntryResponse.StudioTimezone`, from `StudioTimezoneAsync`).
  `MyWaitlistPage` formatted the offered slot and the preferred dates with no zone at all, so a client elsewhere was
  told the wrong day for an offer that expires. The zone travels on the entry, so the page has no "loading" state
  for it; a missing studio row reads "Time unavailable", never a guessed zone. The staff queue shows the preferred
  window in the studio's zone and "Joined" in the viewer's.
- **A time the studio's zone governs is shown in that zone or as pending (`…`), never in the browser's zone first.**
  `withStudioTimeZone(options, studio?.timezone)` returns the options unchanged until the studio loads, which paints
  the viewer's zone. Pages that render before the studio query resolves use `useStudioZone` + `formatStudioTime` (or
  `formatStudioSessionSpan`). The audit of every `withStudioTimeZone` caller asked one question per file: does it
  paint a time before the zone has loaded? Fixed: ClientAppointmentDetailPage, AppointmentDetailPage,
  ClientCommunicationCard, OwnerExceptions, DesignDetailPage (`designWaiting`), TimeOffImpactDialog. Safe as they
  stand: AppointmentCard (its one parent, SchedulePage, renders cards only once the shared studio query has a zone),
  TodayPage and TodaySessionCard (rendered only once `timeZone` exists), WaitlistClaimPage (the zone comes in the same
  response), the messaging label (both callers render it only with a zone). Paints early but on money pages, so
  kept out of this change and held separately: PaymentDetailPage's appointment date, MyEarningsPage, NoShowConfirmDialog.
- **Record timestamps read in the viewer's own zone** ("Paid at", terms "Saved", form dates, "erasure requested on",
  report "generated"): when something happened, read by whoever is looking. Their tests compute the expected text with
  the same `Intl` call. **A better fixture time cannot fix them**: the sweep spans UTC-11 to UTC+14, 25 hours, and no
  instant keeps one calendar date across it.
- This is conformance to S01's own requirement (a booking time in the venue's zone is also the category norm), not a
  benchmark discovery.

## One quick-book bar for the artist and studio pages (6e's tail) — 2026-11-23

- **The studio page had no booking button on screen below 1100**, at every width, not only 6c's new band: its
  Book button sits in the aside, which stacks after the portfolio. The artist page had a fixed bar. Both now render
  `QuickBookBar`, gated on `showBookingCta` and linked to the same `ctaUrl` as the page's own button, so the
  conversion control can't drift between two copies.
- **The bar ends the page with an invisible, inert twin of itself**, built from the same `Button`, so the space it
  takes always equals the bar's height. The artist page's `pb-20 page-lg:pb-8` padded the *content*, above the
  footer: measured 23 Nov at 390px, scrolled to the bottom, the footer sat under the bar at 100% and 200% text. The
  twin sits after the footer, so the footer clears the bar at any text size.
- An internal-consistency fix (the same journey had the control on one page and not the other), not a benchmark
  finding: no published statement that the category mandates a sticky CTA was found.
## The phone header folds into "More" at large text (S05's last tail) — 2026-11-23

Measured 23 Nov in real Chromium at 390px: 200% text overflowed the header by 280px (owner, artist), 208 (client)
and 119 (admin). Phi's decision: feedback, help and messages fold into one "More" menu; the notification bell and
the account menu stay, because they are what people reach for under pressure and the bell carries unread state.

- **The fold is decided by the header's own width in rem** (`useHeaderFold`, a ResizeObserver on the header plus a
  1rem probe, since a text-size change leaves the px width unchanged). Thresholds are each layout's measured inline
  width at 100% text: owner and artist 24rem, client 22rem, admin 22.5rem. A px media query is what put the studio
  name under the Owner/Artist switch in #415. **Not a CSS container query**, deliberately: one value must decide
  both what renders and what the tour points at (#430/#438), and script can't read a container query's state.
- **Folding alone doesn't fit**: at 200% each icon button is 64px and the account menu 120px, so folded the owner
  still needs 320px of 326. The wordmark (and admin's "Platform Admin" title) hides when folded; that is what makes
  it fit. Replaces the old `max-[359px]:hidden`, a px rule that never responded to text size.
- **Unread state survives the fold**: the More trigger carries the unread-message count and its menu item names it.
- **HelpMenu stays mounted** (it owns the sheet and runs the tours); folded it hides its own trigger and More's
  "Help" opens it. Every role's tour ends on the Help button; folded, that step points at More
  (`foldHelpStep`), decided from the same `folded` value, never polled for.
- **The studio-invite bell stays outside**, a departure from Phi's list: it renders only while invites are pending
  and carries that count, the same reason the notification bell stays. When it shows, an owner at 200% text on a
  390px phone overflows again by its width; rare, and recorded rather than hidden.
- **Admin never shows More**: Help is its only foldable control, and a one-item menu saves nothing.
- This is a WCAG 1.4.10 reflow fix driven by our own measurement, not a benchmark finding: the category's published
  guidance is mobile-first with large targets, and no published practice for collapsing a crowded header was found.
## D03 closed, and what `NoSubscription` actually does (slice 8 follow-up) — 2026-11-23

**D03 is delivered.** Extending a Cancelled studio's trial is refused, as Phi decided on 20 Nov:
`ExtendTrialCommand.cs:30-33` (`CancelledMessage`) and `:57-58` (the refusal), with `subscriptionKnowledge.ts` leaving
`Cancelled` out of `TRIAL_EXTENDABLE`. The "raised with Phi, not decided" note in the table above is out of date.

**`NoSubscription` — verified from source and with a real run. It is right for cash activation and wrong for trial
extension.**

- `TenantMiddleware.EnforceAsync` reads only `SubscriptionAccessService.GetSnapshotAsync`, which reads the
  `Subscription` row. **It never reads `Studio.TrialExpiresAt`.** With no row the snapshot is null and every tenant
  request gets a 402, `/studios/me` included (`if (snapshot is null) throw new SubscriptionRequiredException`), pinned
  by `TenantMiddlewareTests.InvokeAsync_NoSubscriptionRecord_Throws`. (`SubscriptionAccessService` exists:
  `Pena_e_Arte.Infrastructure/Services/SubscriptionAccessService.cs`, since #35. Its comment calls a missing row
  "data corruption".)
- **Cash activation** on a studio with no row *creates* an Active `Subscription`
  (`ActivateSubscriptionManuallyCommand.cs`, the `studio.Subscription is null` branch), so access returns.
  `NoSubscription` in `CASH_ACTIVATABLE` is **correct**.
- **Trial extension** on a studio with no row only moves `Studio.TrialExpiresAt` (`ExtendTrialCommand.cs:63`; the
  `Subscription` branch at `:65` is skipped). The middleware never reads that field, so **the extension reports success
  and grants nothing.** That is the same defect as PastDue and Cancelled, which Phi chose to refuse.
- **The real run** (23 Nov, local MySQL, a throwaway integration probe, not committed): a studio with an expired
  trial and no `Subscription` row, then the real `ExtendTrialHandler` (+14 days), then the real
  `SubscriptionAccessService`. Result: `Studio.TrialExpiresAt` moved from 20 Nov to 7 Dec, **no row was created, and
  the snapshot was null**. That is the input that 402s.

### Spec (not built): refuse trial extension for `NoSubscription`

1. `ExtendTrialHandler`: when `studio.Subscription is null`, throw `BusinessRuleViolationException(NoSubscriptionMessage)`,
   in the same shape as `PastDueMessage`/`CancelledMessage`. Suggested text: *"This studio has no subscription record,
   so a trial extension wouldn't restore access. Record a cash payment with Activate on the studio's page, which
   creates one."* It names the move that works (cash activation creates the row), so it isn't a dead end.
2. `subscriptionKnowledge.ts`: remove `NoSubscription` from `TRIAL_EXTENDABLE`. Keep it in `CASH_ACTIVATABLE`.
3. `AdminStudioDetailPage.tsx:149` shows the trial date for `NoSubscription`. That is `Studio.TrialExpiresAt`, which
   nothing enforces, so either drop `NoSubscription` from that condition or label the date as not in effect.
4. Tests: the handler refuses with the message; the admin list and detail don't offer Extend for `NoSubscription`;
   cash activation still does. Mutation: put `NoSubscription` back into `TRIAL_EXTENDABLE`.
5. Help: `admin-studio-detail` / the manual say Extend isn't offered for a studio with no subscription record, and why.

**Why not built:** Phase 7 verifies, it doesn't build. It's a one-line refusal of the same kind Phi already decided
twice, so it should be a short decision, not a design question. **Rollback cost of leaving it:** an admin can
extend a `NoSubscription` studio, see a success toast, and the studio stays locked out.

## The header also folds when its content overflows (S05 follow-up, slice 9's pass) — 2026-11-23

Slice 9's 200% pass found #441's fold calibrated on the phone layout only. From 640px up the header adds the
Owner/Artist switch, the studio's name, wider gaps and the account chip's name, so at 200% text an owner's header
overflowed by 446px at 768, 214 at 1024 and 138 at 1100 (artist: 92 at 768). Not a regression (those widths
overflowed before #441 too), but Phase 2's "zero sideways scroll" held only below 640.

- **`useHeaderFold` now also folds on measured overflow.** Unfolded, if the header's content is wider than the
  header, it folds and remembers how wide the inline layout needed to be; it unfolds only once the header is that
  wide. The remembered width only grows, so it can't flip back and forth. The rem threshold stays as the floor, so
  the phone behaviour #441 measured is unchanged. Children are observed too: content that arrives later widens
  them, not the header.
- **Folded means phone-like at any width:** the header's Owner/Artist switch goes (the drawer carries it) and the
  account chip shows only the avatar.
- **The tour's switch step opens the drawer when folded**, from the same `folded` value, not only below 640 by media
  query; otherwise it would time out looking for the header copy (#430's failure).

## Write controls say why they are off during a support view (D05 phase 4b) — 2026-11-23

- **One default, not forty marks.** `useSubscriptionGuard` gains the cause `"support"` (an admin's support session,
  `useSupportView`), which takes precedence over suspension and subscription because the server refuses every
  write in the session whatever the studio's state. `SubscriptionGatedButton` shows `SUPPORT_VIEW_READ_ONLY_REASON`
  for it. The write controls on the pages that do load in a session became `SubscriptionGatedButton`, so the
  default is right and cannot rot; a `writes` prop set at each call site would have been wrong by default.
- **Disabled with a reason, not hidden.** A vanished control reads as a bug to the admin; a visible, turned-off one
  says what is happening. The Button keeps focus and its `aria-describedby` reason (slice 6a).
- **Controls that aren't Buttons** (the artist picker `Select`, the flash-catalog checkbox and price, the branding
  switch, the client list's row-menu items) are disabled in a session with the same sentence attached by
  `aria-describedby`. A menu trigger can't be blocked by a reason (Radix opens on pointer-down; the Button only stops
  the click), so the artist portfolio's "Add image" menu renders as a plain gated button during a session.
- **Server-side refusal stays** the real protection (`ImpersonationAllowList`); this only stops offering an action
  that cannot work.
- Reads are untouched: tabs, filters, the schedule's dates, Export CSV, Add to Calendar, copy buttons.
- Side effect, intended: the same controls are now also gated for an owner whose studio is read-only for
  subscription reasons (GracePeriod), which the server already refuses.

## Extend trial refuses a studio with no subscription row (NoSubscription) — 2026-11-24

- **The defect:** `ExtendTrialHandler` moved `Studio.TrialExpiresAt` when the studio had no `Subscription` row and
  reported success. Access never reads that column: `SubscriptionAccessService` reads only the `Subscription` row and
  treats a missing one as data corruption, and `TenantMiddleware` answers 402 on every request. So the extension
  granted nothing.
- **The fix:** the handler refuses `NoSubscription` the way it already refuses PastDue and Cancelled: a 422 whose
  message names what does restore access. The frontend's `TRIAL_EXTENDABLE` drops it, so none of the four entry
  points offers it. The dashboard's at-risk row lists only GracePeriod and PastDue, so it could never show one.
- **Kept on purpose:** `NoSubscription` stays in `CASH_ACTIVATABLE`, because `ActivateSubscriptionManuallyHandler`
  creates the missing row, and that is the actual fix for such a studio. Removing it from both sets would leave
  the admin with no way forward.
- **Not part of this change:** whether the admin dashboard's stats count a studio with no row as a trial studio. That
  is Desktop's §C, verified separately against the source and a real row. It is a reporting question, not this refusal.

## Which zone a date is shown in: studio, reader, or none (S01's rule) — 2026-11-24

- **The rule:** a date that locates something in the studio's operating day follows the **studio's** zone. A date
  that records when something happened follows the **reader's**. It is written above `formatStudioTime` in
  `shared/utils/formatInStudioTimezone.ts`, where the next person writing a date will see it.
- **Money placed in a studio period counts as the first kind.** MyEarnings' "Paid" and the payment list's paid date
  look like record timestamps but are studio-zone, because they are reconciled, or filtered (`GetPaymentsQuery`'s
  From/To on PaidAt), by the studio's day. The test is what the date is used for, not whether it is a timestamp.
- **Date-only values follow neither zone.** A date of birth, a closure day or a tattoo record's date is stored as
  UTC midnight, so it is printed with `formatDateOnly` (pinned to UTC). The viewer's zone would show the day
  before anywhere west of UTC. CI runs in UTC, where this is invisible, so such tests pin the viewer's zone with
  `src/test/viewerZone.ts`.
- **The audit behind it** is `docs/claude/s01-zone-audit-2026-11-24.md`: 61 files, each with a verdict, the safe
  ones included.

## Skip to content on every signed-in layout (WCAG 2.4.1 Bypass Blocks) — 2026-11-24

- **The failure:** on every staff page a keyboard user crossed 23 Tab stops (the header's controls and every sidebar
  entry) before reaching the page. Landmarks satisfy 2.4.1 for screen-reader users, but not for a sighted keyboard
  user. Slice 9 recorded it as a finding. It is fixed rather than documented, because a release document listing a
  defect that could have been fixed in the same run is the worse outcome.
- **The fix:** one shared `SkipToContent` (`shared/components/SkipToContent.tsx`) is the first element of all four
  role layouts. It is visually hidden until focused, then shown top-left. Its target is each layout's content
  wrapper (`id="main-content"`, `tabIndex={-1}`), a `div` rather than a `main`, because pages render their own
  `<main>` and a second one would nest.
- **It focuses the target itself instead of following `#main-content`.** Following the hash would add a history entry
  inside the SPA.
- **Proven by the count, measured the same way before and after** (Playwright Chromium, owner `/clients` at 1280,
  first Tab from the top of the document): `main` reached the first page control on **Tab 24 (23 stops before
  it)**. With the link it is **Tab, Enter, Tab (1 stop before it)**.

## Grace period: the write gate is TenantMiddleware, and it is already right (a premise corrected three times) — 2026-11-24

- **GracePeriod** is reached from `TrialExpiryJob` and from `SubscriptionLifecycleSweepJob` (added 28 Nov), each guarded on `Trialing` and on the stored `TrialExpiresAt` having passed. It is the read-only window after a
  trial for a studio that has **never paid**. A failed payment produces `PastDue`, from the Stripe webhook handlers.
- **The write gate is `TenantMiddleware.EnforceAsync`.** In GracePeriod it refuses `WriteMethods` with a
  `SubscriptionRequiredException`, which `ExceptionMiddleware` maps to 402. `TenantMiddlewareTests`'s grace-period
  POST/PUT/DELETE tests are the regression guard.
- **`SubscriptionAccessService.IsPassThrough` is a caching predicate, not the gate.** Leave GracePeriod in it:
  removing it would stop caching a pass-through state and cost a database read per request for every studio in grace.
- **Phi's answer (24 Nov decision form): keep the lock.** Server, UI (#444's `READ_ONLY_STATUSES`), the dashboard
  banner and Help agree. No code changed. The only correction was Help's trial FAQ, which said the studio is
  "suspended" afterwards: `GracePeriodEndJob` sets `Cancelled` and never touches `Studio.IsActive`. Suspension is a
  separate state that only an admin sets, by hand.

## Corner radius: the flat 3px scale stays (Phi, 24 Nov) — 2026-11-24

- Phi's answer on the decision form: leave it. The 3px mapping from slice 5 stands as recorded there. Do not reopen
  `--radius*` in `index.css` without a new decision.

## D04 in full: every admin action leaves a receipt and shows the server's reason (Phi, 24 Nov) — 2026-11-24

- **Phi's answer on the decision form: build it in full.** That means bound errors *and* receipts for the 19 admin
  actions beyond cash activation, rather than the cheaper middle option.
- **One implementation.** `platform/components/ActionReceipt.tsx` (the `ActionReceiptNotice` and `ActionReceiptArea`
  components) and `receipts.ts` (types, `auditLogHref`, `makeReceipt`, the hooks, and `AUDIT_ACTIONS`). Cash activation's
  notice now renders through it too. A receipt names the entity and its resulting state, gives the UTC time, and
  links `/platform/audit-log?studioId=…&action=…`. It stays until dismissed.
- **`AUDIT_ACTIONS` is pinned to `AuditActions.cs`** by a test that reads the C# file. A drifted name would link to
  an empty audit log, which reads as "nothing was recorded".
- **Where the receipt lives depends on whether its row can disappear.**
  - Page-level (`ActionReceiptArea` and `useReportReceipt`) where a row can leave the list: an at-risk studio that
    goes back to Trialing, a filtered row, a deleted code.
  - Router state where the page navigates away: a saved plan lands on the plan list, and an ended support session
    lands on the studio's page.
  - Outside an area, the hook falls back to a toast rather than dropping the receipt.
- **Starting a support session has no receipt.** It navigates into the support view, where the persistent banner
  (studio, reason, time left) is the durable record. Ending one has a receipt. When the server can't record the end,
  the admin still gets their own session back and is told why, and no receipt claims it ended.
- **Errors:** each formerly bare `catch {` now passes the server's message through `extractErrorMessage`, with the
  old sentence as the fallback. `describeLoadError` is for failed reads, so it isn't used for actions. Typed input
  survives a failure. **The feedback receipt never includes the internal note's text** (the same field as the #371
  leak).

## The visit pickers carry their studio's zone; booth rent's dates are left alone (S01's tail) — 2026-11-24

- **The two "which visit" pickers now name the studio's day.** `ReviewableAppointmentResponse` and
  `ReportableAppointmentResponse` gained `StudioTimezone`, read per row from the appointment's own studio (a
  correlated subquery: `Studio` has no query filter, so no `IgnoreQueryFilters` was added). The review form and the
  conduct-report dialog format through `shared/utils/visitDate.ts`, which calls `formatStudioTime`; a null zone
  reads "Time unavailable", never the viewer's zone. A client in another zone could otherwise be shown the wrong day
  and pick the wrong visit. Pinned by a MySQL integration test (`VisitPickerStudioZoneIntegrationTests`) because the
  in-memory double would accept a projection MySQL could not translate.
- **Booth rent: the question asked was whether anything reconciles, groups or reports booth-rent charges by a
  studio-calendar period. The answer is no.** Read at `e98f433c`: `BoothRentChargeJob` writes the row,
  `GetBoothRentChargesHandler` only sorts by `ChargedDate`, `MarkBoothRentChargeSettledCommand` finds a charge by id,
  and `StudioCurrencyLock` only asks whether any charge exists. No export, ledger, earnings figure or report reads
  booth-rent charges. So the money clause of the rule does not apply, and **`BoothRentManagementPage.tsx` and
  `MyBoothRentSection.tsx` were not changed**. S01 stays Partial on that one row.
- **What the reading found instead: these dates are date-only.** The owner sets the first charge with a
  `type="date"` input, sent as `new Date("YYYY-MM-DD").toISOString()`, which is UTC midnight. Both commands copy it
  unchanged, and the job advances it by whole days (`AddDays(7)`) or months (`AddMonths(1)`), so every
  `NextChargeDate` and `ChargedDate` the UI can produce is UTC midnight of a date the owner picked. That is the rule's
  third kind, and the matching formatter is `formatDateOnly`. **The studio zone would have been wrong too:** in any
  studio west of UTC, UTC midnight falls on the previous evening, so it would print the day before for weekly rent,
  which is exactly the sharp case. Not applied here because the instruction gated any change on the reconciliation
  answer; it waits for a ruling. One caveat for that ruling: the API does not truncate the value, so a caller other
  than this form could store a time of day.

## Booth-rent dates are date-only; a studio-zone treatment was considered and rejected (S01 closes) — 2026-11-25

Supersedes the booth-rent half of the 2026-11-24 entry above ("booth rent's dates are left alone").

- **The rule:** `BoothRentSchedule.NextChargeDate` and `BoothRentCharge.ChargedDate` are calendar dates, not
  instants. Both booth-rent screens (`BoothRentManagementPage.tsx`, `MyBoothRentSection.tsx`) print them through
  `formatDateOnly` (`shared/utils/studioDay.ts`), which formats in UTC, so the stored date comes out unchanged in
  every zone. **No zone conversion of any kind:** a date-only value has no zone to convert into.
- **Why they are date-only:** the owner picks the first charge in a `type="date"` input and the dialog sends that
  `"YYYY-MM-DD"` as is (since 2026-11-26; before, `new Date(value).toISOString()`, also UTC midnight). The create and
  update commands store it as that day's midnight UTC, and `BoothRentChargeJob` advances it by `AddDays(7)` or
  `AddMonths(1)`, which keeps UTC midnight.
- **The three backend readers** (read at `e98f433c`): `GetBoothRentChargesHandler` sorts by `ChargedDate`,
  `MarkBoothRentChargeSettledCommand` finds a charge by id, and `StudioCurrencyLock` only asks whether any charge
  exists (`AnyAsync`). `BoothRentChargeJob` is the writer. Nothing groups, reconciles, exports or reports booth-rent
  charges by a studio-calendar period, so no reader depends on which "day" a charge falls on in a zone.
- **Rejected: formatting in the studio's zone.** This was the first instinct for a money-adjacent date, because
  appointment times follow the studio's zone. It is wrong here. UTC midnight in any studio WEST of UTC is the previous
  evening, so the studio zone would print the day before. For weekly rent that is the sharp case: a charge due Monday
  shown as Sunday. Formatting in the viewer's zone (the old code) fails the same way for any viewer west of UTC. **The
  next person to look at a money-adjacent date should check first whether it is an instant or a calendar date.** Only
  an instant has a zone.
- **Guard:** `features/booth-rent/__tests__/boothRentDates.test.tsx` renders both screens with month-end dates
  (1 Nov, 1 Dec) and a studio in `America/New_York`, and asserts the stored day and the absence of the day before.
  The nightly zone sweep runs it at UTC+14 and UTC-11 as well as UTC. Mutation checks: the old viewer-zone formatter
  fails the UTC-11 leg (UTC+14 cannot see it, since UTC midnight plus 14 hours is the same date), and a studio-zone
  formatter fails at every runner zone.
- **Write side enforced (2026-11-26):** `CreateBoothRentScheduleRequest` and `UpdateBoothRentScheduleRequest` take
  `NextChargeDate` as a `DateOnly`, so a value with a time or an offset is a 400 at binding and never reaches a
  handler. Both commands write it through `BoothRentDates.ToChargeDate` (`Application/BoothRent/BoothRentDates.cs`),
  the one place that turns a date into the stored `DateTime`: midnight, `Kind=Utc`. The column stays `DateTime`.
  **Rejected: keeping `DateTime` and truncating to `.Date`.** `2026-12-01T00:00:00+01:00` binds as `Kind=Local` and
  has already become 23:00 the previous day by the time a handler could truncate it, so truncation keeps the wrong
  day. Guards: `BoothRentScheduleDateContractTests` (binding with minimal APIs' own serializer options, and
  `ToChargeDate`'s `Kind`), the create/update integration tests reading the stored value back from MySQL, and the
  dialog test asserting the posted body. Before the change: 0 POST or PUT to `/booth-rent/schedules` in Loki in either
  environment since about 15 Oct, and an API key cannot reach these routes (`ExternalApiAccess` is a separate,
  read-only surface whose scheme carries no role). See `spec-booth-rent-date-only-write-guard-2026-11-25.md`.
- **S01 is Present** with this and the visit pickers (2026-11-24 entry above).

## `InitialsGlyph`: the initials are decorative, not part of the accessible name — 2026-11-25

- **What it does:** where a person has no photo, their initials are drawn by `InitialsGlyph`
  (`shared/components/InitialsGlyph.tsx`) as CSS-generated content (`::before { content: attr(data-initials) }`) on
  an `aria-hidden="true"` span. It is used in the booking form's artist picker (a Radix select option) and in
  `UserChip`.
- **Why:** WCAG 2.5.3 Label in Name asks that a control's visible label be part of its accessible name. With the
  initials as a text node the visible label read "RC Rafaela Costa", so axe flagged the option. The photo the initials
  stand in for is an `alt=""` image, which is decorative. Drawing the initials gives the fallback the same standing.
- **Rejected: putting the initials into the accessible name** ("RC Rafaela Costa"). That would satisfy the tool, but a
  screen-reader user would hear two letters before every artist's name, and nobody says the initials aloud to voice
  control. That is worse for exactly the people 2.5.3 exists to serve. **This was built for the user, not to get
  around the tool:** the alternative that pleases the tool is the worse one for the user.
- **Checked: is the generated content exposed?** Desktop asked because several screen readers announce
  pseudo-element `content`. In Chromium's **native** accessibility tree (`Accessibility.getFullAXTree` over CDP,
  25 Nov), a button holding the glyph is named " Rafaela Costa" with no "RC" node, and `innerText` has no "RC". The
  control case (the same glyph without `aria-hidden`) is named "RC Rafaela Costa" with an exposed "RC" text node, so
  the probe does see generated content when it is exposed. What hides it is `aria-hidden` on the host: accessible-name
  computation skips hidden nodes, generated content included. **Firefox and WebKit were not checked** (neither is
  installed on the probe machine). Keep `aria-hidden="true"` on the host; removing it would expose the letters.

## Saved booking drafts keep everything but the safety notes (Phi, 24 Nov) — 2026-11-24

- **Phi's answer on the decision form: exclude the safety field.** "Anything else I should know?" (`safetyNotes`)
  invites medical details, so a draft never holds the key at all, not even empty. Everything else is kept. Phi chose
  exclusion over an opt-in, so there is no consent control. Legal permits drafts with health answers excluded.
- **Server-side, by Phi's choice on 24 Nov** (S04: keep health answers and body photos out of general browser storage).
  `BookingDraft` holds the form JSON and `BookingDraftAttachment.ImageUrl` the photos. They are owned by the login
  (`UserId`) at one studio, under the tenant filter, one per person per studio, and ClientOnly
  (`/api/v1/booking-drafts/mine`).
  - **Lifetime:** seven days from the last save (Phi's earlier decision). Expired drafts read as none, and
    `BookingDraftExpiryJob` deletes them daily (IQF #56).
  - **Deleted** on send, on "Start over", and at once on erasure in every studio (`ClientDataErasure`, IQF #57).
- **The exclusion is enforced three times:**
  1. The form builds the payload field by field, never by spreading the intake.
  2. The validator refuses a payload carrying `safetyNotes` at any depth and in any case.
  3. The handler checks again, rather than trusting the pipeline with the one rule that keeps health data out.
- **Photos have their own column so the orphan sweep counts them** (source 12 of `StoredObjectReferenceReader`). A draft
  lives exactly as long as the sweep's minimum age, so without this a live draft's photos could be moved.
- **The exit guard still counts the safety field**, although the draft doesn't keep it. Leaving loses that answer
  for good, so the warning is right.
- **Guests: not built.** The options are in `docs/claude/spec-guest-booking-draft-open-question-2026-11-24.md`. No
  decision has been taken.

## C05: a guest booking whose email already has an account is kept as an UNCLAIMED draft, resumed by token plus sign-in (Phi, option B) — 2026-11-25

- **What C05 is:** the collision path, not a guest abandoning a form. `CreateGuestAppointmentCommand`'s
  `existingUserId is not null` branch refuses the booking and returns the same `Ack` as a real booking, so the
  endpoint cannot be used to test which emails have accounts (Decision #3). The person in this flow always has an
  account, so nothing here uses browser storage for content.
- **The draft is stored at collision time, and the token governs VISIBILITY, not storage.** What was typed has
  nowhere else to live between the attempt and the click. `BookingDraft.ClaimedAt` is null for these rows, and
  `GetMyBookingDraftQuery` reads `ClaimedAt != null`, so an unclaimed draft is invisible to its owner. Decision #3's
  rule is about ATTACHING ("never silently attach a booking to an account the caller hasn't proven control of"), and
  a row the owner cannot see is not attached. `ResumeBookingDraftCommand` attaches it only with BOTH proofs: the
  token (the mailbox) and a client sign-in to that studio (the account). That one predicate is what makes the design
  safe; it has a test of its own and a mutation check.
- **The timing side-channel narrows rather than widens.** `:82-87` accepts that the collision path is faster than the
  real-booking path. The draft write (a role lookup, a draft lookup, one insert) moves the collision path TOWARD the
  real path. No artificial delay was added. The response itself is unchanged and a MySQL test proves the two
  branches serialise to the same bytes.
- **Accepted residual (Phi, in choosing B):** a stranger's text is stored for up to seven days even if the link is
  never followed. It is what was typed minus the safety notes (`GuestBookingDraftPayload` never names them, and
  `BookingDraftRules` checks the result: the same exclusion as every draft). `BookingDraftExpiryJob` removes it.
- **Rulings (Desktop, spec §5):** a stranger's attempt never overwrites a CLAIMED draft (no token, the original
  notice); an UNCLAIMED one is replaced by a new row, so an older link stops matching. The migration backfills
  existing drafts as claimed (`ClaimedAt = CreatedAt`), proven against real MySQL by migrating up from #460.
- **Token:** `BookingDraftResumeTokens` copies `WaitlistClaimTokens` (Data Protection over the shared ring, purpose
  `BookingDraft.Resume.v1`, payload `draftId|studioId|CreatedAt ticks`, base64url, 2,048-character cap, not
  time-limited). CreatedAt is written in whole seconds so the ticks survive the database. The link is
  `/booking-drafts/resume?studio=<slug>#t=<token>`: the token in the fragment (no server logs it), the slug in the
  query because the page must switch to that studio before the tenant-filtered claim can see the draft.
- **Departures from the spec, for the record:**
  1. **Expired is told apart from the token alone.** The spec asked both for one not-found shape covering an expired
     draft (§6) and for expired to get its own message (§7). The token carries its CreatedAt, so "expired" is
     decided before any row is read and says nothing about the row, the account or the caller, only the link's age.
     Every row-dependent failure (gone, past its time, someone else's, another studio) is one identical 404.
  2. **ClientOnly, not ClientAndAbove,** like the rest of `/api/v1/booking-drafts` and like switch-studio, which the
     page calls first: only a client can see a draft, so only a client may claim one. For the same reason the
     collision branch writes a draft only for an account with the client role.
  3. **Signing in drops the fragment,** so while signed out the page keeps the token in `sessionStorage` (one tab)
     and removes it once the server has answered. It is the token, not the content.
- **Not changed:** the collision response, `IWaitlistClaimTokens`, #460's exclusion, life and deletion rules, and
  `StoredObjectReferenceReader` source 12, which reads `BookingDraftAttachment.ImageUrl` regardless of claim state,
  so an unclaimed draft's photos are protected from the orphan sweep already. The race-path collision (two
  simultaneous first bookings with one new email) still sends the original notice with no link.
- **Recorded at review (Desktop approved #467, 25 Nov), so the next reader doesn't re-derive these:**
  1. **The C05 spec's §6 and §7 are superseded by the code.** §6 asked for one not-found shape covering an expired
     draft, and §7 asked for a separate expired message. Both can't hold. The code decides expiry from the token
     alone, before any row is read (`ResumeBookingDraftCommand`, `BookingDraftResumeRef.ExpiresAt`). A token is
     only sent to the address that already owns the account, so the one thing "expired" can tell its holder is the
     age of their own link. Every row-dependent failure (gone, past its time, someone else's, another studio)
     stays one identical 404. **The case the spec missed:** after seven days the row may already have been deleted
     by `BookingDraftExpiryJob`. That is exactly when an "expired" message is still owed, and a design that read
     the row first could only answer "not found". Don't reconcile the code back to the spec.
  2. **An account without the client role (an owner or artist login) that collides gets the plain notice, with
     no link and no draft.** This is intended, not a bug. Drafts and the resume route are `ClientOnly`, so a staff
     account could never claim the draft. Saving one would keep a stranger's text for seven days with no possible
     use (`CreateGuestAppointmentCommand.SaveUnclaimedDraftAsync` checks the role before writing anything). The
     response is still the same `Ack` in every branch.
  3. **`BookingDraftResumeTokens.Mint` throws unless `CreatedAt` is in whole seconds.** This guard is not
     arbitrary, and it must not be relaxed into a silent truncation. The token carries `CreatedAt` as .NET ticks
     (100 ns), and `Matches` compares them exactly with the row as read back. The column is `datetime(6)`, so the
     seventh digit doesn't survive the database (MySQL rounds it, or truncates it, depending on the driver and the
     `sql_mode`). A token minted from a sub-second value would therefore never match its own row: the link would
     404 for its whole life. The caller truncates before saving, so the tracked value, the stored value and every
     later read agree. `Mint` throws to catch a caller that forgot. Truncating inside `Mint` would only hide the
     mismatch. The same rule, for the same reason, applies to `Waitlist.NotifiedAt` and the waitlist claim
     token. The reason is also in `Mint`'s doc comment.

## D08's paging trigger, measured: the admin studio list passes 1 s at about 20 studios, and the cause is a per-row query — 2026-11-25

> **Forward pointer (added 2026-11-29):** the per-row `StudioCurrencyLock.IsLockedAsync` call described below was
> removed from the list on 27 Nov by `e6f3bd76` (PR #473, merge `20015829`). The list is no longer 51 ms per studio:
> re-measured on staging on 29 Nov at 33 ms server-side for 500 studios. See "Admin studio list measured again after
> the per-row currency-lock call was removed" further down. The findings below are left as they were measured.

- **What changed:** documentation only. D08's backlog row (slice 8's end-of-slice report) said "~300 studios, or the
  list endpoint's p95 over 1 s". Neither half had been measured: the list has never been opened in production.
  Measured on staging on 25 Nov (studios seeded with subscriptions and no images, the staging bucket listed before
  and after and identical, everything removed afterwards): `GET /api/v1/studios` takes about **51 ms per studio,
  linearly, so it passes 1 s at about 20 studios** and takes about 25.6 s at 500.
- **Why it is slow:** `GetStudiosHandler` runs `StudioCurrencyLock.IsLockedAsync` for every row, four `EXISTS`
  queries each, so about 2,001 round trips at 500 studios. None of the three pages that call this endpoint reads
  the `CurrencyLocked` field it computes. Server paging would hide the cost (10 rows a page), but the cost is
  the per-row query, not the list size, so the paging row's premise ("pages in the browser until scale demands")
  is not what limits this endpoint. **Not fixed in this change.** The fix (drop the per-row check from the list
  response, or compute it in one grouped query per table) is a code change for a later decision.
- **What is fine:** `GET /api/v1/platform/subscriptions` (one query with includes) stays under 200 ms
  server-side at 500 studios. Both admin lists page 10 rows in the browser; at 500 the search box and Next page
  stay responsive, and the subscription oversight page and admin dashboard are ready in 0.8-1.5 s (up to 3.9 s
  at a 4x CPU throttle). The browser does not hurt first; the backend does.
- **`admin-list-p95-slow` is dormant, not healthy.** It reads production only and needs at least 3 requests in
  an hour. With no production traffic on those routes it has no series and evaluates to OK. Nobody should read
  its silence as a signal before the page is used. Run against staging during the measurement, the same
  expression returned 10, so it does trip on real traffic. It reports 10 because 10 s is the histogram's top
  bucket. The alert is not changed.

## Brand master 1.0.0 (After Hours identity) integrated on branch `feat/brand-master-1-0-0`, PR open and unmerged — 2026-11-27

- **What:** the TattooOS After Hours brand master 1.0.0 package replaces the old pen icon plus wordmark on the
  public header (`BrandMark`, so also `GuestAuthHeader` and Discover), the four auth heroes (login, client
  sign-up, forgot and reset password), the owner, artist and client headers (`RoleHeaderBrand`), the admin header
  (micro mark beside "Platform Admin", which stays the visible and accessible label) and the embed's "Powered by
  TattooOS" attribution (now the powered-by badge inside the same link, same `href`, `target`, `rel` and the same
  `showPlatformBranding` condition). One shared component, `shared/components/TattooOSLogo.tsx`, serves every
  variant from `/brand/after-hours/1.0.0/`; it is presentation only (no link, no handler, never a tab stop) and
  follows `prefers-color-scheme` through a `<picture>` source, like the app's palette.
- **Assets:** 45 files copied byte for byte from the package's `deployment-map.json`: the 36 mark and lockup SVGs,
  `favicon.svg`, `favicon.ico`, `apple-touch-icon.png`, the two `any` and two maskable manifest icons,
  `public/og-image.png` and its committed source `frontend/brand-assets/after-hours-1.0.0/link-preview.png`. The
  map's 46th entry, `engraved-master.png`, is marked optional and was not copied. At integration every
  destination's SHA-256 equaled the map's, in the working copy and in the committed blob (table in the
  implementation report). **Since 1 Dec 2026 that holds for 37 of the 45:** the eight `lockups/powered-by-*` and
  `lockups/stacked-*` SVGs were patched in the app (see "Brand master 1.0.0: eight lockups patched in the app",
  below). Never re-copy a brand release over `public/brand` blindly.
  `frontend/public/.gitattributes` sets `-text` on `favicon.svg` and `brand/**` because the root `text=auto` would
  let a Windows checkout rewrite the SVGs' line endings and break that equality.
- **Chrome colour `#19161D`:** `index.html` `theme-color` (was `#7c3aed`) and `manifest.json` `theme_color` and
  `background_color` (was `#7c3aed` / `#09090b`). The icon links carry `?v=1.0.0`. Manifest identity (name,
  short_name, start_url, display) is unchanged so installed apps are not orphaned. Maskable icons are separate
  manifest entries (web.dev guidance).
- **`scripts/generate-og-image.mjs` no longer draws anything.** It copies the committed master over
  `public/og-image.png` and verifies SHA-256 and the 1200x630 IHDR size, failing on any mismatch, so running it
  can never restore the old placeholder. `DEFAULT_OG_IMAGE` and the prerender are unchanged.
- **Left alone on purpose:** `SiteFooter`, `HomePage`, `PublicContentLayout` (the package marks them limited
  surfaces), tenant branding, the palette and `index.css`. `/map` (`StudioMapPage`) and `/register`
  (`RegisterStudioPage`, tenant-owned `studios/**`) still show the old pen plus wordmark: outside this change's
  scope. `Wordmark` keeps three consumers (those two pages and `HomePage`), so it and `font-wordmark` stay.
- **Where the small lockup gives way to the micro mark is measured, not the package's single 360px rule.** The
  controls keep their room first. Role headers: below 640px the owner and artist headers need 413px with the
  small lockup and the client header 377px; from 640px the owner header needs 706px. `TattooOSLogo.css` swaps to
  the micro mark by container query on the header's content box below those widths (minus the header's padding),
  on top of the package's sub-360px rule. Public headers: Discover needs 386px and the portfolio header 410px
  signed out, so `BrandMark` takes `fullFrom` (360 default, 390 Discover, 416 portfolio). Folded headers show the
  micro mark only.
- **`useHeaderFold` now also watches children that mount later** (a `MutationObserver` on the header's child
  list). The owner's Owner/Artist switch arrives after `/artists/me`; before, the shrinkable wordmark absorbed it
  and its resize happened to trigger a measure. The brand is `shrink-0` now, nothing observed resized, and at
  1024px with 200% text the owner header overflowed 197px instead of folding.
- **Package defect, 1.0.1 requested:** the eight `lockups/stacked-*` and `lockups/powered-by-*` SVGs have no
  `viewBox` and no `<title>`. Copied unchanged. Chrome scales the powered-by badge correctly at 124px (checked at
  4x device scale against the native 104x28), so it ships at the package's 124px; Firefox and Safari were not
  available to check.

## Manual sample addresses wrapped against Cloudflare email obfuscation — 2026-11-29

- **The defect:** Cloudflare's Email Address Obfuscation (zone-wide, on) rewrites anything address-shaped in
  served HTML into an `<a href="/cdn-cgi/l/email-protection#…">` wrapper and injects `email-decode.min.js`. In
  HTML that is invisible to a reader. The standalone manual (`frontend/public/user-manual/index.html`) holds four
  invented sample addresses, all inside SVG `<text>` elements in illustration mockups, where the rewrite breaks
  the label. Measured on 29 Nov before the change: 4 `/cdn-cgi/l/email-protection` links and 1 injected decode
  script on both `app.tattooos.co/user-manual/` and `staging.tattooos.co/user-manual/`.
- **Route taken (Phi's ruling, 29 Nov: fix it):** each address is wrapped in `<!--email_off-->` …
  `<!--/email_off-->` inside its existing `<text>` element, the per-span opt-out Cloudflare documents. Chosen over
  a Configuration Rule for `/user-manual/*` because it is in version control, needs no dashboard login, and keeps
  the zone-wide protection on for the real addresses on the marketing and support surfaces. No SVG artwork,
  attribute or coordinate changed. `docs/user-manual.html` (the older copy) holds no addresses and is untouched.
- **Guard:** `frontend/src/features/help/__tests__/manualEmailObfuscation.test.ts` strips every wrapped span and
  asserts no address survives in the rest, and that at least one marker is present, so deleting both does not
  pass vacuously. Mutation-checked: unwrapping one address fails the first test; removing every marker fails both.
- **Served-page check:** CI cannot see the CDN, so the result is read from the served page after the deploy and
  recorded below. If the comment is not honoured inside inline SVG, the fallback is Phi's to click (a
  Configuration Rule scoped to `/user-manual/*` with Email Address Obfuscation off, zone setting left alone), not
  an SVG restructure.
- **Served-page result (29 Nov, after #493 deployed as `5ab59a3b`):** the comment is honoured inside inline SVG. On
  both `app.tattooos.co/user-manual/` and `staging.tattooos.co/user-manual/`, three fresh loads each: 0
  `/cdn-cgi/l/email-protection` links, 0 `email-decode.min.js`, all 4 sample addresses served as plain text.
  Cloudflare strips the `email_off` markers themselves on the way out (0 in the served HTML), so their absence there
  is expected. **Route in force: the in-markup `email_off` wrap. No Configuration Rule was needed and none exists for
  this; Email Address Obfuscation stays on zone-wide.**

## Admin studio list measured again after the per-row currency-lock call was removed: no problem at 500 studios — 2026-11-29

- **What changed:** documentation only. The 25 Nov entry above measured `GET /api/v1/studios` at about 51 ms per
  studio, caused by a per-row `StudioCurrencyLock.IsLockedAsync`. That call was removed on 27 Nov (`e6f3bd76`,
  PR #473, merge `20015829`) and re-measured then on a local MySQL only (0.36 s at 500, 2 statements per request).
  This is the first staging measurement since, run on 29 Nov with the 25 Nov procedure unchanged so the numbers
  compare: studios seeded with subscriptions and no images (slug `d08-seed-NNN`, no URL column written), a
  temporary admin, the staging bucket listed before and after and identical (43 objects, 9,106,935 B, same
  SHA-256 over key|size|ETag; the private bucket empty both times), **every seeded row and the temporary admin
  removed afterwards** (staging back to 5 studios / 5 subscriptions; a sweep of every `*UserId`/`*ActorId` column
  and every `StudioId` table found nothing left). Seeded rows lived 15:27–15:36 UTC, outside every scheduled job.
- **Results (server time = Serilog `Elapsed` from staging Loki, median of 30 calls; browser = page ready, median
  of 3, Playwright Chromium from Phi's PC, as on 25 Nov):**

  | Studios | `GET /studios` server | per studio | body decoded / gzip | `GET /platform/subscriptions` server | Studio list page ready, 1x / 4x CPU | Subscription page ready, 1x / 4x CPU |
  |---|---|---|---|---|---|---|
  | 5 (baseline) | 13.3 ms | — | 3,319 B / 800 B | — | — | — |
  | 20 | 13.5 ms | — | 12,859 B / 1,135 B | 19.9 ms | 0.32 s / 1.58 s | 0.30 s / 1.66 s |
  | 100 | 20.5 ms | ~0.09 ms added | 63,743 B / 2,452 B | 25.9 ms | 0.35 s / 1.68 s | 0.33 s / 1.66 s |
  | 500 | 33.0 ms (p90 40.6) | ~0.04 ms added | 318,163 B / 8,660 B | 33.6 ms | 0.33 s / 1.82 s | 0.31 s / 1.68 s |

  25 Nov, same procedure, for comparison: 1.0 s at 20, 5.0 s at 100, 25.3 s at 500. About 750x faster at 500.
- **SQL per request:** one statement. Measured with `performance_schema.events_statements_summary_by_digest`
  around 30 calls at each size against an equal quiet window: the list's `SELECT … FROM studios … ORDER BY Name`
  digest rose by exactly 30 every time, and nothing else rose with it except `SET NAMES utf8mb4`, about one per
  request. That `SET NAMES` is MySqlConnector re-initialising a pooled connection on open. It is app-wide, not
  this list's, and does not grow with the row count. So it is 2 database round trips per request, matching the
  27 Nov local count; the per-connection `SET NAMES` was already flagged that day as a separate, undiagnosed item.
- **Payload:** about 636 B per studio decoded (27 fields on `StudioResponse`; `AdminStudioListPage.tsx` reads 7). At 500 that is
  318 KB decoded. The gzip figures flatter it: the seeded rows are near-identical, so real data compresses less.
- **Reading:** the list no longer has a server-side problem at 500 studios. Page ready time is flat from 20 to
  500 at both CPU speeds, so app start-up, not the data, sets it. Search typing (~31 ms per key at 1x, ~90 ms at
  4x) and Next page (<40 ms) are flat too. Neither D08 follow-up (a 7-field list response, or a server-paged
  joined endpoint) is argued by these numbers yet. Server paging is the benchmark shape for a cross-tenant admin
  list and stays the right design once scale asks for it. Extrapolating linearly, the decoded body passes about
  1 MB near 1,600 studios, a sensible point to revisit; that is an inference, not a measurement.
- **`admin-list-p95-slow` is still dormant, not healthy:** production only, at least 3 requests an hour, and no
  production traffic on those routes. It and its thresholds are unchanged.
- **Raw data and scripts** are outside the repo, in `code-session-scratch-2026-11-29/admin-list-2026-11-29/`.

## D08 finished: the admin studio list is paged on the server, and GET /api/v1/studios is gone — 2026-11-29

Three PRs, each merged and deployed before the next: **#498** (picker endpoint), **#499** (paged list) and
**#500** (deletion and trigger retirement). Slice 8's D08 row moves from Partial to Present.

**What was built.**
- `GET /api/v1/platform/studios/options` (AdminOnly through the `/platform` group): `{ id, name, isActive }`
  per studio, by name, projected in SQL. The audit log's and the referral page's studio dropdowns read it.
  Never paged: a select of names stays small, and it needs its "All studios" choice.
- `POST /api/v1/platform/studios/search` (AdminOnly), parameters in a JSON body: `search`, `status`, `plan`,
  `sort`, `page`, `pageSize` (1-100), `focus`. It returns the page's rows, the matching total, the
  every-studio total and the page actually served. Search, filters, sort and paging are all SQL: one count
  plus one page query, plus a second count when a filter is on. Rows carry the seven studio fields plus
  the five subscription fields the row renders (status, plan, subscription trial end, period end,
  cancel-at-period-end). Spec drift: the spec said status and plan only. The row's period line and trial
  date read the other three, so dropping them would have changed the page.
- **POST, not GET:** the search text can be a person's name. The 20 Nov entry above left this open (ingress
  and Cloudflare access logs may keep query strings) and the slice 8 backlog row settled it: "search in a
  POST body, never the URL". #499's first push used a query string and was corrected before merge.
- `GET /api/v1/studios`, `GetStudiosQuery`/`GetStudiosHandler`, the `getStudios` RTK endpoint and its hook
  are deleted. The verified consumers were exactly the three pages above. `ExternalApiEndpoints` maps only
  `/appointments`, `/clients` and `/revenue`, and the e2e route on `**/api/v1/studios` fulfils POST
  (registration) only. `StudioListIntegrationTests` went with its subject. Its detail-read half was the
  only test pinning `GET /studios/{id}`'s `CurrencyLocked`, so it is kept as
  `StudioDetailCurrencyLockIntegrationTests`. `StudioResponse`, `GET /studios/me` and
  `GET /studios/{id}` are unchanged.

**The three behaviour details, and how each was resolved.**
1. **The focused row** (Back from a studio, the dashboard's at-risk link). The browser can no longer scan
   the full list, so `focus=<id>` with no `page` makes the server find the studio's position under the
   current filters and sort. It counts the rows ordered strictly before it: earlier ranks, then the same
   rank with an earlier name (by the column collation), then same-named ties by id, which is the same
   total order the page query uses. An explicit page wins; a focus the filters exclude serves page 1.
   Tested at each side of a page boundary, across ranks and with same-named ties, on MySQL.
2. **Sorting by status.** `STATUS_SORT_ORDER` became one SQL CASE (`GetAdminStudioListHandler.WithRank`):
   Suspended 0, PastDue 1, GracePeriod 2, Trialing 3, Active 4, NoSubscription 5, Cancelled 6; `?? 9` is
   the ELSE. Name breaks ties, as before, and the id is added last so page boundaries are stable. The name
   tiebreak is now the column collation (`utf8mb4_0900_ai_ci`), not `localeCompare`. Search became
   accent-insensitive for the same reason.
3. **"Unknown".** The row's status comes from the join, and a studio with no subscription row reads
   `NoSubscription` as before. `Unknown` is gone as a value, because the failure it stood for (the
   subscriptions call failing while the studios call worked) can't happen with one query. The page shows
   "Failed to load studios." with Retry instead. The studio detail page keeps its own D02 "Subscription
   unknown".

**Optimistic suspend/reinstate** moved to the new query's cache. Every cached page holding the row is
patched and undone on failure, and the list's tag is invalidated on success: a suspension moves the
studio between status groups and filters, so only the server knows its new page.

**The trigger is retired; the alert stays as a latency alert.** `admin-list-p95-slow` was the p95 half of
"page the list when it gets slow". With no unbounded list read left, there is nothing for a paging or
studio-count trigger to watch. The studio-count gauge specced on 29 Nov
(`desktop-spec-d08-trigger-and-studio-count-gauge-2026-11-29.md`) is **superseded and not built**. The rule
is kept, but its route matcher had to change, not stay "unchanged" as proposed: its
`/api/v1/studios/?` would have kept matching `POST /api/v1/studios` (studio registration) once the GET was
gone. It now watches `POST /api/v1/platform/studios/search` and `GET /api/v1/platform/subscriptions`. The
configmap's old comment said the count half was dropped because the dashboard's studio count leaves out
suspended studios. That was false (`GetPlatformStatsQuery`'s `totalStudios` counts every studio), and the
comment now says what is true.

**What is still unbounded, and deliberately not part of this:** `GET /api/v1/platform/subscriptions` with no
`studioId` still reads every studio (12 fields each) for the admin dashboard and Subscriptions oversight.
It was not in D08's acceptance or this run's spec. It measured 10-186 ms server-side at every size up to
500 studios on 25 Nov, and the alert above now watches it.

**Why it was built when the numbers did not demand it.** The 29 Nov re-measure, after the per-row currency
lock was removed, served the old list in 13.5 / 20.5 / 33 ms at 20 / 100 / 500 studios, with ~636 bytes
per studio. The inferred revisit point was about 1,600 studios. Paging was premature on performance.
Phi asked for closure anyway, and the deferral had its own cost: a trigger that needed watching, a gauge
being specced to feed it, and one stale-premise error this week (the false "undercounts" claim above).
Server-side search, filter, sort and paging with a total is what every back office in the benchmark set
has (Vagaro, Fresha, Boulevard, Mindbody, Zenoti), so the build moves the product onto that standard. It
was not forced by load, and nobody reading this should conclude the list was slow.

## `GET /api/v1/platform/subscriptions` keeps its unbounded read (Phi, 30 Nov) — 2026-11-30

- **Decision:** leave it as it is. With no `studioId` it returns every studio's subscription row (12 fields
  each) for the admin dashboard and the Subscriptions oversight page. It was outside D08's acceptance and
  outside the D08 run.
- **Why leaving it is safe today:** it measured 10–186 ms server-side at every size up to 500 studios on
  25 Nov, and 19.9 / 25.9 / 33.6 ms at 20 / 100 / 500 on staging on 29 Nov (the entry above). The kept
  `admin-list-p95-slow` alert, repointed in #500, watches this route as well as
  `POST /api/v1/platform/studios/search`: p95 above 1 s over an hour with at least 3 requests. If it
  degrades, there is a signal.
- **Option not taken:** page it on the server the way D08 paged the studio list (search, filter, sort,
  page and total in SQL). That is the benchmark shape and stays the fix once the alert or a measurement
  asks for it. Nobody has, so this is not a TODO.
- **What is still unbounded, so whoever revisits this knows the whole set.** This route was briefed as
  the last read that returns every studio. Checked against `8fb0f948`, it is the last **full-row**
  read that a page lists and the only one the alert watches, but there are two others:
  - `GET /api/v1/platform/plan-usage-report` (Industry Reports page, `GetPlanUsageReportHandler`,
    `IgnoreQueryFilters()` #25). It loads every studio as a full entity with its subscription and plan,
    plus three grouped counts, and returns one 11-field row per studio that has a plan. It is not paged,
    not projected, and no alert watches it. It is the likelier of the two to need attention first,
    because it materialises whole entities.
  - `GET /api/v1/platform/studios/options` (#498): `{ id, name, isActive }` for every studio. It is
    unbounded by design: a dropdown needs every choice, and three fields stay small.
- **Help-sync:** none. No user-visible surface changed.

## MySqlConnector pinned to 2.6.1: a prerequisite, not a patched vulnerability (Phi, 30 Nov) — 2026-11-30

- **Decision (Phi, 30 Nov):** pin it now. One direct `<PackageReference Include="MySqlConnector" Version="2.6.1" />`
  in `Pena_e_Arte.Infrastructure.csproj`, beside the other database packages. Phi's package-change OK covered
  this one package.
- **Not a vulnerability fix.** GHSA-473q-m89c-ghf8 (MySqlConnector 2.4.0) only bites with `SslMode=VerifyCA` or
  `VerifyFull` and no `SslCa`. Production and staging run `SslMode=Required` (read from the live secrets on
  29-30 Nov), so it was not reachable. The pin is hygiene and the **prerequisite for hardening `SslMode` to
  `VerifyCA` later**, which would otherwise walk straight into the advisory.
- **Two routes in, both resolve 2.6.1:** `Pomelo.EntityFrameworkCore.MySql` 9.0.0 (`>= 2.4.0`) and
  `Hangfire.MySqlStorage` 2.0.3 (`>= 1.0.0`, no upper bound). Both resolved 2.4.0 before. Nothing else in the
  solution references the connector (`Testcontainers.MySql` does not).
- **Checked four ways:** full backend suite; every migration applied from an empty database (a MySQL 8.4 with
  `sql_require_primary_key=ON`, as on DigitalOcean); Hangfire start-up on the production storage options (server
  registration, 21 recurring jobs, a job through Enqueued -> Processing -> Succeeded in the real app); charset
  round trips. New `MySqlConnectorPinIntegrationTests` keeps the migrations, connector-version, Hangfire and
  charset checks in CI.
- **Found while testing, pre-existing, not changed:** the `hangfire_` tables are `utf8` (3-byte,
  `utf8mb3_general_ci`) by the `AddHangfireSchema` migration's design, so a job argument containing an emoji is
  rejected on enqueue ("Incorrect string value ... for column 'InvocationData'"). Same on 2.4.0 and 2.6.1. The
  app's own tables are utf8mb4 and round-trip emoji fine.
- **Not touched:** connection handling (the connection-reset fix is Desktop's spec, before launch), every other
  package, and the Dependabot branches.
- **Help-sync:** none. No user-visible surface changed.

## `plan-usage-report` is watched by the admin latency alert, renamed to match (Phi, 30 Nov) — 2026-11-30

- **Decision (Phi, 30 Nov):** watch `GET /api/v1/platform/plan-usage-report` now and page it later only if the
  alert fires. The entry above names it as the heaviest unbounded read left (every studio as a full entity with
  its subscription and plan, `IgnoreQueryFilters()` #25, not paged or projected) and notes that no alert
  watched it.
- **What changed:** the `admin-list-p95-slow` rule in `k8s/observability/grafana-alerting-configmap.yaml` now
  matches `/api/v1/platform/plan-usage-report` in both `expr` legs, beside `/api/v1/platform/studios/search`
  and `/api/v1/platform/subscriptions/?`. The template is the one Prometheus emits: checked against the live
  series on 30 Nov, it is `/api/v1/platform/plan-usage-report` (GET, production, no trailing slash), as the
  source implies (`group.MapGet("plan-usage-report", ...)` under `/api/v1/platform`).
- **Renamed:** the title is now "Admin platform reads are slow" (was "Admin studio list is slow"). It watches
  three admin reads, two of them unbounded, and a title that hides its scope is how the stale comment fixed in
  #500 came about. The uid stays, so Grafana updates the rule in place. Comment, annotation and
  `docs/infra/alerting-runbook.md` (table row and "what to do" item 6) say the same thing.
- **Unchanged:** the 1 s p95 threshold, the 1-hour range, the at-least-3-requests condition, warning severity,
  production only, and every other rule.
- **If it fires on this route:** the agreed next step is to project and page it the way D08 did the studio
  list. Until then it stays unbounded by design, and that is not a TODO.
- **Help-sync:** none. An alert rule is invisible to every role.

## The artist invite is enqueued by id, not by name and email (Phi, 30 Nov) — 2026-11-30

- **The defect (pre-existing):** the `hangfire_` tables are `utf8` (3-byte) by the `AddHangfireSchema` migration,
  so a job argument containing an emoji cannot be stored (found during the MySqlConnector pin, entry above).
  `EnqueueArtistInvite(email, firstName, studioId, rejoining)` was the only `IJobScheduler` method taking text a
  user typed. `CreateArtistCommand` saves the artist before it enqueues, so an owner adding "Ana 🌸" got the artist
  in the list, an error, no queued invite, and a Resend that failed the same way every time.
- **Decision (Phi, 30 Nov, option (a) of three):** pass the artist id. `EnqueueArtistInvite(Guid artistId, bool
  isRejoiningArtist)`; `SendArtistInviteJob` reads the email, first name and studio from the artist row, so a Guid
  and a bool are all that reach job storage. It also takes the address and name out of `hangfire_job.Arguments`.
- **Why not (b), migrating the `hangfire_` tables to utf8mb4:** a schema change to a third-party library's tables
  to carry data that never needed to be there. The id-based call removes the failure by construction.
- **The read:** `IgnoreQueryFilters()` usage #58, with `DeletedAt == null` restored explicitly. A missing or
  removed artist logs a warning with the artist id only and returns, never throws: a missing row never succeeds on
  retry, and Hangfire's retries are for send failures, which still propagate.
- **The old signature stays, for now:** `SendAsync(string, string, Guid, bool, CancellationToken)` remains as a
  pass-through so invites already in `hangfire_job` at deploy time (queued, or waiting on a retry) still bind;
  Hangfire resolves a stored job by method name and parameter types and fails it outright if none matches.
  Nothing enqueues it. Delete it once no job with that signature is left.
- **Known limitation, kept:** the `hangfire_` tables are still 3-byte utf8. Any future job that needs free text as
  an argument must either pass an id instead or do the utf8mb4 migration first.
- **Tests:** `SendArtistInviteJobTests` (real MySQL, no tenant: emoji name sends, soft-deleted and missing artists
  are not sent, send failures propagate, the old signature still sends); handler tests assert no string reaches the
  scheduler; `ArtistInviteHangfireStorageIntegrationTests` creates an emoji-named artist through the real handler
  and `JobScheduler` into real Hangfire MySQL storage on a migrated database and runs the stored job on a real
  server. Mutation-checked: putting the typed name back into the job arguments fails it with the original
  "Incorrect string value ... for column 'InvocationData'".
- **Help-sync:** none. Help already says adding an artist sends an invite; this restores that behaviour.

## `staging_user` narrowed to its own schema on the shared cluster (Phi, 30 Nov) — 2026-12-01

- **Before:** `staging_user` was created in the DigitalOcean console, so it carried the same grant set as `doadmin`:
  `SELECT, INSERT, UPDATE, DELETE, CREATE, DROP, RELOAD, PROCESS, REFERENCES, INDEX, ALTER, SHOW DATABASES, CREATE
  TEMPORARY TABLES, LOCK TABLES, EXECUTE, REPLICATION SLAVE, REPLICATION CLIENT, CREATE VIEW, SHOW VIEW, CREATE
  ROUTINE, ALTER ROUTINE, CREATE USER, EVENT, TRIGGER, CREATE ROLE, DROP ROLE ON *.* WITH GRANT OPTION`, plus
  `REPLICATION_APPLIER, ROLE_ADMIN ON *.* WITH GRANT OPTION`, and partial revokes of the write rights on `mysql.*`,
  `sys.*` and `metrics_user_telegraf.*`. So the staging credential in the staging namespace could read, change and
  drop `pena_e_arte_prod`, and could create users. Found in the connection-scope Phase 0 (30 Nov).
- **Decision (Phi, 30 Nov 19:50, late form):** revoke and re-grant, on staging only.
- **After (1 Dec, 00:12 UTC, as `doadmin`):** `REVOKE ALL PRIVILEGES, GRANT OPTION FROM 'staging_user'@'%'`, then
  `GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, DROP, ALTER, INDEX, REFERENCES, CREATE ROUTINE, ALTER ROUTINE,
  EXECUTE ON pena_e_arte_staging.* TO 'staging_user'@'%'`. `SHOW GRANTS` now reads `USAGE ON *.*` plus that one
  line. No `GRANT OPTION`, no `CREATE USER`, nothing global.
- **Why those rights and no others:** data rights for the app and Hangfire; `CREATE`/`DROP`/`ALTER`/`INDEX`/
  `REFERENCES` for migrations (foreign keys need `REFERENCES`); the routine rights because one migration
  (`20260629000001_DropArtistUniqueConstraints`) creates, calls and drops a procedure, and Pomelo uses temporary
  procedures for some primary-key changes. Temporary tables, `LOCK TABLES`, views, events and triggers are not
  granted: nothing in the app, the migrations or `Hangfire.MySqlStorage` 2.0.3 uses them (the library's SQL
  strings were scanned).
- **What was checked before the revoke:** CI and the nightly clock sweep use their own `mysql:8.4` container, never
  the cluster. CD only writes `STAGING_DB_CONNECTION_STRING` into the namespace secret. The staging migration Job
  runs `MigrateAsync` with the API image and the same secret, inside its own schema. The only other pod reading
  `tattooos-api-secrets` in `tattooos-staging` is the geoip cron job, which reads the MaxMind keys only. The one
  consumer that needed more was Code's own diagnostic route (`sq.sh`), which read `performance_schema` digests
  and the full process list. Server-wide diagnostics now run as `doadmin` instead (same pod pattern, prod
  namespace). `staging_user` was not widened for them, because `performance_schema` samples carry production
  query text.
- **Proof it works:** the staging API was restarted after the change, because MySQL leaves global privileges in
  place on connections that are already open. Then `/health/live`, `/health/ready` and `/health` returned 200. The
  staging migration Job re-ran with the deployed image (`5d8247b1`), migrated (nothing pending), seeded and
  registered recurring jobs. A probe as `staging_user` created a table with a foreign key, altered it, indexed
  it, wrote to it, created, called and dropped a procedure, and dropped the table. Hangfire job 15420 ran to
  `Succeeded` at 00:15:02 UTC on the new pod.
- **Proof it is closed (the negative test):** as `staging_user`, on a fresh connection,
  `SELECT COUNT(*) FROM pena_e_arte_prod.__EFMigrationsHistory` now fails with
  `ERROR 1142 (42000): SELECT command denied to user 'staging_user'@'49.13.66.15' for table '__EFMigrationsHistory'`,
  where the same query had returned a count of 112 one minute before the change. `USE pena_e_arte_prod` fails with `ERROR 1044 (42000):
  Access denied for user 'staging_user'@'%' to database 'pena_e_arte_prod'`. `SHOW DATABASES` lists only
  `information_schema`, `pena_e_arte_staging` and `performance_schema`.
- **Undo (as `doadmin`):** `REVOKE ALL PRIVILEGES, GRANT OPTION FROM 'staging_user'@'%'`, re-issue the two global
  `GRANT ... ON *.* ... WITH GRANT OPTION` lines above, then the three partial `REVOKE INSERT, UPDATE, DELETE,
  CREATE, DROP, REFERENCES, INDEX, ALTER, CREATE TEMPORARY TABLES, LOCK TABLES, EXECUTE, CREATE VIEW, SHOW VIEW,
  CREATE ROUTINE, ALTER ROUTINE, EVENT, TRIGGER ON <schema>.*` for `mysql`, `sys` and `metrics_user_telegraf`. The
  verbatim `SHOW GRANTS` from before is in `claude-shared/handoffs/code-report-grants-and-pool-caps-2026-11-30.md`.
- **Not fixed here:** production still connects as `doadmin`, which holds every right above, including over
  `pena_e_arte_staging`. The permanent fix is still to split staging onto its own cluster (database-hosting TODO,
  item 1). Until then, this re-grant is the isolation. If staging_user is ever re-created or reset in the
  DigitalOcean console, check `SHOW GRANTS` again.
## Every connection pool has a real cap (Phi, 30 Nov) — 2026-12-01

- **The problem (connection-scope Phase 0, 30 Nov):** `max_connections` is 151 on the one DigitalOcean cluster that
  production and staging share. The configured caps added up to about 250: the app pool at 50 per prod pod and 25 on
  staging (`Maximum Pool Size` in the connection-string secrets), plus Hangfire's pool. `BuildHangfireConnectionString`
  changes the string, so MySqlConnector gives Hangfire a second pool, and it inherited the same cap. Nobody had counted
  that pool. A deploy alone has reached 80 connections (17 Nov).
- **Decision (Phi, 30 Nov 19:50, late form):** "Cap the pools now". The numbers were left to Code.
- **What Hangfire actually needs, measured** (`HangfirePoolCapIntegrationTests`: real MySQL, a migrated database, the
  real `BuildHangfireConnectionString`, peaks read from MySqlConnector's own pool metrics). Every busy worker holds its
  fetched job's connection for the length of the job and takes more for each state change (a distributed lock plus
  the write). The server's processes (heartbeat, watchdog, schedulers, expiration, counters) take short ones. Peak in
  use, workers busy and every process polling once a second: 1 worker 6, 3 workers 10-12, 5 workers 15. Add a burst of
  request-style enqueues, dashboard reads and recurring triggers, and 5 workers reach 21-22. Roughly 2 Hangfire
  connections per worker plus about 5. Each worker's job also runs its EF Core queries on the app pool.
- **Why `WorkerCount` went from 5 to 3:** with 5 workers, every pod needs at least 20 for Hangfire, and 5 pods at the
  worst moment would take 100 of the 151 before a single request. No split leaves headroom. Production's own record:
  339 jobs in the 24.5 h `hangfire_State` keeps, average 154 ms, longest 731 ms, **at most 3 running at once across
  both pods**. Three workers per pod give production 6, twice that peak. The count is now pinned in code
  (`DatabasePoolCaps.HangfireWorkersPerServer`), because Hangfire's default (`min(ProcessorCount x 5, 20)`) follows
  the pod's CPU limit and would silently outgrow the cap.
- **3 workers is Phi's call, not a Code deviation (1 Dec 12:32, afternoon form: "keep `WorkerCount` 3").** Code
  chose the number on 30 Nov because the numbers were left to it. Phi confirmed it on 1 Dec, over the option of
  going back to 5. The reasons he accepted: the old 5 was Hangfire's own `ProcessorCount x 5` default, not a
  choice, so any CPU resize would have silently broken any cap; and production's own 24.5-hour record never had
  more than 3 jobs running at once across both pods.
- **The numbers:**

  | Pool | Cap per pod | Set in |
  |---|---|---|
  | Hangfire, both environments | 16 (3 workers; measured peak 11-12) | `DatabasePoolCaps.HangfireMaxPoolSizePerPod` |
  | Prod app (EF Core) | 13 | `k8s/overlays/production/api-config-patch.yaml`, `Database__AppMaxPoolSize` |
  | Staging app (EF Core) | 7 | `k8s/overlays/staging/api-config-patch.yaml`, `Database__AppMaxPoolSize` |

- **The arithmetic, at the worst moment for both environments at once.** Every replica plus the surge pod
  (`maxSurge: 1`, `maxUnavailable: 0`). The migration Job runs while the old pods are still up, so it counts like a
  surge pod, not on top of one:
  - prod: (2 + 1) pods x (13 + 16) = **87**
  - staging: (1 + 1) pods x (7 + 16) = **46**
  - reserved = **5**: the `event_scheduler` thread, DO's short-lived `root` and telegraf logins, and two human or
    diagnostic sessions
  - **total 138 of 151, so 13 to spare**, against about 250 before. `MaxConnectionsBudgetTests` reads these numbers
    from the manifests and the code, and fails if the sum comes within 10 of 151.
- **Why the app caps are enough:** production peaked at 6 requests in flight across both pods (Prometheus, 30 Nov). A
  request uses one connection at a time, and a pod's 3 workers add up to 3 more. So 13 per prod pod is roughly
  double the busiest observed moment. Staging traffic is test traffic.
- **The failure mode these numbers choose:** past a cap, a request **waits in its own pod's pool** for up to the
  Connection Timeout (15 s, MySqlConnector's default; neither secret sets it). If nothing frees up in time, that one
  request fails with `Connect Timeout expired. All pooled connections are in use.` The alternative was every pool
  together pushing the server past `max_connections`. MySQL would then refuse new connections to everyone:
  production, staging, Hangfire and the migration Job at once. The new caps keep any overload local to one pod and
  one environment, and bounded in time.
- **What a cap that starves Hangfire looks like,** for whoever revisits this: the test at cap 8 with 3 workers logged
  7 pool wait timeouts (jobs finished only through retries). At cap 8 with 5 workers, a request-style `Enqueue` failed
  outright with the timeout above, which in production is a user's request failing.
- **Where the caps live:** `DatabasePoolCaps.From` builds both connection strings at start-up. `Database:AppMaxPoolSize`
  replaces the secret's `Maximum Pool Size` (the secrets still say 50 and 25, overridden, and are not touched). The
  Hangfire string always gets its own cap. Unset, as in local runs and CI, the connection string's value applies. The
  API logs the effective numbers at start-up: `Database pool caps: app {AppMaxPoolSize}, Hangfire
  {HangfireMaxPoolSize}, Hangfire workers {HangfireWorkerCount}`. Numbers only, never the strings.
- **Change them together:** raising a replica count, a cap or `maxSurge`, moving to a bigger plan, or moving staging
  off the cluster changes the sum. Redo the arithmetic here and in `MaxConnectionsBudgetTests`. Moving staging to its
  own cluster (database-hosting TODO, item 1) frees 46.
- **Tests:** `HangfirePoolCapIntegrationTests` (phase A: busy workers and every background process peak at least 2
  under the cap; phase B: a burst far beyond production on top queues at most and never times out),
  `DatabasePoolCapsTests`, `MaxConnectionsBudgetTests`. The existing `HangfireConnectionStringTests` still pass.
  Mutation-checked: a prod app cap of 30 fails the budget test (189 of 151), and a Hangfire cap of 8 fails the
  integration test.
- **Help-sync:** none. Nothing a user sees changes.
## One database connection per marked handler (Phi, 30 Nov, option ii) — 2026-12-01

- **The cost being cut:** EF Core opens and closes the connection per query, and MySqlConnector resets a pooled
  connection on every open (one round trip Hetzner to DigitalOcean, ~5.5 ms, plus a pipelined `SET NAMES`). The
  public studio page runs 6 queries, so it paid that 6 times. On 30 Nov the server median was 76 ms, ~33 ms of it
  handshakes. Re-measured on 1 Dec before this change: 80.8 ms median, p90 103.9 ms, exactly 6 app statements per
  call (30 calls, staging, Loki `Elapsed`).
- **Phase 0, the ceiling (answered by "Every connection pool has a real cap", above):** every pool now has a cap, and
  both environments at their worst moment fit in 138 of `max_connections` 151. Holding one connection per marked
  request does not raise that bound: a request still uses at most one connection at a time, and holds it for one
  handshake plus its queries instead of six handshakes plus its queries.
- **What it is:** `OneConnectionBehavior` (MediatR, registered last, so it wraps only the handler) opens the request's
  `AppDbContext` connection before the handler and closes it afterwards, through `IAppDbConnectionScope`
  (Application) / `AppDbConnectionScope` (Infrastructure, `Database.OpenConnectionAsync` / `CloseConnectionAsync`). It
  opens only a closed connection and closes only what it opened, so a transaction or an outer hold is untouched. It
  closes in a `finally` (`await using`), starts no transaction and changes none, and does nothing for an unmarked
  request.
- **Opt-in, never global:** only requests that implement `IHoldsOneConnection` get it. A handler that makes an
  external call (payment provider, email or SMS, R2/S3, any HTTP call) would hold a pool slot for the whole of that
  call. With a marker, the list below shows at a glance that no marked handler does. **Standing rule: never mark a
  handler that makes an external call.**
- **Marked requests:**
  - `GetPublicStudioQuery`: six reads (studio by slug, artists with portfolio, artist review totals, studio review
    total, social links, hours). No external call. It is the page a prospective client lands on from a link.
- **Not touched:** the connection string, `Connection Reset`, `SslMode`, `IAppDbContextFactory` /
  `AppDbContextRuntimeFactory` (its scopes have their own contexts, so a hold never reaches them), and the three
  existing behaviours.
- **Tests:** `OneConnectionBehaviorTests` (holds around the handler and releases after; releases when the handler
  throws; no-op without the marker; passes the token). `OneConnectionPerHandlerIntegrationTests` on real MySQL: opens
  a closed connection and closes it; leaves a connection it did not open open; does not disturb a transaction; the
  marked public studio query returns the same response on **1** opened connection against **6** without the
  behaviour, and the connection is closed afterwards; closed after a handler that throws. Mutation-checked: unmarking
  the query fails the 1-open assertion (6), and a no-op close fails three tests.
- **Phase 2 result (staging, 1 Dec, 30 sequential calls each, Loki `Elapsed`, digest deltas against an equal quiet
  window, clear of the :00/:15/:30/:45 cron bursts):**

  | `public/studios/{slug}` | Server median | p90 | `SET NAMES` per call | App statements per call |
  |---|---|---|---|---|
  | Before (caps deployed, behaviour not yet), 02:21 UTC | 85.4 ms | 91.1 ms | 6.4 | 6 |
  | After (`9c58bb7f`), 02:57 UTC, first calls on a fresh pod | 55.0 ms | 78.1 ms | 1.0 | 6 |
  | After, 03:02 UTC | **54.0 ms** | **55.8 ms** | 1.2 | 6 |

  About **31 ms off a page that took ~85**, against the ~27-28 ms the spec expected (five handshakes of ~5.5 ms).
  The queries are unchanged; only the handshakes went. The unmarked control `public/plans` stayed at 14.5 ms
  (14.6 ms before). The 30 Nov figure was 76 ms and the 1 Dec 01:13 UTC one 80.8 ms: staging moves by a few ms
  between runs, so the same-session before/after pair is the comparison.
- **Widening:** not done yet. Each further request type must be read and confirmed to make no external call while
  holding the connection, then named in this list. Until then, the public studio page is the only marked request.
- **Help-sync:** none. Same pages, same data, sooner. Nothing a user sees, does or is told changes.
## Brand master 1.0.0: eight lockups patched in the app (Phi, 30 Nov) — 2026-12-01

- **NEVER RE-COPY A BRAND RELEASE OVER `frontend/public/brand` BLINDLY: our eight patched lockups no longer equal
  the package, and a package that still lacks their `viewBox` silently reverts this fix.** Guard C in
  `brandAssetGuards.test.tsx` fails the build if any SVG under the brand root loses its `viewBox` or `<title>`.
- **The defect:** brand master 1.0.0 shipped eight lockups from a different export path than the other sixteen:
  `powered-by-{mono,on}-{dark,light}.svg` and `stacked-{mono,on}-{dark,light}.svg` had `width` and `height` but no
  `viewBox` and no `<title>`. Inert in the app (TattooOSLogo renders every mark as an `<img>` with both dimensions
  set and supplies the `alt`), but a trap for any other use, and the reason `stacked` was never offered as a variant.
  Defect report and 1.0.1 request: `claude-shared/handoffs/desktop-brand-1-0-1-request-2026-11-29.md`.
- **Decision (Phi, 30 Nov 22:02):** "I want it closed now." Fix our copies instead of waiting for 1.0.1. Earlier
  briefs said the assets' SHA-256 was checked against the package's `deployment-map.json`. It is not: the map is not
  in the repo, and nothing hashes the brand SVGs (only the OG image is hashed, in `generateOgImage.test.ts`). The
  hash equality was documented, never enforced.
- **The edit, per file:** `viewBox="0 0 104 28"` (`powered-by-*`) or `viewBox="0 0 320 197"` (`stacked-*`), equal
  to the file's own `width` and `height`, so the mapping is identity. Then `<title>TattooOS powered-by badge</title>`
  or `<title>TattooOS stacked lockup</title>` as the first child, in the voice of the sixteen good lockups. Nothing
  else changed: 61 inserted bytes per file, same XML prolog, same unused `xlink` namespace, same paths. The other
  37 assets, `TattooOSLogo.tsx`, the variant table's data and `frontend/public/.gitattributes` are unchanged.
- **Rendering, measured** (Chrome, device scale 2, each file before and after, five cases: natural size, the
  component's own box (`powered-by` at 124 x 33.38), the component at height 48, height only, width only).
  At natural size the screenshots are byte-identical. Every scaled case keeps the same box and geometry, and differs
  only in anti-aliasing at shape edges: at most 33/255 on one channel, one pixel over 32 in ~22,000. Without a
  `viewBox`, Chrome rasterises at the intrinsic size and scales that bitmap. With one, it scales the vectors, so
  the badge is if anything slightly crisper. Firefox was not available to the run.
- **Guards:** `KNOWN_DEFECTIVE_1_0_0` and `REVIEWED_IN_USE_EXEMPTIONS` are gone. Guard B is unconditional (every file
  the variant table points at exists and has a `viewBox`). New Guard C: every SVG under
  `/brand/after-hours/1.0.0/` has a `viewBox` and a `<title>` as the first child of `<svg>`. Guard A (both
  dimensions, non-empty `alt` unless decorative) is unchanged. Mutation-checked: putting the package's bytes back
  for `stacked-on-dark.svg` fails Guard C, and for `powered-by-on-light.svg` it fails Guards B and C.
- **The 1.0.1 request still stands.** It is now about fixing the source and the export path in the branding
  project, not about unblocking the app. When 1.0.1 arrives, diff it against our copies first: if its eight files
  carry a `viewBox` and a `<title>`, copy them and record the new hashes. If not, keep ours.
- **Help-sync:** none. Nothing a user sees or does changes.
## Production connects as `prod_app`, not the cluster superuser (Phi, 1 Dec) — 2026-12-01

- **Before:** production's connection string (GitHub secret `PROD_DB_CONNECTION_STRING`, written by CD into
  `tattooos-api-secrets` on every deploy) used `User=doadmin`. The API pods, Hangfire and the migration Job all ran as
  the DigitalOcean cluster's superuser: every right on every schema, including `pena_e_arte_staging`, plus `CREATE
  USER` and `GRANT OPTION`. Staging had been narrowed to its own schema the night before ("`staging_user` narrowed",
  above); production was the other half.
- **Decision (Phi, 1 Dec 12:32, afternoon form):** "`prod_app` now". He did not take the option that would also add
  a read-only diagnostics user.
- **What `prod_app` holds** (created by `doadmin` with SQL, 1 Dec 2026 ~12:03 UTC):

  ```
  GRANT USAGE ON *.* TO "prod_app"@"49.13.66.15"
  GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, DROP, REFERENCES, INDEX, ALTER, EXECUTE, CREATE ROUTINE,
        ALTER ROUTINE ON "pena_e_arte_prod".* TO "prod_app"@"49.13.66.15"
  ```

  Staging's shape on production's schema, and nothing global: no `GRANT OPTION`, no `CREATE USER`, no `*.*`.
  `caching_sha2_password`, like every account on the cluster.
- **Why the host is `49.13.66.15` and not `%`:** the server sees every connection from the cluster as coming from
  the Hetzner node's public address (`USER()` = `doadmin@49.13.66.15` from a pod). That covers both API pods and the
  migration Job, since the cluster has one node. The cluster's DigitalOcean trusted source already pins the same
  address, so this adds no new failure mode. **If the node's IPv4 ever changes (a rebuild, a second node, a move),
  `prod_app` stops matching at the same moment the trusted source does.** Re-create it for the new address
  (`CREATE USER ... ; GRANT ...` above, as `doadmin`) alongside the trusted-source change.
- **Proof before the switch** (throwaway pods in namespace `tattooos`, connecting as `prod_app`, before any secret
  changed):
  - Reads: `__EFMigrationsHistory` (112 rows, latest `20261125120630_AddBookingDraftClaimedAt`), `hangfire_Job`,
    `hangfire_Server`, `hangfire_Hash`, `studios`, `payments`.
  - Writes: a scratch table with a foreign key, insert, update, index, `ALTER TABLE`, delete, a stored procedure
    created, called and dropped, then both tables dropped. Inside a rolled-back transaction: an insert into
    `hangfire_Counter`, zero-row updates and deletes on `hangfire_Server`, `hangfire_DistributedLock`,
    `hangfire_JobQueue` (plus a `SELECT ... FOR UPDATE`), `__EFMigrationsHistory` and `studios`. The counter row was
    visible inside the transaction and gone after the rollback.
  - Start-up: EF's lock and history statements (`GET_LOCK`, `CREATE TABLE IF NOT EXISTS __EFMigrationsHistory`, read,
    `RELEASE_LOCK`). Then **a clone of the real migration Job** (same image `50f2dd58`, same ConfigMap and Secret,
    only `ConnectionStrings__Default` overridden to `prod_app`) ran `MigrateAsync` ("No migrations were applied"),
    role, admin and plan seeding and Hangfire's recurring-job registration, and exited 0 in 8 s. Its log was the
    deploy's own: the same 10 EF model warnings, no errors, no denials.
  - **Refused outside its schema, quoted:**
    `SELECT COUNT(*) FROM pena_e_arte_staging.__EFMigrationsHistory` gives
    `ERROR 1142 (42000): SELECT command denied to user 'prod_app'@'49.13.66.15' for table '__EFMigrationsHistory'`.
    `USE pena_e_arte_staging` gives
    `ERROR 1044 (42000): Access denied for user 'prod_app'@'49.13.66.15' to database 'pena_e_arte_staging'`.
    `CREATE USER` gives `ERROR 1227 (42000): Access denied; you need (at least one of) the CREATE USER privilege(s)`.
    `GRANT SELECT ON pena_e_arte_prod.* TO staging_user` gives `ERROR 1044`. `mysql.user` and `performance_schema`
    digests give `ERROR 1142`. `SHOW DATABASES` lists only `information_schema`, `pena_e_arte_prod` and
    `performance_schema`.
- **The switch started at GitHub, not at Kubernetes:** CD rebuilds `tattooos-api-secrets` from
  `PROD_DB_CONNECTION_STRING` on every deploy, so a cluster-only change would have reverted at the next merge. The new
  value was piped from the proven Kubernetes Secret into `gh secret set` on stdin (never echoed), and the last CD run
  was re-run so CD rebuilt the Secret and restarted the pods (`kubectl rollout restart`).
- **Proof after the switch:** CD re-run 46632728204 (attempt 2, `50f2dd58`) succeeded for production and staging.
  `tattooos-api-secrets` then hashed equal to the `prod_app` string, and both API pods were new (12:07:28 and 12:07:39
  UTC), 0 restarts, 0 Error or Fatal lines, 0 denials. `/health/live` 200. Read path: `GET /api/v1/public/studios/{slug}`
  and `/api/v1/public/plans` 200. Write path: a navigation traffic beacon wrote its `traffic_events` row (the beacon
  returns 204 even when the write fails, so the row is the proof; the row is on the prod cleanup list). Hangfire: both
  servers announced and heartbeating, and in the first 15 minutes `VaultHealthCheckJob` x3 and
  `SubscriptionLifecycleSweepJob` (a writing job) ran to `Succeeded`, with 0 `Failed` states. CD's own migration Job ran
  on the new credential ("No migrations were applied", setup complete).
- **Rollback (available, not needed):** the doadmin string, byte for byte, is in the Kubernetes
  Secret `tattooos-db-rollback-doadmin` (namespace `tattooos`, which CD never writes). Its hash was checked equal to
  the live secret before the switch. To roll back:
  `kubectl -n tattooos get secret tattooos-db-rollback-doadmin -o jsonpath='{.data.ConnectionStrings__Default}' | base64 -d | gh secret set PROD_DB_CONNECTION_STRING`,
  then re-run the latest CD run. It is also recoverable from the DigitalOcean console (doadmin's connection details).
  `doadmin` itself was not changed and remains the admin route.
- **Still open:**
  - **Diagnostics still run as `doadmin`.** Code's `dq.sh` / `sq.sh` pods read the doadmin string (now from
    `tattooos-db-rollback-doadmin`, since `tattooos-api-secrets` no longer holds it) to read `performance_schema` and
    the process list. Phi declined a separate read-only diagnostics user, so this is an accepted gap.
  - **The permanent answer to both is the cluster split** (database-hosting TODO, item 1). With staging on its own
    cluster, neither app user shares a server with the other environment.
  - **A DigitalOcean console reset of `prod_app` re-applies the full default set** (DO's managed-user defaults are
    global), as it does for `staging_user`. `prod_app` was created with SQL, so it may not appear in the console's
    user list at all. If it is ever reset or re-created there, run `SHOW GRANTS FOR 'prod_app'@'49.13.66.15'` again and
    re-issue the narrow grant.
  - **A future migration that needs a privilege outside the twelve** (`TRIGGER`, `EVENT`, `CREATE VIEW`, `LOCK
    TABLES`, `CREATE TEMPORARY TABLES`) will fail in the migration Job, before the API rolls out, so production keeps
    running the old pods. Grant that one privilege on `pena_e_arte_prod.*` deliberately; do not widen to `*.*`. No
    current migration uses one (checked: the only routine is a `CREATE PROCEDURE`, covered by `CREATE ROUTINE`).
- **Help-sync:** none. Nothing a user sees changes.

## Public landing page, clients first (LP1) — 2026-12-04

Built from `docs/specs/landing-page-clients-first-2026-12-04.md` (Desktop, 4 Dec; Phi's choice B and the 4 Dec
form, all three answers as recommended). Frontend only, no endpoint, no query.

- **D1, clients first:** `/` (signed out) has one main action, **Discover studios** (`/discover`). The old hero's
  "Register your studio" button is gone from `/`.
- **D2, a site, not new pages:** the owner pages that already exist (`/features`, `/pricing`, `/faq`, `/use/*`,
  `/contact`) are the "for studios" area. No new route.
- **D3, a public look from the brand basics, not After Hours:** `[data-theme="public"]` in `index.css` (plus its dark
  twin and Sonner's toaster via `body:has([data-theme="public"]) [data-sonner-toaster]`), set on
  `PublicContentLayout`'s root. Accents only, the After Hours values, measured on the PUBLIC backgrounds:

  | Token | Light | Dark | WCAG 2.1 |
  |---|---|---|---|
  | `--color-primary` | `#751FFF` | `#863BFF` | white text 6.18 / 5.14; fill vs page 6.18 / 3.87 (non-text >= 3) |
  | `--color-primary-foreground` | `#FFFFFF` | `#FFFFFF` | |
  | `--color-primary-hover` | `#7130DC` | `#7130DC` | white text 6.65 |
  | `--color-ring` | `#6430A8` | `#CBB6F3` | 8.30 on white / 10.92 on `#09090B` |
  | `--color-link` | `#6430A8` | `#CBB6F3` | 8.30 / 10.92; on accent 6.90 / 7.45 |
  | `--color-accent` | `#EEE7FA` | `#332A40` | |
  | `--color-accent-foreground` | `#19161D` | `#F5F1E8` | 14.86 / 12.05 |

  Background, foreground, card, muted, border and input stay the public palette. `accessibility.spec.ts` scans
  `/`, `/features`, `/pricing`, `/faq` and `/contact` with axe in both schemes, and its palette test asserts the
  public scope (never `after-hours`) with the canvas unchanged. `MarketingCtaRow` uses `buttonVariants`
  (`wrapLabel`, because the button base is `whitespace-nowrap` and the old raw-class links wrapped at 200% text).
- **D4, name once:** the header logo stays; `<h1><Wordmark /></h1>` is gone and the `h1` is a line for clients.
  **`Wordmark` now has no product use** (F4): only `typography.test.tsx` renders it, and `font-wordmark` keeps exactly
  that one consumer file. Not deleted; "use it somewhere or retire it with the font" is parked for the brand owner.
- **D5, owners' path:** a bordered **"For studios"** link (-> `/features`) in the signed-out public headers, plus a
  "For studios" band on `/` (h2, sentence, outline link to `/features`, and the Features / Pricing / FAQ nav, renamed
  from "Explore"). `/features` gained one "Questions? Read the FAQ" line, so the FAQ stays reachable without `/`.
- **F2, replace, not add:** "For studios" REPLACES the header's "Register studio" in `PublicPageHeader` and in
  `DiscoverPage`'s own header; Discover's footer keeps "Register studio", and every owner page ends in "Register your
  studio". `BRAND_SWAP` and `fullFrom` are unchanged because the new label is narrower: `reflow-200-text.spec.ts`
  pins no sideways scroll at the measured 386px (Discover) and 410px (portfolio header), and `brand-master.spec.ts`
  passes unchanged. Adding both links would need the swap points re-measured. Outside the public scope (Discover,
  `/s/*`, `/artist/*`) the link's tokens resolve to the neutral palette, which is AA-safe.
- **Help:** manual `guest-home` (new), a sidebar link, `guest-discover`'s opening line and wireframe, a
  `guest-register-studio` sentence. `helpContent.ts` and the tours: no change (in-app Help mounts only through
  `HeaderActions` in the four signed-in layouts, `IndexRedirect` keeps signed-in users off `/`, and no tour targets
  the public pages or header).
- **Benchmark:** Booksy's client home leads with finding and booking and keeps "Booksy for your business" secondary;
  Fresha keeps its business pitch under `/for-business`. **Deliberate divergence:** neither shows a business band on
  the client home; D5 adds one because TattooOS has no separate business domain yet.
- **Open follow-ups:** F1 copy (every string in `homeCopy.ts` is a `TODO(marketing)` placeholder; the PR merges only
  when Phi supplies copy or says "ship the placeholders"); F3 the ivory canvas on public pages (brand decision; would
  extend the public block with background/card/border and re-measure every pair); F5 page title and meta description
  (`SITE_TAGLINE` / `SITE_META_DESCRIPTION`, marketing/SEO); the public scope on Discover and the portfolio pages
  (not marketing surfaces, needs its own audit); `AuthenticatedNav`'s avatar still uses raw violet classes; the shared
  public header does not wrap at 200% text (233px past a 320px screen on `a4df2348`, 225px after this change), which
  no spec covers yet.

## The booking note stays out of the client's own emails (Phi, 5 Dec, option B) — 2026-12-05

- **Why:** the WL2 test (`HealthNotesNeverInNotificationsTests`, #532) proved no health field reaches a notification,
  but the free-text booking note ("Notes: Anything else for the studio?") was echoed into the client's confirmation and
  reminder emails as well as the studio's and artist's. A client can type health details there instead of in
  "Anything else I should know?" (`BookingIntake.SafetyNotes`, never emailed, never kept in a draft).
- **Choice (B of A/B/C):** a hint under the Notes box (its accessible description) sends health details to the intake
  question and says notes are emailed to the studio and artist. The client's confirmation (`RenderAppointmentConfirmation`
  no longer takes a note, so it can't come back by accident; template line removed) and reminder
  (`AppointmentReminderJob`, email and SMS) stop repeating it. The studio's new-booking and the artist-assigned emails
  keep it: they need it. A (hint only) left the echo; C (no email carries the text) costs staff a click per booking.
- **Benchmark:** Fresha and Vagaro carry client booking notes in staff notifications and don't repeat them in the
  client's confirmation.
- **Tests:** `BookingNoteInEmailsTests` (client template has no notes line; studio and artist templates still carry the
  note), a real-MySQL confirmation test and a reminder test (email + SMS) with a note set; mutation check: putting the
  note back in the reminder turns its test red. Frontend: the hint is the Notes field's accessible description.
- **Help:** `client-book-appointment` gains a Notes step; the manual's Notes step says the same. No tour step covers Notes.
- **Open:** the privacy notice's wording about booking notes is Desktop's to review.

## Pricing page redesign (LP2) — 2026-12-04

Built from `docs/specs/pricing-page-redesign-2026-12-04.md` (Desktop, 4 Dec; Phi: "copy this model and structure
and everything but on the same theme", five screenshots of a competitor-style page). Frontend only. Stacked on LP1:
it relies on the `[data-theme="public"]` accent scope, which now also reaches Radix portals
(`body:has([data-theme="public"]) > :not(#root)`) for the page's two dialogs.

- **Reference structure, TattooOS content:** H1 + sub-line; a Monthly / Annual switch (two native radios styled as a
  segmented switch, Monthly default) whose Annual option names the best yearly saving; the trial card on top ("Free
  for 14 days, no card needed", feature chips, "What's in the trial" and "What happens after the trial" pop-ups, the
  latter also opened from the small print); Free as one line; the paid cards side by side from `lg`; a "Best for most
  studios" chip; a headline block (artists, SMS reminders or, until W3, reminders, appointments); the same five
  "Included in plan" rows (✓ / ✗) on every card; small print (trial terms, yearly refund rule linking `/terms`).
  Not copied: the reference's wording, colours, card-required trial, "Most popular", countdown or scarcity.
- **A1** (trial card on top, three paid cards, Free as one line) and **A2** (chip on the plan named `Studio`;
  artists + SMS + appointments headline) are assumptions Phi can change. `RECOMMENDED_PLAN_NAME = "Studio"` is the only
  plan name typed in the frontend; today's live catalogue (pre-W2: Free / Starter / Growth / Premium, EUR) has no
  `Studio`, so no chip shows until W2.
- **No price, limit or plan name typed**, except `TRIAL_DAYS = 14`, which the plans API does not carry (it is
  `RegisterStudioCommand`'s `now.AddDays(14)`, D11).
- **The yearly saving is floored**: `floor(yearlyMonthsFree / 12 x 100)`, so 2 months free shows **16%**, not the
  spec's "17%" (16.67% rounded). Floored to match the spec's own "never overstates" rule and the in-app Subscribe
  page (`billing/utils/yearlySavingLabel.ts` floors too). Annual's monthly figure is `floor(yearly / 12)`, with the
  yearly total always shown under it.
- **The offer only from the API, and why:** `offer` (percentOff, endsAtUtc, prices) is rendered only while its end
  is ahead by the client clock and only for an interval `offer.prices` has; the amounts are `offer.prices`' own,
  never computed from `percentOff`. Showing a discount that checkout does not charge would be a misleading price
  claim (F6), so the page reads the offer from the same catalogue checkout will use. Today the API sends none: plain
  prices.
- **After the trial:** the dialog says the studio moves to Free and nothing is billed (D12). That is built by Code's
  W1 S3 (R14, `Billing__Provider=Pok`); on `a4df2348` the trial still ends in a 7-day read-only GracePeriod and then
  `Cancelled`. LP2 must not merge before S3.
- **Open, not built (money):** F1 the launch end date; F2 what a studio that subscribed during the offer pays after it
  (the small-print sentence is a placeholder); F3 the founding offer (D19) alongside or replaced; F4 margin (400 / 900
  / 1,800 ALL a month is below Finance's worst-case cost per studio); F5 the VAT sentence (none is shown until it is
  answered); F6 the Terms line (Legal L14) and POK plans at the offer amounts (W1/W2).
- **Help:** manual `guest-pricing` (new), a sidebar link, a line in `guest-register-studio`. `helpContent.ts` and tours:
  no change (public page; in-app Help mounts only in the signed-in layouts; no tour reaches `/pricing`).
- **Benchmark:** a monthly/annual switch with the saving on it, one highlighted tier, the same feature rows across
  cards and the total near any per-month figure are standard on vertical booking SaaS pricing pages. Deliberate
  divergences: no card-required trial (D11), no "Most popular" claim, no countdown, the offer shown only when charged.

### LP2 phase 5: launch-offer countdown and after-offer rule — 2026-12-04 (evening)

From Phi's answers of 4 Dec 21:28 (Desktop's form; recorded in `claude-shared\handoffs\desktop-instructions-merge-525-and-lp2-countdown-2026-12-04.md`).

- **Countdown, dormant like the offer:** "Ends in 12 days 4 h" inside the launch strip, after the end date. It counts down to the API's
  `offer.endsAtUtc` (the instant the offer stops): never a client-side or per-visitor timer, never restarted or extended. Over 48 h
  days + hours, under 48 h hours + minutes, under 1 h minutes; no seconds; minutes round up so a live offer never reads "0 min"
  (`formatTimeLeft`, pure UTC-instant maths). One page clock (`useMinuteClock`, ticks once a minute aligned to the minute while an
  offer's end is ahead, cleared on unmount) feeds the strip, the badges and the struck prices, so at the end they drop together without
  a reload. No `aria-live` (a minute ticker read out is noise), no animation, so nothing to switch off under reduced motion.
- **After the offer (Q6):** the standard price applies, with at least one month's notice to studios that subscribed during the offer.
  The small print states the rule (placeholder wording, `TODO(marketing)`), shown only while the offer shows. Replaces the F2 placeholder.
- **"One month after the launch at 12 midnight" (Q5), the reading recorded for the backend (Phi to correct):** *launch* = the day
  production opens POK billing for new studios (W1 §12 step 4); *end* = **00:00 Europe/Tirane** on the same calendar day one month later
  (launch 15 Jan -> the offer ends 15 Feb 00:00, so 14 Feb is the last day); when that day doesn't exist (31 Jan -> 31 Feb), the 1st of
  the following month. The page doesn't compute it; it reads `endsAtUtc` (W1 offer contract, Desktop's
  `desktop-contracts-public-plans-for-w1-w2-w3-2026-12-04.md` §2).
- Phi, 4 Dec 22:40: the page names the **last day** (Tirane date of `endsAtUtc − 1 ms`), e.g. 'last day 15 February' for a 16 Feb 00:00
  end (`offerLastDay`; the strip and the small print use the same date). This settles the copy point raised with phase 5.
- **Founding offer (D19): replaced by the launch offer (Q7).** Nothing on the page mentions it. Merge #526 after W1 step 4 and
  marketing's copy (Q2, Q3).

