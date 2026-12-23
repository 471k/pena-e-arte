using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class ConfirmEmailHandlerTests
{
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();

    private readonly FakeDbContext _db = FakeDbContext.Create();

    private ConfirmEmailHandler CreateSut() => new(_identity, ConfirmedAccounts.Linker(_db, _identity));

    private async Task<Client> StudiosRecordAsync(Guid userId, bool confirmed)
    {
        Client record = new() { StudioId = Guid.NewGuid(), FirstName = "Ana", LastName = "Hoxha", Email = "ana@example.com" };
        _db.Clients.Add(record);
        await _db.SaveChangesAsync();
        _identity.HasClientAccount(userId, "ana@example.com", confirmed, record.StudioId);
        return record;
    }

    [Fact]
    public async Task Handle_Confirmed_LinksTheStudiosRecord_AndASecondPressChangesNothing()
    {
        Guid userId = Guid.NewGuid();
        Client record = await StudiosRecordAsync(userId, confirmed: true);
        _identity.ConfirmEmailAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>())
                 .Returns((true, Array.Empty<string>()));

        await CreateSut().Handle(new ConfirmEmailCommand(userId, "token"), default);
        DateTime linkedAt = record.UpdatedAt;
        await CreateSut().Handle(new ConfirmEmailCommand(userId, "token"), default);

        record.UserId.Should().Be(userId);
        record.UpdatedAt.Should().Be(linkedAt);
    }

    [Fact]
    public async Task Handle_InvalidToken_LinksNothing()
    {
        Guid userId = Guid.NewGuid();
        Client record = await StudiosRecordAsync(userId, confirmed: false);
        _identity.ConfirmEmailAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>())
                 .Returns((false, new[] { "Invalid token." }));

        Func<Task> act = () => CreateSut().Handle(new ConfirmEmailCommand(userId, "bad"), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        record.UserId.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ValidToken_DoesNotThrow()
    {
        Guid userId = Guid.NewGuid();
        _identity.ConfirmEmailAsync(userId, "valid-token", Arg.Any<CancellationToken>())
                 .Returns((true, Array.Empty<string>()));

        Func<Task> act = () => CreateSut().Handle(new ConfirmEmailCommand(userId, "valid-token"), default);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Handle_InvalidToken_ThrowsBusinessRuleViolationException()
    {
        Guid userId = Guid.NewGuid();
        _identity.ConfirmEmailAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                 .Returns((false, new[] { "Invalid token." }));

        Func<Task> act = () => CreateSut().Handle(new ConfirmEmailCommand(userId, "bad-token"), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Invalid token.");
    }

    [Fact]
    public async Task Handle_CallsConfirmWithCorrectArguments()
    {
        Guid userId = Guid.NewGuid();
        string token = "tok123";
        _identity.ConfirmEmailAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                 .Returns((true, Array.Empty<string>()));

        await CreateSut().Handle(new ConfirmEmailCommand(userId, token), default);

        await _identity.Received(1).ConfirmEmailAsync(userId, token, Arg.Any<CancellationToken>());
    }
}
