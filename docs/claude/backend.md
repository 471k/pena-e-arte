# Backend Instructions — ASP.NET Core 10

> Load this file when working on anything in `Pena_e_Arte.API`,
> `Pena_e_Arte.Application`, `Pena_e_Arte.Domain`, or
> `Pena_e_Arte.Infrastructure`.

---

## Project Layout

```
Pena_e_Arte.API/
├── Endpoints/              one static class per feature (AppointmentEndpoints.cs)
├── Middleware/             TenantMiddleware.cs, ExceptionMiddleware.cs
├── Extensions/             ServiceCollectionExtensions per concern
└── Program.cs              minimal, just wires extensions

Pena_e_Arte.Application/
├── Appointments/
│   ├── Commands/           CreateAppointmentCommand + Handler
│   ├── Queries/            GetAppointmentsQuery + Handler
│   └── Validators/         CreateAppointmentValidator (FluentValidation)
├── Clients/
├── Studios/
├── Billing/
├── Designs/
└── Notifications/

Pena_e_Arte.Domain/
├── Entities/               pure C# classes, no EF attributes here
├── Enums/                  Role.cs, AppointmentStatus.cs
├── Interfaces/             ICurrentTenant, ICurrentUser, repositories
└── Exceptions/             DomainException base + specifics

Pena_e_Arte.Infrastructure/
├── Persistence/
│   ├── AppDbContext.cs
│   ├── Configurations/     IEntityTypeConfiguration per entity
│   └── Migrations/
├── Services/
│   ├── Pok/                POK: client card deposits and platform subscriptions (Stripe billing removed in W9)
│   ├── MailKit/            email templates
│   └── *.cs                Twilio, R2, Hangfire, Identity, etc.
├── Hubs/                   SignalR hubs
├── Jobs/                   Hangfire job classes
└── Caching/                Redis wrappers

Pena_e_Arte.Contracts/
├── Requests/               input DTOs
└── Responses/              output DTOs
```

---

## Endpoint Pattern

Always use Minimal API. Group by feature. One file per feature group.

```csharp
// Endpoints/AppointmentEndpoints.cs
public static class AppointmentEndpoints
{
    public static void MapAppointmentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/appointments")
            .RequireAuthorization();

        group.MapGet("/",    GetAppointments).RequireAuthorization("ArtistAndAbove");
        group.MapPost("/",   CreateAppointment).RequireAuthorization("ClientAndAbove");
        group.MapDelete("{id}", CancelAppointment).RequireAuthorization("ArtistAndAbove");
    }

    private static async Task<IResult> CreateAppointment(
        CreateAppointmentRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        var result = await mediator.Send(new CreateAppointmentCommand(request), ct);
        return Results.Created($"/api/v1/appointments/{result.Id}", result);
    }
}
```

A paged public list that needs a total keeps its body a plain array and sends the total in `X-Total-Count`
(`GetPortfolioFeed`): the query returns `Items` and `Total`, counted after every filter and before paging, and the
endpoint sets the header. Order by a key that can't tie (end with the id), or pages can overlap.

---

## MediatR Pattern (CQRS)

One command/query per use case. Handler in the same folder.

```csharp
// Application/Appointments/Commands/CreateAppointmentCommand.cs
public record CreateAppointmentCommand(CreateAppointmentRequest Request)
    : IRequest<AppointmentResponse>;

public class CreateAppointmentHandler
    : IRequestHandler<CreateAppointmentCommand, AppointmentResponse>
{
    private readonly AppDbContext _db;
    private readonly ICurrentTenant _tenant;

    public CreateAppointmentHandler(AppDbContext db, ICurrentTenant tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<AppointmentResponse> Handle(
        CreateAppointmentCommand command, CancellationToken ct)
    {
        // business logic here
    }
}
```

**A tenant and its first user in one request:** anything that creates both follows `RegisterStudioOwnerHandler`'s order.
Check everything that can refuse, before any write; create the account with the in-memory tenant id; save the tenant; if
that save throws, delete the account with `CancellationToken.None` and rethrow; only then jobs, notifications and emails.
`RegisterSoloArtistHandler` does the same (2026-12-21).

**Owners sign up only through `/auth/register/studio-owner`; `/auth/register` and `/auth/oauth/register` are for
clients** (their validators refuse any other role with 422). Both take an optional `StudioId`: without one the account
gets no `tenant_id` claim and no `Client` record, and `switch-studio` makes the first. `/auth/oauth/register` creates an
account only when the provider says the email is confirmed (`OAuthUserInfo.EmailVerified`; 2026-12-23). `POST /api/v1/studios` was removed on 2026-12-21.

---

## FluentValidation Pattern

One validator per command/request. Registered automatically via assembly scan.

```csharp
public class CreateAppointmentValidator
    : AbstractValidator<CreateAppointmentCommand>
{
    public CreateAppointmentValidator()
    {
        RuleFor(x => x.Request.ArtistId).NotEmpty();
        RuleFor(x => x.Request.Date).GreaterThan(DateTime.UtcNow);
        RuleFor(x => x.Request.DurationMinutes).InclusiveBetween(30, 480);
    }
}
```

Register the pipeline behavior in `Program.cs` once:
```csharp
builder.Services.AddTransient(
    typeof(IPipelineBehavior<,>),
    typeof(ValidationBehavior<,>));
```

---

## RBAC Policies

Defined once in `Extensions/AuthorizationExtensions.cs`. Never redefine inline.

```csharp
options.AddPolicy("ClientAndAbove",  p => p.RequireRole("client","artist","owner","admin"));
options.AddPolicy("ArtistAndAbove",  p => p.RequireRole("artist","owner","admin"));
options.AddPolicy("OwnerOnly",       p => p.RequireRole("owner","admin"));
options.AddPolicy("AdminOnly",       p => p.RequireRole("admin"));
```

**Own clients (RUN13).** Health data (intake and consent forms, the client profile and body map) is limited further
inside `ArtistAndAbove`: an artist sees only their own clients. Use `ArtistClientAccess` (Application/Clients) for any new
health-data read or write by an artist: `OwnClientIds` to filter a list, `CanSeeAsync` before a single read, and throw
`NotFoundException` (404, never 403) when it says no.

---

## Tenant Middleware

Runs before authorization. Extracts and validates `tenant_id` from JWT claim.
Sets `ICurrentTenant` in DI scope. On the external API (`ExternalApiAccess` policy) the
claim comes from the API key: `UseApiAuthentication()` sets the key as `HttpContext.User`
before this middleware runs. Never call `UseAuthentication()` on its own in Program.cs or a
test host that maps the external API.

```csharp
// Middleware/TenantMiddleware.cs
public class TenantMiddleware
{
    public async Task InvokeAsync(HttpContext context, ICurrentTenant tenant)
    {
        var tenantId = context.User.FindFirstValue("tenant_id");
        if (tenantId is not null) tenant.SetTenant(tenantId);
        await _next(context);
    }
}
```

---

## Accounts And A Studio's Client Records

`Client.UserId` says whose account a studio's record belongs to. Two rules (2026-12-23):

- **Only `ClientRecordLinker` puts an account on a record that exists.** Call `LinkAsync` where an account's email becomes
  confirmed or a studio is added to it; `TryLinkAsync` where a failure must not undo what the request already did. The one
  exception is a record made together with its account (guest booking, sign-up at a studio that has none).
- **A handler never looks a client up by `currentUser.Email` itself.** `db.FindClientForUserAsync(currentUser, ct)` for a
  read (null: show nothing); `db.RequireClientForUserAsync(currentUser, ct)` for a write, which throws
  `EmailNotConfirmedException` (422, `EMAIL_NOT_CONFIRMED`) or `NotFoundException`. The app shows the first with
  "Send the link again" (`ConfirmEmailFirst`, or `toastIfEmailNotConfirmed` on pages that answer in toasts).

- **An email column finds a row; `EmailAddress.Same` says whether it is that person's.** The collation ignores case and
  accents, and accents make another address. `IdentityService.FindAccountAsync` does both for accounts.

A `GET` a client may read must be in one of the two lists in `StudioRecordAfterConfirmationEndpointTests`.

## Passwords And Account Emails: How Often

- **Every check of a typed password goes through `IdentityService.StartPasswordTryAsync` / `EndPasswordTryAsync`** (sign-in,
  change password, change email). `ISignInPace` counts the try *before* the password is looked at; the numbers are in
  `SignInPaceRules` (Domain). Wrong passwords never lock an account: `LockoutEnd` means "closed by erasure" only, and
  `AccessFailedCount` isn't used.
- **Every refused sign-in does the same work**: no account, no password on it and a closed account check the typed password
  against `StandInPassword`. A new reason to refuse has to do so too, and answers "Invalid credentials.".
- **An email anyone can ask for by typing an address goes through `IAuthMailPace`** (one a minute and five an hour per kind
  and recipient). `GiveBackAsync` when it couldn't be sent. A signed-out caller is never told (`ForgotPasswordHandler`); a
  signed-in one gets `MailJustSentException`.
- "Not yet" is a `TryAgainLaterException`: 429 with `code`, `retryAfterSeconds` and `Retry-After`. The app shows its sentence
  (`tryAgainLater`), and the general "Too many tries" for every other 429.
- Both use Redis and go ahead without it. Their keys hold a hash, never the address.

---

## SignalR Hubs

One hub per domain. Connections join a studio's group through the one shared `JoinStudio`, which decides the
group from the caller's role (see "Who hears a studio's events" in `architecture.md`): the owner gets every
payload, the studio's artists get the payload of the events their screens use and never a notification row, the
studio's clients get event names only, everyone else is refused.

```csharp
// Infrastructure/Hubs/ScheduleHub.cs: a studio-scoped hub inherits JoinStudio/LeaveStudio, never declares its own
[Authorize]
public class ScheduleHub(ILogger<ScheduleHub> logger) : StudioGroupHub(logger);
```

Push from the Application layer through `IRealtimeNotifier`, never through `IHubContext` directly and never with a
hand-built group name (a guard test fails on a literal `"studio:` outside `StudioGroups`):
```csharp
await realtime.NotifyStudioAsync(studioId, "AppointmentCreated", response, ct);
// owners: the payload; artists: the payload if the event is in ArtistPayloadEvents, else the name;
// the studio's clients: the event name only
```

---

## Rate Limits On Auth Endpoints

A new endpoint under `/api/v1/auth` gets one of the four policies in `RateLimitingExtensions` and a line in
`AuthEndpointsRateLimitingTests`, which fails without it: `auth` when it checks something typed or a token from an email, or
makes an account; `auth-provider` for a token a provider signed; `auth-session` for renewing a session; `auth-account` for a
signed-in person's own account. "None" only with a reason.

An endpoint anyone signed in can call and that sends an email needs a limit too: `support-write` (10 an hour per person)
for a new support request. A visitor's has its own, `support-guest-write` (10 an hour per address). One that hands out an
address to upload to needs one as well: `support-picture` and `support-guest-picture` (20 an hour per person or address).

---

## Error Handling

Use `ExceptionMiddleware` globally. Never try/catch in handlers unless
you're doing domain-specific recovery.

```csharp
// Domain/Exceptions/DomainException.cs
public abstract class DomainException(string message) : Exception(message);
public class SlotAlreadyBookedException()
    : DomainException("The selected time slot is no longer available.");
```

ExceptionMiddleware maps exception types to HTTP status codes centrally.

A request shape only an older build of the app still sends (a tab opened before a deploy) is refused with
`ClientReloadRequiredException`, not a plain `BusinessRuleViolationException`: same 422 and sentence, plus
`code: "CLIENT_RELOAD_REQUIRED"`, which makes the app show its "TattooOS has been updated" bar. A new field
on an existing request still starts optional; this is for the later step that makes it required.

---

## Cash Payment Pattern

Cash payments do not touch any external service. They follow a two-step manual
confirmation flow entirely within the domain.

```
1. Client books → DeclareCashDepositCommand
   Creates Payment { Method = Cash, Status = CashPending }
   No Stripe call. No external request.

2. Owner/artist confirms receipt → ConfirmCashDepositCommand
   Sets Payment.Status = Paid, Payment.PaidAt = UtcNow
   Sets Appointment.DepositStatus = Paid
   Sets Payment.CashConfirmedByUserId = currentUser.UserId

3. Admin activates cash subscription → ActivateSubscriptionManuallyCommand
   Sets Subscription.Status = Active, CurrentPeriodEnd = UtcNow + 1 month
   Uses IgnoreQueryFilters() — AdminOnly command
```

Cash fields on `Payment`:
- `Method` — `ClientPaymentMethod.Cash`
- `Status` — starts as `CashPending`, becomes `Paid` after confirmation
- `CashNote` — optional freetext (max 500 chars)
- `CashConfirmedByUserId` — set on confirmation (not on declaration)

Card (`Stripe`) fields remain null for cash payments.
Never call `IStripePaymentService` from cash payment handlers.

---

## Serilog Convention

```csharp
Log.Information("Appointment created {@AppointmentId} for tenant {@TenantId}",
    appointment.Id, _tenant.StudioId);
```

Always use structured properties with `@`. Never string interpolation in logs.
The request middleware enriches every log with `tenant_id`, `user_id`,
`request_id` automatically — do not add them manually per log line.

## Clocks

Two defect classes, each with its own fix. Name the class in the PR so the fix matches it.

1. **Time of day read from the wall clock.** Code or a test reads `DateTime.UtcNow` and its answer
   depends on *when* it runs: "now + 3 h" crosses the studio's midnight, a fixture date passes the
   year end, `AddMonths` clamps on the 29th-31st. Fix: inject `TimeProvider` (registered as
   `TimeProvider.System`) and read `GetUtcNow()`; tests use a fixed instant. The nightly
   `Clock sweep` workflow (`.github/workflows/clock-sweep.yml`) finds this class by running the
   suites with the clock faked to midnights, month/year end, DST changes and a leap day.
2. **A duration timed with the wall clock.** Code measures "how long has passed" or "wait until
   now + X" with `DateTime.UtcNow`. A wall-clock step (NTP, a VM resume) stretches or cuts the
   wait. `TimeProvider.GetUtcNow()` does **not** fix this; it is the same wall clock behind an
   abstraction. Fix: the monotonic clock, `TimeProvider.GetTimestamp()` + `GetElapsedTime()`
   (or `Stopwatch`), and `Task.Delay(interval, timeProvider, ct)`. First member:
   `RedisConnectionWait` (fixed 19 Nov 2026). The sweep does not find this class (it keeps the
   monotonic clock real), so look for it in review.

   **What the sweep can and can't say about `RedisConnectionWait`.** Its test
   (`GivesUpAfterTheMaximum`) failed once on 19 Nov under the faked clock, unexplained. libfaketime
   sets a start point and the faked wall clock then runs at real speed, so under the sweep a
   wall-clock deadline and a monotonic one behave the same. So if it **never recurs** after the fix,
   that is evidence for the wall-clock cause, not proof. If it **recurs**, the wall-clock cause is
   ruled out. The only conclusive test is to step the fake clock in the middle of the wait and check
   that the wait still ends on time. That is new work for a single sample, so build it only if the
   failure comes back.

**The ratchet (production code only).** `ClockReadRatchetTests` counts direct wall-clock reads
(`DateTime`/`DateTimeOffset` `.UtcNow`/`.Now`/`.Today`, and `TimeProvider.System.GetUtcNow()`) per
production file, as syntax, so comments and strings never count. The counts are in
`tests/Pena_e_Arte.UnitTests/Architecture/clock-reads-baseline.txt` (348 reads in 213 files on
19 Nov 2026) and may only go down. New code injects `TimeProvider`. When you remove reads, lower the
file's line; the test fails until you do, so the freed room can't be reused. To lower it without
hand-editing, run `UPDATE_CLOCK_BASELINE=1 dotnet test --filter ClockReadRatchetTests` once. It
rewrites only lines that fell, never raises one, and does nothing when `CI` is set. Tests are deliberately
outside it: their clock reads are mostly harmless fixture style, and the nightly sweep finds the
harmful ones by behaviour.
