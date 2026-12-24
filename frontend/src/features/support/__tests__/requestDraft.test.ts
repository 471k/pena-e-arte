import { describe, expect, it } from "vitest";
import { requestDraft } from "../requestDraft";
import type { SupportAnswer } from "../support.types";
import type { Exchange, SupportChatState } from "../supportChatSlice";

const answer = (more: Partial<SupportAnswer>): SupportAnswer => ({
  id: "m", outcome: "answered", reply: null, blocks: [], sources: [], suggestedRoute: null, suggestedTarget: null, handoff: false, teamOnly: false, offersStudio: false,
  createdAt: "2026-12-24T12:00:00Z", ...more,
});
const said = (question: string, given: Partial<SupportAnswer> | null): Exchange =>
  ({ key: question, question, pictureUrl: null, route: null, answer: given && answer(given), failure: null, helpful: null });
const chat = (...exchanges: Exchange[]): SupportChatState => ({ owner: "u1", chatId: "chat-1", exchanges, draft: "", pictureUrl: null });

describe("what the chat hands to the request form", () => {
  it("is the last thing they asked, not the yes or the thanks after it", () => {
    expect(requestDraft(chat(
      said("How do I add a client?", {}),
      said("What colour is the moon?", { outcome: "no-answer", reply: "noAnswer", handoff: true }),
      said("thanks", { outcome: "fixed-reply", reply: "smallTalkThanks" }),
      said("yes", { outcome: "escalated", reply: "handoff", handoff: true }),
    ))).toEqual({ text: "What colour is the moon?", conversationId: "chat-1", teamOnly: false, toStudio: false, pictures: [] });
  });

  it("is empty when they only asked for a person, or said nothing", () => {
    expect(requestDraft(chat(said("a person please", { outcome: "escalated", reply: "handoff", handoff: true }))).text).toBe("");
    expect(requestDraft({ owner: null, chatId: null, exchanges: [], draft: "", pictureUrl: null }))
      .toEqual({ text: "", conversationId: null, teamOnly: false, toStudio: false, pictures: [] });
  });

  it("keeps a question whose answer never came", () => {
    expect(requestDraft(chat(said("Where are my bookings?", null))).text).toBe("Where are my bookings?");
  });

  it("is for the studio when that was offered with the last question, unless something in the chat was for the team", () => {
    const medical = said("My tattoo is swollen", { outcome: "escalated", reply: "tier1Medical", handoff: true, offersStudio: true });
    const yes = said("yes", { outcome: "escalated", reply: "handoff", handoff: true });
    expect(requestDraft(chat(medical, yes))).toMatchObject({ text: "My tattoo is swollen", toStudio: true });
    expect(requestDraft(chat(medical, said("How do I log out?", {}))).toStudio).toBe(false);
    expect(requestDraft(chat(said("Someone harassed me", { outcome: "escalated", handoff: true, teamOnly: true }), medical, yes)).toStudio).toBe(false);
  });

  it("is for the team as soon as one thing in the chat was", () => {
    expect(requestDraft(chat(
      said("Someone harassed me", { outcome: "escalated", reply: "tier1Harassment", handoff: true, teamOnly: true }), said("How do I log out?", {}),
    ))).toMatchObject({ teamOnly: true, text: "How do I log out?" });
  });

  it("has the pictures of the chat, also one that wasn't sent", () => {
    const withPicture: Exchange = { ...said("What does this mean?", {}), pictureUrl: "blob:1" };
    expect(requestDraft({ ...chat(withPicture, said("and this?", {})), pictureUrl: "blob:2" }).pictures).toEqual(["blob:1", "blob:2"]);
  });
});
