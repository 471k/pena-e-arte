using Hangfire;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Platform.Commands;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// RUN8 Phase 11: the platform-admin reminders (<see cref="CheckPlatformAlertsCommand"/>): the first paying studio,
/// 10 paying studios, and the day's emails reaching 70 of Resend's 100. Every 5 minutes, so the email-volume reminder
/// goes out while there is quota left.
/// </summary>
/// <remarks>Retries are off: the next run 5 minutes later reads the same counts, and each reminder records itself, so
/// nothing is lost and nothing is sent twice. One run at a time.</remarks>
[AutomaticRetry(Attempts = 0)]
[DisableConcurrentExecution(timeoutInSeconds: 60)]
public class PlatformAlertsJob(ISender sender, ILogger<PlatformAlertsJob> logger)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        PlatformAlertsRun run = await sender.Send(new CheckPlatformAlertsCommand(), ct);
        if (run.FirstPaying || run.TenPaying || run.EmailVolume)
            logger.LogInformation(
                "Platform alerts: first paying {FirstPaying}, 10 paying {TenPaying}, email volume {EmailVolume} ({PayingStudios} paying studios, {EmailsToday} emails today)",
                run.FirstPaying, run.TenPaying, run.EmailVolume, run.PayingStudios, run.EmailsToday);
    }
}
