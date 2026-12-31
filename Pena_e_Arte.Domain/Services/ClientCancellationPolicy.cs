using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// Gates client self-service cancel/reschedule against the studio's active DepositRule
/// (falling back to AppointmentSelfServiceDefaults.CancellationWindowHours when the rule
/// leaves CancellationWindowHours null, or there is no active rule at all). Staff-initiated
/// cancel/reschedule never call into this — they are unaffected by the notice window.
/// </summary>
public static class ClientCancellationPolicy
{
    /// <summary>
    /// Percent of the deposit to refund on a client-initiated cancel: 100 when the client
    /// gave enough notice, otherwise the rule's configured late-cancel refund percent (0 by
    /// default, i.e. the deposit is forfeited).
    /// </summary>
    public static int ResolveRefundPercent(DepositRule? rule, DateTime appointmentDate, DateTime nowUtc) =>
        IsWithinNoticeWindow(rule, appointmentDate, nowUtc)
            ? 100
            : rule?.RefundPercentOnLateCancel ?? AppointmentSelfServiceDefaults.RefundPercentOnLateCancel;

    /// <summary>
    /// True from the appointment's start on. A client can neither cancel nor move it any more, whatever the window says:
    /// what happened to a session that has begun is the studio's to record (completed, no-show, or cancelled by staff).
    /// </summary>
    public static bool HasStarted(DateTime appointmentDate, DateTime nowUtc) => appointmentDate <= nowUtc;

    /// <summary>The refusal a client reads when they cancel an appointment that <see cref="HasStarted"/>.</summary>
    public const string AlreadyStartedMessage = "This appointment has already started. Contact the studio.";

    /// <summary>The notice window that applies: the rule's own, or the platform default.</summary>
    public static int NoticeWindowHours(DepositRule? rule) =>
        rule?.CancellationWindowHours ?? AppointmentSelfServiceDefaults.CancellationWindowHours;

    /// <summary>
    /// True when the client is cancelling/rescheduling with at least the required notice.
    /// Used directly (without the refund math) to gate client self-reschedule in Phase 3.
    /// </summary>
    public static bool IsWithinNoticeWindow(DepositRule? rule, DateTime appointmentDate, DateTime nowUtc) =>
        (appointmentDate - nowUtc).TotalHours >= NoticeWindowHours(rule);
}
