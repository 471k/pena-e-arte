/** Fired on `window` to open the Help sheet at one article. HelpMenu listens; anything may ask. */
export const OPEN_HELP_ARTICLE_EVENT = "tattooos:open-help-article";

/** Fired on `window` to open the Help sheet searching for a text. HelpMenu listens; anything may ask. */
export const OPEN_HELP_SEARCH_EVENT = "tattooos:open-help-search";

/**
 * Opens Help at an article from outside the Help menu (the quick search does). An event rather than props: the
 * Help sheet is owned by the header's actions, and the caller sits elsewhere in the layout.
 */
export function openHelpArticle(articleId: string): void {
  window.dispatchEvent(new CustomEvent<string>(OPEN_HELP_ARTICLE_EVENT, { detail: articleId }));
}

/** Opens Help with `query` in its search box (the quick search's "See all N help articles" row does). */
export function openHelpSearch(query: string): void {
  window.dispatchEvent(new CustomEvent<string>(OPEN_HELP_SEARCH_EVENT, { detail: query }));
}
