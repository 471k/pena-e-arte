using MediatR;
using Pena_e_Arte.Application.Auth.TwoStep;

namespace Pena_e_Arte.API.Extensions;

/// <summary>
/// AUTH-SECOND-STEP: a platform admin lost the phone and the recovery codes. A one-off run of the API image, like
/// <see cref="MoveStorageCommandLine"/>: <c>dotnet Pena_e_Arte.API.dll turn-off-two-step {user id}</c>. It writes the id and
/// the result, never a key, a code or an address. docs/infra/admin-lost-phone-runbook.md says who may run it.
/// </summary>
public static class TurnOffTwoStepCommandLine
{
    public const string Verb = "turn-off-two-step";

    /// <returns>The process exit code: 0 when it is off now, 1 when the account isn't a platform admin's.</returns>
    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        if (args.Length != 2 || !Guid.TryParse(args[1], out Guid userId))
            throw new ArgumentException($"Expected: {Verb} <user id>.", nameof(args));

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        TwoStepOnServer result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new TurnOffTwoStepOnServerCommand(userId));
        scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TurnOffTwoStepCommandLine))
            .LogInformation("Two-step sign-in of user {UserId}, command on the server: {Result}", userId, result);
        return result is TwoStepOnServer.SwitchedOff or TwoStepOnServer.WasNotOn ? 0 : 1;
    }
}
