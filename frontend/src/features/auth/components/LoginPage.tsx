import { zodResolver } from "@hookform/resolvers/zod";
import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { useForm, useWatch, type Control } from "react-hook-form";
import { Link, useNavigate, useSearchParams } from "react-router-dom";
import { z } from "zod";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { getRoleRedirectPath } from "@/app/router";
import { oauthFailure, type OAuthFailure } from "@/shared/auth/oauthFailure";
import { OAuthButtons } from "@/shared/components/OAuthButtons";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { PasswordInput } from "@/shared/components/ui/password-input";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { isNoAccount } from "@/shared/utils/apiError";
import { cn } from "@/shared/utils/cn";
import { decodeToken } from "@/shared/utils/jwt";
import { safeRedirect } from "@/shared/utils/safeRedirect";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { needsSecondStep, useLoginMutation, useOauthLoginMutation, type AuthResponse, type SignInAnswer } from "../authApi";
import { setCredentials } from "../authSlice";
import { useClientOAuth, type OAuthToken } from "../useClientOAuth";
import { AccountChoices } from "./account/AccountChoices";
import { ACCOUNT_COPY, signInTitle } from "./account/accountCopy";
import { accountError } from "./account/accountError";
import { AccountField } from "./account/AccountField";
import { AccountPageLayout } from "./account/AccountPageLayout";
import { AgreeToTerms } from "./account/AgreeToTerms";
import { SecondStepPage } from "./account/SecondStepPage";

const loginSchema = z.object({
  email:    z.string().min(1, "Email is required").email("Enter a valid email"),
  password: z.string().min(1, "Password is required"),
});

type LoginFormValues = z.infer<typeof loginSchema>;

/** To "Reset your password" with the email typed so far. It travels in the history entry, never in the address. */
function ResetLink({ control, className, children }: { control: Control<LoginFormValues>; className?: string; children: ReactNode }) {
  const email = useWatch({ control, name: "email" });
  return (
    <Link
      to="/forgot-password"
      state={{ email }}
      className={cn("rounded-sm text-link underline underline-offset-4 hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring", className)}
    >
      {children}
    </Link>
  );
}

const MESSAGE_ID = "sign-in-message";

/** What happened just before someone came here: a session that ended, a new password, a confirmed address. */
function arrival(params: URLSearchParams): { kind: "info" | "success"; text: string } | null {
  if (params.get("reason") === "session_expired") return { kind: "info", text: ACCOUNT_COPY.signedOut };
  if (params.get("reason") === "password_changed") return { kind: "success", text: ACCOUNT_COPY.passwordChanged };
  if (params.get("verified") === "true") return { kind: "success", text: ACCOUNT_COPY.emailConfirmed };
  if (params.get("email-changed") === "true") return { kind: "success", text: ACCOUNT_COPY.emailChanged };
  return null;
}

export function LoginPage() {
  useDocumentMeta({
    title:       "Sign in — TattooOS",
    description: "Sign in to TattooOS to see your bookings or run your studio.",
    canonical:   `${window.location.origin}/login`,
  });

  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();
  const existingRole = useAppSelector((s) => s.auth.role);
  const [remember, setRemember] = useState(true);
  const [capsLock, setCapsLock] = useState(false);
  // Google's token for an email with no account, kept for the "Client account" choice. In this state only: never in the
  // address, the history entry, storage or Redux.
  const [newcomer, setNewcomer] = useState<OAuthToken | null>(null);
  const [creating, setCreating] = useState(false);
  const [signUpFailure, setSignUpFailure] = useState<OAuthFailure | null>(null);
  // The API said yes, but not with a token this page can read. Without a word the form would just stand there.
  const [unreadable, setUnreadable] = useState(false);
  // AUTH-SECOND-STEP: the first step was right and the account asks for a code. In this state only, like Google's token.
  const [ticket, setTicket] = useState<string | null>(null);
  const [cameBack, setCameBack] = useState<string | null>(null);
  const [login, { isLoading, error }] = useLoginMutation();
  const [oauthLogin] = useOauthLoginMutation();
  const messageRef = useRef<HTMLDivElement>(null);
  const signUpMessageRef = useRef<HTMLDivElement>(null);
  const signingUp = useRef(false);

  const studioId = searchParams.get("studioId") ?? "";
  // Only a path of this site: a redirect must never lead to another one.
  const redirect = safeRedirect(searchParams.get("redirect"));
  const { signUp } = useClientOAuth({ studioId, redirect, remember, onSecondStep: askForCode });
  const redirectPath = existingRole ? (redirect || getRoleRedirectPath(existingRole)) : null;

  // Client registration is studio-less: the link is always there, with studioId and redirect only when present.
  const carried = new URLSearchParams({ ...(studioId && { studioId }), ...(redirect && { redirect }) }).toString();
  const clientRegisterUrl = `/client-register${carried && `?${carried}`}`;

  // Handles both "already logged in" and "just logged in" cases — fires once
  // existingRole is set. Respects ?redirect= so post-auth deep-links work. A new client account has its own
  // destination (useClientOAuth), which this must not override.
  useEffect(() => {
    if (redirectPath && !signingUp.current) navigate(redirectPath, { replace: true });
  }, [redirectPath, navigate]);

  // A refused sign-in takes the keyboard to its message. Acceptable useEffect: focus, not data.
  useEffect(() => {
    if (error || unreadable || cameBack) messageRef.current?.focus();
  }, [error, unreadable, cameBack]);
  useEffect(() => {
    if (signUpFailure) signUpMessageRef.current?.focus();
  }, [signUpFailure]);

  const { register, handleSubmit, control, resetField, formState: { errors } } = useForm<LoginFormValues>({ resolver: zodResolver(loginSchema) });

  function enter({ accessToken, refreshToken }: AuthResponse) {
    dispatch(setCredentials({ ...decodeToken(accessToken), refreshToken, remember }));
    // Navigation handled by the useEffect above once Redux re-renders with the new role
  }

  function askForCode(newTicket: string) {
    resetField("password");
    setTicket(newTicket);
  }

  function goOn(answer: SignInAnswer) {
    if (needsSecondStep(answer)) askForCode(answer.secondStep.ticket);
    else enter(answer);
  }

  async function onSubmit(values: LoginFormValues) {
    setUnreadable(false);
    setCameBack(null);
    try {
      goOn(await login(values).unwrap());
    } catch (err) {
      // A refusal is in RTK Query's `error` (a plain object). An Error comes from reading the answer.
      setUnreadable(err instanceof Error);
    }
  }

  async function handleOAuthToken(token: OAuthToken) {
    setNewcomer(null);
    setSignUpFailure(null);
    setCameBack(null);
    try {
      goOn(await oauthLogin(token).unwrap());
    } catch (err) {
      setNewcomer(isNoAccount(err) ? token : null);
      throw err;
    }
  }

  async function createClientAccount(token: OAuthToken) {
    setCreating(true);
    setSignUpFailure(null);
    signingUp.current = true;
    try {
      await signUp(token);
    } catch (err) {
      signingUp.current = false;
      const failure = oauthFailure(err, token.provider === "apple" ? "Apple" : "Google");
      setSignUpFailure(failure);
      // Refused for good (an unconfirmed email, a token that ran out): the choices are links to the forms again.
      if (!failure.again) setNewcomer(null);
    } finally {
      setCreating(false);
    }
  }

  if (ticket) {
    return (
      <SecondStepPage
        ticket={ticket}
        onSignedIn={(tokens) => { signingUp.current = false; enter(tokens); }}
        onBack={(reason) => { setTicket(null); setCameBack(reason ?? null); }}
      />
    );
  }

  const arrived = arrival(searchParams);
  // The same words for an unknown email, a wrong password and a closed account: they must not tell which emails exist.
  const failure = error
    ? accountError(error, (
        <>
          Email or password is wrong. Check both, or <ResetLink control={control}>reset your password</ResetLink>.
          {" "}Signed up with Google? Use the Google button.
        </>
      ), (words) => <ResetLink control={control}>{words}</ResetLink>)
    : unreadable ? accountError(null)
    : cameBack ? { kind: "error" as const, text: cameBack, refused: false } : null;
  const refused = failure?.refused ? MESSAGE_ID : undefined;

  const watchCapsLock = (event: KeyboardEvent<HTMLInputElement>) => setCapsLock(event.getModifierState("CapsLock"));

  return (
    <AccountPageLayout title={signInTitle(redirect)} art="shade">
      {arrived && !failure && <StatusMessage kind={arrived.kind} className="mb-6">{arrived.text}</StatusMessage>}

      <form onSubmit={handleSubmit(onSubmit)} noValidate className="space-y-5">
        <AccountField id="email" label="Email" error={errors.email?.message} messageId={refused}>
          {(aria) => <Input {...aria} type="email" autoComplete="username" autoFocus placeholder="you@example.com" {...register("email")} />}
        </AccountField>

        <div>
          <AccountField id="password" label="Password" error={errors.password?.message} messageId={refused}>
            {(aria) => (
              <PasswordInput
                {...aria}
                autoComplete="current-password"
                {...register("password", { onBlur: () => setCapsLock(false) })}
                onKeyDown={watchCapsLock}
                onKeyUp={watchCapsLock}
              />
            )}
          </AccountField>
          <p role="status" className="text-sm text-warning-text">{capsLock && <span className="mt-2 block">{ACCOUNT_COPY.capsLock}</span>}</p>

          {failure && <StatusMessage ref={messageRef} id={MESSAGE_ID} kind={failure.kind} className="mt-4">{failure.text}</StatusMessage>}

          <div className="mt-2 flex flex-wrap items-center justify-between gap-x-4">
            <label className="flex min-h-11 cursor-pointer items-center gap-2.5">
              <input
                type="checkbox"
                checked={remember}
                onChange={(e) => setRemember(e.target.checked)}
                aria-describedby="keep-signed-in-help"
                className="size-5 shrink-0 cursor-pointer accent-primary focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background"
              />
              {ACCOUNT_COPY.keepSignedIn}
            </label>
            <ResetLink control={control} className="inline-flex min-h-11 items-center max-[359px]:order-3">Forgot password?</ResetLink>
            <p id="keep-signed-in-help" className="basis-full pl-[30px] text-sm text-muted-foreground">{ACCOUNT_COPY.keepSignedInHelp}</p>
          </div>
        </div>

        <p role="status" className="sr-only">{isLoading ? "Signing in…" : ""}</p>
        <Button type="submit" loading={isLoading} className="min-h-12 w-full text-base font-semibold aria-disabled:bg-primary-hover aria-disabled:opacity-100">
          {isLoading ? "Signing in…" : "Sign in"}
        </Button>
      </form>

      <div className="mt-3.5"><OAuthButtons onToken={handleOAuthToken} disabled={isLoading || creating} /></div>

      <div className={newcomer ? "mt-3" : "mt-8"}>
        <AccountChoices
          heading={newcomer ? undefined : ACCOUNT_COPY.newHere}
          choices={[
            newcomer
              ? { onChoose: () => void createClientAccount(newcomer), busy: creating, title: "Client account", text: ACCOUNT_COPY.sameEmail[newcomer.provider] }
              : { to: clientRegisterUrl, title: "Create a client account", text: ACCOUNT_COPY.clientLine },
            { to: "/register", title: newcomer ? "Studio" : "Register your studio", text: ACCOUNT_COPY.studioLine },
          ]}
        />
        <p role="status" className="sr-only">{creating ? ACCOUNT_COPY.creating : ""}</p>
        {signUpFailure && <StatusMessage ref={signUpMessageRef} kind={signUpFailure.kind} className="mt-4">{signUpFailure.text}</StatusMessage>}
        {newcomer && <AgreeToTerms>By creating a client account</AgreeToTerms>}
      </div>
    </AccountPageLayout>
  );
}
