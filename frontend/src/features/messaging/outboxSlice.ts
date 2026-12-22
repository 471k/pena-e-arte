import { createSlice, type PayloadAction, type ThunkAction, type UnknownAction } from "@reduxjs/toolkit";
import { toast } from "sonner";
import { apiErrorBody } from "@/shared/utils/apiError";
import { generateUuid } from "@/shared/utils/uuid";
import { fileOf, type ChosenPhoto } from "./messagePhotos";
import { messagingApi, type PhotoToSend } from "./messagingApi";

/**
 * Messages that haven't reached the server (MESSAGES-REST step 2, P8). In the store and not in the conversation, so they
 * outlive a visit to another page; never written to the device, and gone at sign-out with everything else (app/store.ts).
 */
export interface OutgoingMessage {
  /** Sent along: the server stores a message once, however often it is sent. */
  id:             string;
  conversationId: string;
  /** Who it is for, to say so when it fails and the person is somewhere else in the app. */
  name:           string;
  body:           string;
  /** Uploaded when it is sent, and again when it is tried again. Their files are in messagePhotos.ts. */
  photos:         ChosenPhoto[];
  at:             string;
  /** "unanswered" can be tried again. "refused" can't: the server said no, and `reason` is what it said. */
  status:         "waiting" | "sending" | "unanswered" | "refused";
  reason?:        string;
  /** The newest message on the page when it failed: a failed message stays in its place there. */
  afterId?:       string;
}

const NO_REASON = "It can't be sent.";
/** Six photos on a slow connection take a while; one that hangs must not hold up the messages after it. */
const UPLOAD_TIMEOUT_MS = 120_000;

const outboxSlice = createSlice({
  name: "outbox",
  initialState: [] as OutgoingMessage[],
  reducers: {
    queued: (outbox, { payload }: PayloadAction<OutgoingMessage>) => { outbox.push(payload); },
    started: (outbox, { payload: id }: PayloadAction<string>) => {
      const message = outbox.find((m) => m.id === id);
      if (message) message.status = "sending";
    },
    failed: (outbox, { payload }: PayloadAction<Pick<OutgoingMessage, "id" | "status" | "reason" | "afterId">>) => {
      const message = outbox.find((m) => m.id === payload.id);
      if (message) Object.assign(message, payload);
    },
    // Sent now, so it belongs at the end now.
    queuedAgain: (outbox, { payload }: PayloadAction<{ id: string; at: string }>) => {
      const message = outbox.find((m) => m.id === payload.id);
      if (!message) return outbox;
      return [...outbox.filter((m) => m !== message), { ...message, at: payload.at, status: "waiting", reason: undefined, afterId: undefined }];
    },
    removed: (outbox, { payload: id }: PayloadAction<string>) => outbox.filter((m) => m.id !== id),
  },
  extraReducers: (builder) => {
    builder
      // It had arrived; only the answer was lost.
      .addMatcher(messagingApi.endpoints.getMessages.matchFulfilled, (outbox, { payload }) => {
        const stored = new Set(payload.pages.flat().map((m) => m.clientMessageId));
        return outbox.filter((m) => m.status === "sending" || !stored.has(m.id));
      })
      // The client deleted their account: nothing can be sent there any more, and nobody could reach the message.
      .addMatcher(messagingApi.endpoints.getConversations.matchFulfilled, (outbox, { payload }) => {
        const known = new Set(payload.map((c) => c.id));
        return outbox.filter((m) => m.status === "sending" || known.has(m.conversationId));
      });
  },
});

const { queued, started, failed, queuedAgain } = outboxSlice.actions;
export const { removed: removeOutgoing } = outboxSlice.actions;
export default outboxSlice.reducer;

type State = { outbox: OutgoingMessage[] } & Parameters<ReturnType<typeof messagingApi.endpoints.getMessages.select>>[0];
type OutboxThunk<T = void> = ThunkAction<Promise<T>, State, unknown, UnknownAction>;

/** Sends a message without making the person wait: it is on the page at once. */
export const sendInBackground = (message: Pick<OutgoingMessage, "conversationId" | "name" | "body" | "photos">): OutboxThunk =>
  async (dispatch) => {
    dispatch(queued({ ...message, id: generateUuid(), at: new Date().toISOString(), status: "waiting" }));
    await dispatch(deliver(message.conversationId));
  };

export const sendAgain = ({ id, conversationId }: OutgoingMessage): OutboxThunk => async (dispatch) => {
  dispatch(queuedAgain({ id, at: new Date().toISOString() }));
  await dispatch(deliver(conversationId));
};

/** Throws when it can't be uploaded. */
const upload = (conversationId: string, photo: ChosenPhoto): OutboxThunk<PhotoToSend> => async (dispatch) => {
  const file = fileOf(photo);
  if (!file) throw new Error("The photo is gone.");
  const { uploadUrl, publicUrl } = await dispatch(messagingApi.endpoints.getPhotoUploadUrl.initiate(
    { conversationId, contentType: file.type, sizeBytes: file.size }, { track: false },
  )).unwrap();
  const put = await fetch(uploadUrl, {
    method: "PUT", body: file, headers: { "Content-Type": file.type }, signal: AbortSignal.timeout(UPLOAD_TIMEOUT_MS),
  });
  if (!put.ok) throw new Error("The photo wasn't stored.");
  return { url: publicUrl, width: photo.width, height: photo.height };
};

/** One at a time per conversation, so quick messages arrive in the order they were written. A failed one holds up none. */
const deliver = (conversationId: string): OutboxThunk => async (dispatch, getState) => {
  const find = (status: OutgoingMessage["status"]) =>
    getState().outbox.find((m) => m.conversationId === conversationId && m.status === status);
  if (find("sending")) return;

  for (let next = find("waiting"); next; next = find("waiting")) {
    const { id, body, name } = next;
    // Signed out meanwhile: what is in the store now is somebody else's.
    const signedOut = (): boolean => !getState().outbox.some((m) => m.id === id);
    dispatch(started(id));
    let error: unknown;
    try {
      const photos = await Promise.all(next.photos.map((photo) => dispatch(upload(conversationId, photo))));
      if (signedOut()) return;
      await dispatch(
        messagingApi.endpoints.sendMessage.initiate({ conversationId, body, clientMessageId: id, photos }, { track: false }),
      ).unwrap();
      if (signedOut()) return;
      dispatch(removeOutgoing(id));
      continue;
    } catch (e) {
      error = e;
    }
    if (signedOut()) return;

    const answer = apiErrorBody(error);
    if (answer?.status === 404) {
      dispatch(removeOutgoing(id));
      toast.error(`Message to ${name} not sent. This conversation is no longer available.`);
      continue;
    }
    const refused = typeof answer?.status === "number" && answer.status < 500 && answer.status !== 408 && answer.status !== 429;
    dispatch(failed({
      id,
      status:  refused ? "refused" : "unanswered",
      reason:  refused ? (answer.message ?? NO_REASON) : undefined,
      afterId: messagingApi.endpoints.getMessages.select({ conversationId })(getState()).data?.pages[0]?.at(-1)?.id,
    }));
    // One notice per conversation, however many fail together: with no connection they all do. At the top, because at
    // the bottom of a phone it would lie over the box somebody is writing in.
    toast.error(`Message to ${name} not sent.`, { id: `not-sent-${conversationId}`, position: "top-center" });
  }
};
