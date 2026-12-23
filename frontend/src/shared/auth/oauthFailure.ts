import type { StatusMessageKind } from "@/shared/components/ui/status-message";
import { apiErrorBody, isNoAccount } from "@/shared/utils/apiError";

export interface OAuthFailure {
  kind: StatusMessageKind;
  text: string;
  /** The same press may work in a moment: too many tries, no connection, our own fault. False for the API's own no. */
  again: boolean;
}

/**
 * What to tell the person when signing in or up with Google or Apple fails (OAUTH-ERROR-HIDDEN, 21 Dec 2026). An API
 * failure arrives as RTK Query's plain `{ status, data }` object, never an `Error`, so it's read with `apiErrorBody`.
 * Before this, every server answer showed "Sign-in failed. Please try again.", including "No account found …".
 */
export function oauthFailure(err: unknown, provider: "Google" | "Apple"): OAuthFailure {
  const body = apiErrorBody(err);
  if (body) {
    if (body.status === "FETCH_ERROR" || body.status === "TIMEOUT_ERROR")
      return { kind: "error", text: "We can't reach TattooOS. Check your connection, then try again.", again: true };
    if (body.status === 429) return { kind: "wait", text: "Too many tries. Wait a minute, then try again.", again: true };
    if (isNoAccount(err))
      return { kind: "info", text: `No TattooOS account uses this ${provider} email yet. What do you want to create?`, again: false };
    const refused = typeof body.status === "number" && body.status < 500;
    const serverText = refused ? body.message ?? body.detail : undefined;
    return { kind: "error", text: serverText ?? "Something went wrong on our side. Try again, or use your email.", again: !refused };
  }
  return { kind: "error", text: err instanceof Error ? err.message : "Sign-in failed. Try again, or use your email.", again: false };
}
