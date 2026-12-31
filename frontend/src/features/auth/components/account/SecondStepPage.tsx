import { useRef, useState, type FormEvent } from "react";
import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { apiErrorBody } from "@/shared/utils/apiError";
import { useFinishSecondStepMutation, type AuthResponse } from "../../authApi";
import { CodeInput } from "../twoStep/CodeInput";
import { ACCOUNT_COPY } from "./accountCopy";
import { accountError, type AccountMessage } from "./accountError";
import { AccountField } from "./AccountField";
import { AccountPageLayout } from "./AccountPageLayout";

interface SecondStepPageProps {
  /** From the first step. It lives in the page's state only, so loading the page again leads back to signing in. */
  ticket: string;
  /** Throws when it can't read the tokens. */
  onSignedIn: (tokens: AuthResponse) => void;
  /** With the API's sentence when the time or the tries ran out. */
  onBack: (reason?: string) => void;
}

const COPY = ACCOUNT_COPY.secondStep;
const MESSAGE_ID = "second-step-message";
const LINK = "inline-flex min-h-11 items-center rounded-sm text-left text-link underline underline-offset-4 hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

/** AUTH-SECOND-STEP: the code after a right password, or after Google or Apple. Six digits send themselves. */
export function SecondStepPage({ ticket, onSignedIn, onBack }: SecondStepPageProps) {
  const [finish, { isLoading }] = useFinishSecondStepMutation();
  const [isRecoveryCode, setIsRecoveryCode] = useState(false);
  const [code, setCode] = useState("");
  const [message, setMessage] = useState<AccountMessage | null>(null);
  const fieldRef = useRef<HTMLInputElement>(null);
  const sending = useRef(false);
  const words = isRecoveryCode ? COPY.recovery : COPY.app;

  async function send(typed: string) {
    if (sending.current) return;
    sending.current = true;
    setMessage(null);
    try {
      onSignedIn(await finish({ ticket, code: typed, isRecoveryCode }).unwrap());
    } catch (err) {
      const refusal = apiErrorBody(err);
      if (refusal?.code === "SECOND_STEP_OVER") {
        onBack(refusal.message);
        return;
      }
      setMessage(accountError(err));
      // A refused code is spent. After a lost connection it may still be good.
      if (typeof refusal?.status === "number" && refusal.status < 500) setCode("");
      fieldRef.current?.focus();
    } finally {
      sending.current = false;
    }
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (code.trim() === "" || (!isRecoveryCode && code.length < 6)) {
      setMessage({ kind: "error", text: words.missing, refused: true });
      fieldRef.current?.focus();
      return;
    }
    void send(code);
  }

  function switchKind() {
    setIsRecoveryCode(!isRecoveryCode);
    setCode("");
    setMessage(null);
    fieldRef.current?.focus();
  }

  return (
    <AccountPageLayout title={words.title} intro={words.intro} art="shade">
      <form onSubmit={submit} noValidate className="space-y-5">
        <div>
          <AccountField id="second-step-code" label={words.label} messageId={message ? MESSAGE_ID : undefined}>
            {(aria) => (
              <CodeInput
                {...aria}
                ref={fieldRef}
                autoFocus
                value={code}
                isRecoveryCode={isRecoveryCode}
                readOnly={isLoading}
                onValue={setCode}
                onComplete={(typed) => void send(typed)}
              />
            )}
          </AccountField>
          {message && <StatusMessage id={MESSAGE_ID} kind={message.kind} className="mt-4">{message.text}</StatusMessage>}
        </div>

        <p role="status" className="sr-only">{isLoading ? COPY.checking : ""}</p>
        <Button type="submit" loading={isLoading} className="min-h-12 w-full text-base font-semibold aria-disabled:bg-primary-hover aria-disabled:opacity-100">
          {isLoading ? COPY.checking : COPY.submit}
        </Button>
      </form>

      <div className="mt-6 flex flex-col items-start">
        <button type="button" className={LINK} onClick={switchKind}>{words.other}</button>
        <button type="button" className={LINK} onClick={() => onBack()}>{COPY.back}</button>
      </div>
      <p className="mt-6 text-sm text-muted-foreground">
        {COPY.lostBoth} <Link to="/contact" className="text-link underline underline-offset-4 hover:text-foreground">{COPY.contact}</Link>
      </p>
    </AccountPageLayout>
  );
}
