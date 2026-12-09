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
 * What a "NotificationReceived" push is guaranteed to carry. An owner's connection receives the whole
 * row; an artist's and a client's connection receive only the row's id and time (the server never
 * sends them the name or text of a notification over the socket, since the same event goes to every
 * artist and every client of the studio). Code that handles the push must rely on nothing more than this.
 */
export type NotificationPushSignal = Pick<NotificationLogResponse, "id" | "sentAt">;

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
