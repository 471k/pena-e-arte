using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Infrastructure.Services.Legal;

namespace Pena_e_Arte.UnitTests.Legal;

internal static class PolicyNoticeTestData
{
    /// <summary>The real settings class over the given values; without a date the notice is switched off.</summary>
    public static IPolicyNoticeSettings Settings(
        string? date = "2027-01-20", bool emails = true, int maxPerDay = 40, int ceiling = 60) =>
        new PolicyNoticeSettings(Options.Create(new PolicyNoticeOptions
        {
            EffectiveDate = date,
            EmailsEnabled = emails,
            MaxEmailsPerDay = maxPerDay,
            PlatformDailyCeiling = ceiling,
        }));
}
