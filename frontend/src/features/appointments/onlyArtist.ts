import { useEffect } from "react";

interface OnlyArtistOptions {
  /** Every artist the form offers, once the list is there. */
  offeredArtistIds: readonly string[] | undefined;
  artistId:         string | null | undefined;
  bookAnyArtist:    boolean;
  /** Must use `setValue` without `shouldDirty`: a form nobody has touched must not ask before the visitor leaves. */
  chooseArtist:     (artistId: string) => void;
}

/**
 * A studio with one artist: the form chooses them and doesn't ask (STUDIO-ARTIST-BOOK S5). An artist who is already in the
 * form (a link, a waitlist claim, a draft) stays. Returns whether the form leaves the artist question out.
 */
export function useOnlyArtist({ offeredArtistIds, artistId, bookAnyArtist, chooseArtist }: OnlyArtistOptions): boolean {
  const onlyId = offeredArtistIds?.length === 1 ? offeredArtistIds[0] : null;
  const unanswered = !artistId && !bookAnyArtist;

  // Approved useEffect: writes the one possible answer into the form once the list is there, and again after a reset. It
  // fetches nothing.
  useEffect(() => {
    if (onlyId !== null && unanswered) chooseArtist(onlyId);
  }, [onlyId, unanswered, chooseArtist]);

  // Someone else in the form, for example an artist a draft kept who has left since: then the person has to choose.
  return onlyId !== null && (unanswered || bookAnyArtist || artistId === onlyId);
}

/** What "Session" asks for, under its heading. */
export function sessionDescription({ asksWho, hasServices }: { asksWho: boolean; hasServices: boolean }): string {
  if (asksWho) return "Who, what and when.";
  return hasServices ? "What and when." : "When, and for how long.";
}

/** Under "Date and time": whose clock it is, and that the list isn't the only way. */
export function studioTimesHint(city: string | null | undefined): string {
  return `Times are the studio's${city ? `, in ${city}` : ""}. Another start time? Type it here.`;
}
