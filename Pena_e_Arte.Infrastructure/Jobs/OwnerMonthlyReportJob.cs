using Pena_e_Arte.Application.Reports.OwnerMonthly;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// W6 (D27): on the 1st at 08:00 Europe/Tirane, stores last month's summary for every active studio and emails the
/// owners with activity who haven't turned the email off. A retry or a second run leaves stored months alone.
/// </summary>
public class OwnerMonthlyReportJob(OwnerMonthlyReportGenerator generator, TimeProvider time)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        DateOnly month = OwnerMonthlyReportGenerator.PreviousMonth(time.GetUtcNow().UtcDateTime);
        await generator.RunAsync(month, overwrite: false, ct);
    }
}
