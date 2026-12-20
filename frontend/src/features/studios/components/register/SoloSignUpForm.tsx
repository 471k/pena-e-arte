import { Loader2 } from "lucide-react";
import { useState } from "react";
import { useWatch, type Control } from "react-hook-form";
import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { CountrySelectItems } from "@/shared/components/ui/country-select-items";
import { CurrencySelect } from "@/shared/components/ui/currency-select";
import { Input } from "@/shared/components/ui/input";
import { PasswordInput } from "@/shared/components/ui/password-input";
import { PasswordStrengthMeter } from "@/shared/components/ui/PasswordStrengthMeter";
import { Select, SelectContent, SelectTrigger, SelectValue } from "@/shared/components/ui/select";
import { RegisterErrorSummary } from "./RegisterErrorSummary";
import { RegisterField } from "./RegisterField";
import type { SoloValues } from "./registerSchemas";
import type { SoloSignUp } from "./useSoloSignUp";

const TWO_COLUMNS = "grid grid-cols-[repeat(auto-fit,minmax(min(100%,9rem),1fr))] gap-4";

/** The independent artist's sign-up: one step, on the Free plan. */
export function SoloSignUpForm({ signUp }: { signUp: SoloSignUp }) {
  const { form, edited, countryCode } = signUp;
  const { register, control, setValue, formState: { errors, isSubmitting } } = form;
  const currency = useWatch({ control, name: "currency" });
  const [currencyExpanded, setCurrencyExpanded] = useState(false);

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        void signUp.submit();
      }}
      noValidate
      className="space-y-4"
    >
      <RegisterErrorSummary summary={signUp.summary} />

      <div className={TWO_COLUMNS}>
        <RegisterField id="solo-firstName" label="First name" error={errors.firstName?.message}>
          {(aria) => <Input {...aria} autoComplete="given-name" {...register("firstName")} />}
        </RegisterField>
        <RegisterField id="solo-lastName" label="Last name" error={errors.lastName?.message}>
          {(aria) => <Input {...aria} autoComplete="family-name" {...register("lastName")} />}
        </RegisterField>
      </div>

      <RegisterField id="solo-email" label="Email" error={errors.email?.message}>
        {(aria) => (
          <Input {...aria} type="email" autoComplete="email" placeholder="you@example.com" {...register("email")} />
        )}
      </RegisterField>

      <RegisterField id="solo-password" label="Password" error={errors.password?.message}>
        {(aria) => <PasswordInput {...aria} autoComplete="new-password" {...register("password")} />}
      </RegisterField>
      <SoloPasswordStrength control={control} />

      <RegisterField id="solo-confirmPassword" label="Confirm password" error={errors.confirmPassword?.message}>
        {(aria) => <PasswordInput {...aria} autoComplete="new-password" {...register("confirmPassword")} />}
      </RegisterField>

      <div className="space-y-1.5">
        <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
          <p className="text-xs text-muted-foreground">
            Prices and payments will be in <strong>{currency || "…"}</strong>
            {signUp.currencyLoading && " (checking your country's currency…)"}
          </p>
          {!currencyExpanded && (
            <button
              type="button"
              onClick={() => setCurrencyExpanded(true)}
              className="shrink-0 text-xs text-muted-foreground underline underline-offset-2 hover:text-foreground"
            >
              Change currency
            </button>
          )}
        </div>
        {currencyExpanded && (
          <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,11rem),1fr))] gap-4">
            <RegisterField id="solo-country" label="Country" error={errors.countryCode?.message}>
              {(aria) => (
                <Select
                  value={countryCode}
                  autoComplete="country-name"
                  onValueChange={(code) => {
                    // Radix's hidden native <select> can report "" once while its value is being set: never a pick.
                    if (!code) return;
                    edited.current.country = true;
                    setValue("countryCode", code);
                  }}
                >
                  <SelectTrigger {...aria}>
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent className="max-h-72" showScrollbar>
                    <CountrySelectItems />
                  </SelectContent>
                </Select>
              )}
            </RegisterField>
            <RegisterField id="solo-currency" label="Currency" error={errors.currency?.message}>
              {(aria) => (
                <CurrencySelect
                  {...aria}
                  className="text-left"
                  value={currency || null}
                  onChange={(code) => {
                    if (!code) return; // the hidden <select>, as above
                    edited.current.currency = true;
                    setValue("currency", code);
                  }}
                />
              )}
            </RegisterField>
          </div>
        )}
      </div>

      <p className="text-xs text-muted-foreground">
        You'll be able to take bookings right away. Add your studio's business details, or make it visible on the map,
        any time from Settings.
      </p>

      <Button type="submit" className="h-auto min-h-11 w-full whitespace-normal" disabled={isSubmitting}>
        {isSubmitting && <Loader2 className="mr-2 h-4 w-4 animate-spin" aria-hidden="true" />}
        Create my account
      </Button>

      <p className="text-center text-xs text-muted-foreground">
        By registering you agree to our{" "}
        <Link to="/terms" className="underline underline-offset-2 hover:text-foreground">Terms of Service</Link>{" "}
        and{" "}
        <Link to="/privacy" className="underline underline-offset-2 hover:text-foreground">Privacy Policy</Link>.
      </p>
    </form>
  );
}

/** Watches the password itself, so a keystroke re-renders this line and not the page. */
function SoloPasswordStrength({ control }: { control: Control<SoloValues> }) {
  const password = useWatch({ control, name: "password" });
  return password !== "" ? <PasswordStrengthMeter password={password} /> : null;
}
