namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// What staff see beside a conversation with a client. No email, phone, birth date, health note or allergy: those are on
/// the client's own page.
/// </summary>
public record ConversationClientResponse(
    Guid ClientId,
    string FirstName,
    string LastName,
    ConversationClientAppointmentResponse? NextAppointment,
    ConversationClientDesignResponse? LatestDesign);

/// <param name="StartsAt">UTC; shown in the studio's time.</param>
/// <param name="DepositState">In the preparation card's words: "Nothing due", "Secured", "Cash not received yet" or "Not paid yet".</param>
/// <param name="ConsentState">"Not needed", "Not signed yet" or "Signed". Null for an artist whose client this isn't.</param>
public record ConversationClientAppointmentResponse(
    Guid Id,
    DateTime StartsAt,
    int DurationMinutes,
    string? ServiceName,
    string? ArtistName,
    string Status,
    decimal DepositAmount,
    string Currency,
    string DepositState,
    string? ConsentState,
    Guid? ConsentFormId);

/// <param name="WaitingOn">"Artist", "Client" or "Nobody".</param>
public record ConversationClientDesignResponse(Guid Id, string Title, string Status, string WaitingOn);
