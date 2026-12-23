import { useEffect, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { AccountPageLayout } from "./account/AccountPageLayout";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { decodeToken } from "@/shared/utils/jwt";
import { useRefreshTokenMutation } from "../authApi";
import { setCredentials } from "../authSlice";

export function VerifyEmailPage() {
  const [searchParams] = useSearchParams();

  // The backend redirects GET /api/v1/auth/verify-email?userId=&token= to /login?verified=true
  // This page handles the /verify-email client-side route shown in confirmation emails.
  const userId = searchParams.get("userId");
  const token  = searchParams.get("token");

  // Missing params is knowable synchronously from the URL at render time, so the
  // initial state reflects it directly instead of starting at "loading" and
  // setting state from inside the effect.
  const [status, setStatus] = useState<"loading" | "success" | "error">(
    userId && token ? "loading" : "error",
  );

  const dispatch = useAppDispatch();
  // If this browser tab already holds a session (e.g. the user was auto-signed-in
  // right after registering, before verifying), that session's JWT still carries
  // email_verified=false. Clicking "Sign in" below won't fix it — the user is
  // already authenticated, so LoginPage just redirects them without requesting a
  // fresh token. Refresh it here instead, the moment confirmation succeeds.
  const existingRefreshToken = useAppSelector((s) => s.auth.refreshToken);
  const [refreshToken] = useRefreshTokenMutation();

  useEffect(() => {
    if (!userId || !token) return;

    const url = `/api/v1/auth/verify-email?userId=${encodeURIComponent(userId)}&token=${encodeURIComponent(token)}`;

    fetch(url, { method: "GET", redirect: "follow" })
      .then((res) => {
        if (res.ok || res.redirected) {
          setStatus("success");
          if (existingRefreshToken) {
            refreshToken({ refreshToken: existingRefreshToken })
              .unwrap()
              .then(({ accessToken, refreshToken: newRefreshToken }) => {
                const payload = decodeToken(accessToken);
                dispatch(setCredentials({ ...payload, refreshToken: newRefreshToken }));
              })
              .catch(() => {
                // Best-effort — if this fails the user still gets a correct token
                // the next time they actually sign in with credentials.
              });
          }
        } else {
          setStatus("error");
        }
      })
      .catch(() => setStatus("error"));
    // Deliberately excludes existingRefreshToken/refreshToken/dispatch — this must
    // only run once per confirmation link, not re-fire as the token itself updates.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [userId, token]);

  if (status === "loading") {
    return (
      <AccountPageLayout title="Confirming your email…" art="line">
        <Loader2 className="size-8 animate-spin text-muted-foreground" aria-hidden="true" />
      </AccountPageLayout>
    );
  }

  const confirmed = status === "success";
  return (
    <AccountPageLayout
      title={confirmed ? "Email confirmed" : "We couldn't confirm your email"}
      intro={confirmed ? "You can sign in now." : "The link may be too old, or already used. Sign in: if your email still needs confirming, the booking page offers a new link."}
      art={confirmed ? "shade" : "line"}
    >
      <Button asChild className="min-h-12 w-full text-base font-semibold"><Link to="/login">Sign in</Link></Button>
    </AccountPageLayout>
  );
}
