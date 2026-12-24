using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Queries;

/// <summary>On how many of their support requests the caller has an answer they haven't opened yet.</summary>
public record GetNewSupportAnswersQuery : IRequest<NewSupportAnswersResponse>;

public class GetNewSupportAnswersHandler(IAppDbContext db, ICurrentUser user, ICurrentTenant tenant)
    : IRequestHandler<GetNewSupportAnswersQuery, NewSupportAnswersResponse>
{
    public async Task<NewSupportAnswersResponse> Handle(GetNewSupportAnswersQuery query, CancellationToken ct) =>
        new(await db.FeedbackReports.Mine(user, tenant).CountAsync(SupportRequestReads.HasNewAnswer(user.UserId), ct));
}
