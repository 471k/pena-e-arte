using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SavedReplies.Queries;

/// <summary>The studio's saved replies by title: at most <see cref="SavedReply.MaxPerStudio"/>, so there are no pages.</summary>
public record GetSavedRepliesQuery : IRequest<List<SavedReplyResponse>>;

public class GetSavedRepliesHandler(IAppDbContext db, ICurrentUser user)
    : IRequestHandler<GetSavedRepliesQuery, List<SavedReplyResponse>>
{
    public async Task<List<SavedReplyResponse>> Handle(GetSavedRepliesQuery query, CancellationToken ct)
    {
        List<SavedReply> replies = await db.SavedReplies.AsNoTracking().OrderBy(r => r.Title).ThenBy(r => r.CreatedAt).ToListAsync(ct);
        return [.. replies.Select(r => SavedReplyAccess.Map(user, r))];
    }
}
