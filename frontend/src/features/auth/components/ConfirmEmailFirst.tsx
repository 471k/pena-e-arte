import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { apiErrorBody, isEmailNotConfirmed } from "@/shared/utils/apiError";
import { useResendVerificationEmailMutation } from "../authApi";
import { CONFIRM_EMAIL_COPY as COPY } from "../confirmEmailCopy";

/**
 * Under a form the server refused because the email isn't confirmed: the server's sentence, and the link once more.
 * Shows nothing for any other error, and goes once the email is confirmed; the form keeps what was typed.
 */
export function ConfirmEmailFirst({ error }: { error: unknown }) {
  const confirmed = useAppSelector((s) => s.auth.user?.emailVerified !== false);
  if (confirmed || !isEmailNotConfirmed(error)) return null;

  return (
    <div role="alert" className="space-y-2 rounded-md border border-destructive/30 bg-destructive/5 p-3 text-sm">
      <p className="text-destructive-text">{apiErrorBody(error)?.message}</p>
      <SendAgain />
    </div>
  );
}

function SendAgain() {
  const [resend, { isLoading, isSuccess, isError }] = useResendVerificationEmailMutation();
  return (
    <>
      <Button type="button" variant="outline" wrapLabel className="min-h-11" disabled={isLoading} onClick={() => void resend()}>
        {isLoading ? COPY.sending : COPY.sendAgain}
      </Button>
      {isSuccess && <p>{COPY.sent}</p>}
      {isError && <p>{COPY.notSent}</p>}
    </>
  );
}
