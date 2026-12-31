import { useNavigate } from "react-router-dom";
import { useAppDispatch } from "@/app/hooks";
import { getRoleRedirectPath } from "@/app/router";
import { isEmailTaken, isNoAccount } from "@/shared/utils/apiError";
import { Role } from "@/shared/types/roles";
import { decodeToken } from "@/shared/utils/jwt";
import { needsSecondStep, useOauthLoginMutation, useRegisterOAuthUserMutation, type AuthResponse } from "./authApi";
import { setCredentials } from "./authSlice";

/** What Google's (or Apple's) button gives. Keep it in component state only: never in an address, storage, Redux or a log. */
export interface OAuthToken { provider: "google" | "apple"; idToken: string }

interface ClientOAuthOptions {
  /** The studio someone came from; without one the account has no studio until the first booking. */
  studioId?: string;
  /** A checked path (`safeRedirect`), or "". */
  redirect: string;
  /** Sign-in's "Keep me signed in"; left out, the session is kept. */
  remember?: boolean;
  /** The account asks for a code before anybody is signed in: the page shows it, then calls `enter`. */
  onSecondStep: (ticket: string) => void;
}

/**
 * Clients and Google (ACCOUNT-PAGES step 2, 23 Dec 2026), for client sign-up and for sign-in's "no account" choice.
 * Both reject with the API's error, which `oauthFailure` words.
 */
export function useClientOAuth({ studioId, redirect, remember, onSecondStep }: ClientOAuthOptions) {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const [oauthLogin] = useOauthLoginMutation();
  const [registerOAuthUser] = useRegisterOAuthUserMutation();

  function enter({ accessToken, refreshToken }: AuthResponse): void {
    const session = decodeToken(accessToken);
    dispatch(setCredentials({ ...session, refreshToken, remember }));
    // An owner or an artist who picks their account here is simply signed in.
    const home = session.role === Role.Client ? redirect || (studioId ? "/book" : "/discover") : getRoleRedirectPath(session.role);
    navigate(home, { replace: true });
  }

  async function signIn(token: OAuthToken): Promise<void> {
    const answer = await oauthLogin(token).unwrap();
    if (needsSecondStep(answer)) onSecondStep(answer.secondStep.ticket);
    else enter(answer);
  }

  /** Creates the client account, then signs in with the same token: it lasts an hour and isn't single use. */
  async function signUp(token: OAuthToken): Promise<void> {
    try {
      await registerOAuthUser({ ...token, role: "client", ...(studioId && { studioId }) }).unwrap();
    } catch (err) {
      // Taken: an earlier press made the account and was stopped before it could sign in (a 429, a lost connection).
      if (!isEmailTaken(err)) throw err;
    }
    try {
      await signIn(token);
    } catch (err) {
      // An account that exists and may not sign in, for example a closed one.
      if (isNoAccount(err)) throw new Error("This email already has an account. Sign in, or use another email.", { cause: err });
      throw err;
    }
  }

  /** For the sign-up page: whoever has an account is signed in, everyone else gets one. */
  async function signInOrSignUp(token: OAuthToken): Promise<void> {
    try {
      await signIn(token);
    } catch (err) {
      if (!isNoAccount(err)) throw err;
      await signUp(token);
    }
  }

  return { signUp, signInOrSignUp, enter };
}
