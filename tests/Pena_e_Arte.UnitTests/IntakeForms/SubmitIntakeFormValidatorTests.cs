using FluentValidation.TestHelper;
using NSubstitute;
using Pena_e_Arte.Application.IntakeForms.Commands;
using Pena_e_Arte.Application.IntakeForms.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.UnitTests.IntakeForms;

public class SubmitIntakeFormValidatorTests
{
    private static readonly Guid StudioId = Guid.NewGuid();
    private static readonly string ValidUrl = FakeStorage.PrivateRef($"{StudioId}/intake/1.pdf");

    private readonly IR2Service _r2 = FakeStorage.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly SubmitIntakeFormValidator _validator;

    public SubmitIntakeFormValidatorTests()
    {
        _tenant.StudioId.Returns(StudioId);
        _validator = new SubmitIntakeFormValidator(_r2, _tenant);
    }

    private static SubmitIntakeFormCommand ValidCommand() =>
        new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "{\"allergies\":\"none\"}", null, true));

    [Fact]
    public void Validate_ValidCommand_NoErrors()
    {
        _validator.TestValidate(ValidCommand()).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_ValidCommandWithFileUrl_NoErrors()
    {
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(
            Guid.NewGuid(), null, "{}", ValidUrl, true));
        _validator.TestValidate(cmd).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_EmptyClientId_HasError()
    {
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.Empty, null, "{}", null, true));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.ClientId);
    }

    [Fact]
    public void Validate_EmptyFormData_HasError()
    {
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "", null, true));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.FormData);
    }

    [Fact]
    public void Validate_FormDataExceedsMaxLength_HasError()
    {
        string tooLong = new('x', 65536);
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, tooLong, null, true));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.FormData);
    }

    [Fact]
    public void Validate_FileUrlExceedsMaxLength_HasError()
    {
        string tooLong = new('x', 1001);
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "{}", tooLong, true));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.FileUrl);
    }

    [Fact]
    public void Validate_FileUrlNotFromR2_HasError()
    {
        const string externalUrl = "https://external.attacker.com/evil.pdf";
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(
            Guid.NewGuid(), null, "{}", externalUrl, true));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.FileUrl);
    }

    // RUN12: the intake form's upload button sends what the presign answers for intake/pending/{session}/...
    [Fact]
    public void Validate_TheReferenceTheIntakeUploadReturns_NoErrors()
    {
        string fromPresign = FakeStorage.PrivateRef($"{StudioId}/intake/pending/{Guid.NewGuid()}/{Guid.NewGuid():N}.jpg");
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "{}", fromPresign, true));
        _validator.TestValidate(cmd).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Validate_AnotherStudiosPrivateReference_HasError()
    {
        string otherStudios = FakeStorage.PrivateRef($"{Guid.NewGuid()}/intake/pending/{Guid.NewGuid()}/a.jpg");
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "{}", otherStudios, true));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.FileUrl);
    }

    [Fact]
    public void Validate_AnotherStudiosPublicAddress_HasError()
    {
        string otherStudios = FakeStorage.PublicRef($"{Guid.NewGuid()}/portfolio/a.jpg");
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "{}", otherStudios, true));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.FileUrl);
    }

    [Fact]
    public void Validate_NullFileUrl_NoError()
    {
        _validator.TestValidate(ValidCommand()).ShouldNotHaveValidationErrorFor(x => x.Request.FileUrl);
    }

    [Fact]
    public void Validate_ConsentNotAccepted_HasError()
    {
        SubmitIntakeFormCommand cmd = new(new SubmitIntakeFormRequest(Guid.NewGuid(), null, "{}", null, false));
        _validator.TestValidate(cmd).ShouldHaveValidationErrorFor(x => x.Request.ConsentAccepted);
    }
}
