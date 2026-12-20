import { useWatch, type Control } from "react-hook-form";
import { Link } from "react-router-dom";
import { OAuthButtons } from "@/shared/components/OAuthButtons";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { PasswordInput } from "@/shared/components/ui/password-input";
import { PasswordStrengthMeter } from "@/shared/components/ui/PasswordStrengthMeter";
import { RegisterErrorSummary } from "./RegisterErrorSummary";
import { RegisterField } from "./RegisterField";
import { REGISTER_COPY } from "./registerCopy";
import type { AccountValues } from "./registerSchemas";
import type { StudioSignUp } from "./useStudioSignUp";

/** Step 1 of the studio sign-up: how the owner signs in. Nothing is sent from here. */
export function StudioAccountStep({ signUp }: { signUp: StudioSignUp }) {
  const { account, oauth } = signUp;
  const { register, control, formState: { errors } } = account;

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        void signUp.next();
      }}
      noValidate
      className="space-y-4"
    >
      <RegisterErrorSummary summary={signUp.summary} onFix={signUp.fix} />

      <RegisterField id="email" label="Email" help={REGISTER_COPY.emailHelp} error={errors.email?.message}>
        {(aria) => (
          <Input
            {...aria}
            type="email"
            autoComplete="email"
            placeholder="e.g. ana@yourstudio.al"
            readOnly={oauth !== null}
            className={oauth !== null ? "bg-muted/40 cursor-default" : ""}
            {...register("email")}
          />
        )}
      </RegisterField>

      {oauth === null ? (
        <>
          <RegisterField id="password" label="Password" error={errors.password?.message}>
            {(aria) => <PasswordInput {...aria} autoComplete="new-password" {...register("password")} />}
          </RegisterField>
          <AccountPasswordStrength control={control} />
          <RegisterField id="confirmPassword" label="Confirm password" error={errors.confirmPassword?.message}>
            {(aria) => <PasswordInput {...aria} autoComplete="new-password" {...register("confirmPassword")} />}
          </RegisterField>
        </>
      ) : (
        <div className="flex items-center justify-between gap-3 rounded-md border border-rule bg-muted/30 px-3 py-2">
          <p className="text-xs text-muted-foreground">
            Signing in with {oauth.provider === "google" ? "Google" : "Apple"}
          </p>
          <button
            type="button"
            onClick={signUp.forgetOAuth}
            className="text-xs text-muted-foreground underline underline-offset-2 hover:text-foreground"
          >
            Change
          </button>
        </div>
      )}

      <Button type="submit" className="h-auto min-h-11 w-full whitespace-normal">{REGISTER_COPY.next}</Button>

      {oauth === null && <OAuthButtons onToken={signUp.chooseOAuth} />}

      <p className="text-center text-xs text-muted-foreground">
        By registering your studio you agree to our{" "}
        <Link to="/terms" className="underline underline-offset-2 hover:text-foreground">Terms of Service</Link>{" "}
        and{" "}
        <Link to="/privacy" className="underline underline-offset-2 hover:text-foreground">Privacy Policy</Link>.
      </p>
    </form>
  );
}

/** Watches the passwords itself, so a keystroke re-renders this line and not the page. */
function AccountPasswordStrength({ control }: { control: Control<AccountValues> }) {
  const [password, confirmPassword] = useWatch({ control, name: ["password", "confirmPassword"] });
  return password !== "" || confirmPassword !== "" ? <PasswordStrengthMeter password={password} /> : null;
}
