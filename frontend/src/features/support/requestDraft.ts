import type { SupportChatState } from "./supportChatSlice";

/** What the chat hands to the request form. */
export interface RequestDraft {
  text: string;
  conversationId: string | null;
  /** Something said in the chat keeps the request away from the studio. The server decides the same again. */
  teamOnly: boolean;
}

/** The last thing they asked. "Yes", "thanks" and "a person, please" are no questions: their answers are fixed replies. */
export function requestDraft(chat: SupportChatState): RequestDraft {
  const question = chat.exchanges.findLast(({ answer }) => answer?.outcome !== "fixed-reply" && answer?.reply !== "handoff");
  return {
    text: question?.question ?? "",
    conversationId: chat.chatId,
    teamOnly: chat.exchanges.some(({ answer }) => answer?.teamOnly === true),
  };
}
