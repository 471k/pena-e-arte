/** Fired on `window` to open the Help sheet at one article. HelpMenu listens; anything may ask. */
export const OPEN_HELP_ARTICLE_EVENT = "tattooos:open-help-article";

/**
 * Opens Help at an article from outside the Help menu (the quick search does). An event rather than props: the
 * Help sheet is owned by the header's actions, and the caller sits elsewhere in the layout.
 */
export function openHelpArticle(articleId: string): void {
  window.dispatchEvent(new CustomEvent<string>(OPEN_HELP_ARTICLE_EVENT, { detail: articleId }));
}
