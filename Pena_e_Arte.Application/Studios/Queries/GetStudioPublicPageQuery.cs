using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Studios.Queries;

/// <summary>GET /studios/me/public-page (OwnerOnly): the public page's logo, cover photo and description.</summary>
public record GetStudioPublicPageQuery : IRequest<StudioPublicPageResponse>;

public class GetStudioPublicPageValidator : AbstractValidator<GetStudioPublicPageQuery>
{
    // No input: the studio comes from the caller's tenant.
}

public class GetStudioPublicPageHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<GetStudioPublicPageQuery, StudioPublicPageResponse>
{
    public async Task<StudioPublicPageResponse> Handle(GetStudioPublicPageQuery query, CancellationToken ct) =>
        await db.Studios
            .Where(s => s.Id == tenant.StudioId)
            .Select(s => new StudioPublicPageResponse(s.Slug, s.Description, s.CoverImageUrl, s.LogoUrl))
            .FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException(nameof(Domain.Entities.Studio), tenant.StudioId);
}
