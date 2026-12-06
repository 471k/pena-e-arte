namespace Pena_e_Arte.Contracts.Responses;

/// <summary>POST /api/v1/studios/{id}/suspend (W1 S4a). <see cref="PokCancelPending"/> is true when the studio pays by
/// card through POK and POK couldn't be told to cancel just now: the suspension stands, and a background job keeps
/// telling POK until it accepts.</summary>
public record SuspendStudioResponse(bool PokCancelPending);
