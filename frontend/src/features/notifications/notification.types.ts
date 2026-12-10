export interface NotificationLogResponse {
  id:            string;
  recipientId:   string | null;
  recipientName: string | null;
  channel:       "Email" | "Sms" | "InApp";
  subject:     string | null;
  body:        string;
  sentAt:      string | null;
  isSuccess:   boolean;
  createdAt:   string;
}

/**
 * The bell's badge (RT3): the caller's own rows created since they last opened their notifications,
 * counted by the server. A "NotificationReceived" push is only a signal to refetch this; its payload
 * (the whole row for an owner, the row's id and time for an artist or a client) is never read.
 */
export interface UnreadNotificationCountResponse {
  count: number;
}

export interface NotificationsFilter {
  recipientId?: string;
  channel?:     "Email" | "Sms" | "InApp";
  from?:        string;
  to?:          string;
}

export type NotificationType =
  | "AppointmentCreated"
  | "AppointmentConfirmed"
  | "AppointmentCancelled"
  | "DepositCaptured"
  | "PaymentRefunded"
  | "IntakeFormSubmitted"
  | "ConsentFormSigned"
  | "DesignReviewed"
  | "MessageReceived"
  | "DepositHoldLost"
  | "MonthlySummary"
  | "ReadinessReminder";

export type NotificationChannel = "Email" | "Sms";

export interface NotificationPreferenceItem {
  type:      NotificationType;
  channel:   NotificationChannel;
  isEnabled: boolean;
}

export interface NotificationPreferencesResponse {
  preferences: NotificationPreferenceItem[];
}
