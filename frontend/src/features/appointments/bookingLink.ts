import { useEffect, useRef } from "react";

/**
 * What a booking link chose: `/book?studio=…&artist=<slug>&service=<id>` (STUDIO-PAGE S11). The studio and artist
 * pages write these links; both booking forms read them here.
 */
export interface BookingLinkChoice {
  artistSlug: string | null;
  serviceId:  string | null;
}

export function readBookingLinkChoice(params: URLSearchParams): BookingLinkChoice {
  return { artistSlug: params.get("artist") || null, serviceId: params.get("service") || null };
}

interface ApplyBookingLinkOptions {
  link: BookingLinkChoice;
  /** False while the form's lists may still belong to another studio, and whenever the form opened with something of
   *  its own to show: a waitlist claim, a flash design or a resumed draft. */
  enabled: boolean;
  /** The public studio's artists: the only list that has both the link's slug and the form's artist id. */
  publicArtists: ReadonlyArray<{ artistId: string; slug: string }> | undefined;
  /** What the form itself offers. An artist or service it doesn't offer is ignored without a word. */
  offeredArtistIds:  readonly string[];
  offeredServiceIds: readonly string[];
  /** Both must use `setValue` without `shouldDirty`: opening a link isn't typing, and a form that counts as touched saves
   *  a draft and asks before the visitor leaves. Both must leave alone what the person has already chosen. */
  chooseArtist:  (artistId: string) => void;
  chooseService: (serviceId: string) => void;
}

/** Applies the link's choices once each, when the lists that hold them have loaded. Later changes are the person's. */
export function useApplyBookingLink({
  link, enabled, publicArtists, offeredArtistIds, offeredServiceIds, chooseArtist, chooseService,
}: ApplyBookingLinkOptions): void {
  const artistApplied  = useRef(false);
  const serviceApplied = useRef(false);

  const linkedArtistId = publicArtists?.find((a) => a.slug === link.artistSlug)?.artistId;
  const artistId  = enabled && linkedArtistId && offeredArtistIds.includes(linkedArtistId) ? linkedArtistId : null;
  const serviceId = enabled && link.serviceId && offeredServiceIds.includes(link.serviceId) ? link.serviceId : null;

  // Approved useEffect: writes the URL's choice into the form once its lists are there. It fetches nothing.
  useEffect(() => {
    if (artistId !== null && !artistApplied.current) {
      artistApplied.current = true;
      chooseArtist(artistId);
    }
    if (serviceId !== null && !serviceApplied.current) {
      serviceApplied.current = true;
      chooseService(serviceId);
    }
  }, [artistId, serviceId, chooseArtist, chooseService]);
}
