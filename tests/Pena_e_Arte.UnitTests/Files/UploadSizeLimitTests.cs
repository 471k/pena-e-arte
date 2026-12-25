using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Pena_e_Arte.Application.Appointments.ClientImages;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Files.Queries;
using Pena_e_Arte.Application.Files.Validators;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Public.Validators;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Application.SupportAssistant.Validators;
using Pena_e_Arte.Contracts.Requests;

namespace Pena_e_Arte.UnitTests.Files;

/// <summary>
/// The per-file upload limit (7 Dec 2026), on each of the five routes that hand out an upload URL: the general one
/// (designs, portfolio and profile images, consent and intake attachments, reports, feedback, a signed-in client's
/// booking images), a client's reference images on an existing appointment, a guest's booking images, a photo in a
/// message, and a picture for support (SUPPORT-ASSISTANT 17.3).
/// </summary>
public class UploadSizeLimitTests
{
    private const long Limit = UploadLimits.MaxFileBytes;

    private static ValidationResult General(long? size) =>
        new GetPresignedUploadUrlValidator().Validate(
            new GetPresignedUploadUrlQuery(new PresignUploadRequest("designs/photo.png", "image/png", size)));

    private static ValidationResult MyAppointmentImage(long? size) =>
        new GetMyAppointmentImageUploadUrlValidator().Validate(
            new GetMyAppointmentImageUploadUrlQuery(Guid.NewGuid(), new PresignMyAppointmentImageRequest("image/png", size)));

    private static ValidationResult Guest(long? size) =>
        new GetPresignedGuestUploadUrlValidator().Validate(
            new GetPresignedGuestUploadUrlQuery("guest-studio", new PresignGuestUploadRequest("image/png", "area", size)));

    private static ValidationResult MessagePhoto(long? size) =>
        new GetMessagePhotoUploadUrlValidator().Validate(
            new GetMessagePhotoUploadUrlQuery(Guid.NewGuid(), new PresignMessagePhotoRequest("image/jpeg", size)));

    private static ValidationResult SupportPicture(long? size) =>
        new PresignSupportScreenshotValidator().Validate(
            new PresignSupportScreenshotCommand(new PresignSupportScreenshotRequest("image/webp", size), null));

    public static TheoryData<string, Func<long?, ValidationResult>> Routes => new()
    {
        { "files/presign", General },
        { "appointments/{id}/client-images/presign", MyAppointmentImage },
        { "public/studios/{slug}/booking/presign", Guest },
        { "conversations/{id}/photos/upload-url", MessagePhoto },
        { "support/screenshots/presign", SupportPicture },
    };

    [Fact]
    public void TheLimit_Is25Megabytes()
    {
        UploadLimits.MaxFileBytes.Should().Be(26_214_400);
        UploadLimits.TooLargeMessage.Should().Be("This file is too large. Files can be up to 25 MB.");
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void AFileOfExactlyTheLimit_AndASmallOne_AreAccepted(string route, Func<long?, ValidationResult> validate)
    {
        validate(Limit).IsValid.Should().BeTrue($"{route} accepts a file of exactly the limit");
        validate(Limit - 1).IsValid.Should().BeTrue();
        validate(1).IsValid.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void AFileOneByteOverTheLimit_IsRefused_WithTheMessageThePersonSees(
        string route, Func<long?, ValidationResult> validate)
    {
        foreach (long size in new[] { Limit + 1, Limit * 4, long.MaxValue })
        {
            ValidationResult result = validate(size);

            result.IsValid.Should().BeFalse($"{route} refuses {size} bytes");
            result.Errors.Should().ContainSingle()
                .Which.Should().Match<ValidationFailure>(f =>
                    f.PropertyName == "Request.SizeBytes" && f.ErrorMessage == UploadLimits.TooLargeMessage);
        }
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void ASizeThatIsNotOne_IsRefused(string route, Func<long?, ValidationResult> validate)
    {
        foreach (long size in new long[] { 0, -1, long.MinValue })
        {
            ValidationResult result = validate(size);

            result.IsValid.Should().BeFalse($"{route} refuses a size of {size}");
            result.Errors.Should().ContainSingle()
                .Which.ErrorMessage.Should().Be(UploadLimits.SizeInvalidMessage);
        }
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public void ARequestWithNoSize_PassesValidation_BecauseTheStorageServiceDecidesIt(
        string route, Func<long?, ValidationResult> validate)
    {
        // A browser tab still running the app from before the size was sent must keep uploading where sizes are not
        // yet signed into the URL. Where they are, R2Service refuses a missing size (R2ServiceTests).
        validate(null).IsValid.Should().BeTrue($"{route} leaves a missing size to the storage service");
    }

    [Fact]
    public void EveryRequestThatAsksForAnUploadUrl_DeclaresASize_AndItsValidatorChecksIt()
    {
        // An upload route added later must take the size too. Requests are found by name, validators by
        // the query type that wraps them.
        Type[] presignRequests = typeof(PresignUploadRequest).Assembly.GetTypes()
            .Where(t => t.Name.StartsWith("Presign", StringComparison.Ordinal) && t.Name.EndsWith("Request", StringComparison.Ordinal))
            .ToArray();

        presignRequests.Should().HaveCount(5, "this test names each route above; add the new one there too");
        presignRequests.Should().OnlyContain(t => t.GetProperty("SizeBytes") != null
            && t.GetProperty("SizeBytes")!.PropertyType == typeof(long?));
    }
}
