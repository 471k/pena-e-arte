using MediatR;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Messaging.Queries;

public record GetConversationSettingsQuery : IRequest<ConversationSettingsResponse>;

public class GetConversationSettingsHandler(IMessagingSettings settings)
    : IRequestHandler<GetConversationSettingsQuery, ConversationSettingsResponse>
{
    public Task<ConversationSettingsResponse> Handle(GetConversationSettingsQuery query, CancellationToken ct) =>
        Task.FromResult(new ConversationSettingsResponse(settings.PhotosEnabled));
}
