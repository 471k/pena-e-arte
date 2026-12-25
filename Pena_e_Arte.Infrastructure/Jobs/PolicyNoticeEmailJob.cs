using Hangfire;
using MediatR;
using Pena_e_Arte.Application.Legal.Commands;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// PRIVACY-NOTICE: every ten minutes, the emails that tell account holders about a change of the Privacy Policy
/// (<see cref="SendPolicyNoticeEmailsCommand"/>). Does nothing while <c>PolicyNotice:EffectiveDate</c> isn't set.
/// </summary>
/// <remarks>Retries are off: the next run reads the same rows. One run at a time, so nobody gets two emails at once.</remarks>
[AutomaticRetry(Attempts = 0)]
[DisableConcurrentExecution(timeoutInSeconds: 60)]
public class PolicyNoticeEmailJob(ISender sender)
{
    public async Task RunAsync(CancellationToken ct = default) =>
        await sender.Send(new SendPolicyNoticeEmailsCommand(), ct);
}
