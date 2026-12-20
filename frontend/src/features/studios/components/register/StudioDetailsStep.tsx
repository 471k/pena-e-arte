import { Loader2 } from "lucide-react";
import { useEffect, useState } from "react";
import { useWatch, type Control, type UseFormSetValue } from "react-hook-form";
import { Button } from "@/shared/components/ui/button";
import { CountrySelectItems } from "@/shared/components/ui/country-select-items";
import { CurrencySelect } from "@/shared/components/ui/currency-select";
import { Input } from "@/shared/components/ui/input";
import { LocationPicker } from "@/shared/components/ui/location-picker";
import { Select, SelectContent, SelectTrigger, SelectValue } from "@/shared/components/ui/select";
import { useAddressGeocode, type GeocodedLocation } from "@/shared/hooks/useAddressGeocode";
import { RegisterErrorSummary } from "./RegisterErrorSummary";
import { RegisterField } from "./RegisterField";
import { REGISTER_COPY } from "./registerCopy";
import type { StudioValues } from "./registerSchemas";
import { PIN_BUTTON_ID, type StudioSignUp } from "./useStudioSignUp";

// A studio's public page is <site>/s/<slug> (router.tsx). Studio Settings shows the slug alone, so the site's own
// address is the source for the rest of it.
const studioAddressStart = (): string => `${window.location.host}/s/`;

/** Step 2 of the studio sign-up: the studio itself, and the one button that creates anything. */
export function StudioDetailsStep({ signUp }: { signUp: StudioSignUp }) {
  const { studio, edited } = signUp;
  const { register, control, setValue, getValues, formState: { errors, isSubmitting } } = studio;

  // Only fields set by a pick, the map or geocoding are watched here: they change once per action. Typed fields are
  // watched inside the small components below, so a keystroke re-renders that component and not the whole form.
  const [latitude, longitude, city, currency] = useWatch({
    control, name: ["latitude", "longitude", "city", "currency"],
  });
  const pinned = !Number.isNaN(latitude) && !Number.isNaN(longitude);

  // The address the pin already stands at: the pin's own address, or the one typed before this step was left and
  // opened again (or restored after a refresh). Looking it up once more could move a pin the owner placed by hand.
  const [settledAddress, setSettledAddress] = useState<string | null>(() => (pinned ? getValues("addressLine1") : null));

  function applyLocation({ lat, lng, city: foundCity, countryCode }: Pick<GeocodedLocation, "lat" | "lng" | "city" | "countryCode">): void {
    setValue("latitude", lat, { shouldValidate: true });
    setValue("longitude", lng, { shouldValidate: true });
    if (!edited.current.city) setValue("city", foundCity, { shouldValidate: foundCity !== "" });
    if (!edited.current.country && countryCode) setValue("countryCode", countryCode, { shouldValidate: true });
  }

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        void signUp.submit();
      }}
      noValidate
      className="space-y-4"
    >
      <RegisterErrorSummary summary={signUp.summary} onFix={signUp.fix} />

      <SlugAutoFill control={control} setValue={setValue} slugEdited={() => edited.current.slug} />
      <RegisterField id="name" label="Studio name" error={errors.name?.message}>
        {(aria) => (
          <Input {...aria} autoComplete="organization" placeholder="e.g. Ink & Soul Studio" {...register("name")} />
        )}
      </RegisterField>

      <RegisterField
        id="slug"
        label={REGISTER_COPY.webAddress.label}
        error={errors.slug?.message}
        help={<WebAddressHelp control={control} />}
      >
        {(aria) => (
          // Wraps at large text on a narrow phone: the address start alone can be wider than half the screen.
          <div className="flex flex-wrap">
            <span
              aria-hidden="true"
              className="inline-flex min-h-10 max-w-full items-center rounded-l-md border border-r-0 border-input bg-muted px-3 text-sm text-muted-foreground [overflow-wrap:anywhere]"
            >
              {studioAddressStart()}
            </span>
            <Input
              {...aria}
              autoCapitalize="none"
              autoComplete="off"
              spellCheck={false}
              className="w-auto min-w-[8rem] flex-1 rounded-l-none"
              {...register("slug", { onChange: () => { edited.current.slug = true; } })}
            />
          </div>
        )}
      </RegisterField>

      <RegisterField id="countryCode" label="Country" error={errors.countryCode?.message}>
        {(aria) => (
          <Select
            value={signUp.countryCode}
            autoComplete="country-name"
            onValueChange={(code) => {
              // Radix's hidden native <select> can report "" once while its value is being set: never a pick.
              if (!code) return;
              edited.current.country = true;
              setValue("countryCode", code, { shouldValidate: true });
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

      <RegisterField
        id="addressLine1"
        label="Street address"
        error={errors.addressLine1?.message}
        help={<AddressGeocodeHint control={control} settledAddress={settledAddress} onGeocoded={applyLocation} />}
      >
        {(aria) => (
          <Input
            {...aria}
            autoComplete="address-line1"
            placeholder="e.g. Rruga e Kavajës 10"
            {...register("addressLine1", { onChange: () => setSettledAddress(null) })}
          />
        )}
      </RegisterField>

      <div role="group" aria-labelledby="studio-location" className="space-y-1.5">
        <p id="studio-location" className="text-sm font-medium leading-none">Studio location</p>
        <LocationPicker
          value={pinned ? { lat: latitude, lng: longitude, city } : undefined}
          onChange={({ lat, lng, city: pinCity, streetAddress, countryCode }) => {
            applyLocation({ lat, lng, city: pinCity, countryCode });
            if (streetAddress) {
              setSettledAddress(streetAddress);
              setValue("addressLine1", streetAddress, { shouldValidate: true });
            }
          }}
          error={errors.latitude?.message ?? errors.longitude?.message}
          pinButtonId={PIN_BUTTON_ID}
        />
      </div>

      <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,13rem),1fr))] gap-4">
        <RegisterField id="addressLine2" label="Address line 2" optional error={errors.addressLine2?.message}>
          {(aria) => (
            <Input {...aria} autoComplete="address-line2" placeholder="e.g. 2nd floor" {...register("addressLine2")} />
          )}
        </RegisterField>
        <RegisterField id="postalCode" label="Postal code" optional error={errors.postalCode?.message}>
          {(aria) => <Input {...aria} autoComplete="postal-code" {...register("postalCode")} />}
        </RegisterField>
      </div>

      <RegisterField id="city" label="City" error={errors.city?.message}>
        {(aria) => (
          <Input
            {...aria}
            autoComplete="address-level2"
            {...register("city", {
              // Emptied again, it follows the address and the pin as before.
              onChange: (event: { target: { value: string } }) => { edited.current.city = event.target.value !== ""; },
            })}
          />
        )}
      </RegisterField>

      <section aria-labelledby="business-details" className="space-y-4 border-t border-rule pt-5">
        <div className="space-y-1">
          <h2 id="business-details" className="text-base font-semibold">{REGISTER_COPY.business.heading}</h2>
          <p className="text-sm text-muted-foreground">{REGISTER_COPY.business.line}</p>
        </div>
        <RegisterField
          id="nipt"
          label={REGISTER_COPY.business.nipt}
          optional
          help={REGISTER_COPY.business.niptHelp}
          error={errors.nipt?.message}
        >
          {(aria) => (
            <Input {...aria} autoComplete="off" placeholder="e.g. L01234567A" {...register("nipt")} />
          )}
        </RegisterField>
        <RegisterField
          id="currency"
          label="Currency"
          error={errors.currency?.message}
          help="Prices, deposits and payments in your studio use this currency. You can change it until your first payment is recorded."
        >
          {(aria) => (
            <CurrencySelect
              {...aria}
              className="text-left"
              value={currency || null}
              onChange={(code) => {
                // As for the country: an empty value is the hidden <select>, never a pick.
                if (!code) return;
                edited.current.currency = true;
                setValue("currency", code, { shouldValidate: true });
              }}
              placeholder={signUp.currencyLoading ? "Checking…" : "Select a currency"}
            />
          )}
        </RegisterField>
      </section>

      <div className="flex flex-wrap gap-2 pt-1">
        <Button type="button" variant="outline" className="h-auto min-h-11 flex-1" onClick={signUp.back} disabled={isSubmitting}>
          Back
        </Button>
        <Button type="submit" className="h-auto min-h-11 min-w-0 flex-[2_1_auto] whitespace-normal" disabled={isSubmitting}>
          {isSubmitting && <Loader2 className="mr-2 h-4 w-4 animate-spin" aria-hidden="true" />}
          {REGISTER_COPY.submit}
        </Button>
      </div>
      <p className="text-center text-xs text-muted-foreground">{REGISTER_COPY.submitLine}</p>
    </form>
  );
}

function slugify(name: string): string {
  return name
    .toLowerCase()
    .replace(/\s+/g, "-")
    .replace(/[^a-z0-9-]/g, "")
    .replace(/-+/g, "-")
    .replace(/^-|-$/g, "");
}

/** Keeps the web address in step with the studio name until the owner edits it by hand. Renders nothing. */
function SlugAutoFill({ control, setValue, slugEdited }: {
  control: Control<StudioValues>;
  setValue: UseFormSetValue<StudioValues>;
  slugEdited: () => boolean;
}) {
  const name = useWatch({ control, name: "name" });
  useEffect(() => {
    if (slugEdited()) return;
    const slug = slugify(name);
    // Validated only once there is one, which also takes away "Web address is required" after a refused submit.
    setValue("slug", slug, { shouldValidate: slug !== "" });
    // slugEdited reads a ref: only the name re-runs this.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [name, setValue]);
  return null;
}

function WebAddressHelp({ control }: { control: Control<StudioValues> }) {
  const slug = useWatch({ control, name: "slug" });
  return (
    <>
      {slug && (
        <span data-testid="web-address-preview" className="[overflow-wrap:anywhere]">
          {REGISTER_COPY.webAddress.findYou}{" "}
          <strong className="text-foreground">{studioAddressStart()}{slug}</strong>.{" "}
        </span>
      )}
      {REGISTER_COPY.webAddress.help}
    </>
  );
}

/** Looks the typed street address up (moving the map's pin) and shows how that went. */
function AddressGeocodeHint({ control, settledAddress, onGeocoded }: {
  control: Control<StudioValues>;
  settledAddress: string | null;
  onGeocoded: (location: GeocodedLocation) => void;
}) {
  const address = useWatch({ control, name: "addressLine1" });
  const { status } = useAddressGeocode(address, onGeocoded, { enabled: address !== settledAddress });

  if (status === "loading") {
    return (
      <span className="flex items-center gap-1">
        <Loader2 className="h-3 w-3 animate-spin" aria-hidden="true" />
        Locating on the map…
      </span>
    );
  }
  return status === "error"
    ? "Couldn't find that address automatically — you can also click the map below to set your studio's location."
    : "Stays in sync with the map below — type an address to move the pin, or drag the pin to update the address.";
}
