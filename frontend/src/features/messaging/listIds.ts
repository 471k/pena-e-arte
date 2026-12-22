// The ids of the list's buttons, so that leaving a conversation can give the keyboard back to the one that opened it.
export const rowId = (conversationId: string): string => `conversation-${conversationId}`;
export const resultId = (messageId: string): string => `message-result-${messageId}`;
