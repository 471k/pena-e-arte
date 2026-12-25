import type { Middleware } from "@reduxjs/toolkit";
import { picturesOf, type SupportChatState } from "./supportChatSlice";
import { letGoOfPictures } from "./supportPictures";

const chatIn = (state: unknown): SupportChatState => (state as { supportChat: SupportChatState }).supportChat;

/** Pictures that left the chat, whichever way (a new chat, signing out, another studio), aren't kept any longer. */
export const letGoOfChatPictures: Middleware = (api) => (next) => (action) => {
  const before: SupportChatState = chatIn(api.getState());
  const result = next(action);
  const after: SupportChatState = chatIn(api.getState());
  if (before !== after) {
    const still = new Set(picturesOf(after));
    letGoOfPictures(picturesOf(before).filter((url) => !still.has(url)));
  }
  return result;
};
