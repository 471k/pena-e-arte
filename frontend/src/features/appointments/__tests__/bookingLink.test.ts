import { describe, expect, it, vi } from "vitest";
import { renderHook } from "@testing-library/react";
import { readBookingLinkChoice, useApplyBookingLink, type BookingLinkChoice } from "@/features/appointments/bookingLink";

const LINK: BookingLinkChoice = { artistSlug: "luna", serviceId: "svc-1" };
const LISTS = { publicArtists: [{ artistId: "a-1", slug: "luna" }], offeredArtistIds: ["a-1"], offeredServiceIds: ["svc-1"] };

function setUp(first: Partial<Parameters<typeof useApplyBookingLink>[0]> = {}) {
  const chooseArtist = vi.fn();
  const chooseService = vi.fn();
  const base = { link: LINK, enabled: true, ...LISTS, chooseArtist, chooseService };
  const { rerender } = renderHook((over: Partial<typeof base>) => useApplyBookingLink({ ...base, ...over }), {
    initialProps: first as Partial<typeof base>,
  });
  return { chooseArtist, chooseService, rerender };
}

describe("readBookingLinkChoice", () => {
  it("reads both, either or neither; an empty value is no choice", () => {
    expect(readBookingLinkChoice(new URLSearchParams("studio=x&artist=luna&service=svc-1"))).toEqual(LINK);
    expect(readBookingLinkChoice(new URLSearchParams("studio=x&artist="))).toEqual({ artistSlug: null, serviceId: null });
  });
});

describe("useApplyBookingLink", () => {
  it("turns the slug into the artist's id and chooses both", () => {
    const { chooseArtist, chooseService } = setUp();
    expect(chooseArtist).toHaveBeenCalledExactlyOnceWith("a-1");
    expect(chooseService).toHaveBeenCalledExactlyOnceWith("svc-1");
  });

  it("waits for the lists, in whatever order they arrive", () => {
    const { chooseArtist, chooseService, rerender } = setUp({ publicArtists: undefined, offeredArtistIds: [], offeredServiceIds: [] });
    expect(chooseService).not.toHaveBeenCalled();
    rerender({ publicArtists: undefined });
    expect(chooseArtist).not.toHaveBeenCalled();
    expect(chooseService).toHaveBeenCalledTimes(1);
    rerender({});
    expect(chooseArtist).toHaveBeenCalledExactlyOnceWith("a-1");
    expect(chooseService).toHaveBeenCalledTimes(1);
  });

  it("chooses nothing while it isn't enabled: the lists can still be another studio's", () => {
    const { chooseArtist, chooseService, rerender } = setUp({ enabled: false });
    expect(chooseArtist).not.toHaveBeenCalled();
    expect(chooseService).not.toHaveBeenCalled();
    rerender({ enabled: true });
    expect(chooseArtist).toHaveBeenCalledTimes(1);
  });

  it("chooses once per visit, even when the lists come again (after a booking the form is empty once more)", () => {
    const { chooseArtist, rerender } = setUp();
    rerender({ offeredArtistIds: [] });
    rerender({ offeredArtistIds: ["a-1"] });
    expect(chooseArtist).toHaveBeenCalledTimes(1);
  });

  it("ignores an unknown artist or service, and one this studio doesn't offer", () => {
    expect(setUp({ link: { artistSlug: "nobody", serviceId: "svc-9" } }).chooseArtist).not.toHaveBeenCalled();
    const { chooseArtist, chooseService } = setUp({ offeredArtistIds: ["a-2"], offeredServiceIds: ["svc-2"] });
    expect(chooseArtist).not.toHaveBeenCalled();
    expect(chooseService).not.toHaveBeenCalled();
  });
});
