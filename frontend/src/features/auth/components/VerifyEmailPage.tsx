import { useEffect, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { AccountPageLayout } from "./account/AccountPageLayout";
import { useStore } from "react-redux";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { getRoleRedirectPath } from "@/app/router";
import type { RootState } from "@/app/store";
import { renewSessionNow } from "@/shared/api/baseQuery";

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
  const store = useStore<RootState>();
  const role = useAppSelector((s) => s.auth.role);

  useEffect(() => {
    if (!userId || !token) return;

    const url = `/api/v1/auth/verify-email?userId=${encodeURIComponent(userId)}&token=${encodeURIComponent(token)}`;

    fetch(url, { method: "GET", redirect: "follow" })
      .then((res) => {
        if (res.ok || res.redirected) {
          setStatus("success");
          // A session in this browser still says "not confirmed" (someone signs up, is signed in, then opens the
          // email). Renewed here, by the one renewal every tab shares; without a session this does nothing, and if it
          // fails the next renewal brings the news.
          void renewSessionNow(dispatch, store.getState);
        } else {
          setStatus("error");
        }
      })
      .catch(() => setStatus("error"));
  }, [userId, token, dispatch, store]);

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
      intro={confirmed
        ? role ? "Everything studios keep for you under this address is in your account now." : "You can sign in now."
        : "The link may be too old, or already used. Sign in: if your email still needs confirming, a notice there offers a new link."}
      art={confirmed ? "shade" : "line"}
    >
      <Button asChild className="min-h-12 w-full text-base font-semibold">
        {confirmed && role ? <Link to={getRoleRedirectPath(role)}>Go on</Link> : <Link to="/login">Sign in</Link>}
      </Button>
    </AccountPageLayout>
  );
}
