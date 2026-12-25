namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Status">"Reviewing" or "Resolved": the owner's two choices.</param>
public record UpdateStudioSupportRequestStatusRequest(string Status);

/// <param name="UserId">The admin who takes care of it; null for nobody.</param>
public record AssignFeedbackRequest(Guid? UserId);

/// <param name="Reason">Why the chat has to be read, 10 to 500 characters.</param>
public record ReadSupportChatRequest(string Reason);
