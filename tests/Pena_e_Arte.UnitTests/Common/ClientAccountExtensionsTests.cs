using FluentAssertions;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Common;

public class ClientAccountExtensionsTests
{
    private const string Email = "ana@example.com";
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private static FakeCurrentUser Caller(bool emailConfirmed, string role = "client") =>
        new(Guid.NewGuid(), role, Email, EmailConfirmed: emailConfirmed);

    private async Task<Client> StudiosRecordAsync()
    {
        Client record = new() { StudioId = Guid.NewGuid(), FirstName = "Ana", LastName = "Hoxha", Email = Email };
        _db.Clients.Add(record);
        await _db.SaveChangesAsync();
        return record;
    }

    [Fact]
    public async Task FindClientForUser_ConfirmedEmail_LinksTheStudiosRecord()
    {
        Client record = await StudiosRecordAsync();
        FakeCurrentUser caller = Caller(emailConfirmed: true);

        Client? found = await _db.FindClientForUserAsync(caller, default);

        found!.Id.Should().Be(record.Id);
        record.UserId.Should().Be(caller.UserId);
    }

    [Fact]
    public async Task FindClientForUser_UnconfirmedEmail_FindsNothing_AndLinksNothing()
    {
        Client record = await StudiosRecordAsync();

        (await _db.FindClientForUserAsync(Caller(emailConfirmed: false), default)).Should().BeNull();

        record.UserId.Should().BeNull();
    }

    [Fact]
    public async Task FindClientForUser_TheAccountsOwnRecord_IsFoundWithoutAConfirmedEmail()
    {
        Client record = await StudiosRecordAsync();
        FakeCurrentUser caller = Caller(emailConfirmed: false);
        record.UserId = caller.UserId;
        await _db.SaveChangesAsync();

        (await _db.FindClientForUserAsync(caller, default))!.Id.Should().Be(record.Id);
    }

    [Fact]
    public async Task RequireClientForUser_WithARecord_ReturnsIt()
    {
        Client record = await StudiosRecordAsync();

        (await _db.RequireClientForUserAsync(Caller(emailConfirmed: true), default)).Id.Should().Be(record.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequireClientForUser_UnconfirmedEmail_SaysConfirmFirst_WhetherOrNotTheStudioHasARecord(bool studioHasOne)
    {
        if (studioHasOne) await StudiosRecordAsync();

        Func<Task> act = () => _db.RequireClientForUserAsync(Caller(emailConfirmed: false), default);

        await act.Should().ThrowAsync<EmailNotConfirmedException>()
            .WithMessage("Confirm your email first. We sent a link to it.");
    }

    [Theory]
    [InlineData("client", true)]
    [InlineData("owner", false)]
    public async Task RequireClientForUser_NoRecordOtherwise_IsNotFound(string role, bool emailConfirmed)
    {
        Func<Task> act = () => _db.RequireClientForUserAsync(Caller(emailConfirmed, role), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }
}
