import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";

import { LocationPicker } from "../location-picker";
import { DEFAULT_LAT, DEFAULT_LNG } from "@/features/public/defaultLocation";

// ── Mock react-leaflet: jsdom has no layout, and the map itself is not under test ──────────────────

const flyTo = vi.fn();

vi.mock("react-leaflet", () => ({
  MapContainer: ({ children, center, zoom }: { children: React.ReactNode; center: [number, number]; zoom: number }) => (
    <div data-testid="map-container" data-center={center.join(",")} data-zoom={zoom}>{children}</div>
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
    expect(screen.getByText("Click the map to pin your studio")).toBeInTheDocument();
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
