using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Common;

public class ClientRecordLinkerTests
{
    private const string Email = "ana@example.com";
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 20, 0, 0, TimeSpan.Zero);

    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _studioId = Guid.NewGuid();

    private ClientRecordLinker CreateSut() => ConfirmedAccounts.Linker(_db, _identity, new FixedTimeProvider(Now));

    private async Task<Client> RecordAsync(
        Guid? studioId = null, string email = Email, Guid? userId = null, DateTime? deletedAt = null)
    {
        Client record = new()
        {
            StudioId = studioId ?? _studioId,
            FirstName = "Ana",
            LastName = "Hoxha",
            Email = email,
            UserId = userId,
            DeletedAt = deletedAt,
        };
        _db.Clients.Add(record);
        await _db.SaveChangesAsync();
        return record;
    }

    [Fact]
    public async Task AConfirmedEmail_LinksTheStudiosRecord()
    {
        Client record = await RecordAsync();
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId);

        int linked = await CreateSut().LinkAsync(_userId, default);

        linked.Should().Be(1);
        record.UserId.Should().Be(_userId);
        record.UpdatedAt.Should().Be(Now.UtcDateTime);
        record.FirstName.Should().Be("Ana");
    }

    [Fact]
    public async Task AnUnconfirmedEmail_LinksNothing()
    {
        Client record = await RecordAsync();
        _identity.HasClientAccount(_userId, Email, confirmed: false, _studioId);

        (await CreateSut().LinkAsync(_userId, default)).Should().Be(0);

        record.UserId.Should().BeNull();
    }

    [Fact]
    public async Task ARecordTheAccountAlreadyHasThere_StaysTheOnlyOne()
    {
        // The client's own record has an older email; the studio's record has today's.
        await RecordAsync(email: "old@example.com", userId: _userId);
        Client studios = await RecordAsync();
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId);

        (await CreateSut().LinkAsync(_userId, default)).Should().Be(0);

        studios.UserId.Should().BeNull();
    }

    [Fact]
    public async Task ADeletedRecord_StaysUnlinked()
    {
        Client deleted = await RecordAsync(deletedAt: Now.UtcDateTime.AddDays(-3));
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId);

        (await CreateSut().LinkAsync(_userId, default)).Should().Be(0);

        deleted.UserId.Should().BeNull();
        deleted.DeletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ARecordOfAnotherAccount_StaysTheirs()
    {
        Guid someoneElse = Guid.NewGuid();
        Client theirs = await RecordAsync(userId: someoneElse);
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId);

        (await CreateSut().LinkAsync(_userId, default)).Should().Be(0);

        theirs.UserId.Should().Be(someoneElse);
    }

    [Fact]
    public async Task TwoStudiosOfTheAccount_AreBothLinked_AndAThirdStudioIsNot()
    {
        Guid second = Guid.NewGuid();
        Client atFirst = await RecordAsync();
        Client atSecond = await RecordAsync(studioId: second);
        Client elsewhere = await RecordAsync(studioId: Guid.NewGuid());
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId, second);

        (await CreateSut().LinkAsync(_userId, default)).Should().Be(2);

        atFirst.UserId.Should().Be(_userId);
        atSecond.UserId.Should().Be(_userId);
        elsewhere.UserId.Should().BeNull();
    }

    [Fact]
    public async Task CalledTwice_TheSecondCallChangesNothing()
    {
        await RecordAsync();
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId);
        await CreateSut().LinkAsync(_userId, default);

        (await CreateSut().LinkAsync(_userId, default)).Should().Be(0);
    }

    // Erasure and retention act on the account behind a client record, so it must never be an owner's or an artist's.
    [Fact]
    public async Task AStaffAccount_IsNeverPutBehindAClientRecord()
    {
        Client record = await RecordAsync();
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId);
        _identity.GetUserRolesAsync(_userId, Arg.Any<CancellationToken>()).Returns(["owner"]);

        (await CreateSut().LinkAsync(_userId, default)).Should().Be(0);

        record.UserId.Should().BeNull();
    }

    [Fact]
    public async Task TryLink_AFailureDoesNotReachTheCaller()
    {
        _identity.HasClientAccount(_userId, Email, confirmed: true, _studioId);
        _identity.GetTenantIdsAsync(_userId, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));

        Func<Task> act = () => CreateSut().TryLinkAsync(_userId, default);

        await act.Should().NotThrowAsync();
    }
}
