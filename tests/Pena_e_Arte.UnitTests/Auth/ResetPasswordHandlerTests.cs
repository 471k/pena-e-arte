using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class ResetPasswordHandlerTests
{
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();

    private readonly FakeDbContext _db = FakeDbContext.Create();

    private ResetPasswordHandler CreateSut() => new(_identity, ConfirmedAccounts.Linker(_db, _identity));

    // The reset link came by email, so using it confirmed the address (IdentityService does that part).
    [Fact]
    public async Task Handle_ValidReset_LinksTheStudiosRecord()
    {
        Guid userId = Guid.NewGuid();
        Client record = new() { StudioId = Guid.NewGuid(), FirstName = "Ana", LastName = "Hoxha", Email = "ana@test.com" };
        _db.Clients.Add(record);
        await _db.SaveChangesAsync();
        _identity.HasClientAccount(userId, "ana@test.com", confirmed: true, record.StudioId);
        _identity.ResetPasswordAsync("ana@test.com", "tok", "NewPass1!")
                 .Returns((true, Array.Empty<string>(), false, userId));

        await CreateSut().Handle(
            new ResetPasswordCommand(new ResetPasswordRequest("ana@test.com", "tok", "NewPass1!")), default);

        record.UserId.Should().Be(userId);
    }

    [Fact]
    public async Task Handle_ValidReset_DoesNotThrow()
    {
        _identity.ResetPasswordAsync("owner@test.com", "tok", "NewPass1!")
                 .Returns((true, Array.Empty<string>(), false, Guid.NewGuid()));

        Func<Task> act = () => CreateSut().Handle(
            new ResetPasswordCommand(new ResetPasswordRequest("owner@test.com", "tok", "NewPass1!")), default);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Handle_TokenInvalid_ThrowsPasswordResetTokenInvalidException()
    {
        _identity.ResetPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
                 .Returns((false, new[] { "Invalid token." }, true, null));

        Func<Task> act = () => CreateSut().Handle(
            new ResetPasswordCommand(new ResetPasswordRequest("owner@test.com", "expired-tok", "NewPass1!")), default);

        await act.Should().ThrowAsync<PasswordResetTokenInvalidException>();
    }

    [Fact]
    public async Task Handle_PasswordPolicyFailure_ThrowsBusinessRuleViolationException()
    {
        _identity.ResetPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
                 .Returns((false, new[] { "Passwords must have at least one digit." }, false, null));

        Func<Task> act = () => CreateSut().Handle(
            new ResetPasswordCommand(new ResetPasswordRequest("owner@test.com", "tok", "weakpassword")), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Passwords must have at least one digit.");
    }
}
