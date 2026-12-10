using FluentAssertions;
using Pena_e_Arte.Application.Plans.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

public class CreatePlanValidatorTests
{
    private readonly CreatePlanValidator _sut = new();

    [Fact]
    public void Validate_ZeroPrices_IsValid()
    {
        _sut.ShouldBeValid(new CreatePlanCommand(
            new CreatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)])));
    }

    [Fact]
    public void Validate_PositivePrices_IsValid()
    {
        _sut.ShouldBeValid(new CreatePlanCommand(
            new CreatePlanRequest("Pro", 17, [new PlanPriceRequest("Monthly", 49m)])));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(250)]
    public void Validate_MaxSmsPerMonth_ZeroOrMore_IsValid(int sms)
    {
        // 0 is valid: Free sends no SMS (W3, D7).
        _sut.ShouldBeValid(new CreatePlanCommand(
            new CreatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], MaxSmsPerMonth: sms)));
    }

    [Fact]
    public void Validate_NegativeMaxSmsPerMonth_FailsOnIt()
    {
        _sut.ShouldFailOn(
            new CreatePlanCommand(new CreatePlanRequest("Bad", 0, [new PlanPriceRequest("Monthly", 0m)], MaxSmsPerMonth: -1)),
            "Request.MaxSmsPerMonth");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3000)]
    public void Validate_MaxCampaignEmailsPerMonth_ZeroOrMore_IsValid(int campaignEmails)
    {
        // 0 is valid: a plan without campaigns sends none (CMP1).
        _sut.ShouldBeValid(new CreatePlanCommand(
            new CreatePlanRequest("Free", 0, [new PlanPriceRequest("Monthly", 0m)], MaxCampaignEmailsPerMonth: campaignEmails)));
    }

    // CMP3 (RUN6): a null cap now means none, so a plan with campaigns must state its cap (0 allowed).
    [Fact]
    public void Validate_CampaignsOn_WithoutACap_FailsOnTheCap_WithAClearMessage()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(new CreatePlanCommand(new CreatePlanRequest(
            "Studio", 17, [new PlanPriceRequest("Monthly", 49m)], AllowMarketingCampaigns: true)));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "Request.MaxCampaignEmailsPerMonth")
            .Which.ErrorMessage.Should().Be(CreatePlanValidator.CampaignEmailCapRequiredMessage);
    }

    [Fact]
    public void Validate_CampaignsOn_WithACap_IsValid()
    {
        _sut.ShouldBeValid(new CreatePlanCommand(new CreatePlanRequest(
            "Studio", 17, [new PlanPriceRequest("Monthly", 49m)], AllowMarketingCampaigns: true, MaxCampaignEmailsPerMonth: 1000)));
    }

    [Fact]
    public void Validate_NegativeMaxCampaignEmailsPerMonth_FailsOnIt()
    {
        _sut.ShouldFailOn(
            new CreatePlanCommand(new CreatePlanRequest(
                "Bad", 0, [new PlanPriceRequest("Monthly", 0m)], MaxCampaignEmailsPerMonth: -1)),
            "Request.MaxCampaignEmailsPerMonth");
    }

    [Fact]
    public void Validate_NegativePrice_FailsOnPrices()
    {
        _sut.ShouldFailOn(
            new CreatePlanCommand(new CreatePlanRequest("Bad", 0, [new PlanPriceRequest("Monthly", -1m)])),
            "Request.Prices[0].Price");
    }

    [Fact]
    public void Validate_EmptyPrices_IsInvalid()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(
            new CreatePlanCommand(new CreatePlanRequest("Bad", 0, [])));

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_DuplicateInterval_IsInvalid()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(
            new CreatePlanCommand(new CreatePlanRequest("Bad", 17,
                [new PlanPriceRequest("Monthly", 29m), new PlanPriceRequest("Monthly", 39m)])));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("only appear once"));
    }

    [Fact]
    public void Validate_MixedZeroAndPositivePrices_IsInvalid()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(
            new CreatePlanCommand(new CreatePlanRequest("Mixed", 17,
                [new PlanPriceRequest("Monthly", 0m), new PlanPriceRequest("Yearly", 290m)])));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("fully free"));
    }

    [Fact]
    public void Validate_InvalidIntervalString_IsInvalid()
    {
        FluentValidation.Results.ValidationResult result = _sut.Validate(
            new CreatePlanCommand(new CreatePlanRequest("Bad", 17, [new PlanPriceRequest("Weekly", 29m)])));

        result.IsValid.Should().BeFalse();
    }
}
