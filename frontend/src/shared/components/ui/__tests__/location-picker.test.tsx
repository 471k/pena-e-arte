import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import { LocationPicker } from "../location-picker";
import { DEFAULT_LAT, DEFAULT_LNG } from "@/features/public/defaultLocation";

// ── Mock react-leaflet: jsdom has no layout, and the map itself is not under test ──────────────────

const flyTo = vi.fn();
/** Where the map stands now: not where it opened. Past 180 degrees, as after moving it around the world. */
const mapCentre = { lat: 41.5, lng: 379.5, wrap: () => ({ lat: 41.5, lng: 19.5 }) };

type FakeMap = { getContainer: () => HTMLElement; getCenter: () => typeof mapCentre };

vi.mock("react-leaflet", () => ({
  MapContainer: ({ children, center, zoom, scrollWheelZoom, ref }: {
    children: React.ReactNode; center: [number, number]; zoom: number; scrollWheelZoom?: boolean;
    ref?: (map: FakeMap | null) => void;
  }) => (
    <div
      data-testid="map-container"
      data-center={center.join(",")}
      data-zoom={zoom}
      data-wheel-zoom={String(scrollWheelZoom ?? true)}
      ref={(element) => ref?.(element && { getContainer: () => element, getCenter: () => mapCentre })}
    >
      {children}
    </div>
  ),
  TileLayer:    () => <div data-testid="tile-layer" />,
  Marker:       ({ position }: { position: [number, number] }) => (
    <div data-testid="marker" data-position={position.join(",")} />
  ),
  useMap:       () => ({ flyTo }),
  useMapEvents: () => null,
}));

vi.mock("leaflet", () => ({
  default: { divIcon: () => ({}) },
  divIcon: () => ({}),
}));

type PositionCallback = (pos: { coords: { latitude: number; longitude: number } }) => void;
type ErrorCallback = () => void;

function stubGeolocation(impl: (ok: PositionCallback, fail: ErrorCallback) => void) {
  const getCurrentPosition = vi.fn(impl);
  vi.stubGlobal("navigator", { ...navigator, geolocation: { getCurrentPosition } });
  return getCurrentPosition;
}

describe("LocationPicker default location", () => {
  beforeEach(() => {
    flyTo.mockClear();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("opens on Tirana when there is no pin and the visitor's position never arrives", () => {
    // Geolocation that neither answers nor fails: the picker is left on its own default.
    stubGeolocation(() => {});

    render(<LocationPicker onChange={vi.fn()} />);

    expect(screen.getByTestId("map-container")).toHaveAttribute("data-center", `${DEFAULT_LAT},${DEFAULT_LNG}`);
    expect(screen.getByTestId("map-container")).toHaveAttribute("data-center", "41.3275,19.8187");
    expect(screen.queryByTestId("marker")).not.toBeInTheDocument();
    expect(flyTo).not.toHaveBeenCalled();
    expect(screen.getByText("Click the map, or move it and choose 'Pin the centre of the map'")).toBeInTheDocument();
  });

  it("stays on Tirana when geolocation is refused and the IP lookup finds nothing", async () => {
    stubGeolocation((_ok, fail) => fail());
    const fetchMock = vi.fn().mockRejectedValue(new Error("offline"));
    vi.stubGlobal("fetch", fetchMock);

    render(<LocationPicker onChange={vi.fn()} />);

    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(screen.getByTestId("map-container")).toHaveAttribute("data-center", "41.3275,19.8187");
    expect(flyTo).not.toHaveBeenCalled();
  });

  it("opens on Tirana in a browser with no geolocation at all", async () => {
    vi.stubGlobal("navigator", { userAgent: "test" });
    const fetchMock = vi.fn().mockRejectedValue(new Error("offline"));
    vi.stubGlobal("fetch", fetchMock);

    render(<LocationPicker onChange={vi.fn()} />);

    await waitFor(() => expect(fetchMock).toHaveBeenCalled());
    expect(screen.getByTestId("map-container")).toHaveAttribute("data-center", "41.3275,19.8187");
  });

  it("still moves to the visitor's own position when the browser gives one", async () => {
    stubGeolocation((ok) => ok({ coords: { latitude: 42.4411, longitude: 19.2636 } }));

    render(<LocationPicker onChange={vi.fn()} />);

    await waitFor(() => expect(flyTo).toHaveBeenCalledWith([42.4411, 19.2636], 12, { duration: 1.0 }));
  });

  it("shows a studio's saved pin instead of the default, and does not ask for the visitor's position", async () => {
    const getCurrentPosition = stubGeolocation(() => {});

    render(<LocationPicker value={{ lat: 40.6401, lng: 22.9444, city: "Thessaloniki" }} onChange={vi.fn()} />);

    expect(screen.getByTestId("marker")).toHaveAttribute("data-position", "40.6401,22.9444");
    await waitFor(() => expect(flyTo).toHaveBeenCalledWith([40.6401, 22.9444], 13, { duration: 1.0 }));
    expect(getCurrentPosition).not.toHaveBeenCalled();
  });
});

describe("LocationPicker without a mouse", () => {
  const address = {
    city: "Durrës", country: "Albania", country_code: "al", road: "Rruga Taulantia", house_number: "7",
  };

  beforeEach(() => {
    stubGeolocation(() => {});
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ json: () => Promise.resolve({ address }) }));
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("pins the centre of the map, as a click there would", async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<LocationPicker onChange={onChange} />);

    await user.click(screen.getByRole("button", { name: "Pin the centre of the map" }));

    await waitFor(() => expect(onChange).toHaveBeenCalledWith({
      lat: 41.5, lng: 19.5, city: "Durrës", streetAddress: "Rruga Taulantia 7", countryCode: "AL",
    }));
    expect(screen.getByTestId("marker")).toHaveAttribute("data-position", "41.5,19.5");
  });

  it("names the map and what to do with it", () => {
    render(<LocationPicker onChange={vi.fn()} />);

    expect(screen.getByRole("region", { name: "Map: move it to your studio, then pin the centre" }))
      .toBe(screen.getByTestId("map-container"));
  });

  it("leaves the mouse wheel to the page", () => {
    render(<LocationPicker onChange={vi.fn()} />);

    expect(screen.getByTestId("map-container")).toHaveAttribute("data-wheel-zoom", "false");
  });

  it("ties a missing pin's message to the button that fixes it, which a form can link to", () => {
    render(<LocationPicker onChange={vi.fn()} error="Place your studio on the map" pinButtonId="pin" />);

    const button = screen.getByRole("button", { name: "Pin the centre of the map" });
    expect(button).toHaveAttribute("id", "pin");
    expect(button).toHaveAccessibleDescription("Place your studio on the map");
  });
});
