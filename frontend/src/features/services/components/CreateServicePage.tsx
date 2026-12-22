import { useNavigate } from "react-router-dom";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { toast } from "sonner";
import { ArrowLeft, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { MoneyInput, hasAtMostCurrencyMinorUnits, tooManyDecimalsMessage } from "@/shared/components/ui/money-input";
import { Label } from "@/shared/components/ui/label";
import { Textarea } from "@/shared/components/ui/textarea";
import { cn } from "@/shared/utils/cn";
import { currencyLabel } from "@/shared/utils/formatCurrency";
import { useStudioCurrency } from "@/shared/hooks/useStudioCurrency";
import { useCreateServiceMutation } from "../servicesApi";
import type { CreateServiceRequest } from "../service.types";
import { ServiceRequirementsFieldset } from "./ServiceRequirementsFieldset";

const createSchema = z.object({
  name:            z.string().min(1, "Name is required").max(100, "Max 100 characters"),
  description:     z.string().max(2000, "Max 2000 characters").nullable(),
  durationMinutes: z.number({ error: "Duration is required" }).int().min(5, "Must be at least 5 minutes").max(600, "Must be 600 minutes or less"),
  price:           z.number().min(0, "Must be 0 or greater").nullable(),
  depositAmount:   z.number().min(0, "Must be 0 or greater").nullable(),
  isActive:        z.boolean(),
  requiresConsentForm:    z.boolean(),
  requiresIntakeForm:     z.boolean(),
  requiresReferenceImage: z.boolean(),
  requiresDepositPaid:    z.boolean(),
});

type CreateFormValues = z.infer<typeof createSchema>;

export function CreateServicePage() {
  const navigate = useNavigate();
  const [createService, { isLoading }] = useCreateServiceMutation();

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = useForm<CreateFormValues>({
    resolver: zodResolver(createSchema),
    defaultValues: {
      description: null,
      durationMinutes: 60,
      price: null,
      depositAmount: null,
      isActive: true,
      requiresConsentForm: false,
      requiresIntakeForm: false,
      requiresReferenceImage: false,
      requiresDepositPaid: false,
    },
  });
  const { currency } = useStudioCurrency();

  async function onSubmit(values: CreateFormValues) {
    if (currency) {
      if (values.price != null && !hasAtMostCurrencyMinorUnits(values.price, currency)) {
        setError("price", { message: tooManyDecimalsMessage(currency) });
        return;
      }
      if (values.depositAmount != null && !hasAtMostCurrencyMinorUnits(values.depositAmount, currency)) {
        setError("depositAmount", { message: tooManyDecimalsMessage(currency) });
        return;
      }
    }
    const body: CreateServiceRequest = {
      name:            values.name,
      description:     values.description || null,
      durationMinutes: values.durationMinutes,
      price:           values.price,
      depositAmount:   values.depositAmount,
      isActive:        values.isActive,
      requiresConsentForm:    values.requiresConsentForm,
      requiresIntakeForm:     values.requiresIntakeForm,
      requiresReferenceImage: values.requiresReferenceImage,
      requiresDepositPaid:    values.requiresDepositPaid,
    };
    const result = await createService(body);
    if ("data" in result) {
      toast.success("Service created.");
      navigate(`/services/${result.data!.id}`);
    } else {
      toast.error("Failed to create service.");
    }
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate("/services")}
          className="gap-1.5"
          disabled={isLoading}
        >
          <ArrowLeft className="h-4 w-4" />
          Services
        </Button>
      </header>

      <main className="max-w-lg mx-auto px-4 py-8">
        <form onSubmit={handleSubmit(onSubmit)} className="space-y-5">
          <h2 className="text-base font-semibold">New Service</h2>

          <div className="space-y-1.5">
            <Label htmlFor="name">Service name</Label>
            <Input
              id="name"
              placeholder="e.g. New Tattoo Session"
              {...register("name")}
              className={cn(errors.name && "border-destructive-text")}
            />
            {errors.name && (
              <p className="text-xs text-destructive-text">{errors.name.message}</p>
            )}
          </div>

          <div className="space-y-1.5">
            <Label htmlFor="description">Description (optional)</Label>
            <Textarea
              id="description"
              placeholder="What's included in this service"
              {...register("description")}
              className={cn(errors.description && "border-destructive-text")}
            />
            {errors.description && (
              <p className="text-xs text-destructive-text">{errors.description.message}</p>
            )}
          </div>

          <div className="space-y-1.5">
            <Label htmlFor="durationMinutes">Duration (minutes)</Label>
            <Input
              id="durationMinutes"
              type="number"
              step="1"
              {...register("durationMinutes", { valueAsNumber: true })}
              className={cn(errors.durationMinutes && "border-destructive-text")}
            />
            {errors.durationMinutes && (
              <p className="text-xs text-destructive-text">{errors.durationMinutes.message}</p>
            )}
            <p className="text-xs text-muted-foreground">
              A client who picks this service gets this duration automatically — they won't be
              able to change it.
            </p>
          </div>

          <div className="space-y-1.5">
            <Label htmlFor="price">
              Starting price{currency ? ` (${currencyLabel(currency)}, optional)` : " (optional)"}
            </Label>
            {currency ? (
              <MoneyInput
                id="price"
                currency={currency}
                placeholder="Shown to clients — not charged automatically"
                {...register("price", {
                  setValueAs: (v) => (v === "" || v === null || v === undefined ? null : Number(v)),
                })}
                className={cn(errors.price && "border-destructive-text")}
              />
            ) : (
              <Input
                id="price"
                type="number"
                step="0.01"
                min="0"
                placeholder="Shown to clients — not charged automatically"
                {...register("price", {
                  setValueAs: (v) => (v === "" || v === null || v === undefined ? null : Number(v)),
                })}
                className={cn(errors.price && "border-destructive-text")}
              />
            )}
            {errors.price && (
              <p className="text-xs text-destructive-text">{errors.price.message}</p>
            )}
          </div>

          <div className="space-y-1.5">
            <Label htmlFor="depositAmount">
              Deposit{currency ? ` (${currencyLabel(currency)}, optional)` : " (optional)"}
            </Label>
            {currency ? (
              <MoneyInput
                id="depositAmount"
                currency={currency}
                placeholder="Leave blank to use the studio's default deposit rule"
                {...register("depositAmount", {
                  setValueAs: (v) => (v === "" || v === null || v === undefined ? null : Number(v)),
                })}
                className={cn(errors.depositAmount && "border-destructive-text")}
              />
            ) : (
              <Input
                id="depositAmount"
                type="number"
                step="0.01"
                min="0"
                placeholder="Leave blank to use the studio's default deposit rule"
                {...register("depositAmount", {
                  setValueAs: (v) => (v === "" || v === null || v === undefined ? null : Number(v)),
                })}
                className={cn(errors.depositAmount && "border-destructive-text")}
              />
            )}
            {errors.depositAmount && (
              <p className="text-xs text-destructive-text">{errors.depositAmount.message}</p>
            )}
            <p className="text-xs text-muted-foreground">
              When set, this replaces the studio's deposit rule entirely for bookings that pick
              this service.
            </p>
          </div>

          <label className="flex items-center gap-2 cursor-pointer">
            <input
              type="checkbox"
              id="isActive"
              {...register("isActive")}
              className="h-4 w-4 rounded border-input accent-primary"
            />
            <span className="text-sm">Active</span>
          </label>

          <ServiceRequirementsFieldset register={register} idPrefix="create" />

          <Button type="submit" className="w-full" disabled={isLoading}>
            {isLoading ? (
              <>
                <Loader2 className="h-4 w-4 animate-spin" />
                Creating…
              </>
            ) : (
              "Create Service"
            )}
          </Button>
        </form>
      </main>
    </div>
  );
}
