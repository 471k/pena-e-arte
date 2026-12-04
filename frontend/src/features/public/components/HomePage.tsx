import { Link } from "react-router-dom";
import { PublicContentLayout } from "./PublicContentLayout";
import { SITE_TAGLINE, SITE_META_DESCRIPTION } from "@/shared/constants/legalEntity";
import { buttonVariants } from "@/shared/components/ui/button";
import {
  HOME_HEADLINE,
  HOME_SUBLINE,
  HOME_STUDIOS_HEADING,
  HOME_STUDIOS_SENTENCE,
  HOME_STUDIOS_ACTION,
} from "../homeCopy";

const BAND_LINK: string = "text-link underline underline-offset-2";

// First-touch public landing surface for unauthenticated root visits (signed-in users are redirected
// by IndexRedirect and never see it). Clients first since LP1 (2026-12-04): one main action, Discover
// studios; the studio owners' path is the "For studios" band below it and the header's "For studios"
// link. The logo in the header names the product, so the page's h1 is a line for clients (D4).
export function HomePage() {
  return (
    <PublicContentLayout title={SITE_TAGLINE} description={SITE_META_DESCRIPTION} canonicalPath="/">
      <h1 className="text-3xl font-semibold tracking-tight">{HOME_HEADLINE}</h1>
      <p className="mt-3 text-muted-foreground">{HOME_SUBLINE}</p>

      <div className="mt-6">
        <Link to="/discover" className={buttonVariants({ variant: "default", size: "lg", wrapLabel: true })}>
          Discover studios
        </Link>
      </div>

      <section aria-labelledby="home-for-studios" className="mt-12 border-t pt-8">
        <h2 id="home-for-studios" className="text-xl font-semibold">
          {HOME_STUDIOS_HEADING}
        </h2>
        <p className="mt-2 text-muted-foreground">{HOME_STUDIOS_SENTENCE}</p>
        <div className="mt-4">
          <Link to="/features" className={buttonVariants({ variant: "outline", wrapLabel: true })}>
            {HOME_STUDIOS_ACTION}
          </Link>
        </div>

        {/* Policy links are not repeated here — SiteFooter (below, via PublicContentLayout) already
            renders them identically on every public page, Home included; a second copy on this page
            was pure duplication (found 2026-09-27, both rows visible on screen at once). */}
        <nav aria-label="For studios" className="mt-6 flex flex-wrap gap-x-4 gap-y-2 text-sm">
          <Link to="/features" className={BAND_LINK}>
            Features
          </Link>
          <Link to="/pricing" className={BAND_LINK}>
            Pricing
          </Link>
          <Link to="/faq" className={BAND_LINK}>
            FAQ
          </Link>
        </nav>
      </section>
    </PublicContentLayout>
  );
}
