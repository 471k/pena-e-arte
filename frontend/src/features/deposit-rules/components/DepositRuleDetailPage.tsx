import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { toast } from "sonner";
import {
  ArrowLeft,
  Calendar,
  DollarSign,
  Loader2,
  Pencil,
  Percent,
  Trash2,
} from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Input } from "@/shared/components/ui/input";
import { MoneyInput, hasAtMostCurrencyMinorUnits, tooManyDecimalsMessage } from "@/shared/components/ui/money-input";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import { currencyLabel } from "@/shared/utils/formatCurrency";
import { useStudioCurrency } from "@/shared/hooks/useStudioCurrency";
import { formatNoticeWindow } from "@/shared/utils/noticeWindow";
import { usePermission } from "@/shared/hooks/usePermission";
import { Role } from "@/shared/types/roles";
import {
  useGetDepositRuleByIdQuery,
  useGetDepositRuleDefaultsQuery,
  useUpdateDepositRuleMutation,
  useDeleteDepositRuleMutation,
} from "../depositRulesApi";
import type { UpdateDepositRuleRequest } from "../depositRule.types";
import { Money } from "@/shared/components/Money";
import type { ReactNode } from "react";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";

const editSchema = z
  .object({
    name:                      z.string().min(1, "Name is required").max(100, "Max 100 characters"),
    depositType:               z.enum(["fixed", "percent"]),
    amount:                    z.number({ error: "Amount is required" }).positive("Must be greater than 0"),
    isActive:                  z.boolean(),
    cancellationWindowHours:   z.number().positive("Must be greater than 0").nullable(),
    refundPercentOnLateCancel: z.number().min(0, "Must be between 0 and 100").max(100, "Must be between 0 and 100"),
  })
  .superRefine((data, ctx) => {
    if (data.depositType === "percent" && data.amount > 100) {
      ctx.addIssue({ code: z.ZodIssueCode.custom, message: "Must be between 0.01 and 100", path: ["amount"] });
    }
  });

type EditFormValues = z.infer<typeof editSchema>;

function formatDate(iso: string): string {
  return new Date(iso).toLocaleDateString("en-GB", {
    day: "numeric", month: "short", year: "numeric",
  });
}

function formatAmount(amountFixed: number | null, amountPercent: number | null, currency: string | undefined): ReactNode {
  if (amountFixed !== null) {
    return currency ? <Money amount={amountFixed} currency={currency} /> : String(amountFixed);
  }
  return `${amountPercent}%`;
}

export function DepositRuleDetailPage() {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const canManage = usePermission(Role.Owner);
  const { currency } = useStudioCurrency();

  const { data: rule, isLoading, isError } = useGetDepositRuleByIdQuery(id!);
  const { data: defaults } = useGetDepositRuleDefaultsQuery();
  const defaultWindowHours = defaults?.cancellationWindowHours;
  const [updateRule, { isLoading: isSaving }] = useUpdateDepositRuleMutation();
  const [deleteRule, { isLoading: isDeleting }] = useDeleteDepositRuleMutation();

  const [mode, setMode] = useState<"view" | "edit" | "confirm-delete">("view");

  const {
    register,
    handleSubmit,
    watch,
    setError,
    formState: { errors },
    reset,
  } = useForm<EditFormValues>({ resolver: zodResolver(editSchema) });

  const depositType = watch("depositType");

  function startEdit() {
    if (!rule) return;
    reset({
      name:                      rule.name,
      depositType:               rule.amountFixed !== null ? "fixed" : "percent",
      amount:                    (rule.amountFixed ?? rule.amountPercent) as number,
      isActive:                  rule.isActive,
      cancellationWindowHours:   rule.cancellationWindowHours,
      refundPercentOnLateCancel: rule.refundPercentOnLateCancel,
    });
    setMode("edit");
  }

  async function onSave(values: EditFormValues) {
    if (!id) return;
    if (
      values.depositType === "fixed" && currency &&
      !hasAtMostCurrencyMinorUnits(values.amount, currency)
    ) {
      setError("amount", { message: tooManyDecimalsMessage(currency) });
      return;
    }
    const body: UpdateDepositRuleRequest = {
      name:                      values.name,
      amountFixed:               values.depositType === "fixed"   ? values.amount : null,
      amountPercent:             values.depositType === "percent" ? values.amount : null,
      isActive:                  values.isActive,
      cancellationWindowHours:   values.cancellationWindowHours,
      refundPercentOnLateCancel: values.refundPercentOnLateCancel,
    };
    const result = await updateRule({ id, body });
    if ("data" in result) {
      toast.success("Deposit rule updated.");
      setMode("view");
    } else {
      toast.error("Failed to update deposit rule.");
    }
  }

  async function onDelete() {
    if (!id) return;
    const result = await deleteRule(id);
    if ("error" in result) {
      toast.error("Failed to delete deposit rule.");
      return;
    }
    navigate("/deposit-rules");
  }

  if (isLoading) {
    return (
      <div className="min-h-page bg-background" aria-label="Loading deposit rule">
        <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
          <Skeleton className="h-8 w-32" />
        </header>
        <main className="max-w-lg mx-auto px-4 py-8 space-y-4">
          {Array.from({ length: 4 }).map((_, i) => (
            <div key={i} className="space-y-1.5">
              <Skeleton className="h-4 w-24" />
              <Skeleton className="h-10 w-full rounded-md" />
            </div>
          ))}
        </main>
      </div>
    );
  }

  if (isError || !rule) {
    return (
      <div className="min-h-page bg-background flex flex-col items-center justify-center gap-4">
        <p className="text-sm text-destructive-text">Deposit rule not found.</p>
        <Button variant="ghost" size="sm" onClick={() => navigate("/deposit-rules")}>
          <ArrowLeft className="h-4 w-4 mr-1" />
          Back to Deposit Rules
        </Button>
      </div>
    );
  }

  const isFixed = rule.amountFixed !== null;

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate("/deposit-rules")}
          className="gap-1.5"
        >
          <ArrowLeft className="h-4 w-4" />
          Deposit Rules
        </Button>

        {canManage && mode === "view" && (
          <div className="flex items-center gap-2">
            <SubscriptionGatedButton variant="outline" size="sm" onClick={startEdit} className="gap-1.5">
              <Pencil className="h-3.5 w-3.5" />
              Edit
            </SubscriptionGatedButton>
            <SubscriptionGatedButton
              variant="outline"
              size="sm"
              onClick={() => setMode("confirm-delete")}
              className="gap-1.5 text-destructive-text hover:text-destructive-text"
            >
              <Trash2 className="h-3.5 w-3.5" />
              Delete
            </SubscriptionGatedButton>
          </div>
        )}

        {mode === "edit" && (
          <Button variant="ghost" size="sm" onClick={() => setMode("view")} disabled={isSaving}>
            Cancel
          </Button>
        )}
      </header>

      <main className="max-w-lg mx-auto px-4 py-8 space-y-6">
        {mode === "view" && (
          <>
            <div className="flex items-center gap-4">
              <div className={cn(
                "flex h-14 w-14 shrink-0 items-center justify-center rounded-full",
                isFixed ? "bg-blue-500/10 text-blue-600" : "bg-purple-500/10 text-purple-600",
              )}>
                {isFixed ? <DollarSign className="h-6 w-6" /> : <Percent className="h-6 w-6" />}
              </div>
              <div className="space-y-1.5">
                <h1 className="text-lg font-semibold leading-tight">{rule.name}</h1>
                <span className={cn(
                  "text-xs px-2 py-0.5 rounded-full font-medium",
                  rule.isActive ? "bg-green-500/10 text-green-800 dark:text-green-400" : "bg-muted text-muted-foreground",
                )}>
                  {rule.isActive ? "Active" : "Inactive"}
                </span>
              </div>
            </div>

            <Card>
              <CardContent className="p-4 space-y-3">
                <div className="flex items-center gap-2 text-sm">
                  {isFixed
                    ? <DollarSign className="h-4 w-4 shrink-0 text-muted-foreground" />
                    : <Percent    className="h-4 w-4 shrink-0 text-muted-foreground" />
                  }
                  <span>
                    {isFixed ? "Fixed" : "Percentage"} · {formatAmount(rule.amountFixed, rule.amountPercent, currency)}
                  </span>
                </div>
                <div className="text-xs text-muted-foreground pt-1 border-t space-y-1">
                  <p>
                    Cancellation notice:{" "}
                    {rule.cancellationWindowHours !== null
                      ? formatNoticeWindow(rule.cancellationWindowHours)
                      : defaultWindowHours !== undefined
                        ? `${formatNoticeWindow(defaultWindowHours)} (platform default)`
                        : "platform default"}
                  </p>
                  <p>
                    Late cancellation refund: {rule.refundPercentOnLateCancel}%
                  </p>
                </div>
                <div className="flex items-center gap-2 text-xs text-muted-foreground pt-1 border-t">
                  <Calendar className="h-3.5 w-3.5 shrink-0" />
                  <span>Created {formatDate(rule.createdAt)}</span>
                </div>
              </CardContent>
            </Card>

            {canManage && (
              <p className="text-xs text-muted-foreground text-center">
                Last updated {formatDate(rule.updatedAt)}
              </p>
            )}
          </>
        )}

        {mode === "edit" && (
          <form onSubmit={handleSubmit(onSave)} className="space-y-5">
            <h2 className="text-base font-semibold">Edit Deposit Rule</h2>

            <div className="space-y-1.5">
              <Label htmlFor="edit-name">Rule name</Label>
              <Input
                id="edit-name"
                {...register("name")}
                className={cn(errors.name && "border-destructive-text")}
              />
              {errors.name && (
                <p className="text-xs text-destructive-text">{errors.name.message}</p>
              )}
            </div>

            <div className="space-y-1.5">
              <Label>Deposit type</Label>
              <div className="flex gap-4">
                <label className="flex items-center gap-1.5 cursor-pointer text-sm">
                  <input type="radio" value="fixed" {...register("depositType")} className="accent-primary" />
                  Fixed amount
                </label>
                <label className="flex items-center gap-1.5 cursor-pointer text-sm">
                  <input type="radio" value="percent" {...register("depositType")} className="accent-primary" />
                  Percentage
                </label>
              </div>
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="edit-amount">
                {depositType === "fixed"
                  ? `Amount${currency ? ` (${currencyLabel(currency)})` : ""}`
                  : "Percentage (%)"}
              </Label>
              {depositType === "fixed" && currency ? (
                <MoneyInput
                  id="edit-amount"
                  currency={currency}
                  {...register("amount", { valueAsNumber: true })}
                  className={cn(errors.amount && "border-destructive-text")}
                />
              ) : (
                <Input
                  id="edit-amount"
                  type="number"
                  step="0.01"
                  min="0.01"
                  {...register("amount", { valueAsNumber: true })}
                  className={cn(errors.amount && "border-destructive-text")}
                />
              )}
              {errors.amount && (
                <p className="text-xs text-destructive-text">{errors.amount.message}</p>
              )}
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="edit-cancellationWindowHours">Cancellation notice window (hours)</Label>
              <Input
                id="edit-cancellationWindowHours"
                type="number"
                step="1"
                min="1"
                placeholder={defaultWindowHours !== undefined ? `${defaultWindowHours} (platform default)` : "Platform default"}
                {...register("cancellationWindowHours", {
                  setValueAs: (v) => (v === "" || v === null || v === undefined ? null : Number(v)),
                })}
                className={cn(errors.cancellationWindowHours && "border-destructive-text")}
              />
              {errors.cancellationWindowHours && (
                <p className="text-xs text-destructive-text">{errors.cancellationWindowHours.message}</p>
              )}
              <p className="text-xs text-muted-foreground">
                How much notice a client must give to cancel without forfeiting their deposit.
                Leave blank to use the platform default
                {defaultWindowHours !== undefined && ` (${formatNoticeWindow(defaultWindowHours)})`}.
              </p>
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="edit-refundPercentOnLateCancel">Refund if cancelled late (%)</Label>
              <Input
                id="edit-refundPercentOnLateCancel"
                type="number"
                step="1"
                min="0"
                max="100"
                {...register("refundPercentOnLateCancel", { valueAsNumber: true })}
                className={cn(errors.refundPercentOnLateCancel && "border-destructive-text")}
              />
              {errors.refundPercentOnLateCancel && (
                <p className="text-xs text-destructive-text">{errors.refundPercentOnLateCancel.message}</p>
              )}
              <p className="text-xs text-muted-foreground">
                What percentage of the deposit to refund if a client cancels within the notice
                window. 0 means the deposit is forfeited, matching today's behavior.
              </p>
            </div>

            <label className="flex items-center gap-2 cursor-pointer">
              <input
                type="checkbox"
                id="edit-isActive"
                {...register("isActive")}
                className="h-4 w-4 rounded border-input accent-primary"
              />
              <span className="text-sm">Active</span>
            </label>

            <SubscriptionGatedButton type="submit" className="w-full" disabled={isSaving}>
              {isSaving ? (
                <>
                  <Loader2 className="h-4 w-4 animate-spin" />
                  Saving…
                </>
              ) : (
                "Save Changes"
              )}
            </SubscriptionGatedButton>
          </form>
        )}

        {mode === "confirm-delete" && (
          <Card>
            <CardContent className="p-5 space-y-4">
              <p className="text-sm font-medium">Delete "{rule.name}"?</p>
              <p className="text-xs text-muted-foreground">This action cannot be undone.</p>
              <div className="flex gap-2">
                <SubscriptionGatedButton
                  variant="destructive"
                  size="sm"
                  disabled={isDeleting}
                  onClick={onDelete}
                  className="flex-1"
                >
                  {isDeleting ? (
                    <>
                      <Loader2 className="h-4 w-4 animate-spin" />
                      Deleting…
                    </>
                  ) : (
                    "Delete"
                  )}
                </SubscriptionGatedButton>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={isDeleting}
                  onClick={() => setMode("view")}
                  className="flex-1"
                >
                  Cancel
                </Button>
              </div>
            </CardContent>
          </Card>
        )}
      </main>
    </div>
  );
}
