using MediatR;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Queries;

public record GetIndustryReportsQuery : IRequest<IReadOnlyList<IndustryReportSummaryResponse>>;

public class GetIndustryReportsHandler(IR2Service r2)
    : IRequestHandler<GetIndustryReportsQuery, IReadOnlyList<IndustryReportSummaryResponse>>
{
    private const string ReportPrefix = "reports/industry/";

    public async Task<IReadOnlyList<IndustryReportSummaryResponse>> Handle(
        GetIndustryReportsQuery query, CancellationToken ct)
    {
        // No row points at a report, so both buckets are listed. A month in both (RUN10: copied to the private bucket,
        // the public copy not deleted yet) is one report: the private one.
        IReadOnlyList<R2ObjectInfo> inPrivate = await r2.ListByPrefixAsync(StorageBucket.Private, ReportPrefix, ct);
        IReadOnlyList<R2ObjectInfo> inPublic = await r2.ListByPrefixAsync(StorageBucket.Public, ReportPrefix, ct);

        return inPrivate.Select(o => (Object: o, Bucket: StorageBucket.Private))
            .Concat(inPublic.Select(o => (Object: o, Bucket: StorageBucket.Public)))
            .DistinctBy(o => o.Object.Key)
            .OrderByDescending(o => o.Object.Key, StringComparer.Ordinal)
            .Select(o => new IndustryReportSummaryResponse(
                ExtractPeriod(o.Object.Key),
                o.Object.LastModified,
                r2.GetReadUrl(r2.ToReference(o.Bucket, o.Object.Key), TimeSpan.FromHours(24))))
            .ToList();
    }

    private static string ExtractPeriod(string key)
    {
        // "reports/industry/2026-06.json" → "2026-06"
        string filename = key[ReportPrefix.Length..];
        return filename.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? filename[..^5]
            : filename;
    }
}
