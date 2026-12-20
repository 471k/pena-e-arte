import { useEffect, useId, useRef, useState, type FormEvent, type ReactElement } from "react";
import { ChevronDown, Locate, MapPin } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Dialog, DialogClose, DialogContent, DialogTitle, DialogTrigger } from "@/shared/components/ui/dialog";
import { cn } from "@/shared/utils/cn";
import { lookUpCity, RADIUS_CHOICES, type CityLookup, type FoundPlace, type RadiusChoice } from "../discoverLocation";
import {
  LOCATION_CANCEL,
  LOCATION_CITY_LABEL,
  LOCATION_CITY_REQUIRED,
  LOCATION_DISTANCE_LABEL,
  LOCATION_PENDING,
  LOCATION_PICKER_TITLE,
  LOCATION_SUBMIT,
  LOCATION_USE_MINE,
  locationButtonText,
  radiusLabel,
} from "../discoverCopy";

// DISCOVER-FIXES D4: one button says where Discover looks and how far, on both tabs and on phones; its picker changes
// both. It replaced the "Near me" pill, which hid the city on phones, and the Studios tab's own distance menu.

interface DiscoverLocationProps {
  /** The city shown; "" when the visitor's point is known but its town isn't. */
  city:            string;
  radius:          RadiusChoice;
  /** The browser is being asked for a location. */
  locating:        boolean;
  /** The browser can be asked for a location. */
  hasGeo:          boolean;
  onPlace:         (place: FoundPlace, radius: RadiusChoice) => void;
  /** Only the distance changed. */
  onRadius:        (radius: RadiusChoice) => void;
  /** The city was cleared and the distance is Anywhere. */
  onNoCity:        () => void;
  onUseMyLocation: (radius: RadiusChoice) => void;
}

export function DiscoverLocation(props: DiscoverLocationProps): ReactElement {
  const { city, radius, locating } = props;
  const [open, setOpen] = useState<boolean>(false);
  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogTrigger asChild>
        {/* No aria-label: the visible text is the name (WCAG 2.5.3). */}
        <button
          type="button"
          data-testid="location-button"
          className="inline-flex min-h-11 w-full items-center justify-between gap-2 rounded-md border border-input bg-card px-[14px] py-1.5
                     text-left text-sm text-card-foreground transition-colors hover:bg-accent hover:text-accent-foreground
                     focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring page-md:w-auto"
        >
          <span className="inline-flex min-w-0 items-center gap-2">
            <MapPin className="h-4 w-4 shrink-0" aria-hidden="true" />
            <span className="min-w-0 [overflow-wrap:anywhere]">{locating ? LOCATION_PENDING : locationButtonText(city, radius)}</span>
          </span>
          <ChevronDown className="h-4 w-4 shrink-0" aria-hidden="true" />
        </button>
      </DialogTrigger>
      {/* A sheet from the bottom on a phone, a centred dialog from 640px; it scrolls inside itself when the text is
          larger than the screen. */}
      <DialogContent
        aria-describedby={undefined}
        className="max-h-[calc(100dvh-2rem)] overflow-y-auto bg-card text-card-foreground
                   max-sm:bottom-0 max-sm:left-0 max-sm:top-auto max-sm:max-w-none max-sm:translate-x-0 max-sm:translate-y-0 max-sm:rounded-t-lg
                   max-sm:p-[16px]"
      >
        <PickerForm {...props} close={() => setOpen(false)} />
      </DialogContent>
    </Dialog>
  );
}

/** Mounted when the picker opens, so it always starts from what the page shows now. */
function PickerForm({
  city, radius, hasGeo, onPlace, onRadius, onNoCity, onUseMyLocation, close,
}: DiscoverLocationProps & { close: () => void }): ReactElement {
  const id: string = useId();
  const [text,   setText]   = useState<string>(city);
  const [choice, setChoice] = useState<RadiusChoice>(radius);
  const [error,  setError]  = useState<string | null>(null);
  const [busy,   setBusy]   = useState<boolean>(false);
  const inputRef = useRef<HTMLInputElement>(null);

  // Closed while a city is being looked up: the answer must not move the page after a Cancel.
  const openRef = useRef<boolean>(false);
  useEffect(() => {
    openRef.current = true;
    return () => { openRef.current = false; };
  }, []);

  function refuse(message: string): void {
    setError(message);
    inputRef.current?.focus();
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault();
    if (busy) return;
    const typed: string = text.trim();
    if (typed === city) {
      onRadius(choice);
      close();
      return;
    }
    if (typed === "") {
      if (choice !== "anywhere") {
        refuse(LOCATION_CITY_REQUIRED);
        return;
      }
      onNoCity();
      close();
      return;
    }
    setError(null);
    setBusy(true);
    const found: CityLookup = await lookUpCity(typed);
    if (!openRef.current) return;
    setBusy(false);
    if (!found.ok) {
      refuse(found.message);
      return;
    }
    onPlace(found.place, choice);
    close();
  }

  return (
    <form onSubmit={(event) => void handleSubmit(event)} noValidate className="flex min-w-0 flex-col gap-5">
      <DialogTitle className="pr-8 text-xl leading-tight">{LOCATION_PICKER_TITLE}</DialogTitle>
      <div>
        <label htmlFor={`${id}-city`} className="mb-2 block text-sm text-muted-foreground">{LOCATION_CITY_LABEL}</label>
        <input
          ref={inputRef}
          id={`${id}-city`}
          name="city"
          type="text"
          autoComplete="address-level2"
          size={1}
          maxLength={100}
          value={text}
          onChange={(event) => { setText(event.target.value); setError(null); }}
          aria-invalid={error !== null}
          aria-describedby={error !== null ? `${id}-error` : undefined}
          className="h-11 w-full min-w-0 rounded-md border border-input bg-background px-3 text-base text-foreground
                     focus:outline-hidden focus:ring-2 focus:ring-ring"
        />
        {error !== null && <p id={`${id}-error`} role="alert" className="mt-2 text-sm text-destructive-text">{error}</p>}
        {hasGeo && (
          <button
            type="button"
            onClick={() => { onUseMyLocation(choice); close(); }}
            className="mt-2 inline-flex min-h-11 items-center gap-2 rounded-sm text-left text-sm text-link underline underline-offset-4
                       hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
          >
            <Locate className="h-4 w-4 shrink-0" aria-hidden="true" />
            {LOCATION_USE_MINE}
          </button>
        )}
      </div>
      <div role="radiogroup" aria-labelledby={`${id}-far`}>
        <p id={`${id}-far`} className="mb-2 text-sm text-muted-foreground">{LOCATION_DISTANCE_LABEL}</p>
        <div className="flex flex-wrap gap-2">
          {RADIUS_CHOICES.map((option) => (
            <label
              key={option}
              className={cn(
                "inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-full border px-[16px] py-1.5 text-sm",
                "has-[:focus-visible]:ring-2 has-[:focus-visible]:ring-ring has-[:focus-visible]:ring-offset-2 has-[:focus-visible]:ring-offset-card",
                option === choice ? "border-foreground bg-foreground font-semibold text-background" : "border-border",
              )}
            >
              <input
                type="radio"
                name={`${id}-radius`}
                value={option}
                checked={option === choice}
                onChange={() => setChoice(option)}
                className="m-0 shrink-0 accent-primary focus-visible:outline-hidden"
              />
              {radiusLabel(option)}
            </label>
          ))}
        </div>
      </div>
      <div className="flex flex-wrap justify-end gap-3">
        <DialogClose asChild>
          <Button type="button" variant="outline" wrapLabel className="min-h-11">{LOCATION_CANCEL}</Button>
        </DialogClose>
        <Button type="submit" wrapLabel loading={busy} className="min-h-11">{LOCATION_SUBMIT}</Button>
      </div>
    </form>
  );
}
