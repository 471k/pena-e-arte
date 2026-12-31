import { zodResolver } from "@hookform/resolvers/zod";
import { useEffect, useRef, useState } from "react";
import { useForm, useWatch, type Control } from "react-hook-form";
import { Link, useNavigate, useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import { z } from "zod";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { getRoleRedirectPath } from "@/app/router";
import { OAuthButtons } from "@/shared/components/OAuthButtons";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { PasswordInput } from "@/shared/components/ui/password-input";
import { PasswordMatchIndicator } from "@/shared/components/ui/password-match-indicator";
import { PasswordStrengthMeter } from "@/shared/components/ui/PasswordStrengthMeter";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { isEmailTaken } from "@/shared/utils/apiError";
import { decodeToken } from "@/shared/utils/jwt";
import { safeRedirect } from "@/shared/utils/safeRedirect";
import { tokensOf, useLoginMutation, useRegisterUserMutation } from "../authApi";
import { setCredentials } from "../authSlice";
import { useClientOAuth } from "../useClientOAuth";
import { AccountChoices } from "./account/AccountChoices";
import { ACCOUNT_COPY } from "./account/accountCopy";
import { accountError } from "./account/accountError";
import { AccountField } from "./account/AccountField";
import { AccountPageLayout } from "./account/AccountPageLayout";
import { AgreeToTerms } from "./account/AgreeToTerms";
import { SecondStepPage } from "./account/SecondStepPage";

const schema = z
  .object({
    firstName:       z.string().min(1, "First name is required").max(100),
    email:           z.string().min(1, "Email is required").email("Enter a valid email"),
    password:        z.string()
      .min(8, "Password must be at least 8 characters")
      .regex(/[A-Z]/, "Needs an uppercase letter")
      .regex(/[a-z]/, "Needs a lowercase letter")
      .regex(/[0-9]/, "Needs a digit"),
    confirmPassword: z.string().min(1, "Confirm your password"),
  })
  .superRefine((data, ctx) => {
    if (data.password !== data.confirmPassword) {
      ctx.addIssue({
        code:    "custom",
        message: "Passwords do not match",
        path:    ["confirmPassword"],
      });
    }
  });

type FormValues = z.infer<typeof schema>;

const MESSAGE_ID = "sign-up-message";

export function ClientRegisterPage() {
  const dispatch   = useAppDispatch();
  const navigate   = useNavigate();
  const [params]   = useSearchParams();
  const existingRole = useAppSelector((s) => s.auth.role);

  const studioId   = params.get("studioId") ?? "";
  // A client can sign up with no studio at all (studio-less signup) — their first
  // studio membership gets created on demand later via the switch-studio flow, the
  // first time they book. /book needs an active tenant to be useful, so send a
  // studio-less registrant to Discover to pick their first studio instead.
  const redirect   = safeRedirect(params.get("redirect"));
  const redirectTo = redirect || (studioId ? "/book" : "/discover");
  // An owner or an admin who picks their account here is asked for their code (AUTH-SECOND-STEP).
  const [ticket, setTicket] = useState<string | null>(null);
  const { signInOrSignUp, enter } = useClientOAuth({ studioId, redirect, onSecondStep: setTicket });

  const [registerUser, { isLoading: isRegistering, error: registerError }] =
    useRegisterUserMutation();
  const [login, { isLoading: isLoggingIn }] = useLoginMutation();

  const isLoading = isRegistering || isLoggingIn;

  // Kicks out a visitor who's ALREADY authenticated when they land on this page —
  // deliberately checked only at mount, not reactively on every existingRole change.
  // Reacting to existingRole would also fire the moment onSubmit's own login
  // succeeds (existingRole transitions null -> "client"), racing with and silently
  // overriding the explicit navigate(redirectTo) below with getRoleRedirectPath's
  // hardcoded default — dropping any ?redirect= deep link (including ?studio=).
  useEffect(() => {
    if (existingRole) navigate(getRoleRedirectPath(existingRole), { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const {
    register,
    handleSubmit,
    control,
    formState: { errors },
    // Checked on "Create account", then as they are corrected; not when a field is left. Pressing Google's button leaves the
    // focused, empty first name, and an error there would push the button away between press and release.
  } = useForm<FormValues>({ resolver: zodResolver(schema) });

  const messageRef = useRef<HTMLDivElement>(null);
  // A refused sign-up takes the keyboard to its message. Acceptable useEffect: focus, not data.
  useEffect(() => {
    if (registerError) messageRef.current?.focus();
  }, [registerError]);

  async function onSubmit(values: FormValues) {
    try {
      await registerUser({
        email:     values.email,
        password:  values.password,
        role:      "client",
        ...(studioId ? { studioId } : {}),
        firstName: values.firstName,
      }).unwrap();
    } catch {
      // Surfaced via registerError / serverError state below.
      return;
    }

    try {
      const { accessToken, refreshToken } = tokensOf(await login({
        email:    values.email,
        password: values.password,
      }).unwrap());

      dispatch(setCredentials({ ...decodeToken(accessToken), refreshToken }));
      navigate(redirectTo, { replace: true });
    } catch {
      // Account was created successfully, but auto-login failed — send the user
      // to sign in manually instead of leaving them on a stuck/broken form.
      toast.error("Account created. Please sign in manually.");
      navigate(`/login?redirect=${encodeURIComponent(redirectTo)}`);
    }
  }

  const signInUrl = `/login${params.get("redirect") ? `?redirect=${encodeURIComponent(redirectTo)}` : ""}`;
  if (ticket) {
    return <SecondStepPage ticket={ticket} onSignedIn={enter} onBack={(reason) => { if (reason) toast.error(reason); navigate(signInUrl); }} />;
  }

  const emailTaken = isEmailTaken(registerError);
  const failure = registerError
    ? accountError(registerError, emailTaken ? (
        <>This email already has an account. <Link to={signInUrl} className="text-link underline underline-offset-4 hover:text-foreground">Sign in</Link>, or use another email.</>
      ) : undefined)
    : null;

  return (
    <AccountPageLayout title="Create your client account" intro="Book and manage your appointments. It's free." art="stencil">
      <form onSubmit={handleSubmit(onSubmit)} noValidate className="space-y-5">
        <AccountField id="firstName" label="First name" error={errors.firstName?.message}>
          {(aria) => <Input {...aria} type="text" autoComplete="given-name" autoFocus {...register("firstName")} />}
        </AccountField>
        <AccountField id="email" label="Email" error={errors.email?.message} messageId={emailTaken ? MESSAGE_ID : undefined}>
          {(aria) => <Input {...aria} type="email" autoComplete="email" placeholder="you@example.com" {...register("email")} />}
        </AccountField>
        <div className="space-y-2">
          <AccountField id="password" label="Password" error={errors.password?.message} help={ACCOUNT_COPY.passwordRules}>
            {(aria) => <PasswordInput {...aria} autoComplete="new-password" {...register("password")} />}
          </AccountField>
          <Strength control={control} />
        </div>
        <div className="space-y-2">
          <AccountField id="confirmPassword" label="Confirm password" error={errors.confirmPassword?.message}>
            {(aria) => <PasswordInput {...aria} autoComplete="new-password" {...register("confirmPassword")} />}
          </AccountField>
          <Match control={control} />
        </div>

        {failure && <StatusMessage ref={messageRef} id={MESSAGE_ID} kind={failure.kind}>{failure.text}</StatusMessage>}

        <p role="status" className="sr-only">{isLoading ? ACCOUNT_COPY.creating : ""}</p>
        <Button type="submit" loading={isLoading} className="min-h-12 w-full text-base font-semibold aria-disabled:bg-primary-hover aria-disabled:opacity-100">
          {isLoading ? ACCOUNT_COPY.creating : "Create account"}
        </Button>
      </form>

      <div className="mt-3.5"><OAuthButtons onToken={signInOrSignUp} disabled={isLoading} /></div>

      <AgreeToTerms>By creating an account, with a password or with Google,</AgreeToTerms>

      <div className="mt-7">
        <AccountChoices
          choices={[
            { to: signInUrl, title: "Sign in", text: "You already have an account" },
            { to: "/register", title: "Register your studio", text: ACCOUNT_COPY.studioLine },
          ]}
        />
      </div>
    </AccountPageLayout>
  );
}

// These two watch the passwords themselves, so a keystroke re-renders one line and not the page.
function Strength({ control }: { control: Control<FormValues> }) {
  return <PasswordStrengthMeter password={useWatch({ control, name: "password" }) ?? ""} />;
}

function Match({ control }: { control: Control<FormValues> }) {
  const [password, confirm] = useWatch({ control, name: ["password", "confirmPassword"] });
  return <PasswordMatchIndicator password={password ?? ""} confirm={confirm ?? ""} />;
}
