using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.ValueObjects;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Clients;

public class ExportMyDataHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IR2Service _r2 = FakeStorage.Create();

    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly ITwoStepService _twoStep = TwoStepOff.Create();

    private ExportMyDataHandler CreateSut() => new(_db, _currentUser, _r2, _identity, _twoStep);

    // AUTH-SECOND-STEP: when it was switched on, and nothing that could make or replace a code.
    [Fact]
    public async Task Handle_WithTwoStepSignIn_SaysSinceWhen()
    {
        DateTime since = new(2026, 12, 26, 9, 30, 0, DateTimeKind.Utc);
        Guid me = Guid.NewGuid();
        _currentUser.UserId.Returns(me);
        _currentUser.Role.Returns("client");
        _twoStep.GetStatusAsync(me, Arg.Any<CancellationToken>()).Returns(new TwoStepStatus(true, since, 10));

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Account.TwoStepSignInOnSince.Should().Be(since);
        _twoStep.ReceivedCalls().Should().ContainSingle();
    }

    // EXPORT-WITHOUT-STUDIO: the account, the chats and the requests belong to the person, not to a studio.
    [Fact]
    public async Task Handle_AClientWithoutAStudio_GetsTheirAccountAndTheirOwnRequests()
    {
        Guid me = Guid.NewGuid();
        _currentUser.UserId.Returns(me);
        _currentUser.Role.Returns("client");
        _identity.GetUserEmailAsync(me, Arg.Any<CancellationToken>()).Returns("me@example.com");
        foreach (Guid person in new[] { me, Guid.NewGuid() })
        {
            _db.FeedbackReports.Add(FeedbackReport.CreateFromAssistant(person, "client", null, null,
                person == me ? "My question" : "Somebody else's", SupportCategory.Other, SupportRoute.PlatformAdmin, false, null));
        }
        await _db.SaveChangesAsync();

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Account.Should().Be(new ClientDataExportAccount("me@example.com", null));
        result.Studios.Should().BeEmpty();
        result.SupportRequests.Should().ContainSingle().Which.Text.Should().Be("My question");
        result.Note.Should().Be("The links to your files in this export open for 15 minutes after the download. "
            + "To get new links, export your data again.", "there is no studio whose notes could be missing");
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    [InlineData("admin")]
    public async Task Handle_StaffWithoutAClientRow_StillGet404(string role)
    {
        _currentUser.UserId.Returns(Guid.NewGuid());
        _currentUser.Role.Returns(role);

        Func<Task> act = () => CreateSut().Handle(new ExportMyDataQuery(), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_CallerBelongsToTwoStudios_ReturnsOneSectionPerStudio()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Guid studioB = await SeedStudioAsync("Studio B");
        await SeedClientAsync(userId, studioA);
        await SeedClientAsync(userId, studioB);
        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Studios.Should().HaveCount(2);
        result.Studios.Should().Contain(s => s.StudioName == "Studio A");
        result.Studios.Should().Contain(s => s.StudioName == "Studio B");
        result.Note.Should().Be("The links to your files in this export open for 15 minutes after the download. "
            + "To get new links, export your data again. "
            + "Notes your studio's team wrote about you are not in this file. Ask the studio if you want them.");
    }

    [Fact]
    public async Task Handle_ExcludesOtherClientsData()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Client mine = await SeedClientAsync(userId, studioA);
        Client other = await SeedClientAsync(Guid.NewGuid(), studioA, email: "other@example.com");

        TattooRecord otherTattoo = new()
        {
            StudioId = studioA,
            ClientId = other.Id,
            ArtistId = Guid.NewGuid(),
            Description = "Other's tattoo",
            BodyLocation = "Arm",
            CompletedAt = DateTime.UtcNow,
        };
        _db.TattooRecords.Add(otherTattoo);
        TattooRecord myTattoo = new()
        {
            StudioId = studioA,
            ClientId = mine.Id,
            ArtistId = Guid.NewGuid(),
            Description = "My tattoo",
            BodyLocation = "Leg",
            CompletedAt = DateTime.UtcNow,
        };
        _db.TattooRecords.Add(myTattoo);
        await _db.SaveChangesAsync();

        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Studios.Should().ContainSingle();
        result.Studios[0].TattooRecords.Should().ContainSingle(t => t.Description == "My tattoo");
    }

    // RUN13: a soft-deleted tattoo record (deleted by the artist, or by an erasure request) is not exported.
    [Fact]
    public async Task Handle_LeavesOutSoftDeletedTattooRecords()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Client mine = await SeedClientAsync(userId, studioA);
        _db.TattooRecords.AddRange(
            new TattooRecord { StudioId = studioA, ClientId = mine.Id, ArtistId = Guid.NewGuid(), Description = "Live", CompletedAt = DateTime.UtcNow },
            new TattooRecord { StudioId = studioA, ClientId = mine.Id, ArtistId = Guid.NewGuid(), Description = "Deleted", CompletedAt = DateTime.UtcNow, DeletedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Studios[0].TattooRecords.Select(t => t.Description).Should().Equal("Live");
    }

    // RUN14: intake forms and booking photos are exported per studio, the caller's own only.
    [Fact]
    public async Task Handle_TwoStudios_EachSectionHasItsOwnIntakeFormsAndPhotos_NoneFromAnotherClient()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Guid studioB = await SeedStudioAsync("Studio B");
        Client mineA = await SeedClientAsync(userId, studioA);
        Client mineB = await SeedClientAsync(userId, studioB);
        Client other = await SeedClientAsync(Guid.NewGuid(), studioA, email: "other@example.com");
        Appointment bookingA = await SeedAppointmentAsync(mineA);
        Appointment bookingB = await SeedAppointmentAsync(mineB);
        Appointment otherBooking = await SeedAppointmentAsync(other);
        _db.IntakeForms.AddRange(
            Intake(mineA, """{"q":"A"}""", appointmentId: bookingA.Id),
            Intake(mineB, """{"q":"B"}"""),
            Intake(other, """{"q":"other"}"""));
        _db.AppointmentAttachments.AddRange(
            Photo(bookingA, "a.jpg"), Photo(bookingB, "b.jpg"), Photo(otherBooking, "other.jpg"));
        await _db.SaveChangesAsync();
        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        ClientDataExportStudioSection a = result.Studios.Single(s => s.StudioId == studioA);
        ClientDataExportStudioSection b = result.Studios.Single(s => s.StudioId == studioB);
        a.IntakeForms.Should().ContainSingle().Which.Answers.Should().Be("""{"q":"A"}""");
        a.IntakeForms[0].AppointmentId.Should().Be(bookingA.Id);
        b.IntakeForms.Should().ContainSingle().Which.Answers.Should().Be("""{"q":"B"}""");
        b.IntakeForms[0].AppointmentId.Should().BeNull();
        a.Appointments.Should().ContainSingle().Which.Photos.Should().ContainSingle()
            .Which.Url.Should().Contain($"{studioA}/appointments/a.jpg");
        b.Appointments.Should().ContainSingle().Which.Photos.Should().ContainSingle()
            .Which.Url.Should().Contain($"{studioB}/appointments/b.jpg");
    }

    [Fact]
    public async Task Handle_LeavesOutSoftDeletedIntakeFormsAndPhotos()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Client mine = await SeedClientAsync(userId, studioA);
        Appointment booking = await SeedAppointmentAsync(mine);
        IntakeForm deletedForm = Intake(mine, """{"q":"deleted"}""");
        deletedForm.DeletedAt = DateTime.UtcNow;
        AppointmentAttachment deletedPhoto = Photo(booking, "deleted.jpg");
        deletedPhoto.DeletedAt = DateTime.UtcNow;
        _db.IntakeForms.AddRange(Intake(mine, """{"q":"live"}"""), deletedForm);
        _db.AppointmentAttachments.AddRange(Photo(booking, "live.jpg"), deletedPhoto);
        await _db.SaveChangesAsync();
        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Studios[0].IntakeForms.Select(f => f.Answers).Should().Equal("""{"q":"live"}""");
        result.Studios[0].Appointments[0].Photos.Should().ContainSingle()
            .Which.Url.Should().Contain("live.jpg");
    }

    [Fact]
    public async Task Handle_IntakeAttachmentAndBookingPhotos_AreSignedLinks_NeverTheStoredReference()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Client mine = await SeedClientAsync(userId, studioA);
        Appointment booking = await SeedAppointmentAsync(mine);
        string formKey = $"{studioA}/intake-forms/{Guid.NewGuid()}.pdf";
        IntakeForm withFile = Intake(mine, "{}", submittedAt: DateTime.UtcNow.AddDays(-1));
        withFile.FileUrl = FakeStorage.PrivateRef(formKey);
        withFile.ConsentTextSnapshot = "I agree.";
        withFile.ConsentedAt = withFile.SubmittedAt;
        IntakeForm withoutFile = Intake(mine, "{}", submittedAt: DateTime.UtcNow);
        AppointmentAttachment area = Photo(booking, "area.jpg", AppointmentAttachmentCategory.AreaPhoto);
        _db.IntakeForms.AddRange(withFile, withoutFile);
        _db.AppointmentAttachments.Add(area);
        await _db.SaveChangesAsync();
        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        List<ClientDataExportIntakeForm> forms = result.Studios[0].IntakeForms;
        forms.Select(f => f.Id).Should().Equal(withoutFile.Id, withFile.Id); // newest first
        forms[0].AttachmentUrl.Should().BeNull();
        forms[1].AttachmentUrl.Should().StartWith(FakeStorage.SignedLink(StorageBucket.Private, formKey))
            .And.EndWith("=900");
        forms[1].ConsentText.Should().Be("I agree.");
        forms[1].ConsentedAt.Should().Be(withFile.ConsentedAt);
        ClientDataExportBookingPhoto photo = result.Studios[0].Appointments[0].Photos.Single();
        photo.Category.Should().Be("AreaPhoto");
        photo.UploadedAt.Should().Be(area.UploadedAt);
        photo.Url.Should().StartWith(FakeStorage.SignedLink(StorageBucket.Private, $"{studioA}/appointments/area.jpg"));
        _r2.Received().GetReadUrl(withFile.FileUrl, Arg.Any<TimeSpan?>());
        _r2.Received().GetReadUrl(area.ImageUrl, Arg.Any<TimeSpan?>());
    }

    [Fact]
    public async Task Handle_PhotosOldestFirst_FormsWithoutSubmitDateSortByCreatedAt()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Client mine = await SeedClientAsync(userId, studioA);
        Appointment booking = await SeedAppointmentAsync(mine);
        AppointmentAttachment later = Photo(booking, "later.jpg");
        later.UploadedAt = DateTime.UtcNow;
        AppointmentAttachment earlier = Photo(booking, "earlier.jpg");
        earlier.UploadedAt = DateTime.UtcNow.AddHours(-2);
        // Never submitted, started a day ago: sorts by CreatedAt. The other form was created later (now) but submitted
        // three days ago, so sorting by CreatedAt alone would put it first.
        IntakeForm draft = new()
        {
            StudioId = studioA,
            ClientId = mine.Id,
            FormData = """{"q":"not submitted"}""",
            CreatedAt = DateTime.UtcNow.AddDays(-1),
        };
        IntakeForm older = Intake(mine, """{"q":"older"}""", submittedAt: DateTime.UtcNow.AddDays(-3));
        _db.AppointmentAttachments.AddRange(later, earlier);
        _db.IntakeForms.AddRange(older, draft);
        await _db.SaveChangesAsync();
        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Studios[0].Appointments[0].Photos.Select(p => p.UploadedAt).Should().Equal(earlier.UploadedAt, later.UploadedAt);
        result.Studios[0].IntakeForms.Select(f => f.Answers).Should().Equal("""{"q":"not submitted"}""", """{"q":"older"}""");
        result.Studios[0].IntakeForms[0].SubmittedAt.Should().BeNull();
    }

    // RUN14 (D2): the body map is the client's own data, exported with the rest of the profile.
    [Fact]
    public async Task Handle_ExportsBodyMapLocations_EmptyWhenNoneOrNoProfile()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = await SeedStudioAsync("Studio A");
        Guid studioB = await SeedStudioAsync("Studio B");
        Guid studioC = await SeedStudioAsync("Studio C");
        Client a = await SeedClientAsync(userId, studioA);
        Client b = await SeedClientAsync(userId, studioB);
        await SeedClientAsync(userId, studioC); // no profile row at all
        _db.ClientProfiles.AddRange(
            new ClientProfile { StudioId = studioA, ClientId = a.Id, BodyMap = new BodyMap { Locations = ["left_arm", "back"] } },
            new ClientProfile { StudioId = studioB, ClientId = b.Id, BodyMap = new BodyMap { Locations = [] } });
        await _db.SaveChangesAsync();
        _currentUser.UserId.Returns(userId);

        ClientDataExportResponse result = await CreateSut().Handle(new ExportMyDataQuery(), default);

        result.Studios.Single(s => s.StudioId == studioA).Profile.BodyMapLocations.Should().Equal("left_arm", "back");
        result.Studios.Single(s => s.StudioId == studioB).Profile.BodyMapLocations.Should().BeEmpty();
        result.Studios.Single(s => s.StudioId == studioC).Profile.BodyMapLocations.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_NoClientForCaller_ThrowsNotFound()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());

        Func<Task> act = () => CreateSut().Handle(new ExportMyDataQuery(), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    private async Task<Guid> SeedStudioAsync(string name)
    {
        Studio studio = new() { Name = name };
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();
        return studio.Id;
    }

    private async Task<Appointment> SeedAppointmentAsync(Client client)
    {
        Appointment appointment = new()
        {
            StudioId = client.StudioId,
            ClientId = client.Id,
            Date = DateTime.UtcNow.AddDays(-7),
            EndDate = DateTime.UtcNow.AddDays(-7).AddHours(2),
            Status = AppointmentStatus.Completed,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        return appointment;
    }

    private static IntakeForm Intake(Client client, string answers, Guid? appointmentId = null, DateTime? submittedAt = null) => new()
    {
        StudioId = client.StudioId,
        ClientId = client.Id,
        AppointmentId = appointmentId,
        FormData = answers,
        SubmittedAt = submittedAt,
    };

    private static AppointmentAttachment Photo(
        Appointment appointment, string name, AppointmentAttachmentCategory category = AppointmentAttachmentCategory.Reference) => new()
        {
            StudioId = appointment.StudioId,
            AppointmentId = appointment.Id,
            ImageUrl = FakeStorage.PrivateRef($"{appointment.StudioId}/appointments/{name}"),
            Category = category,
        };

    private async Task<Client> SeedClientAsync(Guid userId, Guid studioId, string? email = null)
    {
        Client client = new()
        {
            StudioId = studioId,
            UserId = userId,
            FirstName = "Test",
            LastName = "Client",
            Email = email ?? $"{Guid.NewGuid()}@test.com",
        };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();
        return client;
    }
}
