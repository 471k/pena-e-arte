import { describe, it, expect } from "vitest";
import { HELP_ARTICLES, FAQ_ITEMS } from "../helpContent";
import { SETTINGS_GROUPS } from "@/features/studios/settingsGroups";
// `?raw` (declared by vite/client): the served manual's text, as planNamesInDocs.test.ts reads it.
import userManualHtml from "../../../../public/user-manual/index.html?raw";

// RUN8 REF2 (Marketing, 10 Dec): the referral copy matches the product. A referred studio gets 44 days free instead of
// 14; nobody gets a "free month". The words "free month" stay only as a search keyword, so an owner who searches for
// the old promise still finds the article.

describe("Help and manual: no 'free month' referral promise (RUN8 REF2)", () => {
  it("in-app Help says 'free month' only in keywords", () => {
    for (const article of HELP_ARTICLES) {
      const shown = [article.title, article.summary, ...article.steps, ...(article.tips ?? []), ...(article.warnings ?? [])].join(" ");
      expect(shown, article.id).not.toMatch(/free month/i);
    }
    for (const faq of FAQ_ITEMS) expect(`${faq.question} ${faq.answer}`, faq.id).not.toMatch(/free month/i);
    expect(HELP_ARTICLES.find((a) => a.id === "owner-referral")!.keywords).toContain("free month");
  });

  it("the manual never promises a free month", () => {
    expect(userManualHtml).not.toMatch(/free month/i);
  });

  it("the referral article, FAQ and settings group carry Marketing's strings", () => {
    const article = HELP_ARTICLES.find((a) => a.id === "owner-referral")!;
    expect(article.summary).toBe("Share your link with other studios. A studio that signs up with your code gets 44 days free instead of 14.");
    expect(article.steps.join(" ")).not.toMatch(/rewards earned/i);
    expect(article.tips!.join(" ")).toContain(
      "The launch offer ends on 25 January, before your trial does. To get the launch price, choose a plan by then. Choosing a plan ends your trial.",
    );
    expect(FAQ_ITEMS.find((f) => f.id === "faq-referral-reward")!.answer).toBe(
      "Right now the reward goes to the studio you invite: 44 days free instead of 14. There's no reward for the studio that shares the code.",
    );
    expect(SETTINGS_GROUPS.find((g) => g.id === "referrals")!.summary).toBe(
      "Your link for inviting other studios, and how many have joined with it",
    );
    expect(userManualHtml).toContain("is applied automatically and gives you 44 days free instead of 14.");
  });
});
