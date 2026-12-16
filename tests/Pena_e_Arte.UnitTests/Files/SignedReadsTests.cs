using FluentAssertions;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.BookingDrafts.Queries;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.ConductReports.Queries;
using Pena_e_Arte.Application.Feedback.Queries;
using Pena_e_Arte.Application.IntakeForms.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Files;

/// <summary>
/// RUN10: what a page gets for a stored file opens in a browser (a signed link), and where the form has to send the
/// file back (tattoo photos, saved drafts) the stored reference comes along separately.
/// </summary>
public class SignedReadsTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IR2Service _r2 = FakeStorage.Create();

    private static string Signed(string key) => FakeStorage.SignedLink(StorageBucket.Private, key);

    [Fact]
    public async Task AnAppointmentsPhotos_AreSigned()
    {
        string area = $"{Studio}/appointments/pending/s/area/1.jpg";
        string reference = $"{Studio}/appointments/pending/s/reference/2.jpg";
        Client client = new() { StudioId = Studio, FirstName = "A", LastName = "B", Email = "a@b.test" };
        Appointment appointment = new() { StudioId = Studio, ArtistId = Guid.NewGuid(), ClientId = client.Id, Date = DateTime.UtcNow, EndDate = DateTime.UtcNow.AddHours(1), DurationMinutes = 60 };
        _db.AddRange(client, appointment,
            new AppointmentAttachment { StudioId = Studio, AppointmentId = appointment.Id, ImageUrl = FakeStorage.PrivateRef(area), Category = AppointmentAttachmentCategory.AreaPhoto },
            new AppointmentAttachment { StudioId = Studio, AppointmentId = appointment.Id, ImageUrl = FakeStorage.PrivateRef(reference), Category = AppointmentAttachmentCategory.Reference });
        await _db.SaveChangesAsync();

        AppointmentResponse result = await new GetAppointmentHandler(_db, _r2).Handle(new GetAppointmentQuery(appointment.Id), default);

        result.Attachments.Should().HaveCount(2);
        result.Attachments!.Single(a => a.Category == "AreaPhoto").Url.Should().StartWith(Signed(area));
        result.ImageUrls.Should().ContainSingle().Which.Should().StartWith(Signed(reference));
    }

    [Fact]
    public async Task ATattooRecord_GivesTheReferenceToSendBack_AndTheLinkToShow()
    {
        string key = $"{Studio}/clients/c/photos/1.jpg";
        TattooRecord record = new() { StudioId = Studio, ClientId = Guid.NewGuid(), ArtistId = Guid.NewGuid(), PhotoUrls = [FakeStorage.PrivateRef(key)] };
        _db.Add(record);
        await _db.SaveChangesAsync();

        TattooRecordResponse result = await new GetTattooRecordHandler(_db, _r2).Handle(new GetTattooRecordQuery(record.ClientId, record.Id), default);

        result.PhotoUrls.Should().Equal(FakeStorage.PrivateRef(key));
        result.PhotoDisplayUrls.Should().ContainSingle().Which.Should().StartWith(Signed(key));
    }

    [Fact]
    public async Task ASavedDraft_GivesTheReferenceToSendBack_AndTheLinkToShow()
    {
        string key = $"{Studio}/appointments/pending/s/area/1.jpg";
        FakeCurrentUser user = new(Guid.NewGuid(), "client");
        BookingDraft draft = new() { StudioId = Studio, UserId = user.UserId, PayloadJson = "{}", ExpiresAt = DateTime.UtcNow.AddDays(1), ClaimedAt = DateTime.UtcNow };
        _db.AddRange(draft, new BookingDraftAttachment { StudioId = Studio, DraftId = draft.Id, ImageUrl = FakeStorage.PrivateRef(key) });
        await _db.SaveChangesAsync();

        BookingDraftResponse? result = await new GetMyBookingDraftHandler(_db, user, _r2, TimeProvider.System).Handle(new GetMyBookingDraftQuery(), default);

        BookingDraftImageResponse image = result!.Images.Should().ContainSingle().Subject;
        image.Url.Should().Be(FakeStorage.PrivateRef(key));
        image.DisplayUrl.Should().StartWith(Signed(key));
    }

    [Fact]
    public async Task AConductReportsAttachments_AreSignedForTheAdmin()
    {
        string key = $"{Studio}/conduct-reports/pending/1.png";
        _db.Studios.Add(new Studio { Id = Studio, Name = "Ink", Slug = "ink", OwnerEmail = "o@test.com" });
        _db.ConductReports.Add(ConductReport.ForStudio(Studio, Guid.NewGuid(), Guid.NewGuid(), "R", ReportCategory.Other,
            "A reason that is long enough.", [FakeStorage.PrivateRef(key)]));
        await _db.SaveChangesAsync();

        List<ConductReportResponse> result = await new GetConductReportsHandler(_db, _r2).Handle(new GetConductReportsQuery(), default);

        result.Single().AttachmentUrls.Should().ContainSingle().Which.Should().StartWith(Signed(key));
    }

    [Fact]
    public async Task AFeedbackReportsAttachments_AreSigned()
    {
        string key = $"{Studio}/feedback/pending/1.png";
        _db.FeedbackReports.Add(FeedbackReport.Create(
            Studio, Guid.NewGuid(), "owner", "Ink", FeedbackType.General, "T", "B", [FakeStorage.PrivateRef(key)]));
        await _db.SaveChangesAsync();

        List<FeedbackReportResponse> result = await new GetFeedbackReportsHandler(_db, _r2).Handle(new GetFeedbackReportsQuery(null, null), default);

        result.Single().AttachmentUrls.Should().ContainSingle().Which.Should().StartWith(Signed(key));
    }

    [Fact]
    public async Task AnIntakeFormsFile_IsSigned_AndAFormWithoutOneStaysWithoutOne()
    {
        string key = $"{Studio}/intake/1.pdf";
        IntakeForm with = new() { StudioId = Studio, ClientId = Guid.NewGuid(), FormData = "{}", FileUrl = FakeStorage.PrivateRef(key) };
        IntakeForm without = new() { StudioId = Studio, ClientId = Guid.NewGuid(), FormData = "{}" };
        _db.AddRange(with, without);
        await _db.SaveChangesAsync();
        GetIntakeFormByIdHandler sut = new(_db, FakeCurrentUser.Owner(), _r2);

        (await sut.Handle(new GetIntakeFormByIdQuery(with.Id), default)).FileUrl.Should().StartWith(Signed(key));
        (await sut.Handle(new GetIntakeFormByIdQuery(without.Id), default)).FileUrl.Should().BeNull();
    }
}
