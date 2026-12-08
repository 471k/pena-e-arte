using Pena_e_Arte.Application.Notifications;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>W3: an SMS allowance that never runs out, for tests about something other than the allowance.</summary>
public sealed class UnlimitedSmsAllowance : ISmsAllowance
{
    public Task<bool> CanSendAsync(Guid studioId, CancellationToken ct = default) => Task.FromResult(true);
    public Task<int> CountSentThisMonthAsync(Guid studioId, CancellationToken ct = default) => Task.FromResult(0);
    public Task InvalidateSmsUsageAsync(Guid studioId, CancellationToken ct = default) => Task.CompletedTask;
    public Task<SmsFallbackResult> FallBackAsync(SmsFallback fallback, CancellationToken ct = default) =>
        throw new InvalidOperationException("An unlimited allowance never falls back.");
}
