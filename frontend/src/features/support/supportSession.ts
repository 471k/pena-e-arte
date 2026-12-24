const KEY = "tattooos:support-session";
/** For someone who sends a picture with a request and hasn't accepted the cookie notice. It ends with the page. */
let ofThisPage: string | null = null;

/** A visitor's token for the assistant. It ends with the tab, and is written only after the cookie notice was accepted. */
export function readSupportSession(): string | null {
  try {
    return sessionStorage.getItem(KEY) ?? ofThisPage;
  } catch {
    return ofThisPage;
  }
}

export function keepSupportSession(token: string): void {
  try {
    sessionStorage.setItem(KEY, token);
  } catch {
    // Without storage every question would begin a chat of its own; the notice can't be accepted there either.
  }
}

export function keepSupportSessionForThisPage(token: string): void {
  ofThisPage = token;
}
