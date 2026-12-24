import { useRef, useState } from "react";
import { MailCheck } from "lucide-react";
import { useStore } from "react-redux";
import { toast } from "sonner";
import type { RootState } from "@/app/store";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { renewSessionNow } from "@/shared/api/baseQuery";
import { Button } from "@/shared/components/ui/button";
import { usePublishedHeight } from "@/shared/hooks/usePublishedHeight";
import { cn } from "@/shared/utils/cn";
import { useResendVerificationEmailMutation } from "../authApi";
import { CONFIRM_EMAIL_COPY as COPY } from "../confirmEmailCopy";
import { tryAgainLater } from "../tryAgainLater";

interface ConfirmEmailNoticeProps {
  /** What waits for the confirmation: a studio's bookings and forms, or requests to join a studio. */
  about: "records" | "joinRequests";
  /** `strip` at the top of the signed-in shell's content area, above the page; `box` inside a page's column. */
  layout: "strip" | "box";
}

/**
 * Asks a signed-in person to confirm their email. It can't be closed, because what a studio keeps for them stays away
 * until they do, and it goes by itself once the session says the email is confirmed. Shows nothing otherwise.
 */
export function ConfirmEmailNotice(props: ConfirmEmailNoticeProps) {
  const user = useAppSelector((s) => s.auth.user);
  if (!user || user.emailVerified !== false) return null;
  return <Notice {...props} email={user.email} />;
}

/** The strip's height while it shows. index.css takes it off --page-min-h, so a short page still fits the window. */
const PAGE_NOTICE_HEIGHT_VAR = "--page-notice-h";

type Check = "idle" | "checking" | "notYet" | "failed";

function Notice({ about, layout, email }: ConfirmEmailNoticeProps & { email: string }) {
  const dispatch = useAppDispatch();
  const store = useStore<RootState>();
  const [resend, { isLoading: sending, isSuccess: sent, error: notSent }] = useResendVerificationEmailMutation();
  const [check, setCheck] = useState<Check>("idle");
  const box = useRef<HTMLDivElement>(null);
  usePublishedHeight(box, PAGE_NOTICE_HEIGHT_VAR, layout === "strip");

  async function sendAgain() {
    setCheck("idle");
    await resend();
  }

  // The confirmation happened in the email's own tab, maybe on another device: this session learns of it when renewed.
  async function checkNow() {
    setCheck("checking");
    const renewed = await renewSessionNow(dispatch, store.getState);
    const user = store.getState().auth.user;
    if (user && user.emailVerified !== false) toast.success(COPY.confirmed); // and this notice is gone
    else setCheck(renewed ? "notYet" : "failed");
  }

  const answer = check === "notYet" ? COPY.notYet
    : check === "failed" ? COPY.notChecked
      : check === "checking" ? null
        : sent ? COPY.sent
          : notSent ? tryAgainLater(notSent) ?? COPY.notSent
            : null;

  return (
    <div
      ref={box}
      role="status"
      data-page-notice={layout === "strip" ? "" : undefined}
      className={cn(
        "flex items-start gap-3 bg-card text-sm",
        layout === "strip" ? "border-b border-border px-4 py-3 sm:px-6" : "rounded-lg border border-border px-4 py-4",
      )}
    >
      <MailCheck className="mt-0.5 size-5 shrink-0" aria-hidden="true" />
      <div className="min-w-0 flex-1 space-y-2">
        <p className="[overflow-wrap:anywhere]">
          <strong className="font-semibold">{COPY.title}.</strong>{" "}
          We sent a link to {email}. {COPY[about]}
        </p>
        <div className="flex flex-wrap gap-2">
          <Button type="button" variant="outline" wrapLabel className="min-h-11" disabled={sending} onClick={() => void sendAgain()}>
            {sending ? COPY.sending : COPY.sendAgain}
          </Button>
          <Button type="button" variant="outline" wrapLabel className="min-h-11" disabled={check === "checking"} onClick={() => void checkNow()}>
            {check === "checking" ? COPY.checking : COPY.check}
          </Button>
        </div>
        {answer && <p className="font-medium">{answer}</p>}
      </div>
    </div>
  );
}
