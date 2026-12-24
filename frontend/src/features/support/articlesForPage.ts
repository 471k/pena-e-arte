import { matchPath, parsePath } from "react-router-dom";
import type { HelpArticle } from "@/features/help/help.types";

export const MOST_SUGGESTIONS = 4;

/** The page that is open. `search` tells the sections of Studio Settings apart ("?section=money"). */
export interface OpenPage {
  pathname: string;
  search: string;
}

export interface Suggestions {
  /** Whether they are about the page that is open. */
  forThisPage: boolean;
  articles: HelpArticle[];
}

/** How well an article's address fits the open page: 3 the very address, 2 the page, 1 a pattern such as "/clients/:id", 0 not. */
function fit(route: string | undefined, { pathname, search }: OpenPage): number {
  if (route === undefined) return 0;
  const { pathname: page = "", search: section = "" } = parsePath(route);
  if (matchPath(page, pathname) === null) return 0;
  if (section !== "" && section === search) return 3;
  return page === pathname ? 2 : 1;
}

function aboutPage(articles: HelpArticle[], page: OpenPage): HelpArticle[] {
  return articles
    .map((article) => ({ article, fits: fit(article.route, page) }))
    .filter(({ fits }) => fits > 0)
    .sort((a, b) => b.fits - a.fits)
    .map(({ article }) => article);
}

const suggested = (articles: HelpArticle[]): HelpArticle[] => articles.filter((a) => a.suggested === true);

/** The articles to offer first: the ones about the open page, or, on a page without any, the ones marked "suggested". */
export function suggestArticles(articles: HelpArticle[], page: OpenPage): Suggestions {
  const own: HelpArticle[] = aboutPage(articles, page);
  return { forThisPage: own.length > 0, articles: (own.length > 0 ? own : suggested(articles)).slice(0, MOST_SUGGESTIONS) };
}

/** What to ask the assistant about first: this page's articles, filled up with the "suggested" ones. */
export function suggestQuestions(articles: HelpArticle[], page: OpenPage): HelpArticle[] {
  return [...new Set([...aboutPage(articles, page), ...suggested(articles)])].slice(0, MOST_SUGGESTIONS);
}
