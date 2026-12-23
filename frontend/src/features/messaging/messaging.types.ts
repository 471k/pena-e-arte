import type { AppointmentStatus } from "@/features/appointments/appointment.types";
import type { DesignStatus, DesignWaitingOn } from "@/features/designs/design.types";

export interface ConversationResponse {
  id:                 string;
  otherUserId:        string;
  otherRole:          string;
  otherDisplayName:   string;
  otherAvatarUrl:     string | null;
  lastMessageAt:      string | null;
  lastMessagePreview: string | null;
  lastMessageFromMe:  boolean;
  unreadCount:        number;
  createdAt:          string;
  /** The appointment the last message is about, if any (the id is stored; the label is resolved
   * from the appointment on every read, so a reschedule shows straight away). */
  lastMessageAppointmentId?: string | null;
  lastMessageAppointment?:   MessageAppointmentLabel | null;
  /** This person's own marks: the other one never sees them. Closed ends with the next message from either side. */
  isMarkedUnread?: boolean;
  isClosed?:       boolean;
  lastMessagePhotoCount?: number;
}

/** A message that a search found, newest first. */
export interface MessageSearchResult {
  conversationId: string;
  messageId:      string;
  createdAt:      string;
  fromMe:         boolean;
  /** Up to 160 characters around the match. */
  snippet:        string;
}

/** "Which appointment is this message about" — resolved server-side on every read. `startsAt` is
 * UTC: render it in the studio's timezone. `serviceName` is null when there is no service. */
export interface MessageAppointmentLabel {
  appointmentId: string;
  startsAt:      string;
  serviceName:   string | null;
}

export interface MessagePhoto {
  id:     string;
  /** Works for a while: reading the messages again gives a new one. */
  url:    string;
  width:  number;
  height: number;
}

export interface ChatMessageResponse {
  id:             string;
  conversationId: string;
  senderUserId:   string;
  senderRole:     string;
  body:           string;
  createdAt:      string;
  readAt:         string | null;
  /** The appointment the message is about, when sent from the client appointment page. */
  appointmentId?: string | null;
  /** Its label — present on GET messages; the send response and realtime push carry the id only. */
  appointment?:   MessageAppointmentLabel | null;
  /** The sender's own id for it (outboxSlice). */
  clientMessageId?: string | null;
  /** How many were sent with it. More than there are in `photos` when they are no longer kept. */
  photoCount?: number;
  /** Present on GET messages, like the label. */
  photos?:     MessagePhoto[] | null;
}

/** The client on the other side of a conversation, for the staff member writing with them. No contact details, no health data. */
export interface ConversationClient {
  clientId:  string;
  firstName: string;
  lastName:  string;
  /** The nearest one that is requested or confirmed and hasn't ended. */
  nextAppointment: {
    id:              string;
    /** UTC: render it in the studio's timezone. */
    startsAt:        string;
    durationMinutes: number;
    serviceName:     string | null;
    artistName:      string | null;
    status:          AppointmentStatus;
    depositAmount:   number;
    currency:        string;
    /** In the server's words, the same as on the artist's preparation card. */
    depositState:    string;
    /** Null for an artist whose client this isn't: consent forms are health data. */
    consentState:    string | null;
    consentFormId:   string | null;
  } | null;
  latestDesign: { id: string; title: string; status: DesignStatus; waitingOn: DesignWaitingOn } | null;
}

/** Text the studio's team keeps for messages it writes often. */
export interface SavedReply {
  id:      string;
  title:   string;
  body:    string;
  canEdit: boolean;
}

export interface ConversationContactResponse {
  userId:                 string;
  role:                   string;
  displayName:            string;
  avatarUrl:              string | null;
  existingConversationId: string | null;
}
