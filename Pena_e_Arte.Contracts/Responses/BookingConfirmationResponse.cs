namespace Pena_e_Arte.Contracts.Responses;

/// <summary>What the staff booking form says before booking: whether the studio emails a client whose appointment is confirmed.</summary>
public record BookingConfirmationResponse(bool EmailsClient);
