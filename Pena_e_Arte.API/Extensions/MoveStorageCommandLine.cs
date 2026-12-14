using MediatR;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Extensions;

/// <summary>
/// RUN10: the private-storage move as a one-off Job, for runs too long for a request or with no admin signed in:
/// <c>dotnet Pena_e_Arte.API.dll move-storage {1|2} {DryRun|Move|Reverse}</c>. Same command, validation and audit entry
/// as the admin page; the entry has no actor. It migrates nothing, seeds nothing and serves nothing.
/// </summary>
public static class MoveStorageCommandLine
{
    public const string Verb = "move-storage";

    /// <returns>The process exit code: 0 when the run finished, 1 when it stopped early.</returns>
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        if (args.Length != 3 || !int.TryParse(args[1], out int step))
            throw new ArgumentException($"Expected: {Verb} <1|2> <DryRun|Move|Reverse>.", nameof(args));

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        ISender sender = scope.ServiceProvider.GetRequiredService<ISender>();
        StorageMoveResponse result = await sender.Send(
            new MoveFilesToPrivateStorageCommand(new MoveFilesToPrivateStorageRequest(step, args[2])));
        return result.StoppedBecause is null ? 0 : 1;
    }
}
