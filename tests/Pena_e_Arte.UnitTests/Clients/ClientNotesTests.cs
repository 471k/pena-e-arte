using FluentAssertions;
using FluentValidation.TestHelper;
using NSubstitute;
using Pena_e_Arte.Application.ClientNotes.Commands;
using Pena_e_Arte.Application.ClientNotes.Queries;
using Pena_e_Arte.Application.ClientNotes.Validators;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Clients;

/// <summary>MESSAGES-REST P4: what the team writes about a client for each other. The studio filter, both deletion paths and
/// what a client can ask for: ClientNotesIntegrationTests.</summary>
public class ClientNotesTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly SettableClock _clock = new() { Now = Noon };
    private readonly Guid _studio = Guid.NewGuid();
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _artist = Guid.NewGuid();
    private readonly Guid _otherArtist = Guid.NewGuid();
    private readonly Client _client;

    public ClientNotesTests()
    {
        Artist theirs = new() { StudioId = _studio, UserId = _artist, FirstName = "Bora", LastName = "Demo", Email = "bora@example.test" };
        Artist colleague = new() { StudioId = _studio, UserId = _otherArtist, FirstName = "Dritan", LastName = "Demo", Email = "dritan@example.test" };
        _client = new Client { StudioId = _studio, ArtistId = theirs.Id, FirstName = "Ana", LastName = "Demo", Email = "ana@example.test" };
        _db.AddRange(theirs, colleague, _client);
        _db.SaveChanges();
        _identity.GetUserEmailAsync(_owner, Arg.Any<CancellationToken>()).Returns("owner@example.test");
        _identity.GetUserDisplayNameAsync("owner@example.test", Arg.Any<CancellationToken>()).Returns("Olta Demo");
    }

    [Fact]
    public async Task TheOwnerAndTheClientsArtist_SeeAllNotes_NewestFirst_WithWhatEachMayDo()
    {
        await AddAsync(_artist, "artist", "  Likes to talk\nabout music. ");
        _clock.Now = Noon.AddMinutes(5);
        await AddAsync(_owner, "owner", "Pays in cash.");

        List<ClientNoteResponse> forArtist = await ListAsync(_artist, "artist");
        forArtist.Select(n => (n.AuthorName, n.Body, n.CanEdit, n.CanDelete)).Should().Equal(
            ("Olta Demo", "Pays in cash.", false, false),
            ("Bora Demo", "Likes to talk\nabout music.", true, true));

        List<ClientNoteResponse> forOwner = await ListAsync(_owner, "owner");
        forOwner.Select(n => (n.CanEdit, n.CanDelete)).Should().Equal((true, true), (false, true));
    }

    [Fact]
    public async Task AnArtistWhoseClientThisIsNot_FindsNothing_WhateverTheyTry()
    {
        ClientNoteResponse note = await AddAsync(_owner, "owner", "For the client's artist.");

        foreach (Func<Task> attempt in new Func<Task>[]
        {
            () => ListAsync(_otherArtist, "artist"),
            () => AddAsync(_otherArtist, "artist", "Mine"),
            () => EditAsync(_otherArtist, "artist", note.Id, "Mine"),
            () => DeleteAsync(_otherArtist, "artist", note.Id),
        })
            await attempt.Should().ThrowAsync<NotFoundException>();

        _db.ClientNotes.Should().ContainSingle().Which.Body.Should().Be("For the client's artist.");
    }

    [Fact]
    public async Task AnAuthorWhoIsNoLongerTheClientsArtist_LosesTheirOwnNotesToo()
    {
        ClientNoteResponse note = await AddAsync(_artist, "artist", "Mine");
        _client.ArtistId = null;
        await _db.SaveChangesAsync();

        await FluentActions.Awaiting(() => ListAsync(_artist, "artist")).Should().ThrowAsync<NotFoundException>();
        await FluentActions.Awaiting(() => DeleteAsync(_artist, "artist", note.Id)).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task OnlyTheAuthorEdits_AndTheNoteSaysWhen()
    {
        ClientNoteResponse note = await AddAsync(_artist, "artist", "First");
        await FluentActions.Awaiting(() => EditAsync(_owner, "owner", note.Id, "Changed for them")).Should().ThrowAsync<NotFoundException>();

        _clock.Now = Noon.AddHours(1);
        (await EditAsync(_artist, "artist", note.Id, "First")).EditedAt.Should().BeNull("nothing changed");
        ClientNoteResponse edited = await EditAsync(_artist, "artist", note.Id, "Second");

        edited.Body.Should().Be("Second");
        edited.EditedAt.Should().Be(_clock.Now.UtcDateTime);
        edited.CreatedAt.Should().Be(Noon.UtcDateTime);
    }

    [Fact]
    public async Task TheAuthorOrTheOwnerDeletes_AndAnotherArtistOfThisClientDoesNot()
    {
        // Two artists can have the same client: one by assignment, one by an appointment.
        Artist second = _db.Artists.Single(a => a.UserId == _otherArtist);
        _db.Appointments.Add(new Appointment { StudioId = _studio, ClientId = _client.Id, ArtistId = second.Id, Date = Noon.UtcDateTime, EndDate = Noon.UtcDateTime.AddHours(1) });
        await _db.SaveChangesAsync();
        ClientNoteResponse first = await AddAsync(_artist, "artist", "One");
        ClientNoteResponse next = await AddAsync(_artist, "artist", "Two");

        (await ListAsync(_otherArtist, "artist")).Should().HaveCount(2).And.OnlyContain(n => !n.CanEdit && !n.CanDelete);
        await FluentActions.Awaiting(() => DeleteAsync(_otherArtist, "artist", first.Id)).Should().ThrowAsync<NotFoundException>();

        await DeleteAsync(_artist, "artist", first.Id);
        await DeleteAsync(_owner, "owner", next.Id);
        _db.ClientNotes.Should().HaveCount(2).And.OnlyContain(n => n.DeletedAt == Noon.UtcDateTime, "the nightly job removes them later");
    }

    [Fact]
    public async Task ANoteOfAnotherClient_IsNotFoundUnderThisOne()
    {
        Client other = new() { StudioId = _studio, ArtistId = _client.ArtistId, FirstName = "Era", LastName = "Demo", Email = "era@example.test" };
        _db.Clients.Add(other);
        await _db.SaveChangesAsync();
        ClientNoteResponse note = await AddAsync(_artist, "artist", "About Ana");

        await FluentActions.Awaiting(() => new DeleteClientNoteHandler(_db, User(_artist, "artist"), _clock)
            .Handle(new DeleteClientNoteCommand(other.Id, note.Id), default)).Should().ThrowAsync<NotFoundException>();
        (await new GetClientNotesHandler(_db, User(_artist, "artist"), _identity).Handle(new GetClientNotesQuery(other.Id, null), default)).Should().BeEmpty();
    }

    [Fact]
    public async Task Pages_AreTwentyLong_AndGoOnWhereTheLastOneEnded()
    {
        for (int i = 1; i <= 23; i++)
        {
            _clock.Now = Noon.AddMinutes(i);
            await AddAsync(_artist, "artist", $"Note {i}");
        }

        List<ClientNoteResponse> first = await ListAsync(_artist, "artist");
        List<ClientNoteResponse> second = await ListAsync(_artist, "artist", first[^1].Id);

        first.Should().HaveCount(20);
        first[0].Body.Should().Be("Note 23");
        second.Select(n => n.Body).Should().Equal("Note 3", "Note 2", "Note 1");
    }

    [Fact]
    public async Task ANoteOfSomebodyWhoLeft_KeepsTheRole_NotTheName()
    {
        await AddAsync(_artist, "artist", "Still useful");
        _db.Artists.Single(a => a.UserId == _artist).UserId = null;
        await _db.SaveChangesAsync();

        (await ListAsync(_owner, "owner")).Should().ContainSingle().Which.AuthorName.Should().Be("Artist");
    }

    [Fact]
    public async Task WhileTheClientsDataIsBeingDeleted_NobodyAddsANote()
    {
        _client.ErasureRequestedAt = Noon.UtcDateTime;
        await _db.SaveChangesAsync();

        await FluentActions.Awaiting(() => AddAsync(_owner, "owner", "Too late")).Should().ThrowAsync<ConflictException>()
            .WithMessage("This client's data is being deleted*");
        _db.ClientNotes.Should().BeEmpty();
    }

    [Fact]
    public void TheAuditRow_HasTheNotesId_AndNothingElse()
    {
        DeleteClientNoteCommand command = new(Guid.NewGuid(), Guid.NewGuid());

        command.AuditAction.Should().Be("Client.NoteDeleted");
        command.AuditTargetId.Should().Be(command.ClientId);
        AuditMetadataBuilder.Build(command).Should().Be($$"""{"noteId":"{{command.NoteId}}"}""");
    }

    [Theory]
    [InlineData("", "Write the note first.")]
    [InlineData("   ", "Write the note first.")]
    [InlineData(null, "A note can have at most 2,000 characters.")]
    public void AnEmptyOrTooLongNote_IsRefusedInWords(string? body, string message)
    {
        SaveClientNoteRequest request = new(body ?? new string('a', ClientNote.MaxBodyLength + 1));

        new AddClientNoteValidator().TestValidate(new AddClientNoteCommand(Guid.NewGuid(), request))
            .ShouldHaveValidationErrorFor("Request.Body").WithErrorMessage(message);
        new EditClientNoteValidator().TestValidate(new EditClientNoteCommand(Guid.NewGuid(), Guid.NewGuid(), request))
            .ShouldHaveValidationErrorFor("Request.Body").WithErrorMessage(message);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private sealed class SettableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static ICurrentUser User(Guid id, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(role);
        return user;
    }

    private Task<List<ClientNoteResponse>> ListAsync(Guid who, string role, Guid? before = null) =>
        new GetClientNotesHandler(_db, User(who, role), _identity).Handle(new GetClientNotesQuery(_client.Id, before), default);

    private Task<ClientNoteResponse> AddAsync(Guid who, string role, string body) =>
        new AddClientNoteHandler(_db, User(who, role), _identity, _clock)
            .Handle(new AddClientNoteCommand(_client.Id, new SaveClientNoteRequest(body)), default);

    private Task<ClientNoteResponse> EditAsync(Guid who, string role, Guid note, string body) =>
        new EditClientNoteHandler(_db, User(who, role), _identity, _clock)
            .Handle(new EditClientNoteCommand(_client.Id, note, new SaveClientNoteRequest(body)), default);

    private Task DeleteAsync(Guid who, string role, Guid note) =>
        new DeleteClientNoteHandler(_db, User(who, role), _clock).Handle(new DeleteClientNoteCommand(_client.Id, note), default);
}
