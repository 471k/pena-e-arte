using FluentValidation;
using MediatR;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Constants;

namespace Pena_e_Arte.Application.Plans.Commands;

// Audited (D04 follow-up, 23 Nov): creating a plan changes what every studio can buy. The target id is the
// new plan's, set by the handler after the save (AuditLogBehavior reads it after Handle).
public record CreatePlanCommand(CreatePlanRequest Request) : IRequest<PlanResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.PlanCreated;
    public string AuditTargetType => AuditTargetTypes.Plan;
    public Guid AuditTargetId { get; set; }
}

public class CreatePlanHandler(IAppDbContext db)
    : IRequestHandler<CreatePlanCommand, PlanResponse>
{
    public async Task<PlanResponse> Handle(CreatePlanCommand command, CancellationToken ct)
    {
        CreatePlanRequest req = command.Request;

        Plan plan = new()
        {
            Name = req.Name,
            YearlyDiscountPercent = req.YearlyDiscountPercent,
            AllowBrandingRemoval = req.AllowBrandingRemoval,
            MaxArtists = req.MaxArtists,
            MaxAppointmentsPerMonth = req.MaxAppointmentsPerMonth,
            MaxNotificationsPerMonth = req.MaxNotificationsPerMonth,
            MaxStorageGb = req.MaxStorageGb,
            MaxLocations = req.MaxLocations,
            MaxSmsPerMonth = req.MaxSmsPerMonth,
            MaxCampaignEmailsPerMonth = req.MaxCampaignEmailsPerMonth,
            AllowApiAccess = req.AllowApiAccess,
            PrioritySupport = req.PrioritySupport,
            AllowMarketingCampaigns = req.AllowMarketingCampaigns,
        };

        foreach (PlanPriceRequest pr in req.Prices)
        {
            BillingInterval interval = Enum.Parse<BillingInterval>(pr.Interval, ignoreCase: true);

            plan.Prices.Add(new PlanPrice
            {
                Interval = interval,
                Price = pr.Price,
                IsActive = pr.IsActive,
            });
        }

        db.Plans.Add(plan);
        await db.SaveChangesAsync(ct);
        command.AuditTargetId = plan.Id;

        return Map(plan, subscriberCount: 0);
    }

    // YearlySavingAmount/YearlyMonthsFree are left null here — this Map is used only by
    // the admin create/update response, which the editor doesn't read (it works off
    // YearlyDiscountPercent, see PlanEditPage). GetPlansHandler computes the real values
    // for the owner-facing catalogue (D7).
    internal static PlanResponse Map(Plan plan, int subscriberCount) => new(
        plan.Id, plan.Name, plan.YearlyDiscountPercent, plan.AllowBrandingRemoval,
        subscriberCount,
        plan.MaxArtists, plan.MaxAppointmentsPerMonth, plan.MaxNotificationsPerMonth,
        plan.MaxStorageGb, plan.MaxLocations, plan.AllowApiAccess, plan.PrioritySupport,
        plan.AllowMarketingCampaigns,
        plan.Prices.Select(pp => new PlanPriceResponse(
            pp.Id, pp.Interval.ToString(), pp.Price, pp.IsActive)).ToList(),
        null, null, MrrRules.PlatformCurrency.ToUpperInvariant(), plan.MaxSmsPerMonth,
        plan.MaxCampaignEmailsPerMonth);
}

public class CreatePlanValidator : AbstractValidator<CreatePlanCommand>
{
    /// <summary>CMP3: shared with UpdatePlanValidator.</summary>
    public const string CampaignEmailCapRequiredMessage =
        "Set how many campaign emails a month this plan includes (0 for none). A plan with marketing campaigns needs a number.";

    public CreatePlanValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Request.YearlyDiscountPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.Request.Prices).NotEmpty()
            .WithMessage("At least one billing interval must be provided.");
        RuleForEach(x => x.Request.Prices).ChildRules(price =>
        {
            price.RuleFor(p => p.Interval)
                .NotEmpty()
                .Must(v => Enum.TryParse<BillingInterval>(v, ignoreCase: true, out _))
                .WithMessage("Interval must be 'Monthly' or 'Yearly'.");
            price.RuleFor(p => p.Price).GreaterThanOrEqualTo(0);
        });
        RuleFor(x => x.Request.Prices)
            .Must(prices => prices
                .Select(p => p.Interval.ToUpperInvariant())
                .Distinct().Count() == prices.Count)
            .WithMessage("Each billing interval may only appear once.");
        // A plan is either fully free (lead-gen tier) or fully paid — never a mix of a
        // free interval alongside a paid one.
        RuleFor(x => x.Request.Prices)
            .Must(prices => prices.Count == 0
                || prices.All(p => p.Price == 0) || prices.All(p => p.Price > 0))
            .WithMessage("A plan must be either fully free (all prices = 0) or fully paid (all prices > 0).");
        RuleFor(x => x.Request.MaxArtists).GreaterThan(0)
            .When(x => x.Request.MaxArtists is not null);
        RuleFor(x => x.Request.MaxAppointmentsPerMonth).GreaterThan(0)
            .When(x => x.Request.MaxAppointmentsPerMonth is not null);
        RuleFor(x => x.Request.MaxNotificationsPerMonth).GreaterThan(0)
            .When(x => x.Request.MaxNotificationsPerMonth is not null);
        RuleFor(x => x.Request.MaxStorageGb).GreaterThan(0)
            .When(x => x.Request.MaxStorageGb is not null);
        RuleFor(x => x.Request.MaxLocations).GreaterThan(0)
            .When(x => x.Request.MaxLocations is not null);
        // 0 is valid: Free sends no SMS (W3).
        RuleFor(x => x.Request.MaxSmsPerMonth).GreaterThanOrEqualTo(0)
            .When(x => x.Request.MaxSmsPerMonth is not null);
        // 0 is valid: a plan without campaigns sends none (CMP1).
        RuleFor(x => x.Request.MaxCampaignEmailsPerMonth).GreaterThanOrEqualTo(0)
            .When(x => x.Request.MaxCampaignEmailsPerMonth is not null);
        // CMP3: no cap means none (fail closed), so a plan with campaigns must say how many.
        RuleFor(x => x.Request.MaxCampaignEmailsPerMonth).NotNull()
            .When(x => x.Request.AllowMarketingCampaigns == true)
            .WithMessage(CampaignEmailCapRequiredMessage);
    }
}
