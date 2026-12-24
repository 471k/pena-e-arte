using MediatR;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// SIGNUP-CLEANUP (21 Dec 2026): POST /studios/register and its RegisterStudioHandler are gone; the studio rules their
/// tests checked (web address, referral code, NIPT, currency, time zone, hours, trial) now run through the one sign-up
/// path, RegisterStudioOwnerHandler, with a password and an identity service that always creates the account.
/// </summary>
public static class OwnerSignUp
{
    public const string Password = "Password1!";

    public static RegisterStudioOwnerHandler Handler(
        IAppDbContext db, IJobScheduler jobs, ISender sender, TimeProvider clock, ILogger<RegisterStudioOwnerHandler> logger)
    {
        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.GetUserIdByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((Guid?)null);
        identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns(_ => (true, Guid.NewGuid(), Array.Empty<string>()));
        identity.GenerateEmailConfirmationTokenAsync(Arg.Any<Guid>()).Returns("token");

        IAppSettings appSettings = Substitute.For<IAppSettings>();
        appSettings.BaseUrl.Returns("https://app.test");
        IEmailRenderer emailRenderer = Substitute.For<IEmailRenderer>();
        emailRenderer.RenderEmailVerification(Arg.Any<string>()).Returns("body");

        return new RegisterStudioOwnerHandler(
            db, identity, Substitute.For<IOAuthTokenValidator>(), jobs, sender, emailRenderer,
            Substitute.For<INotificationService>(), appSettings, Substitute.For<IAuthMailPace>(), clock, logger);
    }

    public static RegisterStudioOwnerCommand Command(RegisterStudioRequest studio) =>
        new(new RegisterStudioOwnerRequest(studio, Password));
}
