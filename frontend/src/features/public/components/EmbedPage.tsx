import { useParams } from "react-router-dom";
import { CalendarDays, MapPin } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { TattooOSLogo } from "@/shared/components/TattooOSLogo";
import { apiErrorBody } from "@/shared/utils/apiError";
import { useGetPublicStudioQuery, type PublicArtistSummary } from "../publicApi";

const EMBED_BASE = import.meta.env.VITE_PUBLIC_URL ?? window.location.origin;

function EmbedSkeleton() {
  return (
    <div className="min-h-screen bg-background flex flex-col" aria-label="Loading booking widget">
      <Skeleton className="h-32 w-full rounded-none" />
      <div className="flex-1 px-4 py-5 space-y-4">
        <div className="space-y-2">
          <Skeleton className="h-5 w-36" />
          <Skeleton className="h-3 w-20" />
          <Skeleton className="h-3 w-full" />
        </div>
        <Skeleton className="h-10 w-full rounded-md" />
        <div className="space-y-2">
          <Skeleton className="h-3 w-16" />
          <Skeleton className="h-12 w-full rounded-md" />
          <Skeleton className="h-12 w-full rounded-md" />
        </div>
      </div>
    </div>
  );
}

function isEmbedded(): boolean {
  try {
    return window.self !== window.top;
  } catch {
    return true;
  }
}

function ArtistPill({ artist }: { artist: PublicArtistSummary }) {
  return (
    <div className="flex items-center gap-2 rounded-md border px-3 py-2 text-sm">
      <div className="h-7 w-7 rounded-full bg-muted flex items-center justify-center text-xs font-medium shrink-0">
        {artist.name.charAt(0).toUpperCase()}
      </div>
      <div className="min-w-0">
        <p className="font-medium leading-tight truncate">{artist.name}</p>
        {artist.bio && (
          <p className="text-xs text-muted-foreground line-clamp-1">{artist.bio}</p>
        )}
      </div>
    </div>
  );
}

export function EmbedPage() {
  const { studioSlug = "" } = useParams<{ studioSlug: string }>();
  const embedded = isEmbedded();
  const { currentData: studio, error, isFetching, refetch } = useGetPublicStudioQuery(studioSlug, { skip: !studioSlug });

  if (!studio && !error) return <EmbedSkeleton />;

  if (!studio) {
    // Only the server's 404 says that the studio doesn't exist. Anything else (429, our own fault, no connection) can be
    // tried again.
    const missing = apiErrorBody(error)?.status === 404;
    return (
      <div
        className="flex flex-col items-center justify-center gap-3 min-h-screen bg-background px-4 text-center"
        role="alert"
        aria-live="polite"
      >
        <p className="text-sm text-muted-foreground">{missing ? "Studio not found." : "This didn’t load."}</p>
        {!missing && (
          <Button variant="outline" size="lg" loading={isFetching} onClick={() => void refetch()}>
            {isFetching ? "Trying again…" : "Try again"}
          </Button>
        )}
      </div>
    );
  }

  const studioPageUrl = `${EMBED_BASE}/s/${studio.slug}`;

  function handleBook() {
    if (embedded) {
      window.open(studioPageUrl, "_blank", "noopener,noreferrer");
    } else {
      window.location.href = studioPageUrl;
    }
  }

  return (
    <div className="min-h-screen bg-background flex flex-col">
      {studio.coverImageUrl && (
        <div className="h-32 bg-muted overflow-hidden shrink-0">
          <img
            src={studio.coverImageUrl}
            alt={studio.name}
            className="w-full h-full object-cover"
          />
        </div>
      )}

      <div className="flex-1 px-4 py-5 space-y-4">
        <div className="space-y-1">
          <h1 className="text-lg font-semibold tracking-tight">{studio.name}</h1>
          <div className="flex items-center gap-1 text-xs text-muted-foreground">
            <MapPin className="h-3 w-3" />
            <span>{studio.city}</span>
          </div>
          {studio.description && (
            <p className="text-xs text-muted-foreground">{studio.description}</p>
          )}
        </div>

        {studio.showBookingCta && (
          <Button className="w-full gap-2" onClick={handleBook}>
            <CalendarDays className="h-4 w-4" />
            Book an appointment
          </Button>
        )}

        <div className="space-y-2">
          <p className="text-xs font-medium text-muted-foreground uppercase tracking-wide">Our artists</p>
          {studio.artists.length > 0 ? (
            <div className="space-y-2">
              {studio.artists.map((a) => (
                <ArtistPill key={a.artistId} artist={a} />
              ))}
            </div>
          ) : (
            <p className="text-xs text-muted-foreground">Artists being added soon.</p>
          )}
        </div>
      </div>

      {/* The embed sits on the studio's own website, so it follows the studio's branding switch, as its
          emails, consent forms and receipts do (Decisions Log, 14 Nov 2026). The Book button opens the studio
          page on tattooos.co, which never has the line: its header and footer say whose site it is (23 Dec 2026). */}
      {studio.showPlatformBranding && (
        <footer className="px-4 py-3 border-t text-center">
          <a
            href="https://app.tattooos.co"
            target="_blank"
            rel="noopener noreferrer"
            aria-label="Powered by TattooOS"
            // Brand master 1.0.0 badge. min-h-11: a 44px target around the 33px-tall lockup.
            className="inline-flex min-h-11 items-center text-xs text-muted-foreground hover:underline"
          >
            <TattooOSLogo variant="poweredBy" decorative />
          </a>
        </footer>
      )}
    </div>
  );
}
