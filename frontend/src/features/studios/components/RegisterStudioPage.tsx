import { Check } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { Link, useNavigate, useSearchParams } from "react-router-dom";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { getRoleRedirectPath } from "@/app/router";
import { setPendingReferralCode } from "@/features/auth/authSlice";
import { BrandMark } from "@/features/public/components/PublicPageHeader";
import { useGetVisitorGeoQuery } from "@/features/public/publicApi";
import { SiteFooter } from "@/shared/components/SiteFooter";
import { Card, CardContent } from "@/shared/components/ui/card";
import { cn } from "@/shared/utils/cn";
import { ReferralSignupNotice } from "./ReferralSignupNotice";
import { REGISTER_COPY } from "./register/registerCopy";
import { readRegisterDraft, useSaveRegisterDraft, watchValuesOf } from "./register/registerDraft";
import { SoloSignUpForm } from "./register/SoloSignUpForm";
import { StudioAccountStep } from "./register/StudioAccountStep";
import { StudioDetailsStep } from "./register/StudioDetailsStep";
import { useSoloSignUp } from "./register/useSoloSignUp";
import { useStudioSignUp } from "./register/useStudioSignUp";

type Mode = "studio" | "solo";

/** Studio sign-up (two steps: the account, then the studio) and the independent artist's one-step sign-up. */
export function RegisterStudioPage() {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const existingRole = useAppSelector((s) => s.auth.role);
  const pendingReferralCode = useAppSelector((s) => s.auth.pendingReferralCode);
  const [searchParams] = useSearchParams();
  const { data: visitorGeo } = useGetVisitorGeoQuery();

  const [draft] = useState(readRegisterDraft);
  const [mode, setMode] = useState<Mode>(draft?.mode ?? "studio");

  // Both forms live here, not in the step they show, so switching the mode or the step keeps what was typed.
  const forget = useRef<() => void>(() => {});
  const forgetDraft = () => forget.current();
  const studioSignUp = useStudioSignUp({ draft, visitorGeo, forgetDraft });
  const soloSignUp = useSoloSignUp({ draft, visitorGeo, forgetDraft });
  const stopSaving = useSaveRegisterDraft(
    () => ({ mode, ...studioSignUp.draftOf(), solo: soloSignUp.draftOf() }),
    [watchValuesOf(studioSignUp.account), watchValuesOf(studioSignUp.studio), watchValuesOf(soloSignUp.form)],
  );
  useEffect(() => {
    forget.current = stopSaving;
  });

  useEffect(() => {
    if (existingRole) navigate(getRoleRedirectPath(existingRole), { replace: true });
  }, [existingRole, navigate]);

  useEffect(() => {
    const ref = searchParams.get("ref");
    if (ref) dispatch(setPendingReferralCode(ref));
  }, [searchParams, dispatch]);

  const { step } = studioSignUp;

  return (
    <div className="flex min-h-screen flex-col bg-background text-foreground">
      <RegisterHeader />

      {/* The page's side padding is px, not rem, so at 200% text it does not double and squeeze the form on a 320px phone. */}
      <main className="mx-auto w-full max-w-[35rem] flex-1 space-y-6 px-[16px] py-8">
        {mode === "studio" && <SignUpProgress step={step} />}

        <div className="space-y-3">
          <h1 className="text-3xl font-semibold leading-tight tracking-[-0.01em] [overflow-wrap:anywhere]">
            {mode === "studio" ? "Register your studio" : "Register as an independent artist"}
          </h1>
          <ul className="flex flex-wrap gap-x-5 gap-y-1 text-sm text-muted-foreground">
            {REGISTER_COPY.promises[mode].map((promise) => (
              <li key={promise} className="flex items-center gap-1.5">
                <Check className="h-4 w-4 shrink-0 text-success-text" aria-hidden="true" />
                {promise}
              </li>
            ))}
          </ul>
        </div>

        {mode === "studio" && pendingReferralCode && <ReferralSignupNotice />}

        {!(mode === "studio" && step === 2) && <ModeChoice mode={mode} onChange={setMode} />}

        <Card className="border-rule">
          <CardContent className="p-[16px] sm:p-[24px]">
            {mode === "solo" && <SoloSignUpForm signUp={soloSignUp} />}
            {mode === "studio" && step === 1 && <StudioAccountStep signUp={studioSignUp} />}
            {mode === "studio" && step === 2 && <StudioDetailsStep signUp={studioSignUp} />}
          </CardContent>
        </Card>

        <p className="text-center text-sm text-muted-foreground">
          Already have an account?{" "}
          <Link to="/login" className="underline underline-offset-4 hover:text-link">
            Sign in
          </Link>
        </p>
      </main>

      <SiteFooter />
    </div>
  );
}

/** GuestAuthHeader for the ink page: that one's logo follows the device's colour scheme, and this page is always dark,
 *  so on a device set to light its dark logo would disappear into the ground. */
function RegisterHeader() {
  return (
    <header className="sticky top-0 z-20 border-b border-rule bg-background/95 backdrop-blur-sm" aria-label="Site header">
      <div className="flex items-center justify-between px-4 py-2.5">
        <BrandMark surface="dark" />
        <Link
          to="/discover"
          className="rounded-md px-3 py-2 text-xs text-muted-foreground transition-colors hover:bg-muted/40 hover:text-foreground"
        >
          Discover
        </Link>
      </div>
    </header>
  );
}

function SignUpProgress({ step }: { step: 1 | 2 }) {
  return (
    <nav aria-label="Sign-up steps">
      <p className="sr-only">{REGISTER_COPY.stepOf(step)}</p>
      <ol className="grid grid-cols-2 gap-3 text-sm">
        {REGISTER_COPY.steps.map((label, index) => {
          const position = index + 1;
          const reached = position <= step;
          return (
            <li
              key={label}
              aria-current={position === step ? "step" : undefined}
              className={cn("space-y-2", position === step ? "font-medium text-foreground" : "text-muted-foreground")}
            >
              <span aria-hidden="true" className={cn("block h-1 rounded-full", reached ? "bg-foreground" : "bg-border")} />
              <span className="flex items-center gap-1.5">
                {position < step && <Check className="h-4 w-4 shrink-0 text-success-text" aria-hidden="true" />}
                {label}
              </span>
            </li>
          );
        })}
      </ol>
    </nav>
  );
}

function ModeChoice({ mode, onChange }: { mode: Mode; onChange: (mode: Mode) => void }) {
  return (
    <fieldset data-testid="register-mode">
      <legend className="mb-2 text-sm font-medium">{REGISTER_COPY.mode.legend}</legend>
      {/* Two columns while each gets 12rem, else one. */}
      <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,12rem),1fr))] gap-3">
        {(["studio", "solo"] as const).map((option) => (
          <label
            key={option}
            className={cn(
              "flex cursor-pointer items-start gap-3 rounded-md border-2 p-3",
              mode === option ? "border-foreground" : "border-border hover:border-muted-foreground",
            )}
          >
            <input
              type="radio"
              name="register-mode"
              value={option}
              checked={mode === option}
              onChange={() => onChange(option)}
              aria-describedby={`register-mode-${option}`}
              aria-labelledby={`register-mode-${option}-title`}
              className="mt-1 h-4 w-4 shrink-0 accent-primary focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 ring-offset-background"
            />
            <span className="min-w-0 text-sm">
              <span id={`register-mode-${option}-title`} className="block font-medium">{REGISTER_COPY.mode[option].title}</span>
              <span id={`register-mode-${option}`} className="block text-muted-foreground">{REGISTER_COPY.mode[option].text}</span>
            </span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}
