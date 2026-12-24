const KEY = "tattooos:support-session";

/** A visitor's token for the assistant. It ends with the tab, and is written only after the cookie notice was accepted. */
export function readSupportSession(): string | null {
  try {
    return sessionStorage.getItem(KEY);
  } catch {
    return null;
  }
}

export function keepSupportSession(token: string): void {
  try {
    sessionStorage.setItem(KEY, token);
  } catch {
    // Without storage every question would begin a chat of its own; the notice can't be accepted there either.
  }
}
