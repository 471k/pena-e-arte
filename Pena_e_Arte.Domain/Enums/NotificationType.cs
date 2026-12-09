namespace Pena_e_Arte.Domain.Enums;

public enum NotificationType
{
    AppointmentCreated,
    AppointmentConfirmed,
    AppointmentCancelled,
    DepositCaptured,
    PaymentRefunded,
    IntakeFormSubmitted,
    ConsentFormSigned,
    DesignReviewed,
    Aftercare,
    MessageReceived, // in-app messaging — Email channel only, see architecture.md Decisions Log
    WaitlistSlotAvailable,
    DepositHoldLost, // owner only, Email channel only — the card hold on a deposit ended before it was charged (C-15)
    MonthlySummary, // owner only, Email channel only — W6 monthly summary email (the in-app summary is always there)
    ReadinessReminder, // to clients, Email channel only — PB2 "get ready" email about two days before; on unless the studio turns it off
    AppointmentReminder, // to clients, Email channel only — the automatic 48h/24h reminder email; a client preference (OPT1), on unless the client turns it off; the SMS is not a preference
    ManualReminder, // to clients, Email channel only — the email a studio's manual reminder sends when the SMS can't go; a client preference (OPT1), on unless the client turns it off
}
