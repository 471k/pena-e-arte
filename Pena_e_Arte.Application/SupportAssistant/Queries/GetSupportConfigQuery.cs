using MediatR;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.SupportAssistant.Queries;

/// <summary>What the Help window may offer right now. Always an answer: off is one too.</summary>
public record GetSupportConfigQuery(bool IsGuest) : IRequest<SupportConfigResponse>;

public class GetSupportConfigHandler(SupportAvailability availability, ISupportSettings settings)
    : IRequestHandler<GetSupportConfigQuery, SupportConfigResponse>
{
    public async Task<SupportConfigResponse> Handle(GetSupportConfigQuery query, CancellationToken ct) => new(
        AssistantEnabled: await availability.StateAsync(query.IsGuest, ct) == SupportState.On,
        ScreenshotsEnabled: settings.ScreenshotsEnabled,
        // A visitor's request form comes with run 17.1; until then /contact is the way.
        GuestRequestsEnabled: false);
}
