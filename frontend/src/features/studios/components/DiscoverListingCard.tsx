import { Loader2 } from "lucide-react";
import { toast } from "sonner";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { ToggleSwitch } from "@/shared/components/ui/toggle-switch";
import { useGetMyStudioQuery, useGetSetupReadinessQuery, useUpdateStudioDiscoverListingMutation } from "../studiosApi";
import { SUPPORT_VIEW_READ_ONLY_REASON, useSupportView } from "@/shared/hooks/useSupportView";

/**
 * The owner's choice to be found by people who are browsing: Discover (Studios tab and portfolio feed), the
 * Studio Map and search engines. Off takes the studio and its artists out of all of those; the studio page,
 * the artists' pages, the booking widget and every shared link keep working. Every plan has it. A studio with no artist
 * isn't shown there whatever the switch says (Phi, 23 Dec 2026), so the card says that too.
 */
export function DiscoverListingCard() {
  const { data: studio } = useGetMyStudioQuery();
  const [updateListing, { isLoading }] = useUpdateStudioDiscoverListingMutation();
  const supportView = useSupportView();

  // Older cached responses have no field: absent means listed, which is the default for every studio.
  const listed = studio?.listedOnDiscover !== false;
  const { data: readiness } = useGetSetupReadinessQuery(undefined, {
    skip: !studio || !listed || !studio.isPublished,
    // Adding an artist happens in another API slice, whose cache tags can't reach this answer.
    refetchOnMountOrArgChange: true,
  });
  const artists = readiness?.areas?.find((a) => a.area === "Artists");
  // Open with a detail means there is an artist who only lacks working hours: that studio is listed.
  const hasNoArtist = artists !== undefined && artists.state !== "Reviewed" && !artists.detail;

  if (!studio) return null;

  async function handleToggle() {
    try {
      await updateListing({ listedOnDiscover: !listed }).unwrap();
      toast.success(listed ? "Your studio is off Discover." : "Your studio is listed on Discover.");
    } catch {
      toast.error("That didn't save. Try again.");
    }
  }

  return (
    <Card data-testid="discover-listing-card" data-support-target="discover-listing">
      <CardHeader>
        <CardTitle className="text-base">Discover listing</CardTitle>
      </CardHeader>
      <CardContent>
        <div className="flex items-center justify-between gap-4">
          <div className="space-y-0.5">
            <p className="text-sm font-medium">List my studio on Discover</p>
            <p id="discover-listing-description" className="text-xs text-muted-foreground">
              On: once your studio has an artist, it and its artists show on Discover, on the Studio Map and in search engines.
              Off: they are left out of all three. Your studio page, your artists' pages, your booking
              widget, your QR code and every link you share keep working, so the clients you send there
              can still book.
            </p>
            {!listed && (
              <p className="text-xs text-muted-foreground mt-1">
                Not listed: only people who have your link find your pages. A search engine that already
                knows a page can take a few weeks to drop it.
              </p>
            )}
            {listed && !studio.isPublished && (
              <p className="text-xs text-warning-text dark:text-amber-400 mt-1">
                Your studio isn't on the Map or the Studios tab yet. Save a real city and map location in
                Business details and it appears.
              </p>
            )}
            {listed && studio.isPublished && hasNoArtist && (
              <p className="text-xs text-warning-text mt-1">
                Your studio isn't on Discover or the Map yet: it has no artist. Add one and it appears.
              </p>
            )}
          </div>

          {isLoading
            ? <Loader2 className="h-4 w-4 animate-spin text-muted-foreground shrink-0" />
            : (
              <ToggleSwitch
                checked={listed}
                onChange={handleToggle}
                disabled={supportView}
                aria-label="List my studio on Discover"
                aria-describedby={supportView ? "discover-listing-support-reason" : "discover-listing-description"}
              />
            )
          }
        </div>
        {supportView && (
          <p id="discover-listing-support-reason" className="mt-2 text-xs text-muted-foreground">{SUPPORT_VIEW_READ_ONLY_REASON}</p>
        )}
      </CardContent>
    </Card>
  );
}
