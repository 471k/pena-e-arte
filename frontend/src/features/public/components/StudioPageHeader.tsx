import { Link, useLocation } from "react-router-dom";
import { useAppSelector } from "@/app/hooks";
import { cn } from "@/shared/utils/cn";
import { TRIAL_CTA } from "../pricingCopy";
import { CONTAINER } from "../publicLayout";
import { AuthenticatedNav, BrandMark } from "./PublicPageHeader";

const LINKS = [["/features", "Features"], ["/pricing", "Pricing"], ["/faq", "FAQ"]] as const;

// 44px high at every width. The mark for "you are here" is the underline and aria-current, not the colour alone.
const LINK: string =
  "inline-flex min-h-11 items-center rounded-sm px-2 text-sm font-medium text-muted-foreground hover:text-foreground " +
  "min-[900px]:px-3.5 min-[900px]:text-base " +
  "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring " +
  "aria-[current]:text-foreground aria-[current]:underline aria-[current]:decoration-primary aria-[current]:decoration-2 " +
  "aria-[current]:underline-offset-8";

/** "page" on the page itself; the /use/* pages belong to Features, which is marked without claiming to be the page. */
function current(to: string, pathname: string): "page" | "true" | undefined {
  if (pathname === to) return "page";
  return to === "/features" && pathname.startsWith("/use/") ? "true" : undefined;
}

/**
 * The header of the six pages for studios. The logo stands on the same line as the page's h1 (CONTAINER). One row at
 * every width from 320px; from 700px there is room for the trial button, and below that the page's own is on the first
 * screen. The row and the links may wrap, for 200% text (WCAG 1.4.10). Not pinned on a short window, like the others.
 *
 * Not pinned where it wraps either (23 Dec 2026): on a small phone at 200% text it and the cookie notice covered the whole
 * page. Text size is what a media query can't see, so this asks the page root, which must be a size container
 * (`@container`, StudioContentLayout). Measured in Chromium with the micro mark: the row needs 18rem signed out and just
 * over 17rem signed in, so one width does for both.
 */
export function StudioPageHeader() {
  const token = useAppSelector((s) => s.auth.token);
  const user  = useAppSelector((s) => s.auth.user);
  const role  = useAppSelector((s) => s.auth.role);
  const { pathname } = useLocation();

  return (
    <header
      className="sticky short-viewport:relative @max-[18rem]:relative top-0 z-[100] border-b border-rule bg-background/95 backdrop-blur-sm"
      aria-label="Site header"
    >
      <div className={cn(CONTAINER, "flex flex-wrap items-center justify-between gap-y-1 py-1.5 min-[900px]:py-2.5")}>
        <BrandMark fullFrom={448} surface="dark" />

        <nav className="-mr-2 flex flex-wrap items-center justify-end min-[700px]:mr-0" aria-label="Site navigation">
          {LINKS.map(([to, label]) => (
            <Link key={to} to={to} aria-current={current(to, pathname)} className={LINK}>{label}</Link>
          ))}
          {token ? (
            <AuthenticatedNav user={user} role={role} />
          ) : (
            <>
              <Link to="/login" className={LINK}>Sign in</Link>
              <Link
                to="/register"
                className="ml-2 hidden min-h-11 items-center rounded-sm bg-primary px-4 text-base font-semibold text-primary-foreground
                           hover:bg-primary-hover min-[700px]:inline-flex
                           focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2
                           focus-visible:ring-offset-background"
              >
                {TRIAL_CTA}
              </Link>
            </>
          )}
        </nav>
      </div>
    </header>
  );
}
