using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.Core;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Appointments.Readiness;
using Pena_e_Arte.Application.ConsentForms.Commands;
using Pena_e_Arte.Application.IntakeForms.Commands;
using Pena_e_Arte.Application.Payments.Commands;
using Pena_e_Arte.Application.Waitlists.Commands;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.ValueObjects;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.MailKit;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// WL2 (5 Dec 2026): the published privacy notice says health information is never sent by email or SMS. These
/// tests pin it. Three parts:
/// <list type="number">
/// <item><b>Inventory:</b> every production file that sends an email or SMS (a source scan for
/// <c>.SendEmailAsync(</c> / <c>.SendCampaignEmailAsync(</c> / <c>.SendSmsAsync(</c>) must be listed below, either with the behavioural case that
/// covers it or with the reason it carries no booking or client-record content. A new sender fails until it is
/// classified.</item>
/// <item><b>Source scan:</b> no sender, and not the email renderer, names a health field.</item>
/// <item><b>Behaviour:</b> each booking-content sender runs on a real database where every health field holds a
/// sentinel; no email subject or body, SMS body, notification log row or in-app (SignalR) payload may contain it.
/// Each case must actually send something, so a handler that bails out early can't pass by sending nothing.</item>
/// </list>
/// If one of these fails because a path really includes a health field, don't "fix" the test: the privacy notice
/// would be wrong today. Stop and report it (Desktop + Phi).
/// </summary>
[Collection("Database")]
public class HealthNotesNeverInNotificationsTests(DatabaseFixture fixture)
{
    private const string Sentinel = "HEALTH-SENTINEL-7f3a";

    /// <summary>The health fields, by property name: the one list both the source scan and the seed use.
    /// <c>ClientProfile</c> covers the whole client health record (MedicalNotes, Allergies, BodyMap, date of
    /// birth); <c>FormData</c> is the studio intake form's answers (IntakeForm), which can hold medical
    /// questions.</summary>
    private static readonly string[] HealthIdentifiers =
        ["SafetyNotes", "MedicalNotes", "Allergies", "FormData", "ClientProfile", "BodyMap"];

    /// <summary>Senders whose messages carry booking content, each with the behavioural case(s) that run it.</summary>
    private static readonly Dictionary<string, string[]> CoveredSenders = new()
    {
        ["Pena_e_Arte.Application/Appointments/Commands/SendAppointmentCreatedNotificationCommand.cs"] = ["AppointmentCreated"],
        ["Pena_e_Arte.Application/Appointments/Commands/SendAppointmentConfirmationCommand.cs"] = ["AppointmentConfirmed"],
        ["Pena_e_Arte.Application/Appointments/Commands/SendAppointmentArtistAssignedNotificationCommand.cs"] = ["ArtistAssigned"],
        ["Pena_e_Arte.Application/Appointments/Commands/ArtistBookingNotifier.cs"] = ["AppointmentCreated", "ArtistAssigned", "StaffBooking"],
        ["Pena_e_Arte.Application/Appointments/Commands/SendAppointmentCancellationCommand.cs"] = ["AppointmentCancelled"],
        ["Pena_e_Arte.Application/Appointments/Commands/SendAftercareNotificationCommand.cs"] = ["Aftercare"],
        ["Pena_e_Arte.Application/Payments/Commands/SendDepositCapturedNotificationCommand.cs"] = ["DepositCaptured"],
        ["Pena_e_Arte.Application/Payments/Commands/SendPaymentRefundedNotificationCommand.cs"] = ["PaymentRefunded"],
        ["Pena_e_Arte.Application/Waitlists/Commands/SendWaitlistSlotAvailableNotificationCommand.cs"] = ["WaitlistSlotAvailable"],
        ["Pena_e_Arte.Application/IntakeForms/Commands/SendIntakeFormSubmittedNotificationCommand.cs"] = ["IntakeFormSubmitted"],
        ["Pena_e_Arte.Application/ConsentForms/Commands/SendConsentFormSignedNotificationCommand.cs"] = ["ConsentFormSigned"],
        ["Pena_e_Arte.Infrastructure/Jobs/AppointmentReminderJob.cs"] = ["AppointmentReminder"],
        ["Pena_e_Arte.Application/Appointments/Readiness/ReadinessReminderSender.cs"] = ["ReadinessReminder"],
        ["Pena_e_Arte.Infrastructure/Jobs/ManualReminderJob.cs"] = ["ManualReminder"],
        ["Pena_e_Arte.Infrastructure/Jobs/DepositHoldLostNotificationJob.cs"] = ["DepositHoldLost"],
    };

    /// <summary>Senders with no booking or client-record content, and why (checked 5 Dec 2026). The source scan
    /// still runs on them.</summary>
    private static readonly Dictionary<string, string> SendersWithoutBookingContent = new()
    {
        ["Pena_e_Arte.Application/Auth/Commands/ConfirmChangeEmailCommand.cs"] = "account email: notice and links only",
        ["Pena_e_Arte.Application/Auth/Commands/ForgotPasswordCommand.cs"] = "account email: reset link only",
        ["Pena_e_Arte.Application/Auth/Commands/OAuthLoginCommand.cs"] = "account email: the password was removed, with the provider's name and the reset page's link",
        ["Pena_e_Arte.Application/Auth/Commands/RegisterSoloArtistCommand.cs"] = "account email: verification link only",
        ["Pena_e_Arte.Application/Auth/Commands/RegisterStudioOwnerCommand.cs"] = "account email: verification link only",
        ["Pena_e_Arte.Application/Auth/Commands/RegisterUserCommand.cs"] = "account email: verification link only",
        ["Pena_e_Arte.Application/Auth/Commands/RequestChangeEmailCommand.cs"] = "account email: confirmation link only",
        ["Pena_e_Arte.Application/Auth/Commands/ResendVerificationEmailCommand.cs"] = "account email: verification link only",
        ["Pena_e_Arte.Application/Auth/TwoStep/TwoStepNews.cs"] = "account security email: fixed sentences about two-step sign-in, a count and the devices link only",
        ["Pena_e_Arte.Application/Auth/Sessions/SendNewSignInEmailCommand.cs"] = "account security email: sign-in time, browser/system label and the devices link only",
        ["Pena_e_Arte.Application/Billing/Commands/SendSubscriptionCancelledNotificationCommand.cs"] = "studio billing email to the owner",
        ["Pena_e_Arte.Application/Billing/PokSubscriptions/PokBillingEmails.cs"] = "studio billing email to the owner",
        ["Pena_e_Arte.Infrastructure/Jobs/PastDueReminderJob.cs"] = "studio billing email to the owner",
        ["Pena_e_Arte.Infrastructure/Jobs/TrialExpiryWarningJob.cs"] = "studio billing email to the owner",
        ["Pena_e_Arte.Infrastructure/Jobs/UnpaidCashPlanSteps.cs"] = "studio billing email to the owner: plan, dates and what the Free plan stops",
        ["Pena_e_Arte.Application/Reports/OwnerMonthly/OwnerMonthlyReportGenerator.cs"] = "monthly summary to the owner: three counts, an amount and the studio name only",
        ["Pena_e_Arte.Application/ConductReports/ConductReportNotifier.cs"] = "conduct-report alert: category and studio name only",
        ["Pena_e_Arte.Application/Feedback/SupportRequestNotifier.cs"] =
            "new support request, to the team or the studio's owner: the reference, the sender's role and the studio name; never the text",
        ["Pena_e_Arte.Infrastructure/Jobs/SupportReplyEmailJob.cs"] =
            "a reply on a support request, to the other side: the reference, role and studio name, and a link; never the text. " +
            "A visitor, who has no account, gets the answer someone wrote to them; nothing from a client's record goes into it",
        ["Pena_e_Arte.Application/Contact/Commands/SubmitContactRequestCommand.cs"] = "public contact form: the sender's own message to the platform",
        ["Pena_e_Arte.Application/Studios/Commands/SendStudioRegisteredNotificationCommand.cs"] = "admin notice of a new studio",
        ["Pena_e_Arte.Application/Platform/Commands/CheckPlatformAlertsCommand.cs"] =
            "RUN8 platform alerts to the admins: fixed reminder texts only (first paying studio, 10 paying studios, the day's email count)",
        ["Pena_e_Arte.Application/Legal/Commands/SendPolicyNoticeEmailsCommand.cs"] =
            "a changed legal text, to every account holder: the same fixed words for all, with the change day",
        ["Pena_e_Arte.Application/SupportAssistant/Commands/CheckSupportCostCommand.cs"] =
            "help assistant's cost to the admins: the month, an amount in dollars and the limit; nothing from a chat",
        ["Pena_e_Arte.Infrastructure/Services/BookingCapNotifier.cs"] =
            "W4 studio plan email to the owner: the month's booking count, the cap and the billing link only",
        ["Pena_e_Arte.Infrastructure/Jobs/StorageCapNoticeJob.cs"] =
            "E9 studio plan email to the owner: the storage-limit notice, the studio name and the billing link only",
        ["Pena_e_Arte.Infrastructure/Services/SmsAllowance.cs"] =
            "W3 email-instead relay: sends only the subject and body a covered sender built (its case checks them), plus a fixed subject suffix",
        ["Pena_e_Arte.Application/Studios/StudioJoinInvites/InviteSoloArtistToJoinCommand.cs"] = "staff invite: studio name and link",
        ["Pena_e_Arte.Infrastructure/Jobs/SendArtistInviteJob.cs"] = "staff invite: studio name and link",
        ["Pena_e_Arte.Infrastructure/Jobs/ChatNotificationJob.cs"] = "fixed text (\"You have a new message\") and a link; no message content",
        ["Pena_e_Arte.Infrastructure/Jobs/SendCampaignJob.cs"] = "studio-written marketing text sent as written; no merge fields read client records",
        ["Pena_e_Arte.Application/Public/Commands/CreateGuestAppointmentCommand.cs"] = "guest welcome / collision email: studio name and links; the booking emails themselves go through SendAppointmentCreatedNotificationCommand",
        ["Pena_e_Arte.Application/Designs/Commands/SendDesignReviewNotificationCommand.cs"] = "design approval to the artist: design title and the client's design comments; no booking or client-record fields",
    };

    /// <summary>Not senders, but every email body and every SMS text is built here, so the source scan covers
    /// them too.</summary>
    private static readonly string[] RendererFiles =
    [
        "Pena_e_Arte.Domain/Interfaces/IEmailRenderer.cs",
        "Pena_e_Arte.Infrastructure/Services/MailKit/EmailRenderer.cs",
        "Pena_e_Arte.Application/Notifications/SmsTemplates.cs",
    ];

    private static readonly string[] ProductionProjects =
        ["Pena_e_Arte.API", "Pena_e_Arte.Application", "Pena_e_Arte.Infrastructure"];

    /// <summary>The implementation of INotificationService itself: it sends what it's given.</summary>
    private const string TransportFile = "Pena_e_Arte.Infrastructure/Services/NotificationService.cs";

    // ── 1. Inventory ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void EverySenderInTheCode_IsClassified()
    {
        List<string> senders = FindSenderFiles();
        senders.Should().NotBeEmpty("the scan must find the senders; if it finds none, the scan is broken");

        List<string> unclassified = senders
            .Where(f => !CoveredSenders.ContainsKey(f) && !SendersWithoutBookingContent.ContainsKey(f))
            .ToList();
        unclassified.Should().BeEmpty(
            "every email/SMS sender must be classified in this file: add a behavioural case if it can carry booking " +
            "or client-record content, or say why it can't (privacy notice: health information is never sent by " +
            "email or SMS). Unclassified: {0}", string.Join(", ", unclassified));

        List<string> stale = CoveredSenders.Keys.Concat(SendersWithoutBookingContent.Keys)
            .Where(f => !senders.Contains(f))
            .ToList();
        stale.Should().BeEmpty("these entries no longer send email or SMS (or moved); update the lists: {0}",
            string.Join(", ", stale));
    }

    [Fact]
    public void EveryCoveredSender_NamesARealBehaviouralCase()
    {
        HashSet<string> cases = ((IEnumerable<object[]>)Cases).Select(c => (string)c[0]).ToHashSet();
        List<string> missing = CoveredSenders.SelectMany(kv => kv.Value.Where(c => !cases.Contains(c))
            .Select(c => $"{kv.Key} -> {c}")).ToList();
        missing.Should().BeEmpty();
    }

    // ── 2. Source scan ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void NoSenderOrRenderer_NamesAHealthField()
    {
        string root = FindRepoRoot();
        List<string> hits = [];
        foreach (string file in FindSenderFiles().Concat(RendererFiles))
        {
            string[] lines = File.ReadAllLines(Path.Combine(root, file));
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("//") || trimmed.StartsWith("*")) continue;
                foreach (string id in HealthIdentifiers.Where(id => lines[i].Contains(id, StringComparison.Ordinal)))
                    hits.Add($"{file}:{i + 1} names {id}");
            }
        }

        hits.Should().BeEmpty(
            "the privacy notice says health information is never sent by email or SMS, so no sender or email " +
            "template may read a health field. If this is a real use, report it before changing anything");
    }

    // ── 3. Behaviour ──────────────────────────────────────────────────────────────────────────────────

    public static TheoryData<string> Cases =>
    [
        "AppointmentCreated", "AppointmentConfirmed", "ArtistAssigned", "StaffBooking", "AppointmentCancelled", "Aftercare",
        "DepositCaptured", "PaymentRefunded", "WaitlistSlotAvailable", "IntakeFormSubmitted", "ConsentFormSigned",
        "AppointmentReminder", "ManualReminder", "DepositHoldLost", "ReadinessReminder",
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Notification_NeverCarriesAHealthField(string caseName)
    {
        Seeded s = await SeedAsync();
        CapturingNotifications sent = new();
        IRealtimeNotifier realtime = Substitute.For<IRealtimeNotifier>();
        INotificationPreferenceService prefs = Substitute.For<INotificationPreferenceService>();
        prefs.IsEnabledAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(true));
        IAppSettings appSettings = Substitute.For<IAppSettings>();
        appSettings.BaseUrl.Returns("https://app.tattooos.co");
        IWaitlistClaimTokens claimTokens = Substitute.For<IWaitlistClaimTokens>();
        claimTokens.Mint(Arg.Any<Waitlist>()).Returns("claim-token");
        IClientPreferenceLinkTokens preferenceLinks = Substitute.For<IClientPreferenceLinkTokens>();
        preferenceLinks.Issue(Arg.Any<Guid>(), Arg.Any<Guid>()).Returns("preference-token");
        EmailRenderer renderer = new();

        await using (AppDbContext db = fixture.CreateDbContext(s.StudioId))
        {
            Task run = caseName switch
            {
                "AppointmentCreated" => new SendAppointmentCreatedNotificationHandler(db, renderer, sent, prefs, new UnlimitedSmsAllowance(), realtime,
                    NullLogger<SendAppointmentCreatedNotificationHandler>.Instance)
                    .Handle(new SendAppointmentCreatedNotificationCommand(s.AppointmentId), default),
                "AppointmentConfirmed" => new SendAppointmentConfirmationHandler(db, renderer, sent, prefs, new UnlimitedSmsAllowance(), realtime,
                    NullLogger<SendAppointmentConfirmationHandler>.Instance)
                    .Handle(new SendAppointmentConfirmationCommand(s.AppointmentId), default),
                "ArtistAssigned" => new SendAppointmentArtistAssignedNotificationHandler(db, renderer, sent, prefs, realtime,
                    NullLogger<SendAppointmentArtistAssignedNotificationHandler>.Instance)
                    .Handle(new SendAppointmentArtistAssignedNotificationCommand(s.AppointmentId), default),
                "StaffBooking" => new SendStaffBookingNotificationHandler(db, OwnerWhoBooks(), renderer, sent, prefs, realtime, TimeProvider.System,
                    NullLogger<SendStaffBookingNotificationHandler>.Instance)
                    .Handle(new SendStaffBookingNotificationCommand(s.AppointmentId), default),
                "AppointmentCancelled" => new SendAppointmentCancellationHandler(db, sent, prefs, new UnlimitedSmsAllowance(), realtime, appSettings,
                    NullLogger<SendAppointmentCancellationHandler>.Instance)
                    .Handle(new SendAppointmentCancellationCommand(s.AppointmentId, RefundedAmount: 50m), default),
                "Aftercare" => new SendAftercareNotificationHandler(db, renderer, sent, prefs, new UnlimitedSmsAllowance(),
                    NullLogger<SendAftercareNotificationHandler>.Instance)
                    .Handle(new SendAftercareNotificationCommand(s.AppointmentId), default),
                "DepositCaptured" => new SendDepositCapturedNotificationHandler(db, renderer, sent, prefs, new UnlimitedSmsAllowance(), realtime,
                    NullLogger<SendDepositCapturedNotificationHandler>.Instance)
                    .Handle(new SendDepositCapturedNotificationCommand(s.CapturedPaymentId), default),
                "PaymentRefunded" => new SendPaymentRefundedNotificationHandler(db, renderer, sent, prefs, new UnlimitedSmsAllowance(), realtime,
                    NullLogger<SendPaymentRefundedNotificationHandler>.Instance)
                    .Handle(new SendPaymentRefundedNotificationCommand(s.CapturedPaymentId, 50m), default),
                "WaitlistSlotAvailable" => new SendWaitlistSlotAvailableNotificationHandler(db, sent, prefs, realtime,
                    appSettings, claimTokens, NullLogger<SendWaitlistSlotAvailableNotificationHandler>.Instance)
                    .Handle(new SendWaitlistSlotAvailableNotificationCommand(s.WaitlistEntryId), default),
                "IntakeFormSubmitted" => new SendIntakeFormSubmittedNotificationHandler(db, renderer, sent, prefs, realtime,
                    NullLogger<SendIntakeFormSubmittedNotificationHandler>.Instance)
                    .Handle(new SendIntakeFormSubmittedNotificationCommand(s.IntakeFormId), default),
                "ConsentFormSigned" => new SendConsentFormSignedNotificationHandler(db, renderer, sent, prefs, realtime,
                    NullLogger<SendConsentFormSignedNotificationHandler>.Instance)
                    .Handle(new SendConsentFormSignedNotificationCommand(s.ConsentFormId), default),
                "AppointmentReminder" => new AppointmentReminderJob(sent, db, realtime,
                    new UnlimitedSmsAllowance(), appSettings, preferenceLinks, Substitute.For<IJobScheduler>(), TimeProvider.System,
                    NullLogger<AppointmentReminderJob>.Instance)
                    .SendReminderAsync(s.AppointmentId, "48h"),
                "ManualReminder" => new ManualReminderJob(sent, db, realtime, new UnlimitedSmsAllowance(), appSettings, preferenceLinks,
                    NullLogger<ManualReminderJob>.Instance)
                    .SendAsync(s.ManualReminderId),
                "DepositHoldLost" => new DepositHoldLostNotificationJob(db, renderer, sent, prefs, realtime, appSettings,
                    NullLogger<DepositHoldLostNotificationJob>.Instance)
                    .ExecuteAsync(s.FailedPaymentId),
                "ReadinessReminder" => RunReadinessReminderAsync(s, sent, prefs, appSettings),
                _ => throw new ArgumentOutOfRangeException(nameof(caseName), caseName, "no such case"),
            };
            await run;
        }

        sent.Messages.Should().NotBeEmpty(
            "the case must really send something; if the handler bailed out, fix the seed, or the test proves nothing");

        foreach (SentMessage m in sent.Messages)
        {
            (m.Subject ?? string.Empty).Should().NotContain(Sentinel, "{0} subject to {1}", m.Channel, m.To);
            m.Body.Should().NotContain(Sentinel, "{0} body to {1}", m.Channel, m.To);
        }

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        List<NotificationLog> logs = await verify.NotificationLogs.IgnoreQueryFilters()
            .Where(n => n.StudioId == s.StudioId).ToListAsync();
        if (caseName == "ReadinessReminder")
        {
            // This job runs over every studio in the shared database, so "something was sent" could be another
            // test's appointment. The sentinel studio's own appointment must be the one reminded.
            logs.Should().Contain(l => l.Kind == NotificationKinds.ReadinessReminder && l.AppointmentId == s.AppointmentId);
        }

        foreach (NotificationLog log in logs)
        {
            (log.Subject ?? string.Empty).Should().NotContain(Sentinel, "notification log subject ({0})", log.Channel);
            log.Body.Should().NotContain(Sentinel, "notification log body ({0})", log.Channel);
        }

        foreach (ICall call in realtime.ReceivedCalls())
        {
            string payload = JsonSerializer.Serialize(call.GetArguments().Where(a => a is not CancellationToken).ToArray());
            payload.Should().NotContain(Sentinel, "in-app notification {0}", call.GetMethodInfo().Name);
        }
    }

    private static ICurrentUser OwnerWhoBooks()
    {
        ICurrentUser owner = Substitute.For<ICurrentUser>();
        owner.Role.Returns("owner");
        owner.UserId.Returns(Guid.NewGuid());
        return owner;
    }

    /// <summary>The readiness reminder is a job over every studio and sets the tenant itself, so it gets a context
    /// of its own (the other cases run inside the sentinel studio's). It only writes to a client who still has
    /// something to do, so the sentinel appointment first gets a service that asks for a reference image it
    /// doesn't have (its intake form and consent form, the two that hold health answers, are done).</summary>
    private async Task RunReadinessReminderAsync(
        Seeded s, INotificationService sent, INotificationPreferenceService prefs, IAppSettings appSettings)
    {
        await using (AppDbContext seed = fixture.CreateDbContext(s.StudioId))
        {
            Service service = new()
            {
                StudioId = s.StudioId,
                Name = "Sentinel session",
                DurationMinutes = 120,
                IsActive = true,
                RequiresIntakeForm = true,
                RequiresConsentForm = true,
                RequiresReferenceImage = true,
            };
            seed.Services.Add(service);
            Appointment appointment = await seed.Appointments.SingleAsync(a => a.Id == s.AppointmentId);
            appointment.ServiceId = service.Id;
            await seed.SaveChangesAsync();
        }

        CurrentTenantService tenant = new();
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        ReadinessReminderSender sender = new(
            db, tenant, sent, prefs, appSettings, TimeProvider.System, NullLogger<ReadinessReminderSender>.Instance);
        await sender.RunAsync(default);
    }

    /// <summary>The sentinel really is in the database (each health field, on the rows the handlers read), so a
    /// green behavioural run means "not sent", not "never seeded".</summary>
    [Fact]
    public async Task TheSeed_PutsTheSentinelInEveryHealthField()
    {
        Seeded s = await SeedAsync();

        await using AppDbContext db = fixture.CreateDbContext(s.StudioId);
        ClientProfile profile = await db.ClientProfiles.SingleAsync(p => p.ClientId == s.ClientId);
        BookingIntake intake = await db.BookingIntakes.SingleAsync(i => i.AppointmentId == s.AppointmentId);
        IntakeForm form = await db.IntakeForms.SingleAsync(f => f.Id == s.IntakeFormId);

        profile.MedicalNotes.Should().Contain(Sentinel);
        profile.Allergies.Should().Contain(Sentinel);
        profile.BodyMap.Locations.Should().ContainSingle(l => l.Contains(Sentinel));
        intake.SafetyNotes.Should().Contain(Sentinel);
        form.FormData.Should().Contain(Sentinel);
    }

    // ── Seed ──────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Seeded(
        Guid StudioId, Guid ClientId, Guid AppointmentId, Guid CapturedPaymentId, Guid FailedPaymentId,
        Guid WaitlistEntryId, Guid IntakeFormId, Guid ConsentFormId, Guid ManualReminderId);

    /// <summary>One studio with a client whose every health field holds the sentinel, an appointment with an
    /// intake, a submitted intake form and a signed consent form, a captured and a failed card payment, a notified
    /// waitlist entry and a scheduled manual reminder. Everything else is plain text without the sentinel.</summary>
    private async Task<Seeded> SeedAsync()
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        DateTime now = DateTime.UtcNow;

        Studio studio = new()
        {
            Name = "Sentinel Ink",
            Slug = $"sentinel-ink-{Guid.NewGuid():N}",
            City = "Tirana",
            OwnerEmail = "owner@example.com",
            Timezone = "Europe/Tirane",
        };
        ctx.Studios.Add(studio);

        Artist artist = new()
        {
            StudioId = studio.Id,
            FirstName = "Ari",
            LastName = "Kola",
            Email = "ari@example.com",
        };
        ctx.Artists.Add(artist);

        Client client = new()
        {
            StudioId = studio.Id,
            FirstName = "Ana",
            LastName = "Silva",
            Email = "ana@example.com",
            Phone = "+355690000001",
        };
        ctx.Clients.Add(client);

        ctx.ClientProfiles.Add(new ClientProfile
        {
            StudioId = studio.Id,
            ClientId = client.Id,
            MedicalNotes = $"{Sentinel} medical notes: blood thinners",
            Allergies = $"{Sentinel} allergies: latex",
            BodyMap = new BodyMap { Locations = [$"{Sentinel}-zone"] },
        });

        Appointment appointment = new()
        {
            StudioId = studio.Id,
            ArtistId = artist.Id,
            ClientId = client.Id,
            Date = now.AddDays(2),
            EndDate = now.AddDays(2).AddHours(2),
            DurationMinutes = 120,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 50m,
            Notes = "Plain booking note",
        };
        ctx.Appointments.Add(appointment);

        ctx.BookingIntakes.Add(new BookingIntake
        {
            StudioId = studio.Id,
            AppointmentId = appointment.Id,
            TattooDescription = "Small rose on the forearm",
            SafetyNotes = $"{Sentinel} safety notes: eczema, antibiotics",
        });

        IntakeForm intakeForm = new()
        {
            StudioId = studio.Id,
            ClientId = client.Id,
            AppointmentId = appointment.Id,
            FormData = JsonSerializer.Serialize(new
            {
                fullName = "Ana Silva",
                hasAllergies = true,
                allergies = $"{Sentinel} intake-form allergies",
                medicalConditions = $"{Sentinel} intake-form conditions",
            }),
            SubmittedAt = now,
        };
        ctx.IntakeForms.Add(intakeForm);

        ConsentForm consentForm = new()
        {
            StudioId = studio.Id,
            ClientId = client.Id,
            AppointmentId = appointment.Id,
            SignedAt = now,
            SignatureData = "data:image/png;base64,AAAA",
        };
        ctx.ConsentForms.Add(consentForm);

        Payment captured = new()
        {
            StudioId = studio.Id,
            AppointmentId = appointment.Id,
            ClientId = client.Id,
            Amount = 50m,
            Status = PaymentStatus.Captured,
            Method = ClientPaymentMethod.Card,
            Provider = "Pok",
            Currency = "EUR",
            PaidAt = now,
        };
        // One payment per appointment (ux_payments_appointment_id): the lost card hold belongs to a second
        // booking of the same client, with its own intake carrying the sentinel too.
        Appointment heldBooking = new()
        {
            StudioId = studio.Id,
            ArtistId = artist.Id,
            ClientId = client.Id,
            Date = now.AddDays(9),
            EndDate = now.AddDays(9).AddHours(2),
            DurationMinutes = 120,
            Status = AppointmentStatus.Pending,
            DepositStatus = DepositStatus.Pending,
            DepositAmount = 50m,
        };
        ctx.Appointments.Add(heldBooking);
        ctx.BookingIntakes.Add(new BookingIntake
        {
            StudioId = studio.Id,
            AppointmentId = heldBooking.Id,
            TattooDescription = "Line work",
            SafetyNotes = $"{Sentinel} safety notes on the second booking",
        });

        Payment failed = new()
        {
            StudioId = studio.Id,
            AppointmentId = heldBooking.Id,
            ClientId = client.Id,
            Amount = 50m,
            Status = PaymentStatus.Failed,
            Method = ClientPaymentMethod.Card,
            Provider = "Pok",
            Currency = "EUR",
        };
        ctx.Payments.AddRange(captured, failed);

        Waitlist waitlist = new()
        {
            StudioId = studio.Id,
            ArtistId = artist.Id,
            ClientId = client.Id,
            PreferredDateFrom = now.AddDays(1),
            PreferredDateTo = now.AddDays(10),
            Status = WaitlistStatus.Notified,
            NotifiedAt = now,
            NotifiedSlotStart = now.AddDays(3),
            NotifiedArtistId = artist.Id,
            NotifiedSlotDurationMinutes = 120,
        };
        ctx.WaitlistEntries.Add(waitlist);

        ManualReminder reminder = new()
        {
            StudioId = studio.Id,
            ArtistId = artist.Id,
            AppointmentId = appointment.Id,
            ClientId = client.Id,
            RecipientName = "Ana Silva",
            RecipientPhone = "+355690000001",
            Message = "See you on Thursday",
            ScheduledFor = now,
            Status = ManualReminderStatus.Scheduled,
        };
        ctx.ManualReminders.Add(reminder);

        await ctx.SaveChangesAsync();

        return new Seeded(studio.Id, client.Id, appointment.Id, captured.Id, failed.Id, waitlist.Id,
            intakeForm.Id, consentForm.Id, reminder.Id);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────────────────────────

    private sealed record SentMessage(string Channel, string To, string? Subject, string Body);

    private sealed class CapturingNotifications : INotificationService
    {
        public List<SentMessage> Messages { get; } = [];

        public Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default)
        {
            Messages.Add(new SentMessage("email", to, subject, body));
            return Task.CompletedTask;
        }

        public Task SendEmailAsync(string to, string subject, string body, string? replyTo, CancellationToken ct = default)
        {
            Messages.Add(new SentMessage("email", to, subject, body));
            return Task.CompletedTask;
        }

        public Task SendCampaignEmailAsync(
            string to, string subject, string body, string oneClickUnsubscribeUrl, CancellationToken ct = default)
        {
            Messages.Add(new SentMessage("email", to, subject, body));
            return Task.CompletedTask;
        }

        public Task SendSmsAsync(string to, string body, CancellationToken ct = default)
        {
            Messages.Add(new SentMessage("sms", to, null, body));
            return Task.CompletedTask;
        }
    }

    private static List<string> FindSenderFiles()
    {
        string root = FindRepoRoot();
        return ProductionProjects
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => f != TransportFile)
            .Where(f =>
            {
                string text = File.ReadAllText(Path.Combine(root, f));
                return text.Contains(".SendEmailAsync(", StringComparison.Ordinal)
                       || text.Contains(".SendCampaignEmailAsync(", StringComparison.Ordinal)
                       || text.Contains(".SendSmsAsync(", StringComparison.Ordinal);
            })
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
