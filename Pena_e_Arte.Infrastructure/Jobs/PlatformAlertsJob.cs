using Hangfire;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.SupportAssistant.Commands;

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
        if (run.FirstPaying || run.TenPaying || run.SendVolume)
            logger.LogInformation(
                "Platform alerts: first paying {FirstPaying}, 10 paying {TenPaying}, daily volume {SendVolume} ({PayingStudios} paying studios, {SentToday} sent today)",
                run.FirstPaying, run.TenPaying, run.SendVolume, run.PayingStudios, run.SentToday);
        // RUN17 (D5): counts only.
        if (run.NewInvoiceItems > 0 || run.InvoiceDaily)
            logger.LogInformation("Platform alerts: {NewInvoiceItems} new item(s) to invoice announced, daily invoice line {InvoiceDaily}",
                run.NewInvoiceItems, run.InvoiceDaily);
        if (run.CashUnpaid)
            logger.LogInformation("Platform alerts: unpaid cash plans announced");

        // SUPPORT-ASSISTANT (P18): the assistant's cost this month. Its own command: another recipient, another subject.
        await sender.Send(new CheckSupportCostCommand(), ct);
    }
}
