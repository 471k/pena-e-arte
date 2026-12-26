namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// The admin's view of the notice before a legal text changes: counts only, never a person. <paramref name="Waiting"/>
/// includes open accounts the job hasn't written down yet. <paramref name="EarliestEffectiveDate"/> is the first possible
/// day if the first emails go out tomorrow. <paramref name="State"/>: Off, TooLate, Sending, AllSent or Incomplete.
/// <paramref name="GivenUp"/>: open accounts whose tries are used up, so only "Send again" reaches them. They are also in
/// <paramref name="Failed"/>, or in <paramref name="Waiting"/> when nobody recorded how the last try ended.
/// </summary>
public record PolicyNoticeProgressResponse(
    string Key,
    DateOnly? EffectiveDate,
    DateTime? EmailDeadlineUtc,
    bool EmailsEnabled,
    int OpenAccounts,
    int Sent,
    int Waiting,
    int Failed,
    int GivenUp,
    int NotNeeded,
    int Dismissed,
    DateTime? FirstSentAt,
    DateTime? LastSentAt,
    int MaxEmailsPerDay,
    DateOnly EarliestEffectiveDate,
    string State);
