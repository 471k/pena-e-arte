using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Auth.Sessions;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Auth.Commands;

public record SwitchStudioCommand(SwitchStudioRequest Request) : IRequest<SwitchStudioResponse>;

public class SwitchStudioHandler(
    IAppDbContext db,
    IIdentityService identity,
    ICurrentUser currentUser,
    ClientRecordLinker linker,
    ILogger<SwitchStudioHandler> logger)
    : IRequestHandler<SwitchStudioCommand, SwitchStudioResponse>
{
    public async Task<SwitchStudioResponse> Handle(SwitchStudioCommand command, CancellationToken ct)
    {
        Guid targetStudioId = command.Request.StudioId;

        // SESS1: a signed-out device gets no new tokens, and no new membership either.
        await identity.EnsureCallerSessionLiveAsync(currentUser.UserId, ct);

        // Studio is not itself tenant-scoped (it IS the tenant) — no filter to bypass.
        Studio? studio = await db.Studios.FirstOrDefaultAsync(s => s.Id == targetStudioId, ct);
        if (studio is null) throw new NotFoundException(nameof(Studio), targetStudioId);

        Client? client = await db.FindClientForUserAtStudioAsync(currentUser.UserId, targetStudioId, ct);
        bool isNewMembership = client is null && await JoinStudioAsync(targetStudioId, ct);

        await identity.EnsureTenantClaimAsync(currentUser.UserId, targetStudioId, ct);

        (bool success, string? accessToken, string? refreshToken, string? error) =
            await identity.IssueTokensForTenantAsync(currentUser.UserId, targetStudioId, ct);

        if (!success) throw new BusinessRuleViolationException(error ?? "Could not switch studio.");

        logger.LogInformation(
            "Client {@UserId} switched active studio to {@StudioId} (new membership: {@IsNewMembership})",
            currentUser.UserId, targetStudioId, isNewMembership);

        return new SwitchStudioResponse(accessToken!, refreshToken!, isNewMembership);
    }

    /// <summary>
    /// The account has no record at this studio yet: it gets the one the studio keeps under its email, once that email is
    /// confirmed, or its own first one. Returns whether a record was created. Every refusal comes before the first write.
    /// </summary>
    private async Task<bool> JoinStudioAsync(Guid studioId, CancellationToken ct)
    {
        // The account's own address. The one on another studio's record is that studio's to change.
        string? email = await identity.GetUserEmailAsync(currentUser.UserId, ct);
        if (string.IsNullOrEmpty(email))
            throw new BusinessRuleViolationException("Could not determine an email for this account.");

        Client? onFile = await db.FindClientByEmailAtStudioAsync(studioId, email, ct);
        if (onFile is null)
        {
            await CreateRecordAsync(studioId, email, ct);
            return true;
        }

        // TODO(marketing): the sentence.
        if (onFile.DeletedAt is not null || onFile.UserId is not null || !EmailAddress.Same(onFile.Email, email))
            throw new ConflictException(
                "This studio already uses your email for another client. Ask the studio to sort it out.");

        if (!await identity.IsEmailConfirmedAsync(currentUser.UserId, ct))
            throw new EmailNotConfirmedException();

        // The linker looks at the studios the account belongs to, so the membership comes first. Name and phone stay as the
        // studio wrote them.
        await identity.EnsureTenantClaimAsync(currentUser.UserId, studioId, ct);
        await linker.LinkAsync(currentUser.UserId, ct);
        return false;
    }

    private async Task CreateRecordAsync(Guid studioId, string email, CancellationToken ct)
    {
        // A studio-less registrant has no prior Client row anywhere — this is
        // their first-ever studio membership, so seed from their own account
        // instead of a template (which template lookup correctly returns null for).
        Client? template = await db.FindAnyClientRecordForUserAsync(currentUser.UserId, ct);

        db.Clients.Add(new Client
        {
            StudioId = studioId,
            UserId = currentUser.UserId,
            FirstName = template?.FirstName ?? email.Split('@')[0],
            LastName = template?.LastName ?? string.Empty,
            Email = email,
            Phone = template?.Phone,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Lost a race with a concurrent switch/registration for the same
            // (user, studio) pair — the row now exists under the unique
            // (StudioId, Email) index, so carry on with it instead of
            // failing the request.
            if (await db.FindClientForUserAtStudioAsync(currentUser.UserId, studioId, ct) is null) throw;
        }
    }
}

public class SwitchStudioValidator : AbstractValidator<SwitchStudioCommand>
{
    public SwitchStudioValidator()
    {
        RuleFor(x => x.Request.StudioId).NotEmpty();
    }
}
