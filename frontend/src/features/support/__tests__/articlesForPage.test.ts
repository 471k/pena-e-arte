import { describe, expect, it } from "vitest";
import { HELP_ARTICLES } from "@/features/help/helpContent";
import { HelpRole, type HelpArticle } from "@/features/help/help.types";
import { MOST_SUGGESTIONS, suggestArticles, suggestQuestions, type OpenPage } from "../articlesForPage";

const article = (id: string, more: Partial<HelpArticle> = {}): HelpArticle =>
  ({ id, title: id, roles: [HelpRole.Owner], keywords: [], summary: "", steps: [], ...more });
const at = (address: string): OpenPage => {
  const { pathname, search } = new URL(address, "https://app.test");
  return { pathname, search };
};
const ids = (articles: HelpArticle[], address: string): string[] => suggestArticles(articles, at(address)).articles.map((a) => a.id);

describe("the articles offered first", () => {
  it("are the ones about the open page, whatever id its address has", () => {
    const all = [article("a", { suggested: true }), article("b", { route: "/clients/:id" }), article("c", { route: "/clients" })];
    expect(suggestArticles(all, at("/clients/123"))).toEqual({ forThisPage: true, articles: [all[1]] });
  });

  it("the page's own address goes before a pattern that fits it too", () => {
    expect(ids([article("pattern", { route: "/clients/:id" }), article("own", { route: "/clients/me" })], "/clients/me")).toEqual(["own", "pattern"]);
  });

  it("in Studio Settings the open section's go first", () => {
    const all = [article("page", { route: "/studios/me" }), article("money", { route: "/studios/me?section=money" })];
    expect(ids(all, "/studios/me?section=money")).toEqual(["money", "page"]);
    expect(ids(all, "/studios/me")).toEqual(["page", "money"]);
  });

  it("are the role's suggested ones on a page without any", () => {
    const all = [article("a", { suggested: true }), article("b"), article("c", { route: "/x" })];
    expect(suggestArticles(all, at("/y"))).toEqual({ forThisPage: false, articles: [all[0]] });
  });

  it("are never more than four", () => {
    expect(ids(Array.from({ length: 9 }, (_, i) => article(`s${i}`, { suggested: true })), "/y")).toHaveLength(MOST_SUGGESTIONS);
  });

  it.each(Object.values(HelpRole))("there are always some for: %s", (role) => {
    expect(ids(HELP_ARTICLES.filter((a) => a.roles.includes(role)), "/a-page-without-articles")).toHaveLength(MOST_SUGGESTIONS);
  });
});

describe("the questions the assistant offers first", () => {
  it("are this page's articles, filled up with the suggested ones, each once and never more than four", () => {
    const all = [
      article("s1", { suggested: true }), article("page", { route: "/clients", suggested: true }), article("other", { route: "/x" }),
      ...["s2", "s3", "s4"].map((id) => article(id, { suggested: true })),
    ];
    expect(suggestQuestions(all, at("/clients")).map((a) => a.id)).toEqual(["page", "s1", "s2", "s3"]);
  });
});
