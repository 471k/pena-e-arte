import { useState } from "react";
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
import { cn } from "@/shared/utils/cn";
import { currencyLabel } from "@/shared/utils/formatCurrency";
import { useStudioCurrency } from "@/shared/hooks/useStudioCurrency";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { SpecializationsField } from "@/shared/components/SpecializationsField";
import { useInviteSoloArtistToJoinMutation } from "@/features/studios/studiosApi";
import { useCreateArtistMutation } from "../artistsApi";

const ALREADY_TAKEN_MARKER = "already belongs to an existing account";

const createSchema = z.object({
  firstName:  z.string().min(1, "First name is required"),
  lastName:   z.string().min(1, "Last name is required"),
  email:      z.string().email("Invalid email"),
  hourlyRate: z.number({ message: "Must be a number" }).positive("Must be positive").max(10_000).optional(),
});

type CreateFormValues = z.infer<typeof createSchema>;

export function CreateArtistPage() {
  const navigate = useNavigate();
  const [createArtist, { isLoading }] = useCreateArtistMutation();
  const [inviteToJoin, { isLoading: isInviting }] = useInviteSoloArtistToJoinMutation();
  const [specializations, setSpecializations] = useState<string[]>([]);
  const [alreadyTakenValues, setAlreadyTakenValues] = useState<
    (CreateFormValues & { specializations: string[] }) | null
  >(null);

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = useForm<CreateFormValues>({ resolver: zodResolver(createSchema) });
  const { currency: studioCurrency } = useStudioCurrency();

  async function onSubmit(values: CreateFormValues) {
    setAlreadyTakenValues(null);
    if (
      values.hourlyRate != null && studioCurrency &&
      !hasAtMostCurrencyMinorUnits(values.hourlyRate, studioCurrency)
    ) {
      setError("hourlyRate", { message: tooManyDecimalsMessage(studioCurrency) });
      return;
    }
    const result = await createArtist({
      firstName:       values.firstName,
      lastName:        values.lastName,
      email:           values.email,
      specializations: specializations.length > 0 ? specializations : null,
      hourlyRate:      values.hourlyRate ?? null,
    });
    if ("data" in result) {
      toast.success("Artist created.");
      navigate(`/artists/${result.data!.id}`);
    } else {
      const errMsg =
        (result.error as { data?: { message?: string } } | undefined)?.data?.message
        ?? "Failed to create artist.";
      if (errMsg.includes(ALREADY_TAKEN_MARKER)) {
        setAlreadyTakenValues({ ...values, specializations });
      } else {
        toast.error(errMsg);
      }
    }
  }

  async function onSendJoinRequest() {
    if (!alreadyTakenValues) return;
    try {
      await inviteToJoin({
        firstName:       alreadyTakenValues.firstName,
        lastName:        alreadyTakenValues.lastName,
        email:            alreadyTakenValues.email,
        specializations: alreadyTakenValues.specializations.length > 0 ? alreadyTakenValues.specializations : null,
        hourlyRate:      alreadyTakenValues.hourlyRate ?? null,
      }).unwrap();
      toast.success("Join request sent — they'll see it next time they sign in.");
      setAlreadyTakenValues(null);
      navigate("/artists");
    } catch (err: unknown) {
      const message =
        (err as { data?: { message?: string } } | undefined)?.data?.message
        ?? "Failed to send the join request.";
      toast.error(message);
    }
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate("/artists")}
          className="gap-1.5"
          disabled={isLoading}
        >
          <ArrowLeft className="h-4 w-4" />
          Artists
        </Button>
      </header>

      <main className="max-w-lg mx-auto px-4 py-8">
        <form onSubmit={handleSubmit(onSubmit)} className="space-y-5">
          <h2 className="text-base font-semibold">New Artist</h2>

          <div className="grid grid-cols-2 gap-4">
            <div className="space-y-1.5">
              <Label htmlFor="firstName">First name</Label>
              <Input
                id="firstName"
                {...register("firstName")}
                className={cn(errors.firstName && "border-destructive-text")}
              />
              {errors.firstName && (
                <p className="text-xs text-destructive-text">{errors.firstName.message}</p>
              )}
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="lastName">Last name</Label>
              <Input
                id="lastName"
                {...register("lastName")}
                className={cn(errors.lastName && "border-destructive-text")}
              />
              {errors.lastName && (
                <p className="text-xs text-destructive-text">{errors.lastName.message}</p>
              )}
            </div>
          </div>

          <div className="space-y-1.5">
            <Label htmlFor="email">Email</Label>
            <Input
              id="email"
              type="email"
              {...register("email")}
              className={cn(errors.email && "border-destructive-text")}
            />
            {errors.email && (
              <p className="text-xs text-destructive-text">{errors.email.message}</p>
            )}
          </div>

          <div className="space-y-1.5">
            <Label htmlFor="specializations">Specializations (optional)</Label>
            <SpecializationsField id="specializations" value={specializations} onChange={setSpecializations} />
          </div>

          <div className="space-y-1.5">
            <Label htmlFor="hourlyRate">
              Hourly rate{studioCurrency ? ` (${currencyLabel(studioCurrency)}, optional)` : " (optional)"}
            </Label>
            {studioCurrency ? (
              <MoneyInput
                id="hourlyRate"
                currency={studioCurrency}
                placeholder="e.g. 90"
                {...register("hourlyRate", { setValueAs: (v) => (v === "" || v == null ? undefined : Number(v)) })}
                className={cn(errors.hourlyRate && "border-destructive-text")}
              />
            ) : (
              <Input
                id="hourlyRate"
                type="number"
                step="0.01"
                min="0"
                placeholder="e.g. 90"
                {...register("hourlyRate", { setValueAs: (v) => (v === "" || v == null ? undefined : Number(v)) })}
                className={cn(errors.hourlyRate && "border-destructive-text")}
              />
            )}
            <p className="text-xs text-muted-foreground">
              Used to calculate percentage-based booking deposits.
            </p>
            {errors.hourlyRate && (
              <p className="text-xs text-destructive-text">{errors.hourlyRate.message}</p>
            )}
          </div>

          {/* TODO(marketing) */}
          <p className="text-sm text-muted-foreground">
            They start with the studio's opening hours. Change them under Availability.
          </p>

          {alreadyTakenValues && (
            <div className="rounded-md border bg-muted/30 px-3 py-3 space-y-2">
              <p className="text-xs text-muted-foreground">
                That email already belongs to an existing account and can't be invited directly.
                If it's an independent artist running their own solo studio, you can send them a
                request to join here instead — they'll see it next time they sign in.
              </p>
              <Button
                type="button"
                variant="outline"
                size="sm"
                className="w-full"
                disabled={isInviting}
                onClick={() => void onSendJoinRequest()}
              >
                {isInviting ? "Sending…" : "Send a request to join instead"}
              </Button>
            </div>
          )}

          <SubscriptionGatedButton type="submit" className="w-full" disabled={isLoading}>
            {isLoading ? (
              <>
                <Loader2 className="h-4 w-4 animate-spin" />
                Creating…
              </>
            ) : (
              "Create Artist"
            )}
          </SubscriptionGatedButton>
        </form>
      </main>
    </div>
  );
}
