/** Contracts/Responses/SupportAssistantResponses.cs. */
export interface SupportConfig {
  /** Switched on, with a key, and under the month's ceiling. */
  assistantEnabled: boolean;
  screenshotsEnabled: boolean;
  /** Whether a visitor can write to a person from the window. */
  guestRequestsEnabled: boolean;
}

export interface SupportChatStart {
  id: string;
  /** A visitor's token. Null for a signed-in person. */
  sessionToken: string | null;
  greeting: string;
}

/** Where to upload one picture. */
export interface SupportPictureUpload {
  id: string;
  uploadUrl: string;
  /** As in SupportChatStart. */
  sessionToken: string | null;
}

export interface AnswerSpan {
  text: string;
  bold: boolean;
  /** A page of the app or an https address, taken from an article. Checked once more before it is shown (AnswerBlocks). */
  link: string | null;
}

export interface AnswerBlock {
  kind: "paragraph" | "bullets" | "steps";
  items: AnswerSpan[][];
}

export interface AnswerSource {
  articleId: string;
  title: string;
}

export interface SupportAnswer {
  id: string;
  outcome: "answered" | "no-answer" | "escalated" | "quota-blocked" | "fixed-reply";
  /** The name of the fixed reply (support-kb/config/replies.json); null for an answer from the articles. */
  reply: string | null;
  blocks: AnswerBlock[];
  sources: AnswerSource[];
  suggestedRoute: string | null;
  suggestedTarget: string | null;
  /** Offer to pass the question to a person. */
  handoff: boolean;
  /** A request about this goes to the TattooOS team, never to the studio. */
  teamOnly: boolean;
  /** The reply asks whether to let the studio know. */
  offersStudio: boolean;
  createdAt: string;
}
