import { zodResolver } from "@hookform/resolvers/zod";
import { useEffect, useRef } from "react";
import { useForm, useWatch, type Control } from "react-hook-form";
import { useNavigate, useSearchParams } from "react-router-dom";
import { z } from "zod";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { PasswordInput } from "@/shared/components/ui/password-input";
import { PasswordMatchIndicator } from "@/shared/components/ui/password-match-indicator";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { apiErrorBody } from "@/shared/utils/apiError";
import { useResetPasswordMutation } from "../authApi";
import { BackToSignIn } from "./account/AccountChoices";
import { ACCOUNT_COPY } from "./account/accountCopy";
import { accountError } from "./account/accountError";
import { AccountField } from "./account/AccountField";
import { AccountPageLayout } from "./account/AccountPageLayout";

const schema = z.object({
  email:       z.string().min(1, "Email is required").email("Enter a valid email"),
  token:       z.string().min(1, "Reset token is required"),
  newPassword: z.string()
    .min(8, "Password must be at least 8 characters")
    .regex(/[A-Z]/, "Needs an uppercase letter")
    .regex(/[a-z]/, "Needs a lowercase letter")
    .regex(/[0-9]/, "Needs a digit"),
  confirm:     z.string().min(1, "Please confirm your password"),
}).refine((d) => d.newPassword === d.confirm, {
  path: ["confirm"],
  message: "Passwords do not match",
});

type FormValues = z.infer<typeof schema>;

export function ResetPasswordPage() {
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();
  const [resetPassword, { isLoading, error }] = useResetPasswordMutation();
  const messageRef = useRef<HTMLDivElement>(null);

  // Both come from the link in the email. The token is a long random string nobody can read or type, so without it
  // there is nothing to fill in here: the only way on is a new link.
  const email = searchParams.get("email") ?? "";
  const token = searchParams.get("token") ?? "";

  const { register, handleSubmit, control, getValues, formState: { errors } } = useForm<FormValues>({
    resolver:      zodResolver(schema),
    mode:          "onTouched",
    defaultValues: { email, token, newPassword: "", confirm: "" },
  });

  // Acceptable useEffect: focus, not data.
  useEffect(() => {
    if (error) messageRef.current?.focus();
  }, [error]);

  async function onSubmit({ email: address, token: code, newPassword }: FormValues) {
    try {
      await resetPassword({ email: address, token: code, newPassword }).unwrap();
      navigate("/login?reason=password_changed", { replace: true });
    } catch {
      // surfaced via error state
    }
  }

  if (token === "" || apiErrorBody(error)?.code === "RESET_TOKEN_INVALID") {
    return (
      <AccountPageLayout title="This link no longer works" intro={<>Reset links work once, for 1&nbsp;hour. We can send you a new one.</>} art="line">
        <Button onClick={() => navigate("/forgot-password", { state: { email: getValues("email") } })} className="min-h-12 w-full text-base font-semibold">Send a new link</Button>
        <BackToSignIn />
      </AccountPageLayout>
    );
  }

  const failure = error ? accountError(error) : null;

  return (
    <AccountPageLayout
      title="Choose a new password"
      intro={email ? <>For <strong className="font-medium text-foreground wrap-anywhere">{email}</strong></> : undefined}
      art="line"
    >
      <form onSubmit={handleSubmit(onSubmit)} noValidate className="space-y-5">
        {/* A link without the address: ask for it. With it, a hidden field still tells a password manager whose it is. */}
        {email
          ? <input type="email" autoComplete="username" readOnly tabIndex={-1} aria-hidden="true" className="sr-only" value={email} />
          : (
            <AccountField id="email" label="Email" error={errors.email?.message} help="The email your reset link was sent to.">
              {(aria) => <Input {...aria} type="email" autoComplete="username" {...register("email")} />}
            </AccountField>
          )}
        <AccountField id="newPassword" label="New password" error={errors.newPassword?.message} help={ACCOUNT_COPY.passwordRules}>
          {(aria) => <PasswordInput {...aria} autoComplete="new-password" autoFocus {...register("newPassword")} />}
        </AccountField>
        <div className="space-y-2">
          <AccountField id="confirm" label="Confirm password" error={errors.confirm?.message}>
            {(aria) => <PasswordInput {...aria} autoComplete="new-password" {...register("confirm")} />}
          </AccountField>
          <Match control={control} />
        </div>
        {failure && <StatusMessage ref={messageRef} kind={failure.kind}>{failure.text}</StatusMessage>}
        <Button type="submit" loading={isLoading} className="min-h-12 w-full text-base font-semibold aria-disabled:bg-primary-hover aria-disabled:opacity-100">
          {isLoading ? "Saving…" : "Save new password"}
        </Button>
      </form>
      <BackToSignIn />
    </AccountPageLayout>
  );
}

/** Watches the passwords itself, so a keystroke re-renders this line and not the page. */
function Match({ control }: { control: Control<FormValues> }) {
  const [password, confirm] = useWatch({ control, name: ["newPassword", "confirm"] });
  return <PasswordMatchIndicator password={password} confirm={confirm} />;
}
