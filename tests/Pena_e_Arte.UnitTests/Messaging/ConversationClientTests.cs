using System.Text.Json;
using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Messaging;

/// <summary>MESSAGES-REST step 3: what staff see about a client beside their conversation.</summary>
public class ConversationClientTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Studio _studio = new() { Name = "Demo Studio", Slug = "demo-studio", Currency = "ALL" };
    private readonly Artist _artist;
    private readonly Artist _colleague;
    private readonly Client _client;
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));

    public ConversationClientTests()
    {
        _artist = new Artist { StudioId = _studio.Id, UserId = Guid.NewGuid(), FirstName = "Bora", LastName = "Demo" };
        _colleague = new Artist { StudioId = _studio.Id, UserId = Guid.NewGuid(), FirstName = "Dritan", LastName = "Demo" };
        _client = new Client
        {
            StudioId = _studio.Id,
            UserId = Guid.NewGuid(),
            FirstName = "Ana",
            LastName = "Demo",
            Email = "ana@example.test",
            Phone = "+355690000001",
        };
        _db.AddRange(_studio, _artist, _colleague, _client);
        _db.SaveChanges();
    }

    [Fact]
    public async Task TheOwner_SeesTheNextAppointment_ItsDepositAndConsentForm_AndTheLatestDesign()
    {
        Service service = new() { StudioId = _studio.Id, Name = "Full day", RequiresConsentForm = true };
        Appointment next = Book(_artist, daysAhead: 3, a => { a.Service = service; a.DepositAmount = 5000m; a.DurationMinutes = 240; });
        Book(_artist, daysAhead: 9);
        Design(_artist, "Old idea", daysAgo: 9);
        Design latest = Design(_colleague, "Peony sleeve", daysAgo: 1, withVersion: true);

        ConversationClientResponse panel = await AskAsync(_owner, "owner");

        (panel.ClientId, panel.FirstName, panel.LastName).Should().Be((_client.Id, "Ana", "Demo"));
        panel.NextAppointment.Should().Be(new ConversationClientAppointmentResponse(
            next.Id, next.Date, 240, "Full day", "Bora Demo", "Confirmed", 5000m, "ALL", "Not paid yet", "Not signed yet", null));
        panel.LatestDesign.Should().Be(new ConversationClientDesignResponse(latest.Id, "Peony sleeve", "InReview", "Client"));
    }

    [Fact]
    public async Task TheClientsOwnArtist_SeesTheConsentForm_AndOnlyTheirOwnDesigns()
    {
        Appointment next = Book(_artist, daysAhead: 3);
        ConsentForm form = new() { StudioId = _studio.Id, ClientId = _client.Id, AppointmentId = next.Id, SignedAt = _clock.Now.UtcDateTime };
        _db.ConsentForms.Add(form);
        Design(_artist, "Mine", daysAgo: 5);
        Design(_colleague, "Somebody else's", daysAgo: 1);

        ConversationClientResponse panel = await AskAsync(_artist.UserId!.Value, "artist");

        panel.NextAppointment!.ConsentState.Should().Be("Signed");
        panel.NextAppointment.ConsentFormId.Should().Be(form.Id);
        panel.LatestDesign!.Title.Should().Be("Mine", "an artist can't open a colleague's design");
    }

    [Fact]
    public async Task AnArtistWhoseClientThisIsNot_SeesTheAppointment_WithoutTheConsentForm()
    {
        Appointment next = Book(_colleague, daysAhead: 3);
        _db.ConsentForms.Add(new ConsentForm { StudioId = _studio.Id, ClientId = _client.Id, AppointmentId = next.Id, SignedAt = _clock.Now.UtcDateTime });

        ConversationClientResponse panel = await AskAsync(_artist.UserId!.Value, "artist");

        panel.NextAppointment!.ArtistName.Should().Be("Dritan Demo");
        panel.NextAppointment.ConsentState.Should().BeNull();
        panel.NextAppointment.ConsentFormId.Should().BeNull();
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending, 60, true)]
    [InlineData(AppointmentStatus.Confirmed, 60, true)]
    [InlineData(AppointmentStatus.Confirmed, -30, true)]  // running now: it ends in 30 minutes
    [InlineData(AppointmentStatus.Confirmed, -60, false)] // ended this very moment
    [InlineData(AppointmentStatus.Cancelled, 60, false)]
    [InlineData(AppointmentStatus.Completed, -30, false)]
    [InlineData(AppointmentStatus.NoShow, -30, false)]
    public async Task TheNextAppointment_IsPendingOrConfirmed_AndHasNotEnded(AppointmentStatus status, int startsInMinutes, bool shown)
    {
        Book(_artist, daysAhead: 0, a =>
        {
            a.Status = status;
            a.Date = _clock.Now.UtcDateTime.AddMinutes(startsInMinutes);
            a.EndDate = a.Date.AddMinutes(60);
        });

        (await AskAsync(_owner, "owner")).NextAppointment.Should().Match<ConversationClientAppointmentResponse?>(a => (a != null) == shown);
    }

    [Theory]
    [InlineData(0, DepositStatus.Pending, null, "Nothing due")]
    [InlineData(5000, DepositStatus.Pending, null, "Not paid yet")]
    [InlineData(5000, DepositStatus.Pending, PaymentStatus.CashPending, "Cash not received yet")]
    [InlineData(5000, DepositStatus.Pending, PaymentStatus.Captured, "Secured")]
    [InlineData(5000, DepositStatus.Paid, null, "Secured")]
    public async Task TheDeposit_IsWordedLikeThePreparationCard(int amount, DepositStatus deposit, PaymentStatus? payment, string expected)
    {
        Appointment next = Book(_artist, daysAhead: 3, a => { a.DepositAmount = amount; a.DepositStatus = deposit; });
        if (payment is { } status)
            _db.Payments.Add(new Payment { StudioId = _studio.Id, AppointmentId = next.Id, Amount = amount, Currency = "ALL", Status = status });

        ConversationClientResponse panel = await AskAsync(_owner, "owner");

        panel.NextAppointment!.DepositState.Should().Be(expected);
        panel.NextAppointment.ConsentState.Should().Be("Not needed");
    }

    [Fact]
    public async Task NothingBookedOrDrawn_IsAnAnswerToo()
    {
        ConversationClientResponse panel = await AskAsync(_owner, "owner");

        panel.NextAppointment.Should().BeNull();
        panel.LatestDesign.Should().BeNull();
    }

    [Fact]
    public async Task TheAnswer_HoldsNoContactDetailAndNoHealthData()
    {
        _db.ClientProfiles.Add(new ClientProfile { StudioId = _studio.Id, ClientId = _client.Id, Allergies = "Latex" });
        Book(_artist, daysAhead: 3, a => a.Notes = "A private note");

        string json = JsonSerializer.Serialize(await AskAsync(_owner, "owner"));

        foreach (string secret in new[] { "example.test", "+355", "Latex", "private note" }) json.Should().NotContain(secret);
        foreach (string field in new[] { "email", "phone", "birth", "allerg", "health", "medical", "note" })
            json.Should().NotContainEquivalentOf(field);
    }

    [Fact]
    public async Task SomebodyOutsideTheConversation_IsRefused()
    {
        Conversation conversation = Conversation.Create(_studio.Id, _client.UserId!.Value, "client", _artist.UserId!.Value, "artist");
        _db.Conversations.Add(conversation);
        await _db.SaveChangesAsync();

        await FluentActions.Awaiting(() => HandleAsync(_owner, "owner", conversation.Id)).Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task AConversationBetweenColleagues_OrWithAClientWhoIsGone_HasNoClientToShow()
    {
        Conversation staff = Conversation.Create(_studio.Id, _artist.UserId!.Value, "artist", _owner, "owner");
        Conversation gone = Conversation.Create(_studio.Id, Guid.NewGuid(), "client", _owner, "owner");
        _db.Conversations.AddRange(staff, gone);
        await _db.SaveChangesAsync();

        await FluentActions.Awaiting(() => HandleAsync(_owner, "owner", staff.Id)).Should().ThrowAsync<NotFoundException>();
        await FluentActions.Awaiting(() => HandleAsync(_owner, "owner", gone.Id)).Should().ThrowAsync<NotFoundException>();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private Appointment Book(Artist artist, int daysAhead, Action<Appointment>? change = null)
    {
        DateTime start = _clock.Now.UtcDateTime.AddDays(daysAhead);
        Appointment appointment = new()
        {
            StudioId = _studio.Id,
            ClientId = _client.Id,
            ArtistId = artist.Id,
            Status = AppointmentStatus.Confirmed,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
        };
        change?.Invoke(appointment);
        _db.Appointments.Add(appointment);
        return appointment;
    }

    private Design Design(Artist artist, string title, int daysAgo, bool withVersion = false)
    {
        Design design = new()
        {
            StudioId = _studio.Id,
            ClientId = _client.Id,
            ArtistId = artist.Id,
            Title = title,
            CreatedAt = _clock.Now.UtcDateTime.AddDays(-daysAgo),
        };
        if (withVersion) design.Revisions.Add(new DesignRevision { StudioId = _studio.Id, VersionNumber = 1, FileUrl = "designs/1.webp" });
        _db.Designs.Add(design);
        return design;
    }

    private async Task<ConversationClientResponse> AskAsync(Guid who, string role)
    {
        Conversation conversation = Conversation.Create(_studio.Id, _client.UserId!.Value, "client", who, role);
        _db.Conversations.Add(conversation);
        await _db.SaveChangesAsync();
        return await HandleAsync(who, role, conversation.Id);
    }

    private Task<ConversationClientResponse> HandleAsync(Guid who, string role, Guid conversationId)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(who);
        user.Role.Returns(role);
        return new GetConversationClientHandler(_db, user, _clock).Handle(new GetConversationClientQuery(conversationId), default);
    }
}
