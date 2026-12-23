import { Link } from "react-router-dom";
import { BrandMark } from "@/features/public/components/PublicPageHeader";
import { CONTAINER } from "@/features/public/publicLayout";
import { cn } from "@/shared/utils/cn";

const LINK: string =
  "inline-flex min-h-11 items-center rounded-sm font-medium focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

/**
 * The header of the account pages (sign-in, client and studio sign-up, the password and email-link pages). They have no
 * layout of their own, so this is the way back to the rest of the site. Always on the ink ground, so the light logo.
 * The logo stands on the same line as the form (CONTAINER).
 */
export function GuestAuthHeader() {
  return (
    <header
      className="sticky short-viewport:relative top-0 z-20 border-b border-rule bg-background/95 backdrop-blur-sm"
      aria-label="Site header"
    >
      <div className={cn(CONTAINER, "flex flex-wrap items-center justify-between gap-x-4 py-2.5")}>
        <BrandMark fullFrom={390} surface="dark" />
        <nav className="flex flex-wrap items-center gap-x-3.5 min-[900px]:gap-x-6" aria-label="Site navigation">
          <Link to="/discover" className={cn(LINK, "text-muted-foreground hover:text-foreground")}>Discover</Link>
          <Link to="/features" className={cn(LINK, "border border-border px-3 text-foreground hover:bg-accent min-[900px]:px-4")}>
            For studios
          </Link>
        </nav>
      </div>
    </header>
  );
}
