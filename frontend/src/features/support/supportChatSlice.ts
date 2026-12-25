import { createSlice, nanoid, type PayloadAction } from "@reduxjs/toolkit";
import type { SupportAnswer } from "./support.types";

/** "full": the chat has as many messages as it may have. "picture": the server didn't take the picture. */
export type AskFailure = "offline" | "error" | "full" | "picture";

/** One question and what became of it. With neither an answer nor a failure it is still on its way. */
export interface Exchange {
  key: string;
  question: string;
  /** The picture that goes with it, covered (supportPictures). */
  pictureUrl: string | null;
  /** The pattern of the page it was asked on. */
  route: string | null;
  answer: SupportAnswer | null;
  failure: AskFailure | null;
  helpful: boolean | null;
}

/**
 * The open chat with the assistant. It lives as long as the tab: the server keeps a chat for 7 days, the browser nothing.
 * In the store, so signing out and changing studio clear it (rootReducer), and an answer that arrives after the window was
 * closed is there when it opens again.
 */
export interface SupportChatState {
  /** Whose chat it is, a user's id or "visitor". Somebody else never sees it. */
  owner: string | null;
  chatId: string | null;
  exchanges: Exchange[];
  /** What is written and not sent, kept while the person reads an article. */
  draft: string;
  /** The picture for what is written. */
  pictureUrl: string | null;
}

export const VISITOR = "visitor";
const EMPTY: SupportChatState = { owner: null, chatId: null, exchanges: [], draft: "", pictureUrl: null };

const find = (state: SupportChatState, key: string): Exchange | undefined => state.exchanges.find((e) => e.key === key);

const supportChatSlice = createSlice({
  name: "supportChat",
  initialState: EMPTY,
  reducers: {
    drafted: (state, { payload }: PayloadAction<{ owner: string; text: string }>) => ({
      ...(state.owner === payload.owner ? state : EMPTY), owner: payload.owner, draft: payload.text,
    }),
    pictured: (state, { payload }: PayloadAction<{ owner: string; pictureUrl: string | null }>) => ({
      ...(state.owner === payload.owner ? state : EMPTY), ...payload,
    }),
    asked: {
      reducer: (state, { payload }: PayloadAction<{ owner: string; key: string; question: string; route: string | null }>) => {
        const { owner, ...question } = payload;
        const mine: SupportChatState = state.owner === owner ? state : EMPTY;
        return {
          ...mine, owner, draft: "", pictureUrl: null,
          exchanges: [...mine.exchanges, { ...question, pictureUrl: mine.pictureUrl, answer: null, failure: null, helpful: null }],
        };
      },
      prepare: (payload: { owner: string; question: string; route: string | null }) => ({ payload: { ...payload, key: nanoid() } }),
    },
    askedAgain: (state, { payload: key }: PayloadAction<string>) => {
      const exchange = find(state, key);
      if (exchange) exchange.failure = null;
    },
    pictureLeftOut: (state, { payload: key }: PayloadAction<string>) => {
      const exchange = find(state, key);
      if (exchange) exchange.pictureUrl = null;
    },
    chatStarted: (state, { payload }: PayloadAction<{ key: string; chatId: string }>) => {
      if (find(state, payload.key)) state.chatId = payload.chatId;
    },
    // After "Start a new chat" the old one's answer finds no question any more, and is dropped.
    answered: (state, { payload }: PayloadAction<{ key: string; answer: SupportAnswer }>) => {
      const exchange = find(state, payload.key);
      if (exchange) exchange.answer = payload.answer;
    },
    failed: (state, { payload }: PayloadAction<{ key: string; failure: AskFailure }>) => {
      const exchange = find(state, payload.key);
      if (exchange) exchange.failure = payload.failure;
    },
    rated: (state, { payload }: PayloadAction<{ key: string; helpful: boolean | null }>) => {
      const exchange = find(state, payload.key);
      if (exchange) exchange.helpful = payload.helpful;
    },
    chatLeft: () => EMPTY,
  },
});

export const { drafted, pictured, asked, askedAgain, pictureLeftOut, chatStarted, answered, failed, rated, chatLeft } = supportChatSlice.actions;
export default supportChatSlice.reducer;

/** The pictures of the questions, and the one that isn't sent yet. */
export const picturesOf = ({ exchanges, pictureUrl }: SupportChatState): string[] =>
  [...exchanges.map((e) => e.pictureUrl), pictureUrl].filter((url) => url !== null);

/** The person's own chat, or an empty one. */
export const chatOf = (state: SupportChatState, owner: string): SupportChatState => (state.owner === owner ? state : EMPTY);
