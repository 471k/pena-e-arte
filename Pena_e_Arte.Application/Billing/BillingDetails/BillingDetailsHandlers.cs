using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.BillingDetails;

/// <summary>GET /api/v1/billing/details (OwnerOnly, RUN17): the caller's own studio, under the tenant filter. Last three
/// characters of a personal number only.</summary>
public record GetMyBillingDetailsQuery : IRequest<BillingDetailsResponse>;

public class GetMyBillingDetailsValidator : AbstractValidator<GetMyBillingDetailsQuery>;

public class GetMyBillingDetailsHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<GetMyBillingDetailsQuery, BillingDetailsResponse>
{
    public async Task<BillingDetailsResponse> Handle(GetMyBillingDetailsQuery query, CancellationToken ct)
    {
        // OwnerOnly also admits the platform admin, who has no studio of their own: nothing to read.
        if (!tenant.IsSet)
            throw new NotFoundException(nameof(Studio), Guid.Empty);

        StudioBillingDetails? details = await db.StudioBillingDetails.AsNoTracking()
            .FirstOrDefaultAsync(d => d.StudioId == tenant.StudioId, ct);
        Studio? studio = details is null
            ? await db.Studios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == tenant.StudioId, ct)
            : null;
        return BillingDetailsRules.Map(details, studio);
    }
}

/// <summary>PUT /api/v1/billing/details (OwnerOnly, RUN17 D1): saves the caller's own studio's details. Audited with
/// the kind of buyer id only. Ids only in the logs: never the name, address, NIPT or personal number.</summary>
public record UpdateMyBillingDetailsCommand(UpdateBillingDetailsRequest Request)
    : IRequest<BillingDetailsResponse>, IAuditableCommand
{
    // Set by the handler (AuditLogBehavior reads it after the handler ran).
    public Guid StudioId { get; set; }

    public string AuditAction => AuditActions.StudioBillingDetailsUpdated;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;
}

public class UpdateMyBillingDetailsValidator : AbstractValidator<UpdateMyBillingDetailsCommand>
{
    public UpdateMyBillingDetailsValidator()
    {
        RuleFor(c => c.Request).NotNull().SetValidator(new UpdateBillingDetailsRequestValidator());
    }
}

public class UpdateMyBillingDetailsHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IPersonalNumberProtector protector,
    TimeProvider clock,
    ILogger<UpdateMyBillingDetailsHandler> logger)
    : IRequestHandler<UpdateMyBillingDetailsCommand, BillingDetailsResponse>
{
    public async Task<BillingDetailsResponse> Handle(UpdateMyBillingDetailsCommand command, CancellationToken ct)
    {
        // OwnerOnly also admits the platform admin: without a studio there is nothing to save (and no row for Guid.Empty).
        if (!tenant.IsSet)
            throw new NotFoundException(nameof(Studio), Guid.Empty);

        Guid studioId = tenant.StudioId;
        command.StudioId = studioId;
        DateTime now = clock.GetUtcNow().UtcDateTime;

        StudioBillingDetails? details = await db.StudioBillingDetails
            .FirstOrDefaultAsync(d => d.StudioId == studioId, ct);
        bool created = details is null;
        details ??= new StudioBillingDetails { StudioId = studioId };

        BillingDetailsRules.Apply(details, command.Request, protector, now);
        if (created)
            db.StudioBillingDetails.Add(details);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Billing details {Change} for studio {StudioId}, buyer id kind {IdKind}",
            created ? "added" : "updated", studioId, details.Nipt is not null ? "nipt" : "personal_number");
        return BillingDetailsRules.Map(details, studio: null);
    }
}

/// <summary>GET /api/v1/platform/studios/{studioId}/billing-details (AdminOnly, RUN17): what the manual-activation form
/// shows the admin to confirm. Same shape as the owner's (last three characters only): the full personal number is
/// returned only by the invoice list (D2).</summary>
public record GetStudioBillingDetailsQuery(Guid StudioId) : IRequest<BillingDetailsResponse>;

public class GetStudioBillingDetailsValidator : AbstractValidator<GetStudioBillingDetailsQuery>
{
    public GetStudioBillingDetailsValidator() => RuleFor(q => q.StudioId).NotEmpty();
}

public class GetStudioBillingDetailsHandler(IAppDbContext db) : IRequestHandler<GetStudioBillingDetailsQuery, BillingDetailsResponse>
{
    public async Task<BillingDetailsResponse> Handle(GetStudioBillingDetailsQuery query, CancellationToken ct)
    {
        // IgnoreQueryFilters approved: usage #64, the admin has no tenant; one studio's row, by its id. See architecture.md.
        StudioBillingDetails? details = await db.StudioBillingDetails.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(d => d.StudioId == query.StudioId && d.DeletedAt == null, ct);
        Studio studio = await db.Studios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == query.StudioId, ct)
            ?? throw new NotFoundException(nameof(Studio), query.StudioId);
        return BillingDetailsRules.Map(details, details is null ? studio : null);
    }
}
