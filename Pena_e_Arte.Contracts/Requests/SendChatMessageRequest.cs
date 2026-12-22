namespace Pena_e_Arte.Contracts.Requests;

/// <param name="AppointmentId">Optional: the appointment the message is about. It must belong to the
/// client in this conversation.</param>
/// <param name="ClientMessageId">Optional: the sender's own id for this message. Sent twice, it is stored once.</param>
/// <param name="Photos">Optional: up to six, each uploaded to an address from this conversation. Body may be empty then.</param>
public record SendChatMessageRequest(
    string Body, Guid? AppointmentId = null, Guid? ClientMessageId = null, List<ChatMessagePhotoRequest>? Photos = null);
