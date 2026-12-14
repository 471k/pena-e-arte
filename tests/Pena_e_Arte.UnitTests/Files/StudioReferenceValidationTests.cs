using FluentAssertions;
using FluentValidation.Results;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Appointments.Validators;
using Pena_e_Arte.Application.BookingDrafts.Commands;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Validators;
using Pena_e_Arte.Application.ConductReports.Commands;
using Pena_e_Arte.Application.Designs.Commands;
using Pena_e_Arte.Application.Designs.Validators;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Application.Feedback.Validators;
using Pena_e_Arte.Application.IntakeForms.Commands;
using Pena_e_Arte.Application.IntakeForms.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.UnitTests.Files;

/// <summary>
/// RUN10: every request that stores a file address, held to one rule: a reference to a file of the caller's own
/// studio. Reading a row signs whatever it holds, so an accepted key is an openable file.
/// </summary>
public class StudioReferenceValidationTests
{
    private static readonly Guid Studio = Guid.NewGuid();
    private static readonly Guid OtherStudio = Guid.NewGuid();

    private readonly IR2Service _r2 = FakeStorage.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();

    public StudioReferenceValidationTests()
    {
        _tenant.StudioId.Returns(Studio);
        _tenant.IsSet.Returns(true);
        _user.Role.Returns("owner");
    }

    private static CreateAppointmentRequest Booking(string url) =>
        new(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow.AddDays(2), 60, null, TattooDescription: "Rose",
            Images: [new AppointmentImageRequest(url, "Reference")]);

    private ValidationResult Validate(string where, string url) => where switch
    {
        "booking" => new CreateAppointmentValidator(_r2, _tenant).Validate(new CreateAppointmentCommand(Booking(url))),
        "catalog request" => new RequestCatalogDesignValidator(_r2, _tenant).Validate(new RequestCatalogDesignCommand(Guid.NewGuid(), Booking(url))),
        "draft" => new SaveMyBookingDraftValidator(_r2, _tenant).Validate(new SaveMyBookingDraftCommand(new SaveBookingDraftRequest("{}", [new BookingDraftImageRequest(url, "Reference")]))),
        "new tattoo" => new AddTattooRecordValidator(_r2, _tenant).Validate(new AddTattooRecordCommand(Guid.NewGuid(), new AddTattooRecordRequest(Guid.NewGuid(), null, "Rose", "arm", [url], DateTime.UtcNow.AddDays(-1)))),
        "edited tattoo" => new UpdateTattooRecordValidator(_r2, _tenant).Validate(new UpdateTattooRecordCommand(Guid.NewGuid(), Guid.NewGuid(), new UpdateTattooRecordRequest("Rose", "arm", [url], DateTime.UtcNow.AddDays(-1)))),
        "design" => new UploadDesignRevisionValidator(_r2, _tenant).Validate(new UploadDesignRevisionCommand(new UploadDesignRevisionRequest(Guid.NewGuid(), url, null))),
        "intake" => new SubmitIntakeFormValidator(_r2, _tenant).Validate(new SubmitIntakeFormCommand(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "{}", url, true))),
        "feedback" => new SubmitFeedbackValidator(_user, _tenant, _r2).Validate(new SubmitFeedbackCommand(new SubmitFeedbackRequest("General", "Title", "A description that is long enough.", [url]))),
        "report about an artist" => new FileArtistConductReportValidator(_r2, _tenant).Validate(new FileArtistConductReportCommand("ink", Guid.NewGuid(), Guid.NewGuid(), "R", default, "A reason that is long enough.", [url])),
        "report about a studio" => new FileStudioConductReportValidator(_r2, _tenant).Validate(new FileStudioConductReportCommand("ink", Guid.NewGuid(), Guid.NewGuid(), "R", default, "A reason that is long enough.", [url])),
        _ => throw new ArgumentOutOfRangeException(nameof(where)),
    };

    public static TheoryData<string> Requests => new()
    {
        "booking", "catalog request", "draft", "new tattoo", "edited tattoo", "design", "intake", "feedback",
        "report about an artist", "report about a studio",
    };

    [Theory]
    [MemberData(nameof(Requests))]
    public void AFileOfThisStudio_IsAccepted_FromEitherBucket(string where)
    {
        Validate(where, FakeStorage.PrivateRef($"{Studio}/x/1.jpg")).Errors.Should().BeEmpty();
        Validate(where, FakeStorage.PublicRef($"{Studio}/x/1.jpg")).Errors.Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Requests))]
    public void AnythingElse_IsRefused(string where)
    {
        string[] refused =
        [
            FakeStorage.PrivateRef($"{OtherStudio}/x/1.jpg"),
            FakeStorage.PublicRef($"{OtherStudio}/x/1.jpg"),
            FakeStorage.PrivateRef($"consent/{Studio}/1.pdf"),
            _r2.GetReadUrl(FakeStorage.PrivateRef($"{Studio}/x/1.jpg")),
            $"https://elsewhere.test/{Studio}/x/1.jpg",
            $"{Studio}/x/1.jpg",
        ];

        foreach (string url in refused)
            Validate(where, url).IsValid.Should().BeFalse("{0} must refuse {1}", where, url);
    }
}
