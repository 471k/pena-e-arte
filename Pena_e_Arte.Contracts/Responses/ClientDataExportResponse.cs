namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// Self-service "export my data" (§Phase C). One section per studio the caller is/was a
/// client at — the same cross-tenant fan-out as right-to-erasure, since "my data" means every
/// studio relationship, not just the active one. Never includes another client's data, another
/// studio's unrelated records, or any Identity/auth internals (password hash, tokens).
/// </summary>
/// <param name="Note">Said in the file itself, because it is read long after the page that made it: the links in it stop
/// opening after 15 minutes (RUN10).</param>
/// <param name="Account">The login itself, also for someone who belongs to no studio yet.</param>
/// <param name="AssistantChats">The person's own chats with the assistant that haven't been deleted yet (they go after 7
/// days). They belong to no studio, so they stand beside the studios.</param>
/// <param name="AssistantPictures">The pictures they added in the Help window that haven't been deleted yet (the same 7 days).</param>
/// <param name="SupportRequests">The person's own support requests, whoever answers them.</param>
public record ClientDataExportResponse(
    string Note,
    ClientDataExportAccount Account,
    List<ClientDataExportStudioSection> Studios,
    List<ClientDataExportAssistantChat> AssistantChats,
    List<ClientDataExportAssistantPicture> AssistantPictures,
    List<ClientDataExportSupportRequest> SupportRequests);

/// <param name="Email">The address the person signs in with.</param>
/// <param name="TwoStepSignInOnSince">Null while it is off. The key and the recovery codes are never exported.</param>
public record ClientDataExportAccount(string? Email, DateTime? TwoStepSignInOnSince);

/// <param name="SentTo">"TattooOS team", or the studio's name.</param>
/// <param name="RemovedPictures">"2 pictures are no longer kept." when they are deleted by now; otherwise null.</param>
/// <param name="ChatReadAt">When a TattooOS admin read the chat with the assistant it came from.</param>
public record ClientDataExportSupportRequest(
    string Reference,
    DateTime SentAt,
    string SentTo,
    string Status,
    string Text,
    List<string> PictureUrls,
    string? RemovedPictures,
    List<ClientDataExportSupportReply> Replies,
    List<DateTime> ChatReadAt);

/// <param name="From">"you", "TattooOS team" or "studio".</param>
public record ClientDataExportSupportReply(DateTime SentAt, string From, string Text);

public record ClientDataExportAssistantChat(DateTime StartedAt, List<ClientDataExportAssistantMessage> Messages);

/// <param name="Url">A time-limited signed read link, made for this export.</param>
public record ClientDataExportAssistantPicture(DateTime AddedAt, string Url);

/// <param name="From">"you" or "assistant".</param>
public record ClientDataExportAssistantMessage(DateTime SentAt, string From, string Text);

public record ClientDataExportStudioSection(
    Guid StudioId,
    string StudioName,
    ClientDataExportProfile Profile,
    List<ClientDataExportAppointment> Appointments,
    List<ClientDataExportConsentForm> ConsentForms,
    List<ClientDataExportIntakeForm> IntakeForms,
    List<ClientDataExportTattooRecord> TattooRecords,
    List<ClientDataExportConversation> Conversations);

/// <param name="BodyMapLocations">The body-map areas marked on the client's profile at this studio (RUN14); empty when
/// none are marked.</param>
public record ClientDataExportProfile(
    string FirstName,
    string LastName,
    string Email,
    string? Phone,
    DateTime CreatedAt,
    DateOnly? DateOfBirth,
    string? Allergies,
    string? MedicalNotes,
    List<string> BodyMapLocations);

/// <param name="Photos">The photos the client attached to this booking (RUN14), oldest first.</param>
public record ClientDataExportAppointment(
    Guid Id,
    DateTime Date,
    DateTime EndDate,
    string Status,
    decimal? PaymentAmount,
    string? PaymentStatus,
    List<ClientDataExportBookingPhoto> Photos);

/// <summary>A photo attached to a booking (RUN14).</summary>
/// <param name="Category">"Reference" (an idea or inspiration image) or "AreaPhoto" (a photo of the place on the body).</param>
/// <param name="Url">A time-limited signed read link, generated fresh on each export; never the stored reference.</param>
public record ClientDataExportBookingPhoto(
    string Category,
    DateTime UploadedAt,
    string? Url);

/// <summary>
/// SignedDocumentUrl is a time-limited signed R2 read URL, never the raw storage key and never
/// a permanently public link — generated fresh on each export request via IR2Service.
/// </summary>
public record ClientDataExportConsentForm(
    Guid Id,
    Guid AppointmentId,
    DateTime? SignedAt,
    string? SignedDocumentUrl);

/// <summary>An intake (health) form the client filled in (RUN14).</summary>
/// <param name="AppointmentId">The booking the form was filled in for, when it was linked to one.</param>
/// <param name="Answers">The form's answers exactly as stored: the JSON object the client submitted, field name to
/// answer.</param>
/// <param name="ConsentText">The consent text the client agreed to when submitting, word for word; null for forms
/// submitted before that consent existed.</param>
/// <param name="AttachmentUrl">A time-limited signed read link to the form's attached file; null when it has none.</param>
public record ClientDataExportIntakeForm(
    Guid Id,
    Guid? AppointmentId,
    DateTime? SubmittedAt,
    string Answers,
    string? ConsentText,
    DateTime? ConsentedAt,
    string? AttachmentUrl);

/// <summary>The client's messages with one person of the studio (MESSAGES-REST P1), both sides, because the client can
/// already read both in the app.</summary>
/// <param name="WithRole">"artist" or "owner".</param>
public record ClientDataExportConversation(
    string WithRole,
    string WithName,
    List<ClientDataExportMessage> Messages);

/// <param name="From">"you", or the other person's name.</param>
public record ClientDataExportMessage(
    DateTime SentAt,
    string From,
    string Text,
    List<string> PhotoUrls);

public record ClientDataExportTattooRecord(
    Guid Id,
    string Description,
    string BodyLocation,
    DateTime CompletedAt,
    List<string> PhotoUrls);
