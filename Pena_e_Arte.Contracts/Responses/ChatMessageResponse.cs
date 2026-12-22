namespace Pena_e_Arte.Contracts.Responses;

public record ChatMessageResponse(
    Guid Id,
    Guid ConversationId,
    Guid SenderUserId,
    string SenderRole,
    string Body,
    DateTime CreatedAt,
    DateTime? ReadAt,
    Guid? AppointmentId = null,
    // Resolved on reads (GET messages). The send response and the realtime push carry the id
    // only; the client refetches the thread after either, so it never renders from them.
    MessageAppointmentLabelResponse? Appointment = null,
    // The sender's own id for it, so their browser recognises a message whose answer got lost.
    Guid? ClientMessageId = null,
    // What was sent; more than there are in Photos when they are no longer kept. The photos themselves come with reads
    // only, like the label above: a pushed event names no file.
    int PhotoCount = 0,
    List<ChatMessagePhotoResponse>? Photos = null);
