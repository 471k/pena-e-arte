/**
 * How a flash design travels from an artist's page to a booking form: "Book this design" opens
 * `/book?studio=…&artist=…` with this object in router state (ArtistPortfolioPage). Signed in, the form then books it
 * through RequestCatalogDesignCommand; that needs an account, so signed out the design goes along in the request's words.
 */
export interface FlashDesignHandoff {
  id:       string;
  title:    string;
  imageUrl: string | null;
}

/** Reads the design out of router state, or null when the visit didn't come from one. */
export function readFlashDesignHandoff(state: unknown): FlashDesignHandoff | null {
  if (typeof state !== "object" || state === null) return null;
  const { flashDesignId, flashDesignTitle, flashDesignImageUrl } = state as Record<string, unknown>;
  if (typeof flashDesignId !== "string" || flashDesignId.length === 0) return null;
  return {
    id:       flashDesignId,
    title:    typeof flashDesignTitle === "string" ? flashDesignTitle : "",
    imageUrl: typeof flashDesignImageUrl === "string" && flashDesignImageUrl.length > 0 ? flashDesignImageUrl : null,
  };
}
