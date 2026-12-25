import { picturesOf, type SupportChatState } from "./supportChatSlice";

/** What the chat hands to the request form. */
export interface RequestDraft {
  text: string;
  conversationId: string | null;
  /** Something said in the chat keeps the request away from the studio. The server decides the same again. */
  teamOnly: boolean;
  /** They were asked whether to let their studio know: the form starts with the studio picked. */
  toStudio: boolean;
  /** Pictures from the chat, which may go with the request. */
  pictures: string[];
}

/** The last thing they asked. "Yes", "thanks" and "a person, please" are no questions: their answers are fixed replies. */
export function requestDraft(chat: SupportChatState): RequestDraft {
  const question = chat.exchanges.findLast(({ answer }) => answer?.outcome !== "fixed-reply" && answer?.reply !== "handoff");
  const teamOnly: boolean = chat.exchanges.some(({ answer }) => answer?.teamOnly === true);
  return {
    text: question?.question ?? "",
    conversationId: chat.chatId,
    teamOnly,
    toStudio: !teamOnly && question?.answer?.offersStudio === true,
    pictures: picturesOf(chat),
  };
}
