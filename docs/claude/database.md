# Database Instructions — MySQL 8.4 + EF Core 10

> Load this file when working on entities, migrations, DbContext,
> or anything in `Pena_e_Arte.Infrastructure/Persistence/`.

---

## DbContext Setup

The example below is the full expected DbSet list. Add a DbSet and query filter
for every new tenant-scoped entity. Admin-level entities (Plan, Subscription, Studio)
are NOT query-filtered.

```csharp
// Infrastructure/Persistence/AppDbContext.cs
public class AppDbContext(
    DbContextOptions<AppDbContext> options,
    ICurrentTenant tenant) : DbContext(options)
{
    // --- Tenant-scoped ---
    public DbSet<Appointment>    Appointments    => Set<Appointment>();
    public DbSet<DepositRule>    DepositRules    => Set<DepositRule>();
    public DbSet<Client>         Clients         => Set<Client>();
    public DbSet<ClientProfile>  ClientProfiles  => Set<ClientProfile>();
    public DbSet<TattooRecord>   TattooRecords   => Set<TattooRecord>();
    public DbSet<Artist>         Artists         => Set<Artist>();
    public DbSet<Design>         Designs         => Set<Design>();
    public DbSet<DesignRevision> DesignRevisions => Set<DesignRevision>();
    public DbSet<DesignApproval> DesignApprovals => Set<DesignApproval>();
    public DbSet<Payment>        Payments        => Set<Payment>();
    public DbSet<SessionSplit>   SessionSplits   => Set<SessionSplit>();
    public DbSet<IntakeForm>     IntakeForms     => Set<IntakeForm>();
    public DbSet<ConsentForm>    ConsentForms    => Set<ConsentForm>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    // --- Admin-level (no tenant filter) ---
    public DbSet<Studio>       Studios       => Set<Studio>();
    public DbSet<Plan>         Plans         => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Tenant-scoped query filters
        builder.Entity<Appointment>()   .HasQueryFilter(a => a.StudioId == tenant.StudioId);
        builder.Entity<DepositRule>()   .HasQueryFilter(d => d.StudioId == tenant.StudioId);
        builder.Entity<Client>()        .HasQueryFilter(c => c.StudioId == tenant.StudioId);
        builder.Entity<ClientProfile>() .HasQueryFilter(c => c.StudioId == tenant.StudioId);
        builder.Entity<TattooRecord>()  .HasQueryFilter(t => t.StudioId == tenant.StudioId);
        builder.Entity<Artist>()        .HasQueryFilter(a => a.StudioId == tenant.StudioId);
        builder.Entity<Design>()        .HasQueryFilter(d => d.StudioId == tenant.StudioId);
        builder.Entity<DesignRevision>().HasQueryFilter(d => d.StudioId == tenant.StudioId);
        builder.Entity<DesignApproval>().HasQueryFilter(d => d.StudioId == tenant.StudioId);
        builder.Entity<Payment>()       .HasQueryFilter(p => p.StudioId == tenant.StudioId);
        builder.Entity<SessionSplit>()  .HasQueryFilter(s => s.StudioId == tenant.StudioId);
        builder.Entity<IntakeForm>()    .HasQueryFilter(i => i.StudioId == tenant.StudioId);
        builder.Entity<ConsentForm>()   .HasQueryFilter(c => c.StudioId == tenant.StudioId);
        builder.Entity<NotificationLog>().HasQueryFilter(n => n.StudioId == tenant.StudioId);

        // Admin-level — NOT filtered
        // Studio, Plan, Subscription: IgnoreQueryFilters() not needed, no filter applied
    }
}
```

### Server version: declared once (2026-11-18)

Every `UseMySql(...)` call, in production and in tests alike, passes
`DatabaseServerVersion.MySql` (`Infrastructure/Persistence/DatabaseServerVersion.cs`). Never write a
`new MySqlServerVersion(...)` literal anywhere else. Pomelo generates different SQL for different
declared versions: a correlated subquery becomes a LATERAL join from 8.0.14 and can't be translated
below that. Before this rule, production declared 8.4.0 twice, and the integration tests declared
8.0.0 in 31 files and 8.4.0 in 5. The suite could not run the POK credential query that runs on every
card payment, and nobody saw it.

The constant must match the servers the repo runs against: `docker-compose.yml` and
`.github/workflows/ci.yml` both use `mysql:8.4`. Raising the constant lets EF emit SQL an older server
can't run. LATERAL needs 8.0.14 and `CAST(... AS DOUBLE)` needs 8.0.17, so run local integration tests
on compose's 8.4 server: a different local server is a third version nobody declares.

---

## Studio Entity Fields

All fields the Studio entity must carry (scattered across architecture.md — consolidated here):

```csharp
public class Studio  // NOT a TenantEntity — admin-owned
{
    public Guid     Id               { get; init; } = Guid.NewGuid();
    public string   Name             { get; set; }
    public string   Slug             { get; set; }  // url-safe unique identifier
    public string   City             { get; set; }
    public string?  Nipt             { get; set; }  // business tax ID (NUIS) — nullable for backfill, not an auth factor
    public string?  AddressLine1     { get; set; }  // street address — nullable for backfill, required for new registrations (app-layer)
    public string?  AddressLine2     { get; set; }  // suite/unit/floor — always optional
    public string?  PostalCode       { get; set; }  // always optional
    public double   Latitude         { get; set; }
    public double   Longitude        { get; set; }
    public string   CountryCode      { get; set; }  // ISO 3166-1 alpha-2, upper-case (2026-09-27)
    public string   Currency         { get; set; }  // ISO 4217, upper-case — every price/payment in this studio (2026-09-27)
    public bool     IsActive         { get; set; }  // gates tenant access entirely
    public bool     IsSolo           { get; set; }  // auto-provisioned solo-artist studio (never set elsewhere)
    public bool     IsPublished      { get; set; }  // gates studio-directory listing only — see architecture.md
    public DateTime? ClosedAt        { get; set; }  // set when its owner accepted a StudioJoinInvite to join elsewhere
    public DateTime TrialExpiresAt   { get; set; }  // CreatedAt + 14 days
    public DateTime CreatedAt        { get; init; } = DateTime.UtcNow;
}
```

---

## What Was Sent About an Unpaid Cash Plan (CASH-PLANS, 2026-12-24)

Three nullable `datetime(6)` columns on `subscriptions` (migration `AddCashPlanNoticeColumns`), written only by
`UnpaidCashPlanSteps` and emptied only by `SetDunningExclusionCommand`:

| Column | Holds |
|---|---|
| `CashNoticeFor` | The `CurrentPeriodEnd` the first email was sent for. Another value than the row's own means: not sent for this month |
| `CashNoticeAt` | When that email was accepted. The seven days start here. Null while it is being sent |
| `CashReminderFor` | The `CurrentPeriodEnd` the reminder was sent for. While the first email is being sent, the time of that claim: it lapses after an hour, so a run that died is picked up |

Compare them with the row's period end through `UnpaidCashPlan`, never on their own: a recorded payment moves the period
end and leaves them as they are.

---

## When a Support Request Was Last Emailed About (SUPPORT-ASSISTANT 15.1, 2026-12-24)

Two nullable `datetime(6)` columns on `FeedbackReports` (migration `AddSupportEmailTimes`). They only space the emails:

| Column | Holds |
|---|---|
| `SupportEmailedAt` | When the TattooOS team was last emailed: about the request itself, then about the requester's replies |
| `RequesterEmailedAt` | When the requester was last emailed about a reply |

`SupportReplyEmailJob` claims them with one conditional UPDATE. They say nothing about what was read.

---

## When a Support Request's Pictures Are Gone (SUPPORT-REQUEST-RETENTION, 2026-12-25)

`FeedbackReports.RemovedPictureCount`, an `int` that starts at 0 (migration `AddRemovedPictureCount`). `RetentionPurgeJob` deletes the
files 12 months after the request was closed, empties `AttachmentUrls` and writes here how many there were. The readers show the
number. An empty list with 0 means that nobody ever sent a picture.

## Who Sent a Support Request, and Who Reads It (SUPPORT-ASSISTANT 17.1, 2026-12-24)

Migration `ExtendSupportRequests` on `FeedbackReports`. It only adds; an existing row keeps its meaning through the defaults.

| Column | Holds |
|---|---|
| `StudioId`, `SubmitterUserId` | May be empty now: someone without a studio, and a visitor (who has neither). `StudioName` is then "TattooOS" |
| `GuestEmail` | Where a visitor's answer goes. Null for everyone with an account |
| `Category`, `RoutedTo`, `Source` | Text, not numbers. Defaults `Other`, `PlatformAdmin`, `Form` |
| `AboutStudioOwner` | They ticked "This is about the studio owner" |
| `AssignedToUserId` | The admin who takes care of it (17.2) |
| `SupportConversationId` | The chat it comes from. No foreign key: a chat is deleted after 7 days, the request stays |
| `RequesterReadAt` | When the requester last had the thread on their screen. An answer that is newer is a new one |

There is no tenant filter on this table. Read a person's own rows through `SupportRequestReads.Mine`, a studio's through
`StudioSupportRequests.SentToStudio`, and check one row with `FeedbackReport.IsAccessibleBy`.

**Who read a chat (17.2).** `support_admin_access_logs` (migration `AddSupportAdminAccessLog`) has one row each time an admin
read the text of the chat behind a request: request, admin, reason, time. It goes with the request (cascade). No tenant filter:
the reason and the admin are read by nobody in the app, and a request's sender and its studio's owner only ever get the times.

**Pictures (17.3).** `support_screenshots` (migration `AddSupportScreenshots`): one row for each picture added in the Help window,
owned by a user or by a visitor's session (`GuestSessionHash`), like a chat, so there is no tenant filter: read it only through
`SupportScreenshots`. `UsedInChatAt` and `SentToPersonAt` say that it was used; each can happen once. The row is the only thing that
knows where the file is, so the file goes first and the row after it. A message names its picture by id in `support_messages.ScreenshotKey`, without a
foreign key.

---

## Stripe Columns Dropped (W9-COL, 2026-12-09)

Stripe billing went in W9. The nine Stripe columns it left behind are gone, in two steps, so no pod ever ran against a
schema it did not expect. None of these exists any more, in the model or the database:

| Dropped column | Was |
|---|---|
| `studios.StripeCustomerId` | `Studio.StripeCustomerId` |
| `subscriptions.StripeSubscriptionId` (+ index `ix_subscriptions_stripe_id`) | `Subscription.StripeSubscriptionId` |
| `subscriptions.RecurringDiscountPercent` | `Subscription.RecurringDiscountPercent` |
| `plan_prices.StripePriceId` | `PlanPrice.StripePriceId` |
| `referral_redemptions.ReferrerRewardCouponId` | `ReferralRedemption.ReferrerRewardCouponId` |
| `subscription_invoice_payments.StripeInvoiceId` (+ unique index `ix_subscription_invoice_payments_stripe_invoice_id`) | `SubscriptionInvoicePayment.StripeInvoiceId` |
| `subscription_invoice_payments.StripePaymentIntentId` | `SubscriptionInvoicePayment.StripePaymentIntentId` |
| `subscription_refunds.StripeRefundId` | `SubscriptionRefund.StripeRefundId` |
| `subscription_refunds.StripeInvoiceId` | `SubscriptionRefund.StripeInvoiceId` |

- **Step 3a (`RemoveStripeColumnsFromModel`):** the properties and their configuration are gone, so EF neither reads
  nor writes the columns. The columns and indexes stay in the database. The migration only makes
  `subscription_refunds.StripeInvoiceId` nullable: it was `NOT NULL` with no default, and an INSERT that omits it is
  refused in strict mode. The other eight were already nullable. `StripeColumnsOutOfModelMigrationTests` runs the new
  model against that schema.
- **Step 3b (`DropStripeColumns`):** drops the two indexes and the nine columns. Merged only after 3a was deployed and
  verified, so no running pod mapped them. Its `Down` re-creates the nine columns nullable and empty, with their old
  types and both indexes (the invoice one still unique).
- **Kept:** `subscription_revenue_events.StripeEventId` (the revenue ledger's duplicate check; a rename would break pods
  mid-rollout) and `Payment.ProviderReference`.

### Decisions Log

| Decision | Detail |
|---|---|
| Drop the nine Stripe columns (2026-12-09, PR #606) | Phi's go of 9 Dec (form answer 4). Counted read-only first: production had 1 studio and 1 subscription, and all nine columns were empty (0 non-empty values on test and on real studios; `RecurringDiscountPercent` null everywhere). Recovery: `DropStripeColumns`' `Down` restores the columns empty; the values come back only from DigitalOcean's backups, which is why the counts were read before the drop. |

---

## Period-End Charge Retries and the Step-Up's End Request (#596, 2026-12-09)

One additive migration, `AddPokPeriodEndChargeRetriesAndStepUpEndRequest`. Both tables are platform scope (StudioId
column, no tenant query filter), so nothing here needs `IgnoreQueryFilters()`.

| Table.column | Type | Meaning |
|---|---|---|
| `pok_period_end_charges.PlanKeptAt` | datetime, null | When the studio was kept on its plan at the period end, waiting for the charge (#596 (a)). |
| `pok_period_end_charges.FailedAt` | datetime, null | When the charge failed; the retry days 1, 3 and 7 count from here (#596 (b)). |
| `pok_period_end_charges.RetryCount` | int, not null, default 0 | Retry steps done (0 to 3). |
| `pok_period_end_charges.NextRetryAt` | datetime, null | When the job next looks at a `Retrying` row (a step day, or 5 minutes after an attempt to read it). |
| `launch_offer_step_ups.EndRequestedAt` | datetime, null | Committed just before POK is asked to end the offer subscription, so POK's later flag is read as the step-up if the save after POK's answer failed (#596 (e)). |

`pok_period_end_charges.Status` (varchar(20), the enum name) gains the value `Retrying`; no column change. The job's
due query (`Status = 'Scheduled' AND DueAt <= now`, or `Status = 'Retrying' AND NextRetryAt <= now`) uses the existing
`(Status, DueAt)` index for its first half; the second half reads few rows (only open retries) and needs no index.

---

## Money Columns (Studio Currency, 2026-09-27)

Every studio prices and charges in exactly one currency (`Studio.Currency`), defaulted from
`Studio.CountryCode` via .NET's `RegionInfo` at registration, owner-changeable until the studio's
first `Payment`, `GiftCard`, `PackagePurchase`, or `BoothRentCharge` row exists (`StudioCurrencyLock`
— IgnoreQueryFilters usage #54).

- **Money records keep their own `Currency` column** — `Payment`, `GiftCard`, `PackagePurchase`,
  `BoothRentCharge` — snapshotted from `Studio.Currency` at creation and never recomputed. This is
  deliberate: if a studio's currency is ever changed later, a historical record must not silently
  change what it meant.
- **Price *settings* carry no currency column at all** — `Service.Price`/`DepositAmount`,
  `DepositRule.AmountFixed`, `PromoCode.AmountFixed`, `Package.Price`, `BoothRentSchedule.AmountFixed`,
  `Artist.HourlyRate`, `StudioJoinInvite.HourlyRate`, `Appointment.DepositAmount` — they're always
  read in the studio's *current* `Currency`. Safe only because the currency locks once real money
  moves.
- **Flow A money columns are `decimal(18,4)`** (widened from `decimal(10,2)` in the same migration
  that added `Studio.Currency`) — 4 decimal places accommodates every ISO 4217 currency's minor
  unit (0 for JPY, 2 for most, 3 for KWD/BHD/OMR), rounded with `CurrencyCatalog.Round`
  (`MidpointRounding.AwayFromZero`) at every write boundary, not a fixed 2.
- **Flow B (platform subscription billing: `PlanPrice.Price`, Stripe amounts) stays
  `decimal(10,2)`** — untouched by this migration. Flow B is fixed-currency (EUR,
  `MrrRules.PlatformCurrency`), out of scope for per-studio currency and not part of this change.
- All studios that existed before this migration were backfilled to `Currency = "EUR"` (not the
  backend's old hardcoded `"ALL"`), because every studio's prices were always shown in `€` on the
  frontend pre-migration — see `docs/payments/runbook-studio-currency-migration-2026-09-27.md` for
  the exact backfill SQL and `docs/claude/architecture.md`'s Decisions Log for the full rationale.

---

## Artist Pay Model Columns (A07a, 2026-11-11)

- `studios.DefaultPayArrangement` varchar(32), stored as the `ArtistPayArrangement` name, default `Commission`.
- `studios.DefaultCommissionRate` and `artists.CommissionRate` are `decimal(5,2)` **percentages to the artist**
  (60.00 = 60%, 0-100). `Artist.CommissionRate` was documented as a percent before A07a and its column is
  `decimal(5,2)`, so it stays a percent rather than becoming a fraction (a fraction in that column could only
  hold whole percents). Both are null by default and never seeded: null means the share is unknown.
- `studios.DefaultFlatFeePerSession` and `artists.FlatFeePerSession` are `decimal(18,4)` in the studio currency
  (price settings, no currency column).
- `artists.PayArrangement` varchar(32), null = use the studio default. `studios.PayModelReviewedAt` has the same
  semantics as `HoursReviewedAt`; it was backfilled to null for every studio.

## Booking Page Shared (OWNER-DASHBOARD, 2026-12-21)

- `studios.BookingPageSharedAt` datetime(6), nullable, no default, no backfill (migration
  `AddStudioBookingPageSharedAt`; `Down` drops it). Null = the setup checklist's "Share your booking page" step is
  to do. Set once, by `POST /studios/me/booking-page-shared`, when the owner first copies the link, downloads the
  QR code or presses Done; never moved afterwards. Safe with the previous code running: nothing else reads it.

---

## Messages (MESSAGES-REST, 2026-12-22)

- `conversation_states` (migration `AddConversationStatesAndClientMessageId`): what one person did with one
  conversation in their own list. `MarkedUnreadAt`, `ClosedAt` (both nullable, no default), unique
  (`ConversationId`, `UserId`), cascade from `conversations`. No row = nothing marked. "Closed" means `ClosedAt` is set
  and no message came after it, so nothing clears it when a message arrives.
- `chat_messages.ClientMessageId` char(36), nullable: the id the sender's browser made. Unique
  (`ConversationId`, `SenderUserId`, `ClientMessageId`); MySQL lets NULLs repeat, so older rows and messages sent by an
  older page are untouched. It is what makes "Try again" store a message once.
- **Accents and case in search are the collation's** (`utf8mb4_0900_ai_ci`): `LIKE` on `chat_messages.Body` finds
  "Përmeti" for "permeti". Don't lower-case or strip in C#.
- `saved_replies` (migration `AddSavedReplies`): `Title` varchar(80), `Body` varchar(2000), `CreatedByUserId` (who may
  change it besides the owner; no foreign key, the reply stays when the person leaves). Soft-deleted, and the 50 per
  studio count live rows only.
- `client_notes` (migration `AddClientNotes`): `ClientId` (foreign key, restrict), `AuthorUserId` and `AuthorRole` (no
  foreign key: the note stays when the person leaves), `Body` varchar(2000), `EditedAt`. Index (`StudioId`, `ClientId`,
  `CreatedAt`) serves the list. Soft-deleted with the client's data, purged by `RetentionPurgeJob`. A new query on this
  table fails `ClientNotesIntegrationTests.OnlyTheseFiles_ReadTeamNotes` until it is listed there: check who can call it.
- `chat_message_photos` (migration `AddChatMessagePhotos`): `ChatMessageId` (cascade), `ConversationId`, `ImageUrl`
  varchar(2048) (private: sign it on every read), `Width`, `Height`, `Position`. `chat_messages.PhotoCount` and
  `conversations.LastMessagePhotoCount` (int, default 0) say how many were sent and don't go down when photos are
  deleted. **Never delete a row before its file:** `RetentionPurgeJob` deletes the file first, also before it removes a
  whole conversation.

---

## Client Notification Preferences: Whose Id Is `UserId` (OPT2/OPT3, 2026-12-10)

- **UserId holds a Client id for clients without an account; the pair (UserId, StudioId) is unique either way.**
  A client with an account keeps their rows under their Identity user id (`IdentityUser.Id`, `Guid.NewGuid()`); a
  client the studio added without an account keeps them under their `clients.Id` (`TenantEntity.Id`,
  `Guid.NewGuid()`). Both are random v4 Guids, so the two kinds never collide in practice
  (`ClientNotificationPreferenceOwnerIdTests`). The unique index is
  `uix_client_notification_preferences_user_studio_type_channel` (UserId, StudioId, Type, Channel).
- The column is **not renamed** on purpose: a rename would break pods still running the old code mid-deploy.
- `UpdatedAt` (datetime(6), OPT3): when the switch was last set, by the signed-in sheet or the email link. A client
  with rows under both ids (set by link before they had an account) gets the latest change; on a tie the account's
  row wins. Rows from before OPT3 carry `0001-01-01`, so the account's row wins for them, as before.
- No tenant query filter on this table (a client holds preferences for studios that aren't their active tenant):
  every read is keyed explicitly on the owner id and the studio id.
- The campaign switch is not stored here: it is `clients.MarketingOptIn` on the client's row at that studio.

---

## Lek Reference Columns and Exchange Rates (2026-10-26)

For Albanian studios that price in EUR, clients see the lek amount next to every euro amount
(`docs/specs/spec-eur-with-lek-display-2026-10-26.md`). Two pieces of schema carry it:

- **`exchange_rates`** (`ExchangeRate`) — **global, not a `TenantEntity`**: a public central-bank
  rate belongs to no studio, so there is no query filter and no `IgnoreQueryFilters()` is needed.
  One row per (BaseCurrency, QuoteCurrency, RateDate, Source), unique index
  `ix_exchange_rates_pair_date_source`; `Rate` is `decimal(18,6)` (lek per euro). Written only by
  `BankOfAlbaniaRateFetcher` (via `ExchangeRateFetchJob`), read by `ExchangeRateProvider`.
- **Five nullable reference columns** on `payments`, `gift_cards`, `package_purchases`
  (`IHasReferenceAmount`, configured once in `ReferenceAmountColumns`): `ReferenceCurrency`
  (`varchar(3)`), `ReferenceRate` (`decimal(18,6)`), `ReferenceRateDate` (`date`),
  `ReferenceRateSource` (`varchar(20)`), `ReferenceAmount` (`decimal(18,4)`, whole lek). Set by
  `IReferenceAmountSnapshotter` when the client pays and **never changed after** — only
  `ReferenceAmount.Freeze`/`Clear` write them, so capture, refund and reconciliation can't. Null
  means no reference (other studios, records from before 2026-10-26, or no rate stored yet).
- Both migrations (`AddExchangeRates`, `AddMoneyReferenceSnapshot`) are additive: a new table and
  nullable columns, no backfill.

---

## Data Protection Keys (2026-10-27)

- **`DataProtectionKeys`** (`Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey`,
  migration `AddDataProtectionKeys`) — **global, not a `TenantEntity`**: ASP.NET Core's key ring,
  shared by every API replica (`AddSharedDataProtection`, application name `TattooOS`). It signs
  Identity's password-reset, set-password and email-confirmation tokens.
- **Why it's in the database:** before this, each pod kept its own in-memory keys. A link only
  worked on the pod that issued it, and every deploy invalidated all outstanding links (production,
  27 Oct 2026). `Program.cs` refuses to start if the key repository isn't this table
  (`EnsureSharedKeyRepository`).
- **Operations:** never truncate the table and never change the application name; either one
  invalidates every outstanding link. The rows hold the key XML unencrypted at rest, so database
  access is the security boundary.

---

## Entity Configuration Pattern

Never put EF attributes on domain entities. Use `IEntityTypeConfiguration`.

```csharp
// Infrastructure/Persistence/Configurations/AppointmentConfiguration.cs
public class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("appointments");

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedOnAdd();

        builder.Property(a => a.StudioId).IsRequired();
        builder.Property(a => a.Status)
               .HasConversion<string>()
               .HasMaxLength(32);

        builder.HasIndex(a => new { a.StudioId, a.ArtistId, a.Date })
               .HasDatabaseName("ix_appointments_studio_artist_date");

        builder.HasOne(a => a.Artist)
               .WithMany(ar => ar.Appointments)
               .HasForeignKey(a => a.ArtistId)
               .OnDelete(DeleteBehavior.Restrict);
    }
}
```

### A default on an enum or yes/no column needs its sentinel

`HasDefaultValue(X)` on an enum or bool must be followed by `HasSentinel(X)` when `X` isn't the type's zero. EF leaves
a property out of the INSERT when it holds the sentinel, normally the zero, and the database then writes its default:
every booking photo marked "area" (`AreaPhoto`, the zero) was stored as `Reference` until 22 Dec 2026. The in-memory
context has no database defaults and never shows it. `DatabaseDefaultSentinelTests` reads the whole model.

---

## Naming Conventions (MySQL)

| Object | Convention | Example |
|---|---|---|
| Tables | snake_case, plural | `appointments` |
| Columns | snake_case | `studio_id`, `created_at` |
| Indexes | `ix_table_columns` | `ix_appointments_studio_artist_date` |
| FK constraints | `fk_table_reference` | `fk_appointments_artists` |
| Primary keys | `pk_table` | `pk_appointments` |

---

## Tenant Isolation Rules

**Query with filter (default — all tenant-scoped entities):**
```csharp
// Tenant filter applied automatically
var appointments = await _db.Appointments.ToListAsync(ct);
```

**Query without filter (`admin` role cross-tenant queries only):**
```csharp
// Only use IgnoreQueryFilters in AdminOnly-authorized handlers
var allAppointments = await _db.Appointments
    .IgnoreQueryFilters()
    .Where(a => a.Date >= from)
    .ToListAsync(ct);
```

Never call `IgnoreQueryFilters()` in a handler that is not behind `AdminOnly` policy,
except the following documented, narrowly-scoped exceptions:

| # | Location | Purpose | Guardrail |
|---|---|---|---|
| 3 | `PortableProfileService` | Cross-tenant client profile read | Requires `ClientProfile.AllowCrossTenantRead == true` opt-in |
| 4 | `IndustryReportJob` | Admin-level industry aggregate | No PII, admin-only consumer |
| 5 | `ClientAccountExtensions.FindClientForUserAtStudioAsync` / `FindAnyClientRecordForUserAsync` / `FindAllClientRecordsForUserAsync` / `FindClientByEmailAtStudioAsync`, and `ClientRecordLinker` (2026-12-23) | Multi-studio client "switch active studio" flow (`SwitchStudioCommand`), and fanning out right-to-erasure/export/cancel-erasure to every studio a client belongs to (2026-09-18) | Queries by the *caller's own* `UserId`, or by the account's own email at one named studio (to see whether a record is there) or, once that email is confirmed, at its own studios (to link it); never used to read another user's data, and never copies medical/`ClientProfile` data across studios |
| 6 | `StudioJoinInvites` reads in `InviteSoloArtistToJoinHandler` / `GetMyStudioJoinInvitesHandler` / `AcceptStudioJoinInviteHandler` / `DeclineStudioJoinInviteHandler` | Solo artist accepting/declining a cross-studio join invite (`docs/claude/overnight-prompt-solo-independent-artist-2026-08-26.md` Phase 6) | `StudioJoinInvite` itself carries no query filter (it isn't a `TenantEntity` — the invitee is not a member of the inviting studio's tenant until they accept); every read is additionally scoped by the *caller's own* email or the studio the caller currently owns, never an arbitrary studio id |

---

## Base Entity

All tenant-scoped entities inherit from this:

```csharp
// Domain/Entities/TenantEntity.cs
public abstract class TenantEntity
{
    public Guid      Id        { get; init; } = Guid.NewGuid();
    public Guid      StudioId  { get; set; }  // tenant key
    public DateTime  CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime  UpdatedAt { get; set; }  = DateTime.UtcNow;
}
```

---

## Migrations

Always name migrations descriptively.

```bash
# Add migration
dotnet ef migrations add AddAppointmentDepositColumn \
  --project Pena_e_Arte.Infrastructure \
  --startup-project Pena_e_Arte.API

# Apply
dotnet ef database update \
  --project Pena_e_Arte.Infrastructure \
  --startup-project Pena_e_Arte.API
```

`NoPendingModelChangesTests` (integration project, no server needed) fails when the model has changes no migration covers, for example after a bad snapshot merge between two migration PRs. Production's `MigrateAsync` throws `PendingModelChangesWarning` in that case, so without the test the first sign would be a failed deploy.

**Zero-downtime migration order for breaking changes:**
1. Add new nullable column → migrate
2. Deploy code writing to both columns
3. Backfill data
4. Deploy code reading from new column
5. Make column non-nullable → migrate
6. Remove old column in a later release

---

## Soft Deletes

Tenant data is soft-deleted, never hard-deleted (GDPR right to erasure is
handled by a separate purge pipeline, not by direct DELETE).

```csharp
// Add to TenantEntity
public DateTime? DeletedAt { get; set; }

// Add to query filters
builder.Entity<Client>().HasQueryFilter(c =>
    c.StudioId == tenant.StudioId && c.DeletedAt == null);
```

**`Client.ArchivedAt` is NOT `DeletedAt` and carries no query filter.** Added 2026-09-18 for the
non-destructive "remove client from list" action (`ArchiveClientCommand`/`RestoreClientCommand`).
EF Core applies a related entity's own global query filter even when reached via a navigation
`Include()` from an unfiltered parent — reusing `DeletedAt` for archiving would silently null out
an archived client's `Client` navigation on every past `Appointment`/`Payment`/`ConsentForm`.
`ArchivedAt` is applied only as an explicit, opt-out `Where` in `GetClientsQuery`, never as a
query filter, so every other lookup (client detail, appointment/payment/consent-form client
links) keeps resolving normally.

---

## Useful Queries

```csharp
// Check slot availability (accounts for buffer time)
var conflict = await _db.Appointments
    .Where(a =>
        a.ArtistId == artistId &&
        a.Date < requestEnd &&
        a.EndDate > requestStart &&
        a.Status != AppointmentStatus.Cancelled)
    .AnyAsync(ct);

// Paginated list — always cursor-based, never offset
var results = await _db.Appointments
    .Where(a => a.Id > lastSeenId)
    .OrderBy(a => a.Date)
    .Take(pageSize)
    .ToListAsync(ct);
```

---

## Redis Patterns

```csharp
// Appointment slot lock (prevent double-booking race condition)
var lockKey = $"slot:{studioId}:{artistId}:{date:yyyyMMddHHmm}";
var acquired = await _cache.SetAsync(lockKey, "1",
    new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30) },
    when: When.NotExists);

if (!acquired) throw new SlotAlreadyBookedException();

// Session store key convention
// session:{userId}
// ratelimit:{tenantId}:{endpoint}
// slot:{studioId}:{artistId}:{datetime}
```
