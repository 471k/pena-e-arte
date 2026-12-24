import type { AppDispatch, RootState } from "@/app/store";
import type { SupportAnswer } from "./support.types";
import { supportApi } from "./supportApi";
import { answered, asked, askedAgain, chatOf, chatStarted, failed, VISITOR, type AskFailure } from "./supportChatSlice";
import { keepSupportSession, readSupportSession } from "./supportSession";

type Thunk<T> = (dispatch: AppDispatch, getState: () => RootState) => Promise<T>;

/** The chat keeps what is said; a second copy in the API's own cache would stay until the tab closes. */
const UNTRACKED = { track: false } as const;

const statusOf = (error: unknown): unknown => (error as { status?: unknown } | null)?.status;
const isNotFound = (error: unknown): boolean => statusOf(error) === 404;

export const ownerOf = (state: Pick<RootState, "auth">): string => state.auth.user?.id ?? VISITOR;

/** Sends a question and waits for its answer. Null when none came: the chat then says so. */
export function ask(question: string, route: string | null): Thunk<SupportAnswer | null> {
  return async (dispatch, getState) => {
    const { payload } = dispatch(asked({ owner: ownerOf(getState()), question, route }));
    return dispatch(deliver(payload.key));
  };
}

/** The same question once more, after it failed. */
export function askAgain(key: string): Thunk<SupportAnswer | null> {
  return async (dispatch) => {
    dispatch(askedAgain(key));
    return dispatch(deliver(key));
  };
}

function deliver(key: string): Thunk<SupportAnswer | null> {
  return async (dispatch, getState) => {
    const guest: boolean = getState().auth.role === null;
    const asker = () => ({ guest, sessionToken: guest ? readSupportSession() : null });

    const begin = async (): Promise<string> => {
      const chat = await dispatch(supportApi.endpoints.startSupportChat.initiate(asker(), UNTRACKED)).unwrap();
      if (chat.sessionToken) keepSupportSession(chat.sessionToken);
      dispatch(chatStarted({ key, chatId: chat.id }));
      return chat.id;
    };
    const send = (chatId: string): Promise<SupportAnswer> => {
      const { question: text, route } = getState().supportChat.exchanges.find((e) => e.key === key)!;
      return dispatch(supportApi.endpoints.sendSupportMessage.initiate({ ...asker(), chatId, text, route }, UNTRACKED)).unwrap();
    };

    try {
      const current: string | null = chatOf(getState().supportChat, ownerOf(getState())).chatId;
      let answer: SupportAnswer;
      try {
        answer = await send(current ?? await begin());
      } catch (error) {
        // The chat is gone on the server (they are deleted after 7 days): the question goes into a new one.
        if (current === null || !isNotFound(error)) throw error;
        answer = await send(await begin());
      }
      dispatch(answered({ key, answer }));
      return answer;
    } catch (error) {
      // Switched off since the window opened: asking again turns it into the articles.
      if (isNotFound(error)) dispatch(supportApi.util.invalidateTags(["SupportConfig"]));
      const failure: AskFailure = !navigator.onLine ? "offline" : statusOf(error) === 422 ? "full" : "error";
      dispatch(failed({ key, failure }));
      return null;
    }
  };
}
