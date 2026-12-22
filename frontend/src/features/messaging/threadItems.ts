import { showsAppointmentLabel } from "./appointmentLabel";
import type { ChatMessageResponse, MessageAppointmentLabel, MessagePhoto } from "./messaging.types";
import type { OutgoingMessage } from "./outboxSlice";

/** One bubble of a conversation: a message the server has, or one of this person's that hasn't reached it. */
export interface ThreadItem {
  key:       string;
  /** The server's id; undefined until it has one. */
  id?:       string;
  body:      string;
  photoCount: number;
  /** Undefined until the server has said where they are. */
  photos?:   MessagePhoto[];
  at:        string;
  mine:      boolean;
  read:      boolean;
  /** Which appointment it is about, where that changes: context for the message, not part of it. */
  label:     MessageAppointmentLabel | null;
  outgoing?: OutgoingMessage;
}

const fromOutbox = (m: OutgoingMessage): ThreadItem =>
  ({
    key: `outgoing-${m.id}`, body: m.body, at: m.at, mine: true, read: false, label: null, outgoing: m,
    photoCount: m.photos.length, photos: m.photos.map((photo) => ({ id: photo.url, ...photo })),
  });

/**
 * What the server has, in order, with this person's unsent messages between it. One that failed stays where it was
 * written, after the message that was the newest then; those still on their way are at the end.
 */
export function threadItems(messages: ChatMessageResponse[], outgoing: OutgoingMessage[], myId: string | undefined): ThreadItem[] {
  const lastMineId = messages.findLast((m) => m.senderUserId === myId)?.id;
  const ids        = new Set(messages.map((m) => m.id));
  const stored     = new Set(messages.map((m) => m.clientMessageId));
  const unsent     = outgoing.filter((m) => !stored.has(m.id));
  const failed     = unsent.filter((m) => m.status === "unanswered" || m.status === "refused");
  const after      = (id: string | undefined): ThreadItem[] => failed.filter((m) => m.afterId === id).map(fromOutbox);

  return [
    ...failed.filter((m) => m.afterId === undefined || !ids.has(m.afterId)).map(fromOutbox),
    ...messages.flatMap((m, i): ThreadItem[] => [
      {
        key: m.id, id: m.id, body: m.body, at: m.createdAt, mine: m.senderUserId === myId,
        read: m.id === lastMineId && Boolean(m.readAt), photoCount: m.photoCount ?? 0, photos: m.photos ?? undefined,
        label: showsAppointmentLabel(m, messages[i - 1]) ? (m.appointment ?? null) : null,
      },
      ...after(m.id),
    ]),
    ...unsent.filter((m) => m.status === "waiting" || m.status === "sending").map(fromOutbox),
  ];
}
