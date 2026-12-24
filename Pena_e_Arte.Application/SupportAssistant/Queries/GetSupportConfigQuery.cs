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
        ScreenshotsEnabled: settings.ScreenshotsEnabled && (!query.IsGuest || settings.GuestEnabled),
        // A person answers these, so they don't wait for the AI's key or its ceiling. Off, /contact is a visitor's way.
        GuestRequestsEnabled: settings.GuestEnabled);
}
