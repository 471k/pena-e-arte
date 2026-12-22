using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Studios.Commands;

/// <summary>
/// PUT /studios/me/public-page (OwnerOnly): the logo, cover photo and description on the studio's public page
/// (STUDIO-PAGE, 22 Dec 2026). Saved as one group; an empty value clears that setting. The studio is always the
/// caller's own (<see cref="ICurrentTenant"/>), never part of the request. A replaced picture stays in storage until
/// the orphaned-file sweep finds that no row names it.
/// </summary>
public record UpdateStudioPublicPageCommand(Guid StudioId, string? Description, string? CoverImageUrl, string? LogoUrl)
    : IRequest<StudioPublicPageResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.StudioPublicPageChanged;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => StudioId;

    /// <summary>Set by the handler: false when the saved values were already these, so no audit entry is written.</summary>
    public bool Changed { get; set; }
    public bool ShouldAudit => Changed;

    /// <summary>What an empty or blank value is stored as.</summary>
    internal static string? OrNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public class UpdateStudioPublicPageHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<UpdateStudioPublicPageCommand, StudioPublicPageResponse>
{
    public async Task<StudioPublicPageResponse> Handle(UpdateStudioPublicPageCommand command, CancellationToken ct)
    {
        if (command.StudioId != tenant.StudioId)
            throw new NotFoundException(nameof(Domain.Entities.Studio), command.StudioId);

        Domain.Entities.Studio studio = await db.Studios.FirstOrDefaultAsync(s => s.Id == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Studio), command.StudioId);

        string? description = UpdateStudioPublicPageCommand.OrNull(command.Description);
        string? cover = UpdateStudioPublicPageCommand.OrNull(command.CoverImageUrl);
        string? logo = UpdateStudioPublicPageCommand.OrNull(command.LogoUrl);

        if (studio.Description != description || studio.CoverImageUrl != cover || studio.LogoUrl != logo)
        {
            studio.Description = description;
            studio.CoverImageUrl = cover;
            studio.LogoUrl = logo;
            await db.SaveChangesAsync(ct);
            command.Changed = true;
        }

        return new StudioPublicPageResponse(studio.Slug, studio.Description, studio.CoverImageUrl, studio.LogoUrl);
    }
}

public class UpdateStudioPublicPageValidator : AbstractValidator<UpdateStudioPublicPageCommand>
{
    public const int MaxDescriptionLength = 1000;
    public const int MaxAddressLength = 500;
    public const string PictureMessage = "Upload the picture again.";

    public UpdateStudioPublicPageValidator(IR2Service r2, ICurrentTenant tenant, IAppDbContext db)
    {
        RuleFor(x => x.StudioId).NotEmpty();
        RuleFor(x => x.Description)
            .Must(d => (UpdateStudioPublicPageCommand.OrNull(d)?.Length ?? 0) <= MaxDescriptionLength)
            .WithMessage("The description can be at most 1,000 characters.");
        RuleFor(x => x.CoverImageUrl)
            .MustAsync(async (url, ct) => Uploaded(url)
                || await db.Studios.Where(s => s.Id == tenant.StudioId).Select(s => s.CoverImageUrl).FirstOrDefaultAsync(ct)
                    == UpdateStudioPublicPageCommand.OrNull(url))
            .WithMessage(PictureMessage);
        RuleFor(x => x.LogoUrl)
            .MustAsync(async (url, ct) => Uploaded(url)
                || await db.Studios.Where(s => s.Id == tenant.StudioId).Select(s => s.LogoUrl).FirstOrDefaultAsync(ct)
                    == UpdateStudioPublicPageCommand.OrNull(url))
            .WithMessage(PictureMessage);

        // Empty clears the picture. Otherwise a file of THIS studio, in the public folder: everyone opens this page, so
        // a private file would show nobody anything. The database is asked only when that fails: a value that is already
        // stored is accepted, so an older cover never blocks saving the description.
        bool Uploaded(string? url) => UpdateStudioPublicPageCommand.OrNull(url) is not { } value
            || (value.Length <= MaxAddressLength && r2.IsStudioReference(value, tenant.StudioId) && r2.IsPubliclyServable(value));
    }
}
