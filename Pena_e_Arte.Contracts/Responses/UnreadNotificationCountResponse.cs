namespace Pena_e_Arte.Contracts.Responses;

/// <summary>How many rows of the caller's own notification list arrived since they last opened it (RT3).</summary>
public record UnreadNotificationCountResponse(int Count);
