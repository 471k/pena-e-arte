import { Link } from "react-router-dom";
import { CONTAINER } from "@/features/public/publicLayout";
import { adPixelId } from "@/shared/ads/adPixelId";
import { openCookieSettings } from "@/shared/ads/cookieSettings";

// Site-wide legal footer: links to the four policy pages and Contact, on every public route.
// Entity-level trader disclosure (NIPT) lives on the Privacy/Terms
// pages instead of here — deliberately removed from the site-wide footer.

const POLICY_LINKS: ReadonlyArray<{ to: string; label: string }> = [
  { to: "/privacy", label: "Privacy Policy" },
  { to: "/terms", label: "Studio Terms" },
  { to: "/client-terms", label: "Client Terms" },
  { to: "/refund-policy", label: "Refund Policy" },
  { to: "/contact", label: "Contact" },
];

// The pages for studios (STUDIO-PAGES, 22 Dec 2026). Their header has no "Discover", so someone looking for a studio finds
// the way here, first.
const STUDIO_LINKS: typeof POLICY_LINKS = [{ to: "/discover", label: "Find a studio" }, ...POLICY_LINKS];

const LARGE_LINK =
  "inline-flex min-h-11 items-center rounded-sm underline-offset-4 transition-colors hover:text-foreground hover:underline " +
  "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";
const SMALL_LINK = "underline-offset-2 transition-colors hover:text-foreground hover:underline";

/** Opens the cookie notice again (META-PIXEL). A button that looks like the links beside it: it leads nowhere. Only where
 *  there is a choice to change. */
function CookieSettings({ className }: { className: string }) {
  if (!adPixelId()) return null;
  return (
    <button type="button" className={className} onClick={(event) => openCookieSettings(event.currentTarget)}>
      Cookie settings
    </button>
  );
}

interface SiteFooterProps {
  /** "studio" and "account": left-aligned on the page's own line, 16px text and 44px links. "account" (sign-in, sign-up
   *  and the password pages) has no "Find a studio": Discover is in their header. */
  variant?: "default" | "studio" | "account";
}

export function SiteFooter({ variant = "default" }: SiteFooterProps = {}) {
  const currentYear: number = new Date().getFullYear();

  if (variant !== "default") {
    const links = variant === "studio" ? STUDIO_LINKS : POLICY_LINKS;
    return (
      <footer className="help-room border-t border-rule bg-background text-muted-foreground" aria-label="Site footer">
        <div className={`${CONTAINER} flex flex-wrap items-center justify-between gap-x-8 gap-y-2 py-6`}>
          <nav aria-label="Site links" className="flex min-w-0 flex-wrap items-center gap-x-6">
            {links.map((link) => (
              <Link key={link.to} to={link.to} className={LARGE_LINK}>
                {link.label}
              </Link>
            ))}
            <CookieSettings className={LARGE_LINK} />
          </nav>
          <p>© {currentYear} TattooOS</p>
        </div>
      </footer>
    );
  }

  return (
    <footer
      className="help-room border-t border-border/40 bg-background/95 px-4 py-6 text-center text-xs text-muted-foreground"
      aria-label="Site footer"
    >
      <nav
        aria-label="Legal and policy links"
        className="mb-3 flex flex-wrap items-center justify-center gap-x-4 gap-y-1.5"
      >
        {POLICY_LINKS.map((link) => (
          <Link key={link.to} to={link.to} className={SMALL_LINK}>
            {link.label}
          </Link>
        ))}
        <CookieSettings className={SMALL_LINK} />
      </nav>
      <p className="leading-relaxed">© {currentYear} TattooOS</p>
    </footer>
  );
}
