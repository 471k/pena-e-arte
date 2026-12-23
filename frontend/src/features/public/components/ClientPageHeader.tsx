import { Link } from "react-router-dom";
import { useAppSelector } from "@/app/hooks";
import { cn } from "@/shared/utils/cn";
import { CONTAINER } from "../publicLayout";
import { AuthenticatedNav, BrandMark } from "./PublicPageHeader";

const LINK: string =
  "min-h-11 items-center rounded-sm font-medium focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";
const PLAIN: string = cn("inline-flex text-muted-foreground hover:text-foreground", LINK);

/**
 * The header of the pages a client books on: a studio's page, an artist's page and the signed-out booking form
 * (STUDIO-ARTIST-BOOK, 23 Dec 2026). The logo stands on the same line as the page (CONTAINER).
 *
 * Every width here is a container query in rem, so it follows the text size as well as the window; a media query sees
 * only the window. The page's root must be a size container (`@container`, ClientPageLayout). Measured in Chromium:
 * signed out the row needs just under 20rem, signed in just under 12rem. Below that it wraps, and there it lets go of the top: pinned, it and the
 * Book bar left 6px of the page on a small phone at 200% text.
 */
export function ClientPageHeader() {
  const token = useAppSelector((s) => s.auth.token);
  const user  = useAppSelector((s) => s.auth.user);
  const role  = useAppSelector((s) => s.auth.role);

  return (
    <header
      className={cn(
        "sticky short-viewport:relative top-0 z-[100] border-b border-rule bg-background/95 backdrop-blur-sm",
        token ? "@max-[12rem]:relative" : "@max-[20rem]:relative",
      )}
      aria-label="Site header"
    >
      <div className={cn(CONTAINER, "flex flex-wrap items-center justify-between gap-x-3 py-2.5")}>
        <BrandMark fullFrom="29rem" surface="dark" />
        <nav className="flex flex-wrap items-center gap-x-3 @min-[24rem]:gap-x-4 @min-[56rem]:gap-x-6" aria-label="Site navigation">
          <Link to="/discover" className={PLAIN}>Discover</Link>
          {token ? (
            <AuthenticatedNav user={user} role={role} />
          ) : (
            <>
              <Link to="/login" className={PLAIN}>Sign in</Link>
              {/* Phones: the sign-in page leads to it (S4). */}
              <Link to="/client-register" className={cn(PLAIN, "hidden @min-[40rem]:inline-flex")}>Sign up</Link>
              <Link
                to="/features"
                className={cn(LINK, "inline-flex border border-border px-2.5 text-foreground hover:bg-accent @min-[24rem]:px-3 @min-[56rem]:px-4")}
              >
                For studios
              </Link>
            </>
          )}
        </nav>
      </div>
    </header>
  );
}
