import { matchPath } from "react-router-dom";
import type { HelpArticle } from "@/features/help/help.types";

export const MOST_SUGGESTIONS = 4;

export interface Suggestions {
  /** Whether they are about the page that is open. */
  forThisPage: boolean;
  articles: HelpArticle[];
}

/** The articles to offer first: the ones about the open page, or, on a page without any, the ones marked "suggested". */
export function suggestArticles(articles: HelpArticle[], pathname: string): Suggestions {
  const aboutThePage: HelpArticle[] = articles.filter((a) => a.route !== undefined && matchPath(a.route, pathname) !== null);
  // "/clients/me" is also a "/clients/:id": the page's own address goes first.
  const sorted: HelpArticle[] = [
    ...aboutThePage.filter((a) => a.route === pathname),
    ...aboutThePage.filter((a) => a.route !== pathname),
  ];
  return sorted.length > 0
    ? { forThisPage: true, articles: sorted.slice(0, MOST_SUGGESTIONS) }
    : { forThisPage: false, articles: articles.filter((a) => a.suggested === true).slice(0, MOST_SUGGESTIONS) };
}
