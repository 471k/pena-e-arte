"use client";
import "leaflet/dist/leaflet.css";
import L from "leaflet";
import { useEffect, useId, useRef, useState } from "react";
import { MapContainer, Marker, TileLayer, useMap, useMapEvents } from "react-leaflet";
import { Crosshair, Loader2, LocateFixed, MapPin } from "lucide-react";
import { Button } from "./button";
import { cn } from "@/shared/utils/cn";
import { DEFAULT_LAT, DEFAULT_LNG } from "@/features/public/defaultLocation";

// ── custom pin ───────────────────────────────────────────────────────────────

const PIN_ICON = L.divIcon({
  className: "",
  html: `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 36" width="24" height="36">
    <path d="M12 0C5.373 0 0 5.373 0 12c0 9 12 24 12 24S24 21 24 12C24 5.373 18.627 0 12 0z" fill="#e11d48"/>
    <circle cx="12" cy="12" r="4.5" fill="white"/>
  </svg>`,
  iconSize:   [24, 36],
  iconAnchor: [12, 36],
});

// Where the map opens before a pin exists and before (or without) the visitor's own location: the same
// default the public pages use (Tirana), from one place.
const DEFAULT_CENTER: [number, number] = [DEFAULT_LAT, DEFAULT_LNG];
const DEFAULT_ZOOM = 5;

// ── geocoding helpers ────────────────────────────────────────────────────────

async function reverseGeocode(
  lat: number,
  lng: number
): Promise<{ city: string; country: string; countryCode: string; streetAddress: string }> {
  try {
    const r = await fetch(
      `https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat=${lat}&lon=${lng}`,
      { headers: { "Accept-Language": "en" } }
    );
    const d: { address?: Record<string, string> } = await r.json();
    const a = d.address ?? {};
    const road = a.road ?? a.pedestrian ?? a.footway ?? "";
    return {
      city:          a.city ?? a.town ?? a.village ?? a.municipality ?? a.county ?? "",
      country:       a.country ?? "",
      countryCode:   (a.country_code ?? "").toUpperCase(),
      streetAddress: [road, a.house_number].filter(Boolean).join(" "),
    };
  } catch {
    return { city: "", country: "", countryCode: "", streetAddress: "" };
  }
}

async function detectIpLocation(): Promise<{ lat: number; lng: number } | null> {
  try {
    const r = await fetch("https://ipapi.co/json/");
    const d: { latitude?: number; longitude?: number } = await r.json();
    if (d.latitude != null && d.longitude != null) return { lat: d.latitude, lng: d.longitude };
  } catch { /* silent */ }
  return null;
}

// ── inner map helpers ────────────────────────────────────────────────────────

function ClickHandler({ onPin }: { onPin: (lat: number, lng: number) => void }) {
  useMapEvents({ click: (e) => onPin(e.latlng.lat, e.latlng.lng) });
  return null;
}

function FlyTo({ lat, lng, zoom }: { lat: number; lng: number; zoom: number }) {
  const map  = useMap();
  const prev = useRef("");
  useEffect(() => {
    const key = `${lat},${lng},${zoom}`;
    if (key !== prev.current) {
      prev.current = key;
      map.flyTo([lat, lng], zoom, { duration: 1.0 });
    }
  }, [map, lat, lng, zoom]);
  return null;
}

// ── public types ─────────────────────────────────────────────────────────────

export interface LocationPickerValue {
  lat:  number;
  lng:  number;
  city: string;
}

interface LocationPickerProps {
  value?:    LocationPickerValue;
  // streetAddress is the reverse-geocoded road (+ house number, if Nominatim has one) at
  // the pin's current position — "" when a pin has been placed but no road name resolved
  // (e.g. a rural point), so callers should only use it to overwrite their own address
  // field when it's non-empty, never to blank one out.
  onChange:  (val: LocationPickerValue & { streetAddress: string; countryCode: string }) => void;
  error?:    string;
  className?: string;
  /** The id of "Pin the centre of the map", so a form's error summary can lead there. */
  pinButtonId?: string;
}

// 32px with a mouse, 44px where the pointer is a finger. They wrap rather than overflow at large text.
const MAP_BUTTON = "h-auto min-h-8 whitespace-normal py-1 gap-1.5 text-xs shadow-md pointer-coarse:min-h-11";

// ── component ────────────────────────────────────────────────────────────────

export function LocationPicker({ value, onChange, error, className, pinButtonId }: LocationPickerProps) {
  const mapRef  = useRef<L.Map | null>(null);
  const errorId = useId();
  const hasInitial = value != null && !isNaN(value.lat) && !isNaN(value.lng) && value.lat !== 0;

  const [pin,       setPin]       = useState<[number, number] | null>(
    hasInitial ? [value.lat, value.lng] : null
  );
  const [label,     setLabel]     = useState<{ city: string; country: string } | null>(
    hasInitial && value.city ? { city: value.city, country: "" } : null
  );
  const [resolving, setResolving] = useState(false);
  const [flyTarget, setFlyTarget] = useState<{ lat: number; lng: number; zoom: number } | null>(
    hasInitial ? { lat: value.lat, lng: value.lng, zoom: 13 } : null
  );
  const [locating,  setLocating]  = useState(false);

  // Sync pin/label/flyTarget when value arrives externally (e.g. form reset from API).
  // useState only initialises once on mount; if value wasn't available then (async load),
  // this effect catches the update without needing a key-driven remount.
  useEffect(() => {
    if (value == null || isNaN(value.lat) || value.lat === 0) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setPin([value.lat, value.lng]);
    if (value.city) setLabel({ city: value.city, country: "" });
    setFlyTarget({ lat: value.lat, lng: value.lng, zoom: 13 });
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value?.lat, value?.lng]);

  // Auto-detect location on first mount when there's no existing pin
  useEffect(() => {
    if (hasInitial) return;
    if ("geolocation" in navigator) {
      navigator.geolocation.getCurrentPosition(
        (pos) => setFlyTarget({ lat: pos.coords.latitude, lng: pos.coords.longitude, zoom: 12 }),
        async () => {
          const loc = await detectIpLocation();
          if (loc) setFlyTarget({ lat: loc.lat, lng: loc.lng, zoom: 10 });
        },
        { timeout: 6000 }
      );
    } else {
      detectIpLocation().then((loc) => {
        if (loc) setFlyTarget({ lat: loc.lat, lng: loc.lng, zoom: 10 });
      });
    }
    // intentionally run once on mount only
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  async function handlePin(lat: number, lng: number) {
    setPin([lat, lng]);
    setResolving(true);
    const geo = await reverseGeocode(lat, lng);
    setResolving(false);
    setLabel(geo);
    onChange({ lat, lng, city: geo.city, streetAddress: geo.streetAddress, countryCode: geo.countryCode });
  }

  // The keyboard's way to place the pin: Leaflet moves the focused map with the arrow keys, this pins where it stands.
  function handlePinCentre() {
    const centre = mapRef.current?.getCenter().wrap(); // wrap: the map can be moved around the world more than once
    if (centre) void handlePin(centre.lat, centre.lng);
  }

  function handleUseMyLocation() {
    if (!("geolocation" in navigator)) return;
    setLocating(true);
    navigator.geolocation.getCurrentPosition(
      async (pos) => {
        setLocating(false);
        const { latitude: lat, longitude: lng } = pos.coords;
        setFlyTarget({ lat, lng, zoom: 15 });
        await handlePin(lat, lng);
      },
      () => setLocating(false),
      { timeout: 8000 }
    );
  }

  return (
    <div className={cn("@container space-y-1.5", className)}>
      {/* Map */}
      {/* isolate: Leaflet's panes and controls use z-indexes up to 1000; without their own stacking
          context they paint over any dropdown or dialog that opens above the map. */}
      <div className="relative isolate">
        <div className="h-[260px] overflow-hidden rounded-md border border-input">
        <MapContainer
          center={DEFAULT_CENTER}
          zoom={DEFAULT_ZOOM}
          className="h-full w-full"
          zoomControl
          // The wheel scrolls the page past the map. Zooming: the + and - buttons, a double click, a pinch.
          scrollWheelZoom={false}
          ref={(map) => {
            mapRef.current = map;
            const container = map?.getContainer();
            container?.setAttribute("role", "region");
            container?.setAttribute("aria-label", "Map: move it to your studio, then pin the centre");
          }}
        >
          <TileLayer
            attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>'
            url="https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png"
          />
          <ClickHandler onPin={handlePin} />
          {flyTarget && (
            <FlyTo lat={flyTarget.lat} lng={flyTarget.lng} zoom={flyTarget.zoom} />
          )}
          {pin && (
            <Marker
              position={pin}
              icon={PIN_ICON}
              draggable
              eventHandlers={{
                dragend: (e) => {
                  const { lat, lng } = (e.target as L.Marker).getLatLng();
                  handlePin(lat, lng);
                },
              }}
            />
          )}
        </MapContainer>
        </div>

        {/* Over the map where it is at least 24rem wide, else under it: on a phone, and on any screen at large text,
            two buttons and the hint would cover most of the map. left-14 keeps clear of Leaflet's zoom buttons. */}
        <div className="mt-2 flex flex-wrap gap-2 @sm:absolute @sm:top-2 @sm:right-2 @sm:left-14 @sm:z-[1000] @sm:mt-0 @sm:justify-end">
          <Button
            id={pinButtonId}
            type="button"
            size="sm"
            variant="secondary"
            className={MAP_BUTTON}
            onClick={handlePinCentre}
            aria-describedby={error ? errorId : undefined}
          >
            <Crosshair className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            Pin the centre of the map
          </Button>
          <Button
            type="button"
            size="sm"
            variant="secondary"
            className={MAP_BUTTON}
            onClick={handleUseMyLocation}
            disabled={locating}
          >
            {locating
              ? <Loader2 className="h-3.5 w-3.5 shrink-0 animate-spin" aria-hidden="true" />
              : <LocateFixed className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />}
            My location
          </Button>
        </div>

        {/* Hint before any pin */}
        {!pin && !locating && (
          // A pill over a wide map, clear of the map's credit line; a line under a narrow one (see the buttons above).
          <p className="mt-2 text-xs text-muted-foreground @sm:pointer-events-none @sm:absolute @sm:bottom-7 @sm:left-1/2 @sm:z-[1000] @sm:mt-0 @sm:w-max @sm:max-w-[calc(100%-24px)] @sm:-translate-x-1/2 @sm:rounded-full @sm:border @sm:bg-background/90 @sm:px-3 @sm:py-1 @sm:text-center @sm:shadow-sm @sm:backdrop-blur-sm">
            Click the map, or move it and choose 'Pin the centre of the map'
          </p>
        )}
      </div>

      {/* Summary row */}
      <div className="flex items-center justify-between text-xs px-0.5 min-h-4">
        <span
          className={cn(
            "flex items-center gap-1",
            error && !label ? "text-destructive-text" : "text-muted-foreground"
          )}
        >
          {resolving ? (
            <>
              <Loader2 className="h-3 w-3 animate-spin" />
              Resolving location…
            </>
          ) : label ? (
            <>
              <MapPin className="h-3 w-3 shrink-0" />
              <span>
                <strong>{label.city || "Unknown city"}</strong>
                {label.country && `, ${label.country}`}
              </span>
            </>
          ) : (
            <span id={error ? errorId : undefined}>{error ?? "No location pinned yet"}</span>
          )}
        </span>
        {pin && !resolving && (
          <span className="font-mono text-[11px] text-muted-foreground">
            {pin[0].toFixed(5)}, {pin[1].toFixed(5)}
          </span>
        )}
      </div>

      {/* Validation error when there's a pin but city is empty */}
      {error && label && (
        <p id={errorId} className="text-xs text-destructive-text">{error}</p>
      )}
    </div>
  );
}
