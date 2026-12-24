/** Fired on `window` to open the help window at one article. AssistantHost listens; anything may ask. */
export const OPEN_HELP_ARTICLE_EVENT = "tattooos:open-help-article";

/** Fired on `window` to open the help window searching for a text. AssistantHost listens; anything may ask. */
export const OPEN_HELP_SEARCH_EVENT = "tattooos:open-help-search";

/**
 * Opens Help at an article from outside the help window (the quick search does). An event rather than an import: the
 * caller needs nothing of the window's code.
 */
export function openHelpArticle(articleId: string): void {
  window.dispatchEvent(new CustomEvent<string>(OPEN_HELP_ARTICLE_EVENT, { detail: articleId }));
}

/** Opens Help with `query` in its search box (the quick search's "See all N help articles" row does). */
export function openHelpSearch(query: string): void {
  window.dispatchEvent(new CustomEvent<string>(OPEN_HELP_SEARCH_EVENT, { detail: query }));
}
