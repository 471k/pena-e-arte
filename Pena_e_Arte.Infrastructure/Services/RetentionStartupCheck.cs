using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// Refuses to start on a period that would break a promise. An erased client's support requests have to be gone in 10 days
/// (to a studio) and 30 days (to TattooOS), and the job runs once a night, so the longest settings are a day shorter.
/// </summary>
public static class RetentionStartupCheck
{
    public const int LongestToStudio = 9;
    public const int LongestToUs = 29;

    public static void Ensure(IServiceProvider services)
    {
        RetentionOptions options = services.GetRequiredService<IOptions<RetentionOptions>>().Value;
        Check(nameof(RetentionOptions.ErasedClientRequestsToStudio), options.ErasedClientRequestsToStudio, LongestToStudio);
        Check(nameof(RetentionOptions.ErasedClientRequestsToUs), options.ErasedClientRequestsToUs, LongestToUs);
        Check(nameof(RetentionOptions.SupportRequestPictures), options.SupportRequestPictures, int.MaxValue);
    }

    private static void Check(string name, int days, int longest)
    {
        if (days < 1)
            throw new InvalidOperationException($"{RetentionOptions.Section}:{name} must be at least 1.");
        if (days > longest)
            throw new InvalidOperationException($"{RetentionOptions.Section}:{name} can't be more than {longest}.");
    }
}
