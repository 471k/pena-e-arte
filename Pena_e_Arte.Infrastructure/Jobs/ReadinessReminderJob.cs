using Pena_e_Arte.Application.Appointments.Readiness;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// PB2: every day at 09:00 Europe/Tirane, the "get ready" email for confirmed appointments about two days ahead that
/// still have something the client can do in the app. A retry or a second run sends nothing twice.
/// </summary>
public class ReadinessReminderJob(ReadinessReminderSender sender)
{
    public async Task RunAsync(CancellationToken ct = default) => await sender.RunAsync(ct);
}
