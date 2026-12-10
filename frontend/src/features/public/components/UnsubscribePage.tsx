import { useSearchParams } from "react-router-dom";
import { CheckCircle2, Loader2, MailX, XCircle } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useWithdrawMarketingOptInMutation } from "@/features/public/marketingApi";

// UNSUB1 (RUN7, Phi 10 Dec 2026): the page asks before it acts. Mail scanners open every link in an email, and the
// page used to unsubscribe on load, so a scanner could unsubscribe a client. Now nothing is sent until the person
// clicks "Confirm unsubscribe". The page can't check a token without acting, so an invalid or expired link shows its
// message only after the click. Mail apps' own button uses the RFC 8058 one-click POST
// (/api/v1/public/unsubscribe/{token}), which is unchanged and never reaches this page.
export function UnsubscribePage() {
  useDocumentMeta({ title: "Unsubscribe — TattooOS", canonical: "/unsubscribe" });

  const [searchParams] = useSearchParams();
  // OPT3: the token is standard Base64. Emails sent before OPT3 put it in the link unescaped, so a "+" in it reads
  // back as a space here; Base64 never holds a space, so turning spaces back into "+" repairs those links.
  const token = searchParams.get("token")?.replaceAll(" ", "+") ?? null;

  const [withdraw, { isLoading, isSuccess, isError }] = useWithdrawMarketingOptInMutation();
  const asking = token !== null && !isLoading && !isSuccess && !isError;

  return (
    <div className="min-h-screen bg-background flex items-center justify-center px-4">
      <div className="max-w-sm w-full text-center space-y-4">
        {(!token || isError) && (
          <>
            <XCircle aria-hidden="true" className="h-10 w-10 mx-auto text-destructive" />
            <p className="font-semibold">This unsubscribe link is invalid or has expired</p>
          </>
        )}
        {asking && (
          <>
            <MailX aria-hidden="true" className="h-10 w-10 mx-auto text-muted-foreground" />
            <h1 className="font-semibold">Stop marketing emails from this studio?</h1>
            <p className="text-sm text-muted-foreground">
              Booking emails, like confirmations and reminders, aren't affected.
            </p>
            <Button type="button" onClick={() => { void withdraw(token); }}>
              Confirm unsubscribe
            </Button>
          </>
        )}
        {isLoading && (
          <>
            <Loader2 aria-hidden="true" className="h-10 w-10 animate-spin mx-auto text-muted-foreground" />
            <p role="status" className="text-sm text-muted-foreground">Unsubscribing…</p>
          </>
        )}
        {isSuccess && (
          <>
            <CheckCircle2 aria-hidden="true" className="h-10 w-10 mx-auto text-emerald-500" />
            <p className="font-semibold">You've been unsubscribed</p>
            <p className="text-sm text-muted-foreground">
              You won't receive marketing emails from this studio anymore.
            </p>
          </>
        )}
      </div>
    </div>
  );
}
