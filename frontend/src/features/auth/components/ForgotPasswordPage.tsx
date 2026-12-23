import { zodResolver } from "@hookform/resolvers/zod";
import { useEffect, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { useLocation } from "react-router-dom";
import { z } from "zod";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { useRequestPasswordResetMutation } from "../authApi";
import { BackToSignIn } from "./account/AccountChoices";
import { accountError } from "./account/accountError";
import { AccountField } from "./account/AccountField";
import { AccountPageLayout } from "./account/AccountPageLayout";

const schema = z.object({
  email: z.string().min(1, "Email is required").email("Enter a valid email"),
});

type FormValues = z.infer<typeof schema>;

/** The email someone had already typed on the page they came from. In the history entry, never in the address. */
function carriedEmail(state: unknown): string {
  const email: unknown = typeof state === "object" && state !== null && "email" in state ? state.email : "";
  return typeof email === "string" ? email : "";
}

export function ForgotPasswordPage() {
  const { state } = useLocation();
  const [requestReset, { isLoading, error }] = useRequestPasswordResetMutation();
  const [sentTo, setSentTo] = useState<string | null>(null);
  const [sentAgain, setSentAgain] = useState(false);
  const messageRef = useRef<HTMLDivElement>(null);

  const { register, handleSubmit, formState: { errors } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { email: carriedEmail(state) },
  });

  // Acceptable useEffect: focus, not data.
  useEffect(() => {
    if (error) messageRef.current?.focus();
  }, [error]);

  async function send(email: string, again: boolean) {
    setSentAgain(false);
    try {
      await requestReset(email).unwrap();
      setSentTo(email);
      setSentAgain(again);
    } catch {
      // surfaced via error state
    }
  }

  const failure = error ? accountError(error) : null;
  const message = failure && <StatusMessage ref={messageRef} kind={failure.kind}>{failure.text}</StatusMessage>;

  if (sentTo !== null) {
    return (
      <AccountPageLayout
        title="Check your email"
        intro={<>If <strong className="font-medium text-foreground wrap-anywhere">{sentTo}</strong> has an account, a reset link is on its way. It works for 1&nbsp;hour.</>}
        art="line"
      >
        <div className="space-y-3">
          <p className="pb-3 text-muted-foreground">Nothing after a few minutes? Look in your spam folder, or send it again.</p>
          {message}
          {sentAgain && !failure && <StatusMessage kind="success">Sent again.</StatusMessage>}
          <Button variant="outline" loading={isLoading} onClick={() => void send(sentTo, true)} className="min-h-12 w-full text-base font-semibold">
            {isLoading ? "Sending…" : "Send it again"}
          </Button>
          <Button variant="outline" onClick={() => setSentTo(null)} className="min-h-12 w-full text-base font-semibold">Use another email</Button>
        </div>
        <BackToSignIn />
      </AccountPageLayout>
    );
  }

  return (
    <AccountPageLayout title="Reset your password" intro={<>Enter your email and we'll send you a link. It works for 1&nbsp;hour.</>} art="line">
      <form onSubmit={handleSubmit(({ email }) => send(email, false))} noValidate className="space-y-5">
        <AccountField id="email" label="Email" error={errors.email?.message}>
          {(aria) => <Input {...aria} type="email" autoComplete="username" autoFocus placeholder="you@example.com" {...register("email")} />}
        </AccountField>
        {message}
        <Button type="submit" loading={isLoading} className="min-h-12 w-full text-base font-semibold aria-disabled:bg-primary-hover aria-disabled:opacity-100">
          {isLoading ? "Sending…" : "Send reset link"}
        </Button>
      </form>
      <p className="mt-5 text-muted-foreground">Signed up with Google? You don't need a password: use the Google button on the sign&#8209;in page.</p>
      <BackToSignIn />
    </AccountPageLayout>
  );
}
