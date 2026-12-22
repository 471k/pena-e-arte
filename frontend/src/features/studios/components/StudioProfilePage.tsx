import { useEffect, useRef, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { useForm, Controller } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { Building2, Loader2, Save } from "lucide-react";
import { toast } from "sonner";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { LocationPicker } from "@/shared/components/ui/location-picker";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Alert, AlertDescription } from "@/shared/components/ui/alert";
import { Select, SelectContent, SelectTrigger, SelectValue } from "@/shared/components/ui/select";
import { CountrySelectItems } from "@/shared/components/ui/country-select-items";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { useAddressGeocode } from "@/shared/hooks/useAddressGeocode";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetMyStudioQuery, useUpdateMyStudioMutation, useUpdateStudioSlugMutation } from "../studiosApi";
import { useGetVisitorGeoQuery } from "@/features/public/publicApi";
import { TimezoneSelect } from "@/shared/components/ui/timezone-select";
import { defaultTimezoneId, suggestedTimezoneIds } from "@/shared/utils/timezones";
import { StudioSettingsSections } from "./StudioSettingsSections";
import { useSettingsGroups } from "../useSettingsGroups";
import { PhoneInput } from "@/shared/components/ui/phone-input";
import { asPhoneCountry } from "@/shared/utils/phoneCountries";
import { isValidE164Phone, PHONE_ERROR_MESSAGE } from "@/shared/utils/phoneValidation";

const NIPT_HELP = "NIPT format looks wrong — expected a letter, 8 digits, then a letter (e.g. L01234567A)";

const schema = z.object({
  name:            z.string().min(1, "Name is required").max(200),
  city:            z.string().min(1, "City is required").max(200),
  latitude:        z.number({ message: "Must be a number" }).min(-90).max(90),
  longitude:       z.number({ message: "Must be a number" }).min(-180).max(180),
  phoneNumber:     z.string().refine(isValidE164Phone, PHONE_ERROR_MESSAGE).optional(),
  timezone:        z.string().min(1, "Choose your studio's timezone").optional(),
  addressLine1:    z.string().max(300).optional().or(z.literal("")),
  addressLine2:    z.string().max(150).optional().or(z.literal("")),
  postalCode:      z.string().max(20).optional().or(z.literal("")),
  countryCode:     z.string().length(2, "Country is required").optional().or(z.literal("")),
  nipt: z
    .string()
    .trim()
    .length(10, "NIPT must be exactly 10 characters")
    .regex(/^[A-Za-z]\d{8}[A-Za-z]$/, NIPT_HELP)
    .transform((v) => v.toUpperCase())
    .optional()
    .or(z.literal("")),
});

type FormValues = z.infer<typeof schema>;

function StudioProfileSkeleton() {
  return (
    <div className="min-h-page bg-background" aria-label="Loading studio settings">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Building2 className="h-5 w-5 text-muted-foreground" />
        <Skeleton className="h-5 w-32" />
      </header>
      <main className="max-w-2xl mx-auto px-4 py-6 space-y-4">
        <div className="rounded-xl border bg-card p-3">
          <Skeleton className="h-4 w-64" />
        </div>
        <div className="rounded-xl border bg-card p-5 space-y-4">
          <Skeleton className="h-5 w-28" />
          <div className="space-y-1.5">
            <Skeleton className="h-4 w-24" />
            <Skeleton className="h-10 w-full rounded-md" />
          </div>
          <div className="space-y-1.5">
            <Skeleton className="h-4 w-16" />
            <Skeleton className="h-48 w-full rounded-md" />
          </div>
          <Skeleton className="h-9 w-full rounded-md" />
        </div>
      </main>
    </div>
  );
}

function validateSlug(value: string): string | null {
  if (!value)                        return "Slug is required.";
  if (value.length > 60)             return "Slug must be 60 characters or fewer.";
  if (!/^[a-z0-9-]+$/.test(value))   return "Slug may only contain lowercase letters, numbers, and hyphens.";
  return null;
}

export function StudioProfilePage() {
  useDocumentMeta({ title: "Studio Settings — TattooOS", canonical: "/studios/me" });

  const { data: studio, isLoading } = useGetMyStudioQuery();
  const [updateStudio, { isLoading: saving, isSuccess }] = useUpdateMyStudioMutation();
  const [serverError, setServerError] = useState<string | null>(null);

  const [searchParams] = useSearchParams();
  useEffect(() => {
    const social = searchParams.get("social");
    const platform = searchParams.get("platform");
    if (social === "connected") toast.success(`${platform ?? "Account"} connected successfully!`);
    if (social === "error")     toast.error(`${platform ?? "Account"} connection failed. Please try again.`);
    if (social === "denied")    toast.info(`${platform ?? "Account"} connection cancelled.`);
  }, [searchParams]);

  const niptInputRef = useRef<HTMLInputElement | null>(null);
  const [niptBannerDismissed, setNiptBannerDismissed] = useState(
    () => sessionStorage.getItem("nipt-banner-dismissed") === "true",
  );

  // E05c (O04): the cards are grouped. Business details (this form) is always shown, so the banners'
  // "Add now" below still lands on a laid-out field.
  const groups = useSettingsGroups();

  const addressInputRef = useRef<HTMLInputElement | null>(null);
  const [addressBannerDismissed, setAddressBannerDismissed] = useState(
    () => sessionStorage.getItem("address-banner-dismissed") === "true",
  );

  function handleAddAddressNow() {
    addressInputRef.current?.scrollIntoView({ behavior: "smooth", block: "center" });
    addressInputRef.current?.focus();
  }

  function dismissAddressBanner() {
    sessionStorage.setItem("address-banner-dismissed", "true");
    setAddressBannerDismissed(true);
  }

  const [slugEditing, setSlugEditing] = useState(false);
  const [slugInput,   setSlugInput]   = useState("");
  const [slugError,   setSlugError]   = useState<string | null>(null);
  const [updateStudioSlug, { isLoading: slugSaving }] = useUpdateStudioSlugMutation();

  async function handleSlugSave() {
    const err = validateSlug(slugInput);
    if (err) { setSlugError(err); return; }
    setSlugError(null);
    try {
      await updateStudioSlug({ id: studio!.id, newSlug: slugInput }).unwrap();
      toast.success("Studio URL updated.");
      setSlugEditing(false);
    } catch (e: unknown) {
      const msg =
        e && typeof e === "object" && "data" in e &&
        (e as { data?: unknown }).data && typeof (e as { data?: unknown }).data === "object" &&
        "message" in ((e as { data?: unknown }).data as object)
          ? String(((e as { data: { message: string } }).data).message)
          : "Failed to update slug.";
      setSlugError(msg);
    }
  }

  const { register, handleSubmit, control, reset, watch, setValue, getValues, formState: { errors, isDirty } } =
    useForm<FormValues>({ resolver: zodResolver(schema) });

  const { ref: niptFieldRef, ...niptRegister } = register("nipt");
  const { ref: addressLine1FieldRef, ...addressLine1Register } = register("addressLine1");

  function handleAddNiptNow() {
    niptInputRef.current?.scrollIntoView({ behavior: "smooth", block: "center" });
    niptInputRef.current?.focus();
  }

  function dismissNiptBanner() {
    sessionStorage.setItem("nipt-banner-dismissed", "true");
    setNiptBannerDismissed(true);
  }

  const latValue  = watch("latitude");
  const lngValue  = watch("longitude");
  const cityValue = watch("city");
  const addressLine1Value = watch("addressLine1");
  const countryCodeValue = watch("countryCode");
  const { data: visitorGeo, isLoading: visitorGeoLoading } = useGetVisitorGeoQuery();

  // See RegisterStudioPage.tsx's identical guard: suppresses the forward-geocode fetch
  // useAddressGeocode would otherwise redundantly fire right after a pin-driven
  // addressLine1 write-back below.
  const pinDrivenAddressUpdate = useRef(false);

  const { status: geocodeStatus } = useAddressGeocode(
    addressLine1Value ?? "",
    ({ lat, lng, city }) => {
      setValue("latitude",  lat,  { shouldDirty: true, shouldValidate: true });
      setValue("longitude", lng,  { shouldDirty: true, shouldValidate: true });
      setValue("city",      city, { shouldDirty: true, shouldValidate: true });
    },
    { enabled: !pinDrivenAddressUpdate.current }
  );

  useEffect(() => {
    pinDrivenAddressUpdate.current = false;
  }, [addressLine1Value]);

  // Load the form once per studio, not on every refetch: the currency, branding and slug controls on
  // this page invalidate the same query, and a refetch with changed content used to replace whatever
  // the owner was typing here (A07a cleanup, finding 2). onSubmit resets the form after a save.
  const formLoadedFor = useRef<string | null>(null);
  useEffect(() => {
    if (studio && formLoadedFor.current !== studio.id) {
      formLoadedFor.current = studio.id;
      reset({
        name:            studio.name,
        city:            studio.city,
        latitude:        studio.latitude,
        longitude:       studio.longitude,
        phoneNumber:     studio.phoneNumber ?? "",
        nipt:            studio.nipt ?? "",
        timezone:        studio.timezone,
        addressLine1:    studio.addressLine1 ?? "",
        addressLine2:    studio.addressLine2 ?? "",
        postalCode:      studio.postalCode ?? "",
        countryCode:     studio.countryCode ?? "",
      });
    }
  }, [studio, reset]);

  // A studio that has no timezone yet (every studio registered before this default existed, and
  // new ones) gets the best available guess preselected: the country's zone, led by the visitor's
  // own IP zone when their IP is in that country, else the browser's zone. It is only a form
  // default and is deliberately not marked dirty (the owner has changed nothing); it is saved with
  // the next Save. getValues, not the watched value, so this never overwrites a timezone the
  // reset above has just loaded in the same commit.
  useEffect(() => {
    // Wait for the IP lookup to settle (answered or failed) so a worse guess is never locked in first.
    if (!studio || visitorGeoLoading || getValues("timezone")) return;
    const suggestion = defaultTimezoneId(
      suggestedTimezoneIds(
        getValues("countryCode") || studio.countryCode,
        visitorGeo?.countryCode,
        visitorGeo?.timeZone,
      ),
    );
    if (suggestion) setValue("timezone", suggestion, { shouldValidate: true });
    // countryCodeValue re-runs this when the owner picks a country while the timezone is still empty.
  }, [studio, visitorGeo, visitorGeoLoading, countryCodeValue, getValues, setValue]);

  async function onSubmit(values: FormValues) {
    setServerError(null);
    try {
      await updateStudio(values).unwrap();
      reset(values);
    } catch (err: unknown) {
      const msg =
        err && typeof err === "object" && "data" in err &&
        err.data && typeof err.data === "object" && "message" in err.data
          ? String((err.data as { message: string }).message)
          : "Unable to save changes.";
      setServerError(msg);
    }
  }

  if (isLoading) {
    return <StudioProfileSkeleton />;
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Building2 className="h-5 w-5" />
        <span className="font-semibold tracking-tight">Studio Settings</span>
      </header>

      <main className="max-w-2xl mx-auto px-4 py-6 space-y-4">
        {studio && !studio.nipt && !niptBannerDismissed && (
          <Alert className="flex items-start justify-between gap-3">
            <AlertDescription className="flex-1">
              Add your business tax ID (NIPT) to keep your invoices compliant.{" "}
              <button
                type="button"
                onClick={handleAddNiptNow}
                className="font-medium underline underline-offset-4"
              >
                Add now
              </button>
            </AlertDescription>
            <button
              type="button"
              onClick={dismissNiptBanner}
              aria-label="Dismiss"
              className="text-xs text-muted-foreground hover:text-foreground"
            >
              Dismiss
            </button>
          </Alert>
        )}

        {studio && !studio.addressLine1 && !addressBannerDismissed && (
          <Alert className="flex items-start justify-between gap-3">
            <AlertDescription className="flex-1">
              Add your studio's street address so clients can find you.{" "}
              <button
                type="button"
                onClick={handleAddAddressNow}
                className="font-medium underline underline-offset-4"
              >
                Add now
              </button>
            </AlertDescription>
            <button
              type="button"
              onClick={dismissAddressBanner}
              aria-label="Dismiss"
              className="text-xs text-muted-foreground hover:text-foreground"
            >
              Dismiss
            </button>
          </Alert>
        )}

        <StudioSettingsSections
          groups={groups}
          profile={
            <>
              {studio && (
                <Card>
                  <CardContent className="py-3 px-4 space-y-2">
                    <div className="flex items-center gap-2 flex-wrap">
                      <span className="text-xs font-semibold text-foreground">Studio URL:</span>
                      {!slugEditing ? (
                        <>
                          <span className="font-mono text-xs text-foreground/80">{studio.slug}</span>
                          {studio.slugLockedAt ? (
                            <span className="text-xs text-muted-foreground italic ml-1">
                              · locked
                            </span>
                          ) : (
                            <Button
                              variant="ghost"
                              size="sm"
                              className="h-6 px-2 text-xs"
                              onClick={() => { setSlugInput(studio.slug); setSlugEditing(true); setSlugError(null); }}
                            >
                              Edit
                            </Button>
                          )}
                        </>
                      ) : (
                        <div className="flex items-center gap-2 flex-1 min-w-0">
                          <Input
                            value={slugInput}
                            onChange={(e) => { setSlugInput(e.target.value.toLowerCase()); setSlugError(null); }}
                            className="h-7 text-xs font-mono w-48"
                            placeholder="my-studio-slug"
                            maxLength={60}
                            aria-label="New studio URL slug"
                            aria-invalid={!!slugError}
                            aria-describedby={slugError ? "slug-error" : undefined}
                          />
                          <Button
                            size="sm"
                            className="h-7 text-xs"
                            onClick={handleSlugSave}
                            disabled={slugSaving || !slugInput}
                          >
                            {slugSaving ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : "Save"}
                          </Button>
                          <Button
                            variant="ghost"
                            size="sm"
                            className="h-7 text-xs"
                            onClick={() => setSlugEditing(false)}
                            disabled={slugSaving}
                          >
                            Cancel
                          </Button>
                        </div>
                      )}
                      <span className="text-foreground/65">·</span>
                      <span className="text-xs text-foreground/70">
                        Registered {new Date(studio.createdAt).toLocaleDateString("en-GB")}
                      </span>
                    </div>

                    {slugError && (
                      <p id="slug-error" className="text-xs text-destructive-text">{slugError}</p>
                    )}

                    {studio.slugLockedAt && (
                      <p className="text-xs text-muted-foreground">
                        Studio URL was changed on {new Date(studio.slugLockedAt).toLocaleDateString("en-GB")}.
                        URLs can only be changed once.
                      </p>
                    )}
                  </CardContent>
                </Card>
              )}

              <Card>
                <CardHeader>
                  <CardTitle className="text-base">Studio details</CardTitle>
                </CardHeader>
                <CardContent>
                  {isSuccess && (
                    <p className="text-sm text-success-text mb-4">Changes saved.</p>
                  )}
                  {serverError && (
                    <p className="text-sm text-destructive-text mb-4">{serverError}</p>
                  )}
                  <form onSubmit={handleSubmit(onSubmit)} className="space-y-4">
                    <div className="space-y-1.5">
                      <Label htmlFor="name">Studio name</Label>
                      <Input id="name" {...register("name")} aria-invalid={!!errors.name} />
                      {errors.name && <p className="text-xs text-destructive-text">{errors.name.message}</p>}
                    </div>

                    <div className="space-y-1.5">
                      <Label htmlFor="phoneNumber">Phone number (optional)</Label>
                      <Controller
                        control={control}
                        name="phoneNumber"
                        render={({ field }) => (
                          <PhoneInput
                            id="phoneNumber"
                            defaultCountry={asPhoneCountry(countryCodeValue || studio?.countryCode)}
                            value={field.value ?? ""}
                            onChange={field.onChange}
                            onBlur={field.onBlur}
                            aria-invalid={!!errors.phoneNumber}
                            aria-describedby={errors.phoneNumber ? "phoneNumber-error" : undefined}
                          />
                        )}
                      />
                      {errors.phoneNumber && (
                        <p id="phoneNumber-error" className="text-xs text-destructive-text">{errors.phoneNumber.message}</p>
                      )}
                    </div>

                    <div className="space-y-1.5">
                      <Label htmlFor="nipt">Business tax ID (NIPT)</Label>
                      {studio?.nipt ? (
                        <>
                          <Input id="nipt" value={studio.nipt} readOnly className="bg-muted/40 cursor-default font-mono" />
                          <p className="text-xs text-muted-foreground">Contact support to change.</p>
                        </>
                      ) : (
                        <>
                          <Input
                            id="nipt"
                            placeholder="L01234567A"
                            {...niptRegister}
                            ref={(el) => {
                              niptFieldRef(el);
                              niptInputRef.current = el;
                            }}
                            aria-invalid={!!errors.nipt}
                            aria-describedby="nipt-help"
                          />
                          <p id="nipt-help" className="text-xs text-muted-foreground">
                            Used for invoicing and business verification. Format: one letter, 8 digits, one letter.
                          </p>
                          {errors.nipt && (
                            <p className="text-xs text-destructive-text">{errors.nipt.message}</p>
                          )}
                        </>
                      )}
                    </div>

                    <div className="space-y-1.5">
                      <Label htmlFor="addressLine1">Street address</Label>
                      <Input
                        id="addressLine1"
                        placeholder="Rruga e Kavajës 10"
                        {...addressLine1Register}
                        ref={(el) => {
                          addressLine1FieldRef(el);
                          addressInputRef.current = el;
                        }}
                        aria-invalid={!!errors.addressLine1}
                        aria-describedby="addressLine1-help"
                      />
                      <p id="addressLine1-help" className="text-xs text-muted-foreground flex items-center gap-1">
                        {geocodeStatus === "loading" && (
                          <>
                            <Loader2 className="h-3 w-3 animate-spin" />
                            Locating on the map…
                          </>
                        )}
                        {geocodeStatus === "error" &&
                          "Couldn't find that address automatically — you can also click the map below to set your studio's location."}
                        {(geocodeStatus === "idle" || geocodeStatus === "success") &&
                          "Stays in sync with the map below — type an address to move the pin, or drag the pin to update the address."}
                      </p>
                      {errors.addressLine1 && (
                        <p className="text-xs text-destructive-text">{errors.addressLine1.message}</p>
                      )}
                    </div>

                    <div className="grid grid-cols-2 gap-3">
                      <div className="space-y-1.5">
                        <Label htmlFor="addressLine2">Address line 2 (optional)</Label>
                        <Input id="addressLine2" placeholder="Suite, floor, unit" {...register("addressLine2")} />
                      </div>
                      <div className="space-y-1.5">
                        <Label htmlFor="postalCode">Postal code (optional)</Label>
                        <Input id="postalCode" {...register("postalCode")} />
                      </div>
                    </div>

                    <div className="space-y-1.5">
                      <Label htmlFor="countryCode">Country</Label>
                      <Controller
                        control={control}
                        name="countryCode"
                        render={({ field }) => (
                          // Radix's hidden native-<select> autofill shim can fire a spurious
                          // onValueChange("") the first time `value` goes from unset to a real
                          // code (observed once PHONE_COUNTRIES' ~250 items are registered) —
                          // there's no real "blank country" option in this list, so an empty
                          // callback value is always that shim, never a genuine user choice.
                          <Select
                            value={field.value ?? ""}
                            onValueChange={(v) => { if (v) field.onChange(v); }}
                          >
                            <SelectTrigger id="countryCode" aria-invalid={!!errors.countryCode}>
                              <SelectValue placeholder="Select a country" />
                            </SelectTrigger>
                            <SelectContent className="max-h-72" showScrollbar>
                              <CountrySelectItems />
                            </SelectContent>
                          </Select>
                        )}
                      />
                      {errors.countryCode && (
                        <p className="text-xs text-destructive-text">{errors.countryCode.message}</p>
                      )}
                    </div>

                    <div className="space-y-1.5">
                      <Label>Location</Label>
                      <p className="text-xs text-muted-foreground">
                        Click the map or drag the pin to update your studio location.
                      </p>
                      {/* key forces remount once studio data arrives so the pin initialises correctly */}
                      <LocationPicker
                        key={studio ? `${studio.latitude},${studio.longitude}` : "unset"}
                        value={
                          latValue != null && !isNaN(latValue) && lngValue != null && !isNaN(lngValue)
                            ? { lat: latValue, lng: lngValue, city: cityValue ?? "" }
                            : undefined
                        }
                        onChange={({ lat, lng, city, streetAddress }) => {
                          setValue("latitude",  lat,  { shouldDirty: true, shouldValidate: true });
                          setValue("longitude", lng,  { shouldDirty: true, shouldValidate: true });
                          setValue("city",      city, { shouldDirty: true, shouldValidate: true });
                          if (streetAddress) {
                            pinDrivenAddressUpdate.current = true;
                            setValue("addressLine1", streetAddress, { shouldDirty: true, shouldValidate: true });
                          }
                        }}
                        error={
                          errors.latitude?.message ??
                          errors.longitude?.message ??
                          errors.city?.message
                        }
                      />
                    </div>

                    <div className="space-y-1.5">
                      <Label htmlFor="timezone">Timezone</Label>
                      <Controller
                        control={control}
                        name="timezone"
                        render={({ field }) => (
                          <TimezoneSelect
                            id="timezone"
                            value={field.value}
                            onChange={(tz) => field.onChange(tz)}
                            countryCode={countryCodeValue}
                            ipCountry={visitorGeo?.countryCode}
                            ipTimezone={visitorGeo?.timeZone}
                            aria-invalid={!!errors.timezone}
                          />
                        )}
                      />
                      <p className="text-xs text-muted-foreground">
                        Appointment times in emails, texts, and reports are shown in this timezone.
                      </p>
                      {errors.timezone && (
                        <p className="text-xs text-destructive-text">{errors.timezone.message}</p>
                      )}
                    </div>

                    <SubscriptionGatedButton
                      type="submit"
                      className="w-full gap-2"
                      disabled={saving || !isDirty}
                    >
                      {saving ? <Loader2 className="h-4 w-4 animate-spin" /> : <Save className="h-4 w-4" />}
                      Save changes
                    </SubscriptionGatedButton>
                  </form>
                </CardContent>
              </Card>

            </>
          }
        />
      </main>
    </div>
  );
}
