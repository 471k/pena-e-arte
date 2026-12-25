import { describe, expect, it } from "vitest";
import { requestDraft } from "../requestDraft";
import type { SupportAnswer } from "../support.types";
import type { Exchange, SupportChatState } from "../supportChatSlice";

const answer = (more: Partial<SupportAnswer>): SupportAnswer => ({
  id: "m", outcome: "answered", reply: null, blocks: [], sources: [], suggestedRoute: null, suggestedTarget: null, handoff: false, teamOnly: false,
  createdAt: "2026-12-24T12:00:00Z", ...more,
});
const said = (question: string, given: Partial<SupportAnswer> | null): Exchange =>
  ({ key: question, question, route: null, answer: given && answer(given), failure: null, helpful: null });
const chat = (...exchanges: Exchange[]): SupportChatState => ({ owner: "u1", chatId: "chat-1", exchanges, draft: "" });

describe("what the chat hands to the request form", () => {
  it("is the last thing they asked, not the yes or the thanks after it", () => {
    expect(requestDraft(chat(
      said("How do I add a client?", {}),
      said("What colour is the moon?", { outcome: "no-answer", reply: "noAnswer", handoff: true }),
      said("thanks", { outcome: "fixed-reply", reply: "smallTalkThanks" }),
      said("yes", { outcome: "escalated", reply: "handoff", handoff: true }),
    ))).toEqual({ text: "What colour is the moon?", conversationId: "chat-1", teamOnly: false });
  });

  it("is empty when they only asked for a person, or said nothing", () => {
    expect(requestDraft(chat(said("a person please", { outcome: "escalated", reply: "handoff", handoff: true }))).text).toBe("");
    expect(requestDraft({ owner: null, chatId: null, exchanges: [], draft: "" })).toEqual({ text: "", conversationId: null, teamOnly: false });
  });

  it("keeps a question whose answer never came", () => {
    expect(requestDraft(chat(said("Where are my bookings?", null))).text).toBe("Where are my bookings?");
  });

  it("is for the team as soon as one thing in the chat was", () => {
    expect(requestDraft(chat(
      said("Someone harassed me", { outcome: "escalated", reply: "tier1Harassment", handoff: true, teamOnly: true }), said("How do I log out?", {}),
    ))).toMatchObject({ teamOnly: true, text: "How do I log out?" });
  });
});
