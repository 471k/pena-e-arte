import { useEffect, useRef, useState, type FormEvent, type ReactNode } from "react";
import { useStore } from "react-redux";
import { useAppDispatch } from "@/app/hooks";
import type { RootState } from "@/app/store";
import { renewSessionNow } from "@/shared/api/baseQuery";
import { OAuthButtons } from "@/shared/components/OAuthButtons";
import { Button } from "@/shared/components/ui/button";
import { PasswordInput } from "@/shared/components/ui/password-input";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { apiErrorBody, isEmailNotConfirmed } from "@/shared/utils/apiError";
import {
  useBeginTwoStepMutation, useConfirmTwoStepMutation, useRenewRecoveryCodesMutation, useTurnOffTwoStepMutation,
  type IdentityProof, type TwoStepSetup,
} from "../../authApi";
import { AccountField } from "../account/AccountField";
import { accountError, type AccountMessage } from "../account/accountError";
import { ConfirmEmailFirst } from "../ConfirmEmailFirst";
import { CodeInput } from "./CodeInput";
import { RecoveryCodes } from "./RecoveryCodes";
import { TWO_STEP_COPY as COPY, type TwoStepAction } from "./twoStepCopy";
import { useCopy } from "./useCopy";

const LINK = "inline-flex min-h-11 items-center text-left text-sm text-link underline underline-offset-4 hover:text-foreground rounded-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

const isWrongCode = (error: unknown): boolean => apiErrorBody(error)?.code === "TWO_STEP_WRONG_CODE";

interface TwoStepChangeProps {
  action: TwoStepAction;
  /** It is on already, so a code is asked for as well. */
  needsCode: boolean;
  hasPassword: boolean;
  /** This account can't work without it, so the session has to say at once that it passed. */
  isRequired: boolean;
  /** With the sentence that says what was done, or null when it was cancelled. */
  onEnd: (done: string | null) => void;
}

/** The steps of one change: who are you, then the app, then the recovery codes. What it shows is in this state only. */
export function TwoStepChange({ action, needsCode, hasPassword, isRequired, onEnd }: TwoStepChangeProps) {
  const dispatch = useAppDispatch();
  const store = useStore<RootState>();
  const [begin] = useBeginTwoStepMutation();
  const [renewCodes] = useRenewRecoveryCodesMutation();
  const [turnOff] = useTurnOffTwoStepMutation();
  const [setup, setSetup] = useState<TwoStepSetup | null>(null);
  const [codes, setCodes] = useState<string[] | null>(null);
  const { done } = COPY.actions[action];

  async function prove(proof: IdentityProof, code: string, isRecoveryCode: boolean): Promise<void> {
    if (action === "newCodes") setCodes((await renewCodes({ proof, code, isRecoveryCode }).unwrap()).codes);
    else if (action === "turnOff") {
      await turnOff({ proof, code, isRecoveryCode }).unwrap();
      onEnd(done);
    } else setSetup(await begin({ proof, ...(needsCode && { code, isRecoveryCode }) }).unwrap());
  }

  function connected(newCodes: string[]) {
    setCodes(newCodes);
    if (isRequired) void renewSessionNow(dispatch, store.getState);
  }

  if (codes) return <RecoveryCodes codes={codes} onDone={() => onEnd(done)} />;
  if (setup) return <ConnectApp setup={setup} onConnected={connected} onCancel={() => onEnd(null)} />;
  return <WhoAreYou action={action} needsCode={needsCode} hasPassword={hasPassword} onProve={prove} onCancel={() => onEnd(null)} />;
}

/** The title of a step takes the keyboard, so a screen reader starts reading there. */
function StepTitle({ children }: { children: ReactNode }) {
  const ref = useRef<HTMLHeadingElement>(null);
  useEffect(() => { ref.current?.focus(); }, []);
  return <h3 ref={ref} tabIndex={-1} className="font-semibold focus:outline-hidden">{children}</h3>;
}

interface WhoAreYouProps extends Omit<TwoStepChangeProps, "onEnd" | "isRequired"> {
  onProve: (proof: IdentityProof, code: string, isRecoveryCode: boolean) => Promise<void>;
  onCancel: () => void;
}

function WhoAreYou({ action, needsCode, hasPassword, onProve, onCancel }: WhoAreYouProps) {
  const words = COPY.actions[action];
  const [password, setPassword] = useState("");
  const [code, setCode] = useState("");
  const [isRecoveryCode, setIsRecoveryCode] = useState(false);
  const [missing, setMissing] = useState<{ password?: string; code?: string }>({});
  const [message, setMessage] = useState<AccountMessage | null>(null);
  const [unconfirmed, setUnconfirmed] = useState<unknown>(null);
  const [working, setWorking] = useState(false);
  const passwordRef = useRef<HTMLInputElement>(null);
  const codeRef = useRef<HTMLInputElement>(null);

  function complete(): boolean {
    const noCode = needsCode && (code.trim() === "" || (!isRecoveryCode && code.length < 6));
    const found = {
      ...(hasPassword && password === "" && { password: COPY.noPassword }),
      ...(noCode && { code: isRecoveryCode ? COPY.noRecovery : COPY.noCode }),
    };
    setMissing(found);
    if (found.password) passwordRef.current?.focus();
    else if (found.code) codeRef.current?.focus();
    return !found.password && !found.code;
  }

  async function send(proof: IdentityProof): Promise<void> {
    setMessage(null);
    setUnconfirmed(null);
    if (!complete()) return;
    setWorking(true);
    try {
      await onProve(proof, code, isRecoveryCode);
    } catch (err) {
      setWorking(false);
      if (isEmailNotConfirmed(err)) return setUnconfirmed(err);
      setMessage(accountError(err));
      // Without an answer the code may still be good; with one it is spent.
      if (apiErrorBody(err)?.code) setCode("");
      (isWrongCode(err) ? codeRef : passwordRef).current?.focus();
    }
  }

  return (
    <form onSubmit={(event: FormEvent) => { event.preventDefault(); if (!working) void send({ password }); }} noValidate className="space-y-4">
      <StepTitle>{words.title}</StepTitle>
      <p className="text-sm text-muted-foreground">{words.text}</p>

      {hasPassword && (
        <AccountField id="two-step-password" label={COPY.password} error={missing.password}>
          {(aria) => <PasswordInput {...aria} ref={passwordRef} autoComplete="current-password" value={password} readOnly={working} onChange={(e) => setPassword(e.target.value)} />}
        </AccountField>
      )}
      {needsCode && (
        <div>
          <AccountField id="two-step-code" label={isRecoveryCode ? COPY.recovery : COPY.appCode} error={missing.code}>
            {(aria) => <CodeInput {...aria} ref={codeRef} value={code} isRecoveryCode={isRecoveryCode} readOnly={working} onValue={setCode} />}
          </AccountField>
          <button type="button" className={LINK} onClick={() => { setIsRecoveryCode(!isRecoveryCode); setCode(""); setMissing({}); codeRef.current?.focus(); }}>
            {isRecoveryCode ? COPY.useApp : COPY.useRecovery}
          </button>
        </div>
      )}
      {message && <StatusMessage kind={message.kind}>{message.text}</StatusMessage>}
      <ConfirmEmailFirst error={unconfirmed} />

      {!hasPassword && (
        <div className="space-y-3">
          <p className="text-sm text-muted-foreground">{needsCode ? COPY.provider : COPY.onlyProvider}</p>
          <OAuthButtons divider={false} disabled={working} onToken={({ provider, idToken }) => send({ provider, idToken })} />
        </div>
      )}
      <p role="status" className="sr-only">{working ? COPY.working : ""}</p>
      <div className="flex flex-wrap gap-2">
        {hasPassword && <Button type="submit" wrapLabel loading={working}>{words.submit}</Button>}
        <Button type="button" variant="outline" onClick={onCancel} disabled={working}>{COPY.cancel}</Button>
      </div>
    </form>
  );
}

function ConnectApp({ setup, onConnected, onCancel }: { setup: TwoStepSetup; onConnected: (codes: string[]) => void; onCancel: () => void }) {
  const [confirm, { isLoading }] = useConfirmTwoStepMutation();
  const [code, setCode] = useState("");
  const [missing, setMissing] = useState<string | undefined>();
  const [message, setMessage] = useState<AccountMessage | null>(null);
  const { copy, said } = useCopy();
  const codeRef = useRef<HTMLInputElement>(null);

  async function send(event: FormEvent) {
    event.preventDefault();
    if (isLoading) return;
    setMessage(null);
    setMissing(code.length < 6 ? COPY.noCode : undefined);
    if (code.length < 6) {
      codeRef.current?.focus();
      return;
    }
    try {
      onConnected((await confirm({ code }).unwrap()).codes);
    } catch (err) {
      setMessage(accountError(err));
      if (isWrongCode(err)) setCode("");
      codeRef.current?.focus();
    }
  }

  return (
    <form onSubmit={(event) => void send(event)} noValidate className="space-y-4">
      <StepTitle>{COPY.scan.title}</StepTitle>
      <p className="text-sm text-muted-foreground">{COPY.scan.first}</p>
      {/* White around the code in both themes: a phone can't read a dark one. */}
      <img src={setup.qrCode} alt={COPY.scan.alt} width={200} height={200} className="size-[200px] rounded-md border bg-white" />
      <div className="space-y-1">
        <p className="text-sm text-muted-foreground">{COPY.scan.byHand}</p>
        <p className="font-mono text-sm break-words select-all" data-testid="two-step-key">{setup.key}</p>
        <Button type="button" variant="outline" size="sm" onClick={() => void copy(setup.key.replace(/\s/g, ""))}>{COPY.scan.copyKey}</Button>
        <p role="status" className="text-sm text-muted-foreground">{said}</p>
      </div>
      <p className="text-sm text-muted-foreground">{COPY.scan.second}</p>
      <AccountField id="two-step-first-code" label={COPY.appCode} error={missing}>
        {(aria) => <CodeInput {...aria} ref={codeRef} value={code} isRecoveryCode={false} readOnly={isLoading} onValue={setCode} />}
      </AccountField>
      {message && <StatusMessage kind={message.kind}>{message.text}</StatusMessage>}
      <div className="flex flex-wrap gap-2">
        <Button type="submit" loading={isLoading}>{COPY.scan.submit}</Button>
        <Button type="button" variant="outline" onClick={onCancel} disabled={isLoading}>{COPY.cancel}</Button>
      </div>
    </form>
  );
}
