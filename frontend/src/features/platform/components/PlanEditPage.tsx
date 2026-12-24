import { useEffect, useRef, useState } from "react";
import { useForm, useWatch, type Resolver, type Control, type UseFormRegister, type UseFormSetValue } from "react-hook-form";
import { useNavigate, useParams, useBlocker, Link } from "react-router-dom";
import { toast } from "sonner";
import { AUDIT_ACTIONS, makeReceipt, type ActionReceipt } from "./receipts";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { PAGE_BAR_HEIGHT_VAR, usePublishedHeight } from "@/shared/hooks/usePublishedHeight";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { ArrowLeft, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { ToggleSwitch } from "@/shared/components/ui/toggle-switch";
import {
  AlertDialog,
  AlertDialogContent,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogAction,
  AlertDialogCancel,
} from "@/shared/components/ui/alert-dialog";
import {
  useGetAdminPlansQuery,
  useCreatePlanMutation,
  useUpdatePlanMutation,
  type PlanPriceRequest,
} from "@/features/billing/billingApi";
import { priceFor, type PlanResponse } from "@/features/billing/billing.types";
import { formatCurrency } from "@/shared/utils/formatCurrency";

// Blank input, undefined, or NaN all mean "unlimited" (null) — anything else must be a
// positive integer. Used for the five Plan usage-limit fields below.
const optionalPositiveInt = z.preprocess((v) => {
  if (v === "" || v === undefined || v === null) return null;
  const n = typeof v === "string" ? Number(v) : v;
  return Number.isNaN(n) ? null : n;
}, z.number().int().positive().nullable());

// Same, but 0 is allowed: the SMS allowance (W3), where Free's 0 means "no SMS, email only", and the
// campaign-email allowance (CMP1), where 0 means "no campaign emails".
const optionalNonNegativeInt = z.preprocess((v) => {
  if (v === "" || v === undefined || v === null) return null;
  const n = typeof v === "string" ? Number(v) : v;
  return Number.isNaN(n) ? null : n;
}, z.number().int().min(0).nullable());

// CMP3 (RUN6): the campaign-email allowance has no "unlimited": a plan without a number allows none (fail closed),
// so the editor always sends one. Empty is refused here rather than saved as 0 by surprise.
const requiredNonNegativeInt = z.preprocess((v) => {
  if (v === "" || v === undefined || v === null) return undefined;
  const n = typeof v === "string" ? Number(v) : v;
  return Number.isNaN(n) ? undefined : n;
}, z.number({ message: "Enter a number (0 for none)." }).int().min(0));

const priceSectionSchema = z.object({
  enabled:       z.boolean(),
  price:         z.number().min(0).optional(),
});

const schema = z.object({
  name:                     z.string().min(1, "Name is required").max(100),
  // Admin-facing input only — feeds the suggested-yearly-price helper below. Sent to the
  // API as yearlyDiscountPercent (Math.round(monthsFreeOnYearly / 12 * 100)) so the
  // contract and validators stay unchanged; no owner-facing surface reads it (D7).
  monthsFreeOnYearly:       z.number({ message: "Required" }).min(0).max(11),
  monthly:                  priceSectionSchema,
  yearly:                   priceSectionSchema,
  allowBrandingRemoval:     z.boolean(),
  maxArtists:               optionalPositiveInt,
  maxAppointmentsPerMonth:  optionalPositiveInt,
  // W3: the SMS allowance replaces the retired notifications cap (no longer edited or sent).
  maxSmsPerMonth:           optionalNonNegativeInt,
  // CMP1: campaign emails a month; a campaign larger than what is left is refused whole. CMP3: always a number.
  maxCampaignEmailsPerMonth: requiredNonNegativeInt,
  maxStorageGb:             optionalPositiveInt,
  maxLocations:             optionalPositiveInt,
  allowApiAccess:           z.boolean(),
  prioritySupport:          z.boolean(),
  // CMP2: always sent; the API refuses an update without it.
  allowMarketingCampaigns:  z.boolean(),
}).refine((v) => v.monthly.enabled || v.yearly.enabled, {
  message: "At least one billing interval must be enabled.",
  path: ["monthly"],
}).refine((v) => !v.monthly.enabled || v.monthly.price !== undefined, {
  message: "Price is required when this interval is enabled.",
  path: ["monthly", "price"],
}).refine((v) => !v.yearly.enabled || v.yearly.price !== undefined, {
  message: "Price is required when this interval is enabled.",
  path: ["yearly", "price"],
}).refine((v) => {
  const prices = [v.monthly, v.yearly].filter((s) => s.enabled).map((s) => s.price ?? 0);
  return prices.every((p) => p === 0) || prices.every((p) => p > 0);
}, {
  message: "A plan must be either fully free (both prices = 0) or fully paid (both prices > 0).",
  path: ["monthly", "price"],
});

type FormValues = z.infer<typeof schema>;
type LimitFieldName =
  | "maxArtists" | "maxAppointmentsPerMonth" | "maxSmsPerMonth" | "maxCampaignEmailsPerMonth"
  | "maxStorageGb" | "maxLocations";

const EMPTY_DEFAULTS: FormValues = {
  name:                     "",
  monthsFreeOnYearly:       2,
  monthly:                  { enabled: true, price: undefined },
  yearly:                   { enabled: false, price: undefined },
  allowBrandingRemoval:     false,
  maxArtists:               null,
  maxAppointmentsPerMonth:  null,
  maxSmsPerMonth:           null,
  maxCampaignEmailsPerMonth: 0,
  maxStorageGb:             null,
  maxLocations:             null,
  allowApiAccess:           false,
  prioritySupport:          false,
  allowMarketingCampaigns:  false,
};

function planToFormValues(plan: PlanResponse): FormValues {
  const monthly = priceFor(plan, "Monthly");
  const yearly  = priceFor(plan, "Yearly");
  return {
    name:                     plan.name,
    monthsFreeOnYearly:       Math.round((plan.yearlyDiscountPercent / 100) * 12),
    monthly: {
      enabled:       monthly !== undefined,
      price:         monthly?.price,
    },
    yearly: {
      enabled:       yearly !== undefined,
      price:         yearly?.price,
    },
    allowBrandingRemoval:     plan.allowBrandingRemoval,
    maxArtists:               plan.maxArtists,
    maxAppointmentsPerMonth:  plan.maxAppointmentsPerMonth,
    maxSmsPerMonth:           plan.maxSmsPerMonth ?? null,
    // CMP3: a stored null allows none, so the editor shows it as 0.
    maxCampaignEmailsPerMonth: plan.maxCampaignEmailsPerMonth ?? 0,
    maxStorageGb:             plan.maxStorageGb,
    maxLocations:             plan.maxLocations,
    allowApiAccess:           plan.allowApiAccess,
    prioritySupport:          plan.prioritySupport,
    allowMarketingCampaigns:  plan.allowMarketingCampaigns,
  };
}

function toPrices(values: FormValues): PlanPriceRequest[] {
  const prices: PlanPriceRequest[] = [];
  if (values.monthly.enabled) {
    prices.push({ interval: "Monthly", price: values.monthly.price ?? 0 });
  }
  if (values.yearly.enabled) {
    prices.push({ interval: "Yearly", price: values.yearly.price ?? 0 });
  }
  return prices;
}

// The API returns a single joined FluentValidation message on 422, not a per-field
// payload — so there's nothing to map onto individual RHF fields. Surface it as a
// form-level banner instead of pretending field-level errors exist.
function extractErrorMessage(err: unknown): string {
  if (err && typeof err === "object" && "data" in err) {
    const data = (err as { data?: unknown }).data;
    if (data && typeof data === "object" && "message" in data) {
      const message = (data as { message?: unknown }).message;
      if (typeof message === "string" && message.length > 0) return message;
    }
  }
  return "Something went wrong. Please try again.";
}

interface LimitFieldProps {
  id:       string;
  label:    string;
  name:     LimitFieldName;
  control:  Control<FormValues>;
  register: UseFormRegister<FormValues>;
  setValue: UseFormSetValue<FormValues>;
  error?:   string;
  /** Lowest allowed value; 1 for every limit except the SMS and campaign-email allowances, where 0 is valid. */
  min?:     0 | 1;
  /** CMP3: false for the campaign-email allowance, which has no "Unlimited" (no number = none). */
  allowUnlimited?: boolean;
}

function LimitField({ id, label, name, control, register, setValue, error, min = 1, allowUnlimited = true }: LimitFieldProps) {
  const value = useWatch({ control, name });
  const unlimited = allowUnlimited && (value === null || value === undefined);

  return (
    <div className="space-y-1.5">
      <div className="flex items-center justify-between gap-2">
        <Label htmlFor={id} className="text-xs text-muted-foreground">{label}</Label>
        {allowUnlimited && <label className="flex items-center gap-1.5 text-xs text-muted-foreground cursor-pointer select-none">
          <input
            id={`${id}-unlimited`}
            type="checkbox"
            className="h-3.5 w-3.5 rounded border-input accent-primary"
            checked={unlimited}
            onChange={(e) =>
              setValue(name, e.target.checked ? null : min, { shouldDirty: true, shouldValidate: true })
            }
          />
          Unlimited
        </label>}
      </div>
      <Input id={id} type="number" min={String(min)} disabled={unlimited} {...register(name)} />
      {error && <p className="text-xs text-destructive-text">{error}</p>}
    </div>
  );
}

export function PlanEditPage() {
  const navigate = useNavigate();
  const { planId } = useParams<{ planId?: string }>();
  const isEditMode = Boolean(planId);
  const [submitError, setSubmitError] = useState<string | null>(null);

  const { data: plans, isLoading } = useGetAdminPlansQuery();
  const [createPlan, { isLoading: creating }] = useCreatePlanMutation();
  const [updatePlan, { isLoading: updating }] = useUpdatePlanMutation();
  const saving = creating || updating;

  const plan = isEditMode ? plans?.find((p) => p.id === planId) : undefined;
  const notFound = isEditMode && !isLoading && plans !== undefined && !plan;

  const {
    register, handleSubmit, control, setValue, reset,
    formState: { errors, isDirty },
  } = useForm<FormValues>({
    resolver:      zodResolver(schema) as Resolver<FormValues>,
    defaultValues: EMPTY_DEFAULTS,
  });

  // Load the form once per plan, not on every refetch of the plans list, so a refetch with changed
  // content can't replace an edit in progress (A07a cleanup, finding 2). onSubmit resets after a save.
  const formLoadedFor = useRef<string | null>(null);
  const mobileBar = useRef<HTMLDivElement>(null);
  usePublishedHeight(mobileBar, PAGE_BAR_HEIGHT_VAR, !(isEditMode && isLoading) && !notFound);
  useEffect(() => {
    if (plan && formLoadedFor.current !== plan.id) {
      formLoadedFor.current = plan.id;
      reset(planToFormValues(plan), { keepDirty: false });
    }
  }, [plan, reset]);

  useDocumentMeta({
    title:     isEditMode ? `${plan?.name ?? "Edit plan"} — Platform Admin` : "New plan — Platform Admin",
    canonical: isEditMode && planId ? `/platform/plans/${planId}/edit` : "/platform/plans/new",
  });

  const blocker = useBlocker(
    ({ currentLocation, nextLocation }) => isDirty && currentLocation.pathname !== nextLocation.pathname,
  );

  // Navigating right after reset() in the same event handler would race the blocker:
  // its predicate closure is only refreshed on the next render, so it could still see
  // the pre-reset isDirty=true. Deferring the navigate to an effect guarantees it runs
  // after the reset's re-render has already committed with isDirty=false.
  // D04: the plan list shows the save's receipt, carried in router state, since this page closes on success.
  const [navigateAfterSave, setNavigateAfterSave] = useState<ActionReceipt | null>(null);
  useEffect(() => {
    if (navigateAfterSave) navigate("/platform/plans", { state: { receipt: navigateAfterSave } });
  }, [navigateAfterSave, navigate]);

  const watchedMonthlyEnabled = useWatch({ control, name: "monthly.enabled" });
  const watchedYearlyEnabled  = useWatch({ control, name: "yearly.enabled" });
  const watchedMonthlyPrice   = useWatch({ control, name: "monthly.price" });
  const watchedMonthsFree     = useWatch({ control, name: "monthsFreeOnYearly" });
  const watchedBranding       = useWatch({ control, name: "allowBrandingRemoval" });
  const watchedApiAccess      = useWatch({ control, name: "allowApiAccess" });
  const watchedCampaigns      = useWatch({ control, name: "allowMarketingCampaigns" });

  const paidMonths = watchedMonthsFree !== undefined ? 12 - watchedMonthsFree : null;
  const suggestedYearly =
    watchedMonthlyPrice !== undefined && watchedMonthlyPrice > 0 && paidMonths !== null && paidMonths > 0
      ? watchedMonthlyPrice * paidMonths
      : null;

  async function onSubmit(values: FormValues) {
    setSubmitError(null);
    const payload = {
      name:                     values.name,
      // Sent as a percentage for the (unchanged) API contract, but the admin only ever
      // enters months free (D7) — no owner-facing surface reads this field back.
      yearlyDiscountPercent:    Math.round((values.monthsFreeOnYearly / 12) * 100),
      prices:                   toPrices(values),
      allowBrandingRemoval:     values.allowBrandingRemoval,
      maxArtists:               values.maxArtists,
      maxAppointmentsPerMonth:  values.maxAppointmentsPerMonth,
      maxSmsPerMonth:           values.maxSmsPerMonth,
      maxCampaignEmailsPerMonth: values.maxCampaignEmailsPerMonth,
      maxStorageGb:             values.maxStorageGb,
      maxLocations:             values.maxLocations,
      allowApiAccess:           values.allowApiAccess,
      prioritySupport:          values.prioritySupport,
      allowMarketingCampaigns:  values.allowMarketingCampaigns,
    };

    let savedReceipt: ActionReceipt;
    try {
      if (isEditMode && planId) {
        const saved = await updatePlan({ id: planId, ...payload }).unwrap();
        savedReceipt = makeReceipt(`Plan "${saved.name}" is updated.`, AUDIT_ACTIONS.planUpdated);
      } else {
        const saved = await createPlan(payload).unwrap();
        savedReceipt = makeReceipt(`Plan "${saved.name}" is created.`, AUDIT_ACTIONS.planCreated);
      }
      // Clear dirty state so the unsaved-changes blocker doesn't fire; the actual
      // navigation is deferred to an effect (see navigateAfterSave above).
      reset(values, { keepDirty: false });
      setNavigateAfterSave(savedReceipt);
    } catch (err) {
      setSubmitError(extractErrorMessage(err));
      toast.error(isEditMode ? "Failed to update plan" : "Failed to create plan");
    }
  }

  if (isEditMode && isLoading) {
    return (
      <div className="min-h-page bg-background">
        <div className="max-w-3xl mx-auto px-4 py-8 space-y-4">
          <Skeleton className="h-6 w-40" />
          <Skeleton className="h-40 w-full" />
          <Skeleton className="h-40 w-full" />
        </div>
      </div>
    );
  }

  if (notFound) {
    return (
      <div className="min-h-page bg-background">
        <div className="max-w-3xl mx-auto px-4 py-16 text-center">
          <p className="text-sm text-destructive-text">Plan not found.</p>
          <Link to="/platform/plans" className="text-sm text-link hover:underline mt-2 inline-block">
            ← Back to Plans
          </Link>
        </div>
      </div>
    );
  }

  return (
    <div className="min-h-page bg-background pb-20 page-md:pb-0">
      <header className="flex items-center justify-between gap-4 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="min-w-0">
          <Link
            to="/platform/plans"
            className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground transition-colors mb-1"
          >
            <ArrowLeft className="h-3.5 w-3.5" />
            Plans
          </Link>
          <h1 className="text-base font-semibold truncate">
            {isEditMode ? plan?.name ?? "Edit plan" : "New plan"}
          </h1>
        </div>
        <div className="hidden page-md:flex items-center gap-2 shrink-0">
          <Button type="button" variant="ghost" size="sm" onClick={() => navigate("/platform/plans")}>
            Cancel
          </Button>
          <Button type="submit" form="plan-edit-form" size="sm" disabled={saving} className="gap-1.5">
            {saving && <Loader2 className="h-4 w-4 animate-spin" />}
            Save
          </Button>
        </div>
      </header>

      <main className="max-w-3xl mx-auto px-4 py-6">
        {submitError && (
          <div role="alert" className="mb-4 rounded-md border border-destructive/40 bg-destructive/10 px-4 py-3 text-sm text-destructive-text">
            {submitError}
          </div>
        )}

        <form id="plan-edit-form" onSubmit={handleSubmit(onSubmit)} className="space-y-6">
          <Card>
            <CardHeader>
              <CardTitle className="text-sm">Basic info</CardTitle>
            </CardHeader>
            <CardContent className="grid grid-cols-1 page-md:grid-cols-2 gap-4">
              <div className="space-y-1.5">
                <Label htmlFor="planName">Name</Label>
                <Input id="planName" {...register("name")} aria-invalid={!!errors.name} />
                {errors.name && <p className="text-xs text-destructive-text">{errors.name.message}</p>}
              </div>
              <div className="space-y-1.5">
                <Label htmlFor="monthsFree">Months free on yearly</Label>
                <Input id="monthsFree" type="number" min="0" max="11"
                  {...register("monthsFreeOnYearly", { valueAsNumber: true })} />
                <p className="text-[11px] text-muted-foreground">
                  Feeds the suggested yearly price below — owners see the saving computed
                  from the real prices, not this number.
                </p>
                {errors.monthsFreeOnYearly && (
                  <p className="text-xs text-destructive-text">{errors.monthsFreeOnYearly.message}</p>
                )}
              </div>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle className="text-sm">Pricing</CardTitle>
            </CardHeader>
            <CardContent className="space-y-4">
              <div className="space-y-2">
                <div className="flex items-center gap-2">
                  <ToggleSwitch
                    checked={watchedMonthlyEnabled}
                    onChange={() => setValue("monthly.enabled", !watchedMonthlyEnabled, { shouldDirty: true, shouldValidate: true })}
                    aria-label="Monthly price"
                  />
                  <Label className="font-medium">Monthly price</Label>
                </div>
                {watchedMonthlyEnabled && (
                  <div className="grid grid-cols-1 page-md:grid-cols-2 gap-3 pl-2">
                    <div className="space-y-1.5">
                      <Label htmlFor="monthlyPrice" className="text-xs text-muted-foreground">Monthly price (€)</Label>
                      <Input id="monthlyPrice" type="number" step="0.01" min="0"
                        {...register("monthly.price", { valueAsNumber: true })} />
                      {errors.monthly?.price && <p className="text-xs text-destructive-text">{errors.monthly.price.message}</p>}
                    </div>
                  </div>
                )}
              </div>

              <div className="space-y-2 border-t pt-4">
                <div className="flex items-center gap-2">
                  <ToggleSwitch
                    checked={watchedYearlyEnabled}
                    onChange={() => setValue("yearly.enabled", !watchedYearlyEnabled, { shouldDirty: true, shouldValidate: true })}
                    aria-label="Yearly price"
                  />
                  <Label className="font-medium">Yearly price</Label>
                </div>
                {watchedYearlyEnabled && (
                  <div className="grid grid-cols-1 page-md:grid-cols-2 gap-3 pl-2">
                    <div className="space-y-1.5">
                      <Label htmlFor="yearlyPrice" className="text-xs text-muted-foreground">Yearly price (€)</Label>
                      <Input id="yearlyPrice" type="number" step="0.01" min="0"
                        {...register("yearly.price", { valueAsNumber: true })} />
                      {suggestedYearly !== null && paidMonths !== null && (
                        <p className="text-[11px] text-muted-foreground">
                          {/* No plan (or no .currency) yet when creating a brand-new plan — there is only
                              ever one platform currency (MrrRules.PlatformCurrency), so "EUR" is a safe,
                              always-correct fallback here, not a guess. */}
                          Suggested: {formatCurrency(suggestedYearly, plan?.currency ?? "EUR")} (monthly × {paidMonths})
                        </p>
                      )}
                      {errors.yearly?.price && <p className="text-xs text-destructive-text">{errors.yearly.price.message}</p>}
                    </div>
                  </div>
                )}
                {errors.monthly?.message && (
                  <p className="text-xs text-destructive-text">{errors.monthly.message}</p>
                )}
              </div>
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle className="text-sm">Feature flags</CardTitle>
            </CardHeader>
            <CardContent className="space-y-3">
              <div className="flex items-center gap-2">
                <ToggleSwitch
                  checked={watchedBranding}
                  onChange={() => setValue("allowBrandingRemoval", !watchedBranding, { shouldDirty: true })}
                  aria-label="Allow branding removal"
                />
                <Label>Allow branding removal</Label>
              </div>
              <div className="flex items-center gap-2">
                <ToggleSwitch
                  checked={watchedApiAccess}
                  onChange={() => setValue("allowApiAccess", !watchedApiAccess, { shouldDirty: true })}
                  aria-label="API access & webhooks"
                />
                <Label>API access &amp; webhooks</Label>
              </div>
              <div className="flex items-center gap-2">
                <ToggleSwitch
                  checked={watchedCampaigns}
                  onChange={() => setValue("allowMarketingCampaigns", !watchedCampaigns, { shouldDirty: true })}
                  aria-label="Marketing campaigns"
                />
                <Label>Marketing campaigns</Label>
              </div>
              {/* prioritySupport toggle intentionally hidden — no support-priority routing
                  is implemented, unlike allowApiAccess above (real, enforced feature). */}
            </CardContent>
          </Card>

          <Card>
            <CardHeader>
              <CardTitle className="text-sm">Usage limits</CardTitle>
            </CardHeader>
            <CardContent className="grid grid-cols-1 page-md:grid-cols-2 gap-4">
              <LimitField id="maxArtists" label="Artists" name="maxArtists"
                control={control} register={register} setValue={setValue}
                error={errors.maxArtists?.message} />
              <LimitField id="maxAppointmentsPerMonth" label="Appointments/mo" name="maxAppointmentsPerMonth"
                control={control} register={register} setValue={setValue}
                error={errors.maxAppointmentsPerMonth?.message} />
              <div className="space-y-1.5">
                <LimitField id="maxSmsPerMonth" label="SMS per month" name="maxSmsPerMonth" min={0}
                  control={control} register={register} setValue={setValue}
                  error={errors.maxSmsPerMonth?.message} />
                <p className="text-[11px] text-muted-foreground">
                  0 = no SMS. When used up, messages go by email instead; nothing is blocked.
                </p>
              </div>
              <div className="space-y-1.5">
                <LimitField id="maxCampaignEmailsPerMonth" label="Campaign emails per month"
                  name="maxCampaignEmailsPerMonth" min={0} allowUnlimited={false}
                  control={control} register={register} setValue={setValue}
                  error={errors.maxCampaignEmailsPerMonth?.message} />
                <p className="text-[11px] text-muted-foreground">
                  0 = none; there is no unlimited. A campaign larger than what is left this month is refused whole;
                  nothing is half-sent.
                </p>
              </div>
              <LimitField id="maxStorageGb" label="Storage (GB)" name="maxStorageGb"
                control={control} register={register} setValue={setValue}
                error={errors.maxStorageGb?.message} />
              <div className="space-y-1.5">
                <LimitField id="maxLocations" label="Locations" name="maxLocations"
                  control={control} register={register} setValue={setValue}
                  error={errors.maxLocations?.message} />
                <p className="text-[11px] text-muted-foreground">
                  Not enforced yet — multi-location isn't built.
                </p>
              </div>
            </CardContent>
          </Card>
        </form>
      </main>

      {/* Sticky mobile footer — desktop uses the header actions instead. It sits on top of the cookie notice while that
          shows (--cookie-bar-h, CookieConsentBanner), which otherwise covered Cancel and Save on a phone. The help button
          sits on top of this one (--page-bar-h). */}
      <div ref={mobileBar} className="page-md:hidden fixed bottom-[var(--cookie-bar-h,0px)] inset-x-0 z-10 flex gap-2 border-t bg-background px-4 py-3">
        {/* px-2: at 200% text both still fit beside each other at 320px. */}
        <Button type="button" variant="ghost" className="flex-1 px-2" onClick={() => navigate("/platform/plans")}>
          Cancel
        </Button>
        <Button type="submit" form="plan-edit-form" className="flex-1 gap-1.5 px-2" disabled={saving}>
          {saving && <Loader2 className="h-4 w-4 animate-spin" />}
          Save
        </Button>
      </div>

      {blocker.state === "blocked" && (
        <AlertDialog open onOpenChange={(open) => { if (!open) blocker.reset(); }}>
          <AlertDialogContent>
            <AlertDialogHeader>
              <AlertDialogTitle>Discard unsaved changes?</AlertDialogTitle>
              <AlertDialogDescription>
                You have unsaved changes to this plan. Leaving now will discard them.
              </AlertDialogDescription>
            </AlertDialogHeader>
            <AlertDialogFooter>
              <AlertDialogCancel onClick={() => blocker.reset()}>Keep editing</AlertDialogCancel>
              <AlertDialogAction onClick={() => blocker.proceed()}>Discard changes</AlertDialogAction>
            </AlertDialogFooter>
          </AlertDialogContent>
        </AlertDialog>
      )}
    </div>
  );
}
