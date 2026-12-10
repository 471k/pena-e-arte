import { useCallback } from "react";
import { useStore } from "react-redux";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import type { RootState } from "@/app/store";
import { freshAccessToken } from "@/shared/api/baseQuery";

export interface HubAuth {
  /**
   * Who the connection is for: changes when the person, role, active studio or support view changes, not when the
   * access token is renewed. Null when signed out. A hub effect keys on this, so a renewal (every few minutes while the
   * app is in use) doesn't tear down and rebuild every connection.
   */
  identity: string | null;
  /** RT4: the current access token, renewed first when it is about to expire. Pass it to createHubConnection. */
  accessToken: () => Promise<string>;
}

/** RT4: what every hub hook needs to connect, and reconnect, with a token that is still valid. */
export function useHubAuth(): HubAuth {
  const identity = useAppSelector(selectHubIdentity);
  const dispatch = useAppDispatch();
  const store = useStore();

  const accessToken = useCallback(async (): Promise<string> => {
    const token = await freshAccessToken(dispatch, store.getState);
    // Signed out meanwhile: the connection can't start; the hook's effect stops it as the identity goes.
    if (!token) throw new Error("Signed out");
    return token;
  }, [dispatch, store]);

  return { identity, accessToken };
}

export function selectHubIdentity(state: RootState): string | null {
  const { token, user, role, tenantId, impersonation } = state.auth;
  if (!token) return null;
  return [user?.id ?? "", role ?? "", tenantId ?? "", impersonation?.sessionId ?? ""].join("|");
}
