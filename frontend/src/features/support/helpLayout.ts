/**
 * When the help window is a full-screen sheet and the page behind it waits: narrower than 640px, or too low for a window
 * beside a page (a phone on its side, 200% zoom). The same as the `help-sheet:` variant in index.css (helpLayout.test.ts).
 */
export const HELP_SHEET_QUERY = "(width < 40rem), (max-height: 30rem)";

/** On the round button. index.css makes room at the end of the page while it is there (--help-room). */
export const HELP_BUTTON_ATTR = "data-help-button";
