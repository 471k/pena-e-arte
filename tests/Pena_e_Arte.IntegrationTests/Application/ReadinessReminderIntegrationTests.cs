using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Readiness;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

// PB2 on real MySQL with the real tenant filter and the real preference service: the job has no tenant of its own,
// so it sets one studio at a time. Each studio's client gets that studio's reminder only, a studio that turned the
// reminder off gets none, a studio with no stored preference gets it (on by default), and no tenant is left set.
[Collection("Database")]
public class ReadinessReminderIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task EachStudiosClientsGetTheirOwnReminder_OnByDefault_OffWhenTheStudioSaysSo_AndOnlyOnce()
    {
        Seeded on = await SeedAsync("On by default");
        Seeded off = await SeedAsync("Turned off");
        Seeded ready = await SeedAsync("Nothing to do", requiresConsent: false);
        await using (AppDbContext seed = fixture.CreateDbContext(off.StudioId))
        {
            seed.StudioNotificationPreferences.Add(new StudioNotificationPreference
            {
                StudioId = off.StudioId,
                Type = NotificationType.ReadinessReminder,
                Channel = NotificationChannel.Email,
                IsEnabled = false,
            });
            await seed.SaveChangesAsync();
        }

        List<(string To, string Body)> emails = [];
        INotificationService notifications = Substitute.For<INotificationService>();
        notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                emails.Add((call.ArgAt<string>(0), call.ArgAt<string>(2)));
                return Task.CompletedTask;
            });
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.example.test");

        CurrentTenantService tenant = new();
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        ReadinessReminderSender sender = new(
            db, tenant, notifications, new NotificationPreferenceService(db), settings, TimeProvider.System,
            NullLogger<ReadinessReminderSender>.Instance);

        await sender.RunAsync(default);
        await sender.RunAsync(default);

        // Other tests share this database, so the assertions are about these three studios only.
        string[] mine = [on.ClientEmail, off.ClientEmail, ready.ClientEmail];
        (string to, string body) = emails.Where(e => mine.Contains(e.To)).Should().ContainSingle().Subject;
        to.Should().Be(on.ClientEmail);
        body.Should().Contain($"/forms/consent/new?appointmentId={on.AppointmentId}")
            .And.NotContain(off.AppointmentId.ToString()).And.NotContain(ready.AppointmentId.ToString());
        tenant.IsSet.Should().BeFalse("the job must not leave the last studio set");

        await using AppDbContext check = fixture.CreateDbContext(Guid.Empty);
        Guid?[] appointmentIds = [on.AppointmentId, off.AppointmentId, ready.AppointmentId];
        List<NotificationLog> logs = await check.NotificationLogs.IgnoreQueryFilters()
            .Where(n => appointmentIds.Contains(n.AppointmentId))
            .ToListAsync();
        NotificationLog log = logs.Should().ContainSingle().Subject;
        log.StudioId.Should().Be(on.StudioId);
        log.AppointmentId.Should().Be(on.AppointmentId);
        log.Kind.Should().Be(NotificationKinds.ReadinessReminder);
        log.Channel.Should().Be(NotificationChannel.Email);
        log.IsSuccess.Should().BeTrue();
    }

    private sealed record Seeded(Guid StudioId, Guid AppointmentId, string ClientEmail);

    private async Task<Seeded> SeedAsync(string name, bool requiresConsent = true)
    {
        Guid studioId = Guid.NewGuid();
        string email = $"{Guid.NewGuid():N}@c.test";
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio { Id = studioId, Name = name, Slug = studioId.ToString("N")[..8], CountryCode = "AL", Currency = "EUR" });
        Client client = new() { StudioId = studioId, UserId = Guid.NewGuid(), FirstName = "C", LastName = "D", Email = email };
        Service service = new() { StudioId = studioId, Name = "Session", DurationMinutes = 60, IsActive = true, RequiresConsentForm = requiresConsent };
        ctx.Clients.Add(client);
        ctx.Services.Add(service);
        await ctx.SaveChangesAsync();
        DateTime start = DateTime.UtcNow.AddHours(48);
        Appointment appointment = new()
        {
            StudioId = studioId,
            ClientId = client.Id,
            ServiceId = service.Id,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 0m,
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();
        return new Seeded(studioId, appointment.Id, email);
    }
}
