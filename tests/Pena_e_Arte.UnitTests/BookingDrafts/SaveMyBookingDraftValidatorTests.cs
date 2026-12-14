using FluentAssertions;
using FluentValidation.Results;
using NSubstitute;
using Pena_e_Arte.Application.BookingDrafts.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.UnitTests.BookingDrafts;

public class SaveMyBookingDraftValidatorTests
{
    private static readonly Guid StudioId = Guid.NewGuid();
    private readonly IR2Service _r2 = FakeStorage.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();

    public SaveMyBookingDraftValidatorTests() => _tenant.StudioId.Returns(StudioId);

    private ValidationResult Validate(string payload, List<BookingDraftImageRequest>? images = null) =>
        new SaveMyBookingDraftValidator(_r2, _tenant).Validate(new SaveMyBookingDraftCommand(new SaveBookingDraftRequest(payload, images)));

    [Fact]
    public void ThePayloadMayNotCarryTheSafetyNotesKey() =>
        Validate("""{"safetyNotes":"x"}""").Errors.Should().Contain(e => e.ErrorMessage == SaveMyBookingDraftHandler.ExcludedFieldMessage);

    [Fact]
    public void ThePayloadMustBeAJsonObject() =>
        Validate("[]").IsValid.Should().BeFalse();

    [Fact]
    public void PhotosMustBeStorageUrls_InAKnownCategory()
    {
        Validate("{}", [new("https://elsewhere.example/a.jpg", "AreaPhoto")]).IsValid.Should().BeFalse();
        Validate("{}", [new(FakeStorage.PrivateRef($"{StudioId}/appointments/pending/a.jpg"), "Selfie")]).IsValid.Should().BeFalse();
        Validate("{}", [new(FakeStorage.PrivateRef($"{StudioId}/appointments/pending/a.jpg"), "Reference")]).IsValid.Should().BeTrue();
    }
}
