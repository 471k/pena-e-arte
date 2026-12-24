using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>The confirmation email of a sign-up is the first one of its minute, and goes out whatever the count says.</summary>
public class SignUpMailCountsTests
{
    [Fact]
    public async Task ASignUpsConfirmation_IsCountedAndAlwaysSent()
    {
        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns((true, Guid.NewGuid(), Array.Empty<string>()));
        identity.GenerateEmailConfirmationTokenAsync(Arg.Any<Guid>()).Returns("token");
        IAuthMailPace mailPace = Substitute.For<IAuthMailPace>();
        mailPace.TryTakeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(TimeSpan.FromMinutes(1));
        INotificationService notifications = Substitute.For<INotificationService>();
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.test");

        await new RegisterUserHandler(
                identity, FakeDbContext.Create(), Substitute.For<IEmailRenderer>(), notifications, settings, mailPace,
                NullLogger<RegisterUserHandler>.Instance)
            .Handle(new RegisterUserCommand(new RegisterUserRequest("ana@example.com", "Password1!", "client", null)), default);

        await mailPace.Received(1).TryTakeAsync(AuthMailKinds.ConfirmEmail, "ana@example.com", Arg.Any<CancellationToken>());
        await notifications.Received(1).SendEmailAsync(
            "ana@example.com", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        identity.ReceivedCalls().Should().NotBeEmpty();
    }
}
