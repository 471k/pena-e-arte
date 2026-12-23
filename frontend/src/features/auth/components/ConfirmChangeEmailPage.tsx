import { useEffect, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { AccountPageLayout } from "./account/AccountPageLayout";

export function ConfirmChangeEmailPage() {
  const [searchParams] = useSearchParams();

  // The backend redirects GET /api/v1/auth/confirm-change-email?userId=&newEmail=&token=
  // to /login?email-changed=true — this page handles the /confirm-change-email
  // client-side route linked from the confirmation email.
  const userId   = searchParams.get("userId");
  const newEmail = searchParams.get("newEmail");
  const token    = searchParams.get("token");

  // Missing params is knowable synchronously from the URL at render time, so the
  // initial state reflects it directly instead of starting at "loading" and
  // setting state from inside the effect.
  const [status, setStatus] = useState<"loading" | "success" | "error">(
    userId && newEmail && token ? "loading" : "error",
  );

  useEffect(() => {
    if (!userId || !newEmail || !token) return;

    const url = `/api/v1/auth/confirm-change-email` +
      `?userId=${encodeURIComponent(userId)}` +
      `&newEmail=${encodeURIComponent(newEmail)}` +
      `&token=${encodeURIComponent(token)}`;

    fetch(url, { method: "GET", redirect: "follow" })
      .then((res) => {
        if (res.ok || res.redirected) {
          setStatus("success");
        } else {
          setStatus("error");
        }
      })
      .catch(() => setStatus("error"));
  }, [userId, newEmail, token]);

  if (status === "loading") {
    return (
      <AccountPageLayout title="Confirming your new email…" art="line">
        <Loader2 className="size-8 animate-spin text-muted-foreground" aria-hidden="true" />
      </AccountPageLayout>
    );
  }

  const confirmed = status === "success";
  return (
    <AccountPageLayout
      title={confirmed ? "Email changed" : "We couldn't change your email"}
      intro={confirmed ? "Sign in with your new email." : "The link may be too old, or already used. Sign in, then choose Change email in your account menu to get a new one."}
      art={confirmed ? "shade" : "line"}
    >
      <Button asChild className="min-h-12 w-full text-base font-semibold"><Link to="/login">Sign in</Link></Button>
    </AccountPageLayout>
  );
}
