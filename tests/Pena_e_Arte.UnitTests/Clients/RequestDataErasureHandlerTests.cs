using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Clients;

public class RequestDataErasureHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly IR2Service _r2 = FakeStorage.Create();
    private readonly ListLogger<RequestDataErasureHandler> _logger = new();

    private RequestDataErasureHandler CreateSut() => new(_db, _identity, _r2, _logger);

    [Fact]
    public async Task Handle_ErasesOnlyTheTargetedClient_NeverAnotherClients()
    {
        Guid targetUserId = Guid.NewGuid();
        (Guid targetClientId, Guid targetFormId) = await SeedClientWithData(targetUserId);
        (Guid otherClientId, Guid otherFormId) = await SeedClientWithData(Guid.NewGuid());

        await CreateSut().Handle(new RequestDataErasureCommand(targetClientId), default);

        // Targeted client's data soft-deleted, marked for anonymization, login disabled.
        _db.ConsentForms.Single(f => f.Id == targetFormId).DeletedAt.Should().NotBeNull();
        _db.ClientProfiles.Single(p => p.ClientId == targetClientId).DeletedAt.Should().NotBeNull();
        _db.Clients.Single(c => c.Id == targetClientId).ErasureRequestedAt.Should().NotBeNull();
        await _identity.Received(1).DisableLoginAsync(targetUserId, Arg.Any<CancellationToken>());

        // The OTHER client's data is completely untouched.
        _db.ConsentForms.Single(f => f.Id == otherFormId).DeletedAt.Should().BeNull();
        _db.ClientProfiles.Single(p => p.ClientId == otherClientId).DeletedAt.Should().BeNull();
        _db.Clients.Single(c => c.Id == otherClientId).ErasureRequestedAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ClientBelongsToTwoStudios_ErasesBothAndDisablesLoginOnce()
    {
        Guid userId = Guid.NewGuid();
        (Guid clientAId, Guid formAId) = await SeedClientWithData(userId, Guid.NewGuid());
        (Guid clientBId, Guid formBId) = await SeedClientWithData(userId, Guid.NewGuid());

        await CreateSut().Handle(new RequestDataErasureCommand(clientAId), default);

        _db.Clients.Single(c => c.Id == clientAId).ErasureRequestedAt.Should().NotBeNull();
        _db.Clients.Single(c => c.Id == clientBId).ErasureRequestedAt.Should().NotBeNull();
        _db.ConsentForms.Single(f => f.Id == formAId).DeletedAt.Should().NotBeNull();
        _db.ConsentForms.Single(f => f.Id == formBId).DeletedAt.Should().NotBeNull();
        _db.ClientProfiles.Single(p => p.ClientId == clientAId).DeletedAt.Should().NotBeNull();
        _db.ClientProfiles.Single(p => p.ClientId == clientBId).DeletedAt.Should().NotBeNull();
        await _identity.Received(1).DisableLoginAsync(userId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_DeletesTheLoginsBookingDraftsInEveryStudio_AtOnce_AndNobodyElses()
    {
        // Phi's decision: erasure deletes saved booking drafts immediately, not after the grace window.
        Guid userId = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();
        (Guid clientAId, _) = await SeedClientWithData(userId, Guid.NewGuid());
        await SeedClientWithData(userId, studioB);
        BookingDraft mineHere = new() { StudioId = Guid.NewGuid(), UserId = userId, ExpiresAt = DateTime.UtcNow.AddDays(5) };
        mineHere.Attachments.Add(new BookingDraftAttachment { StudioId = mineHere.StudioId, DraftId = mineHere.Id, ImageUrl = "https://media.tattooos.co/a.jpg" });
        BookingDraft mineThere = new() { StudioId = studioB, UserId = userId, ExpiresAt = DateTime.UtcNow.AddDays(5) };
        BookingDraft someoneElses = new() { StudioId = studioB, UserId = Guid.NewGuid(), ExpiresAt = DateTime.UtcNow.AddDays(5) };
        _db.BookingDrafts.AddRange(mineHere, mineThere, someoneElses);
        await _db.SaveChangesAsync();

        await CreateSut().Handle(new RequestDataErasureCommand(clientAId), default);

        _db.BookingDrafts.Select(d => d.Id).Should().Equal(someoneElses.Id);
        _db.BookingDraftAttachments.Should().BeEmpty();
    }

    // RUN13 (D1/D2): intake forms, booking photos and tattoo records join the erasure, in every studio of the login,
    // stamped with the same instant as the consent forms (what a cancel matches on). Another client's stay live.
    [Fact]
    public async Task Handle_SoftDeletesIntakeFormsBookingPhotosAndTattooRecords_InEveryStudioOfTheLogin()
    {
        Guid userId = Guid.NewGuid();
        (Guid clientAId, Guid formAId) = await SeedClientWithData(userId, Guid.NewGuid());
        (Guid clientBId, _) = await SeedClientWithData(userId, Guid.NewGuid());
        (Guid otherClientId, _) = await SeedClientWithData(Guid.NewGuid());
        HealthRows a = await SeedHealthRows(clientAId);
        HealthRows b = await SeedHealthRows(clientBId);
        HealthRows other = await SeedHealthRows(otherClientId);

        await CreateSut().Handle(new RequestDataErasureCommand(clientAId), default);

        DateTime stamp = _db.ConsentForms.Single(f => f.Id == formAId).DeletedAt!.Value;
        foreach (HealthRows rows in new[] { a, b })
        {
            _db.IntakeForms.Single(i => i.Id == rows.IntakeId).DeletedAt.Should().Be(stamp);
            _db.AppointmentAttachments.Single(p => p.Id == rows.PhotoId).DeletedAt.Should().Be(stamp);
            _db.TattooRecords.Single(t => t.Id == rows.TattooId).DeletedAt.Should().Be(stamp);
        }
        _db.IntakeForms.Single(i => i.Id == other.IntakeId).DeletedAt.Should().BeNull();
        _db.AppointmentAttachments.Single(p => p.Id == other.PhotoId).DeletedAt.Should().BeNull();
        _db.TattooRecords.Single(t => t.Id == other.TattooId).DeletedAt.Should().BeNull();
        // Their files wait for the grace window: a cancel must find them.
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WalkInWithNoLogin_SoftDeletesTheThreeKindsToo()
    {
        (Guid clientId, _) = await SeedClientWithData(userId: null);
        HealthRows rows = await SeedHealthRows(clientId);

        await CreateSut().Handle(new RequestDataErasureCommand(clientId), default);

        _db.IntakeForms.Single(i => i.Id == rows.IntakeId).DeletedAt.Should().NotBeNull();
        _db.AppointmentAttachments.Single(p => p.Id == rows.PhotoId).DeletedAt.Should().NotBeNull();
        _db.TattooRecords.Single(t => t.Id == rows.TattooId).DeletedAt.Should().NotBeNull();
    }

    // A row deleted earlier keeps its own timestamp, so a cancel (which restores DeletedAt == ErasureRequestedAt)
    // can never bring back a tattoo record the artist had deleted.
    [Fact]
    public async Task Handle_TattooRecordDeletedEarlier_KeepsItsOwnTimestamp()
    {
        (Guid clientId, _) = await SeedClientWithData(Guid.NewGuid());
        HealthRows rows = await SeedHealthRows(clientId);
        DateTime earlier = DateTime.UtcNow.AddDays(-3);
        _db.TattooRecords.Single(t => t.Id == rows.TattooId).DeletedAt = earlier;
        await _db.SaveChangesAsync();

        await CreateSut().Handle(new RequestDataErasureCommand(clientId), default);

        _db.TattooRecords.Single(t => t.Id == rows.TattooId).DeletedAt.Should().Be(earlier);
    }

    // RUN14 (D5): only live profiles are stamped. A profile deleted earlier (here: by retention) keeps its own date,
    // so the cancel that follows, which restores DeletedAt == ErasureRequestedAt, leaves it deleted.
    [Fact]
    public async Task Handle_ProfileDeletedEarlier_KeepsItsOwnDate_AndACancelLeavesItDeleted()
    {
        Guid userId = Guid.NewGuid();
        (Guid liveClientId, _) = await SeedClientWithData(userId);
        (Guid retiredClientId, _) = await SeedClientWithData(userId, Guid.NewGuid());
        DateTime earlier = DateTime.UtcNow.AddDays(-40);
        _db.ClientProfiles.Single(p => p.ClientId == retiredClientId).DeletedAt = earlier;
        await _db.SaveChangesAsync();

        await CreateSut().Handle(new RequestDataErasureCommand(liveClientId), default);

        DateTime? stamped = _db.ClientProfiles.Single(p => p.ClientId == liveClientId).DeletedAt;
        stamped.Should().NotBeNull().And.NotBe(earlier);
        _db.ClientProfiles.Single(p => p.ClientId == retiredClientId).DeletedAt.Should().Be(earlier);

        await new CancelDataErasureHandler(_db, _identity).Handle(new CancelDataErasureCommand(liveClientId), default);

        _db.ClientProfiles.Single(p => p.ClientId == liveClientId).DeletedAt.Should().BeNull();
        _db.ClientProfiles.Single(p => p.ClientId == retiredClientId).DeletedAt.Should().Be(earlier);
    }

    // RUN13 (D1): the photo FILES of a saved draft go at once, with the rows. A file the client's booking also names
    // stays (the booking form uploads before the booking exists); the booking photo is only soft-deleted.
    [Fact]
    public async Task Handle_DeletesDraftPhotoFilesAtOnce_ButKeepsOneABookingStillNames()
    {
        Guid userId = Guid.NewGuid();
        (Guid clientId, _) = await SeedClientWithData(userId);
        HealthRows rows = await SeedHealthRows(clientId);
        string sharedRef = _db.AppointmentAttachments.Single(p => p.Id == rows.PhotoId).ImageUrl;
        string draftOnlyKey = $"{_studioId}/pending/{Guid.NewGuid()}.jpg";
        BookingDraft draft = new() { StudioId = _studioId, UserId = userId, ExpiresAt = DateTime.UtcNow.AddDays(5) };
        draft.Attachments.Add(new BookingDraftAttachment { StudioId = _studioId, DraftId = draft.Id, ImageUrl = FakeStorage.PrivateRef(draftOnlyKey) });
        draft.Attachments.Add(new BookingDraftAttachment { StudioId = _studioId, DraftId = draft.Id, ImageUrl = sharedRef });
        _db.BookingDrafts.Add(draft);
        await _db.SaveChangesAsync();

        await CreateSut().Handle(new RequestDataErasureCommand(clientId), default);

        await _r2.Received(1).DeleteAsync(StorageBucket.Private, draftOnlyKey, Arg.Any<CancellationToken>());
        await _r2.Received(1).DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _db.BookingDraftAttachments.Should().BeEmpty();
        _logger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().Be("Data erasure deleted 1 booking-draft file(s), kept 1 another row still names, 0 failed");
    }

    [Fact]
    public async Task Handle_DraftPhotoDeleteFails_IsCounted_AndTheErasureStillCompletes()
    {
        Guid userId = Guid.NewGuid();
        (Guid clientId, Guid formId) = await SeedClientWithData(userId);
        string key = $"{_studioId}/pending/{Guid.NewGuid()}.jpg";
        BookingDraft draft = new() { StudioId = _studioId, UserId = userId, ExpiresAt = DateTime.UtcNow.AddDays(5) };
        draft.Attachments.Add(new BookingDraftAttachment { StudioId = _studioId, DraftId = draft.Id, ImageUrl = FakeStorage.PrivateRef(key) });
        _db.BookingDrafts.Add(draft);
        await _db.SaveChangesAsync();
        _r2.DeleteAsync(Arg.Any<StorageBucket>(), key, Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("storage down"));

        await CreateSut().Handle(new RequestDataErasureCommand(clientId), default);

        _db.Clients.Single(c => c.Id == clientId).ErasureRequestedAt.Should().NotBeNull();
        _db.ConsentForms.Single(f => f.Id == formId).DeletedAt.Should().NotBeNull();
        _db.BookingDrafts.Should().BeEmpty();
        _db.BookingDraftAttachments.Should().BeEmpty();
        await _identity.Received(1).DisableLoginAsync(userId, Arg.Any<CancellationToken>());
        _logger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().Be("Data erasure deleted 0 booking-draft file(s), kept 0 another row still names, 1 failed");
    }

    [Fact]
    public async Task Handle_ClientWithNoLogin_SkipsDisableLogin()
    {
        (Guid clientId, _) = await SeedClientWithData(userId: null);

        await CreateSut().Handle(new RequestDataErasureCommand(clientId), default);

        _db.Clients.Single(c => c.Id == clientId).ErasureRequestedAt.Should().NotBeNull();
        await _identity.DidNotReceive().DisableLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_UnknownClientId_ThrowsNotFound()
    {
        Func<Task> act = () => CreateSut().Handle(new RequestDataErasureCommand(Guid.NewGuid()), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public void Command_ExposesAuditFields_ForTheTargetedClient()
    {
        Guid clientId = Guid.NewGuid();
        RequestDataErasureCommand command = new(clientId);

        command.AuditTargetId.Should().Be(clientId);
        command.AuditAction.Should().NotBeNullOrWhiteSpace();
    }

    private sealed record HealthRows(Guid IntakeId, Guid PhotoId, Guid TattooId);

    /// <summary>One intake form, one booking photo (on an appointment) and one tattoo record, each with a file.</summary>
    private async Task<HealthRows> SeedHealthRows(Guid clientId)
    {
        Client client = _db.Clients.Single(c => c.Id == clientId);
        Guid studioId = client.StudioId;
        Artist artist = new() { StudioId = studioId, FirstName = "Art", LastName = "Ist", Email = $"{Guid.NewGuid()}@test.com" };
        _db.Artists.Add(artist);
        Appointment appointment = new()
        {
            StudioId = studioId,
            ClientId = clientId,
            ArtistId = artist.Id,
            Date = DateTime.UtcNow.AddDays(3),
            EndDate = DateTime.UtcNow.AddDays(3).AddHours(2),
            DurationMinutes = 120,
        };
        _db.Appointments.Add(appointment);
        IntakeForm intake = new()
        {
            StudioId = studioId,
            ClientId = clientId,
            AppointmentId = appointment.Id,
            FormData = "{}",
            FileUrl = FakeStorage.PrivateRef($"{studioId}/intake/{Guid.NewGuid()}.pdf"),
            SubmittedAt = DateTime.UtcNow,
        };
        AppointmentAttachment photo = new()
        {
            StudioId = studioId,
            AppointmentId = appointment.Id,
            ImageUrl = FakeStorage.PrivateRef($"{studioId}/pending/{Guid.NewGuid()}.jpg"),
        };
        TattooRecord tattoo = new()
        {
            StudioId = studioId,
            ClientId = clientId,
            ArtistId = artist.Id,
            Description = "d",
            BodyLocation = "arm",
            PhotoUrls = [FakeStorage.PrivateRef($"{studioId}/tattoos/{Guid.NewGuid()}.jpg")],
            CompletedAt = DateTime.UtcNow,
        };
        _db.IntakeForms.Add(intake);
        _db.AppointmentAttachments.Add(photo);
        _db.TattooRecords.Add(tattoo);
        await _db.SaveChangesAsync();
        return new HealthRows(intake.Id, photo.Id, tattoo.Id);
    }

    private Task<(Guid ClientId, Guid FormId)> SeedClientWithData(Guid? userId) =>
        SeedClientWithData(userId, _studioId);

    private async Task<(Guid ClientId, Guid FormId)> SeedClientWithData(Guid? userId, Guid studioId)
    {
        Client client = new()
        {
            StudioId = studioId,
            UserId = userId,
            FirstName = "Test",
            LastName = "Client",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();

        ConsentForm form = new()
        {
            StudioId = studioId,
            ClientId = client.Id,
            AppointmentId = Guid.NewGuid(),
            SignedAt = DateTime.UtcNow,
        };
        _db.ConsentForms.Add(form);
        _db.ClientProfiles.Add(new ClientProfile { StudioId = studioId, ClientId = client.Id });
        await _db.SaveChangesAsync();

        return (client.Id, form.Id);
    }
}
