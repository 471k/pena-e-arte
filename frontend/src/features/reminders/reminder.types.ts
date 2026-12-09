export interface CreateManualReminderRequest {
  appointmentId?: string | null;
  clientId?:      string | null;
  artistId?:      string | null;
  recipientName?: string | null;
  recipientPhone?: string | null;
  message?:       string | null;
  scheduledFor?:  string | null;
}

export type ManualReminderStatus = "Scheduled" | "Sent" | "Failed" | "Cancelled";

/** Why a reminder is Failed — a category only, never provider text. Null/absent for other statuses. */
export type ManualReminderFailureReason =
  "SmsOptOut" | "PlanLimit" | "UnknownOutcome" | "ProviderError" | "ClientEmailOptOut";

export interface ManualReminderResponse {
  id:            string;
  appointmentId: string | null;
  clientId:      string | null;
  recipientName: string;
  recipientPhone: string;
  message:       string | null;
  scheduledFor:  string;
  status:        ManualReminderStatus;
  sentAt:        string | null;
  createdAt:     string;
  failureReason?: ManualReminderFailureReason | null;
}

export const FAILURE_REASON_LABELS: Record<ManualReminderFailureReason, string> = {
  SmsOptOut:      "Client has opted out of SMS",
  // W3: the studio's SMS allowance was used and there was no email to send it by instead (marketing's K6, PR-K;
  // neutral wording 6 Dec so it's also true for quick reminders to typed-in contacts).
  PlanLimit:      "Couldn't send: this month's SMS allowance is used up, and there's no email address to send it to instead.",
  UnknownOutcome: "Delivery couldn't be confirmed — not re-sent to avoid texting twice",
  ProviderError:  "The SMS provider couldn't deliver it",
  // OPT1: the SMS couldn't go, and the email that would have gone instead is one the client turned off.
  ClientEmailOptOut: "Not sent: the client turned off reminder emails",
};

export interface GetManualRemindersParams {
  appointmentId?: string;
  clientId?:      string;
  /** Quick reminders: raw-contact SMS linked to no appointment and no client (newest 50). */
  quick?:         boolean;
  /** Owner/admin only: narrow quick reminders to one artist. An artist is always scoped to their own. */
  artistId?:      string;
}
