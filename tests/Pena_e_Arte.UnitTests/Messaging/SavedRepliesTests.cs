using FluentAssertions;
using FluentValidation.TestHelper;
using NSubstitute;
using Pena_e_Arte.Application.SavedReplies.Commands;
using Pena_e_Arte.Application.SavedReplies.Queries;
using Pena_e_Arte.Application.SavedReplies.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Messaging;

/// <summary>MESSAGES-REST step 3: the texts a studio's team keeps for messages it writes often.</summary>
public class SavedRepliesTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _studio = Guid.NewGuid();
    private readonly Guid _artist = Guid.NewGuid();
    private readonly Guid _otherArtist = Guid.NewGuid();
    private readonly Guid _owner = Guid.NewGuid();

    [Fact]
    public async Task Everybody_SeesAll_ByTitle_AndKnowsWhichTheyMayChange()
    {
        await CreateAsync(_artist, "artist", "Price list", "From 5,000 lek.");
        await CreateAsync(_otherArtist, "artist", "Aftercare", "Keep it clean.");

        List<SavedReplyResponse> forArtist = await ListAsync(_artist, "artist");
        forArtist.Select(r => (r.Title, r.CanEdit)).Should().Equal(("Aftercare", false), ("Price list", true));

        (await ListAsync(_owner, "owner")).Should().OnlyContain(r => r.CanEdit);
    }

    [Fact]
    public async Task Create_TrimsAndKeepsTheStudioAndTheAuthor()
    {
        SavedReplyResponse reply = await CreateAsync(_artist, "artist", "  Price list ", " From 5,000 lek.\nAsk me.  ");

        reply.Title.Should().Be("Price list");
        reply.Body.Should().Be("From 5,000 lek.\nAsk me.");
        SavedReply stored = _db.SavedReplies.Single();
        stored.StudioId.Should().Be(_studio);
        stored.CreatedByUserId.Should().Be(_artist);
    }

    [Fact]
    public async Task AnArtist_ChangesTheirOwn_AndSomebodyElsesIsNotFound()
    {
        SavedReplyResponse mine = await CreateAsync(_artist, "artist", "Mine", "Mine");
        SavedReplyResponse theirs = await CreateAsync(_otherArtist, "artist", "Theirs", "Theirs");

        (await UpdateAsync(_artist, "artist", mine.Id, "Mine again")).Title.Should().Be("Mine again");
        await FluentActions.Awaiting(() => UpdateAsync(_artist, "artist", theirs.Id, "Taken")).Should().ThrowAsync<NotFoundException>();
        await FluentActions.Awaiting(() => DeleteAsync(_artist, "artist", theirs.Id)).Should().ThrowAsync<NotFoundException>();

        _db.SavedReplies.Single(r => r.Id == theirs.Id).Should().Match<SavedReply>(r => r.Title == "Theirs" && r.DeletedAt == null);
    }

    [Fact]
    public async Task TheOwner_ChangesAndDeletesAll()
    {
        SavedReplyResponse reply = await CreateAsync(_artist, "artist", "Price list", "Old");

        (await UpdateAsync(_owner, "owner", reply.Id, "New list")).Title.Should().Be("New list");
        await DeleteAsync(_owner, "owner", reply.Id);

        _db.SavedReplies.Single().DeletedAt.Should().NotBeNull("a deleted reply is kept as deleted, like the studio's other lists");
    }

    [Fact]
    public async Task TheFiftieth_IsKept_AndTheFiftyFirstIsRefusedWithTheReason()
    {
        for (int i = 1; i <= 50; i++) await CreateAsync(_artist, "artist", $"Reply {i}", "Text");
        _db.SavedReplies.Should().HaveCount(50);

        (await FluentActions.Awaiting(() => CreateAsync(_owner, "owner", "One more", "Text")).Should().ThrowAsync<ConflictException>())
            .WithMessage("You have 50 saved replies, the most a studio can keep. Delete one to add another.");
        _db.SavedReplies.Should().HaveCount(50);
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(80, 2000, true)]
    [InlineData(81, 2000, false)]
    [InlineData(80, 2001, false)]
    [InlineData(0, 1, false)]
    [InlineData(1, 0, false)]
    public void TitleAndText_HaveTheirLimits(int title, int body, bool valid)
    {
        SaveReplyRequest request = new(new string('t', title), new string('b', body));
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.IsSet.Returns(true);

        new CreateSavedReplyValidator(tenant).TestValidate(new CreateSavedReplyCommand(request)).IsValid.Should().Be(valid);
        new UpdateSavedReplyValidator().TestValidate(new UpdateSavedReplyCommand(Guid.NewGuid(), request)).IsValid.Should().Be(valid);
    }

    [Fact]
    public void WithoutAStudio_NothingIsSaved() =>
        new CreateSavedReplyValidator(Substitute.For<ICurrentTenant>())
            .TestValidate(new CreateSavedReplyCommand(new SaveReplyRequest("Title", "Text"))).IsValid.Should().BeFalse();

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private static ICurrentUser User(Guid id, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(role);
        return user;
    }

    private Task<SavedReplyResponse> CreateAsync(Guid who, string role, string title, string body)
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_studio);
        return new CreateSavedReplyHandler(_db, tenant, User(who, role), TimeProvider.System)
            .Handle(new CreateSavedReplyCommand(new SaveReplyRequest(title, body)), default);
    }

    private Task<SavedReplyResponse> UpdateAsync(Guid who, string role, Guid id, string title) =>
        new UpdateSavedReplyHandler(_db, User(who, role), TimeProvider.System)
            .Handle(new UpdateSavedReplyCommand(id, new SaveReplyRequest(title, "Text")), default);

    private Task DeleteAsync(Guid who, string role, Guid id) =>
        new DeleteSavedReplyHandler(_db, User(who, role), TimeProvider.System).Handle(new DeleteSavedReplyCommand(id), default);

    private Task<List<SavedReplyResponse>> ListAsync(Guid who, string role) =>
        new GetSavedRepliesHandler(_db, User(who, role)).Handle(new GetSavedRepliesQuery(), default);
}
