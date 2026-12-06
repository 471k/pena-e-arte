import type { ThunkAction, UnknownAction } from "@reduxjs/toolkit";
import type { RootState } from "@/app/store";
import { isTokenExpired } from "@/shared/utils/jwt";
import { logout } from "./authSlice";

const API = "/api/v1";

/**
 * Ends this device's session on the server, so its refresh token stops working at once. Best effort and in the
 * background: signing out on this device never waits for the network and never fails because of it. An access
 * token that has run out is renewed first (it lasts 15 minutes, and people sign out from tabs left open for hours).
 */
async function endServerSession(token: string, refreshToken: string | null): Promise<void> {
  let bearer = token;
  if (isTokenExpired(token, 30)) {
    if (!refreshToken) return;
    const renewed = await fetch(`${API}/auth/refresh`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ refreshToken }),
      keepalive: true,
    });
    if (!renewed.ok) return;
    bearer = ((await renewed.json()) as { accessToken: string }).accessToken;
  }
  await fetch(`${API}/auth/sign-out`, {
    method: "POST",
    headers: { Authorization: `Bearer ${bearer}` },
    keepalive: true,
  });
}

/**
 * PB3: signing out. Forgets the tokens on this device straight away (as before), then tells the server, which ends
 * this device's session. Other devices stay signed in. Ending an "acting as a studio" view is not a sign-out of
 * the admin's own device, so nothing is sent then.
 */
export function signOut(): ThunkAction<void, Pick<RootState, "auth">, unknown, UnknownAction> {
  return (dispatch, getState) => {
    const { token, refreshToken, impersonation } = getState().auth;
    dispatch(logout());
    if (token && !impersonation) void endServerSession(token, refreshToken).catch(() => undefined);
  };
}
