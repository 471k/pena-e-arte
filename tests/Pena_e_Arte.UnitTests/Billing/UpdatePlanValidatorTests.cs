using FluentAssertions;
using Pena_e_Arte.Application.Plans.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

public class UpdatePlanValidatorTests
{
    private readonly UpdatePlanValidator _sut = new();

    [Fact]
    public void Validate_ZeroPrices_IsValid()
    {
        _sut.ShouldBeValid(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], AllowBrandingRemoval: false,
                AllowMarketingCampaigns: false)));
    }

    [Fact]
    public void Validate_PositivePrices_IsValid()
    {
        _sut.ShouldBeValid(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Pro", 17, [new PlanPriceRequest("Monthly", 49m)], AllowBrandingRemoval: false,
                AllowMarketingCampaigns: false)));
    }

    // CMP2: the plan editor used to leave allowMarketingCampaigns out, and every save turned campaigns off. Omitted
    // is now refused (422) instead of read as false; true and false both pass.
    [Fact]
    public void Validate_AllowMarketingCampaignsOmitted_FailsOnIt_WithAClearMessage()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Studio", 17, [new PlanPriceRequest("Monthly", 49m)])));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.PropertyName == "Request.AllowMarketingCampaigns")
            .Which.ErrorMessage.Should().Be("Marketing campaigns must be set to on or off. Reload the page and save again.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validate_AllowMarketingCampaignsTrueOrFalse_IsValid(bool allow)
    {
        _sut.ShouldBeValid(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Studio", 17, [new PlanPriceRequest("Monthly", 49m)], AllowMarketingCampaigns: allow,
                MaxCampaignEmailsPerMonth: 1000)));
    }

    // CMP3 (RUN6): a null cap now means none, so a plan with campaigns must state its cap (0 allowed).
    [Fact]
    public void Validate_CampaignsOn_WithoutACap_FailsOnTheCap_WithAClearMessage()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Studio", 17, [new PlanPriceRequest("Monthly", 49m)], AllowMarketingCampaigns: true)));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "Request.MaxCampaignEmailsPerMonth")
            .Which.ErrorMessage.Should().Be(CreatePlanValidator.CampaignEmailCapRequiredMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public void Validate_CampaignsOn_WithACap_IsValid(int cap)
    {
        _sut.ShouldBeValid(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Studio", 17, [new PlanPriceRequest("Monthly", 49m)], AllowMarketingCampaigns: true,
                MaxCampaignEmailsPerMonth: cap)));
    }

    [Fact]
    public void Validate_CampaignsOff_WithoutACap_IsValid()
    {
        _sut.ShouldBeValid(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], AllowMarketingCampaigns: false)));
    }

    [Fact]
    public void Validate_MaxSmsPerMonthZero_IsValid_AndNegative_FailsOnIt()
    {
        _sut.ShouldBeValid(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], MaxSmsPerMonth: 0,
                AllowMarketingCampaigns: false)));
        _sut.ShouldFailOn(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], MaxSmsPerMonth: -1)),
            "Request.MaxSmsPerMonth");
    }

    [Fact]
    public void Validate_MaxCampaignEmailsPerMonthZero_IsValid_AndNegative_FailsOnIt()
    {
        _sut.ShouldBeValid(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], MaxCampaignEmailsPerMonth: 0,
                AllowMarketingCampaigns: false)));
        _sut.ShouldFailOn(new UpdatePlanCommand(Guid.NewGuid(),
            new UpdatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], MaxCampaignEmailsPerMonth: -1)),
            "Request.MaxCampaignEmailsPerMonth");
    }

    [Fact]
    public void Validate_NegativePrice_FailsOnPrices()
    {
        _sut.ShouldFailOn(
            new UpdatePlanCommand(Guid.NewGuid(),
                new UpdatePlanRequest("Bad", 0, [new PlanPriceRequest("Monthly", -1m)], AllowBrandingRemoval: false)),
            "Request.Prices[0].Price");
    }

    [Fact]
    public void Validate_MixedZeroAndPositivePrices_IsInvalid()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(
            new UpdatePlanCommand(Guid.NewGuid(),
                new UpdatePlanRequest("Mixed", 17,
                    [new PlanPriceRequest("Monthly", 0m), new PlanPriceRequest("Yearly", 290m)],
                    AllowBrandingRemoval: false)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("fully free"));
    }

    [Fact]
    public void Validate_EmptyPrices_IsInvalid()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(
            new UpdatePlanCommand(Guid.NewGuid(), new UpdatePlanRequest("Bad", 0, [], AllowBrandingRemoval: false)));

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_DuplicateInterval_IsInvalid()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(
            new UpdatePlanCommand(Guid.NewGuid(), new UpdatePlanRequest("Bad", 17,
                [new PlanPriceRequest("Yearly", 290m), new PlanPriceRequest("Yearly", 390m)],
                AllowBrandingRemoval: false)));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("only appear once"));
    }
}
