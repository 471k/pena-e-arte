import { useEffect, useRef, useState } from "react";
import { Link, useNavigate }           from "react-router-dom";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { getRoleRedirectPath }           from "@/app/router";
import { signOut }                       from "@/features/auth/signOut";
import type { Role }                     from "@/shared/types/roles";
import { cn }                            from "@/shared/utils/cn";
import { TattooOSLogo, type TattooOSLogoSurface } from "@/shared/components/TattooOSLogo";

// ── Brand mark ─────────────────────────────────────────────────────────────────

/**
 * Where the small lockup gives way to the 20px micro mark, per header: the narrowest window in which the lockup and the
 * signed-out links, each header's widest, stand in one row at 100% text (HEADER-TWO-ROWS, Dec 2026). Leave room for the
 * letters: a system that rounds their widths to whole pixels needs up to 1px more for each one, so a value measured on one
 * machine wraps on another. Needed as measured, and with every letter rounded up: Discover ("Map · Sign in · Sign up ·
 * For studios") 448 and 461px, this file's header ("Discover · Sign in · Sign up · For studios") 472 and 488px, the pages
 * for studios ("Features · Pricing · FAQ · Sign in") 417 and 434px, the account pages' two links 371 and 384px.
 * Static class strings, so Tailwind generates them. Its max-[464px] is `width < 464px`: at 464 the lockup shows.
 * "29rem" is ClientPageHeader's (23 Dec 2026) and asks the page's root, a size container, so it also gives way for large
 * text: the lockup is an image and keeps its 141px while the links beside it grow.
 */
const BRAND_SWAP = {
  360: { full: "inline-flex max-[359px]:hidden", micro: "hidden max-[359px]:inline-flex" },
  390: { full: "inline-flex max-[389px]:hidden", micro: "hidden max-[389px]:inline-flex" },
  448: { full: "inline-flex max-[448px]:hidden", micro: "hidden max-[448px]:inline-flex" },
  464: { full: "inline-flex max-[464px]:hidden", micro: "hidden max-[464px]:inline-flex" },
  488: { full: "inline-flex max-[488px]:hidden", micro: "hidden max-[488px]:inline-flex" },
  "29rem": { full: "hidden @min-[29rem]:inline-flex", micro: "inline-flex @min-[29rem]:hidden" },
} as const;

interface BrandMarkProps {
  /** The width from which the small lockup shows; below it, the micro mark. A number is the window's, in px. */
  fullFrom?: keyof typeof BRAND_SWAP;
  /** The ground behind the header. "auto" follows the device's colour scheme, as the public palette does; the ink
   *  pages (Home, Discover: REDESIGN-INK) are dark in both schemes, so they pass "dark". */
  surface?: TattooOSLogoSurface;
}

export function BrandMark({ fullFrom = 360, surface = "auto" }: BrandMarkProps) {
  const swap = BRAND_SWAP[fullFrom];
  return (
    <Link
      // The logo goes home (REDESIGN-INK-RELAND R7). Signed in, "/" sends people to their own home screen.
      to="/"
      aria-label="TattooOS — Home"
      // min-h-11 makes the link a 44px target; -my-1.5 lets those 44px reach into the header's own
      // py-2.5, so the row (sized by the 32px nav links) and the header height do not change.
      className="flex min-h-11 -my-1.5 items-center focus-visible:outline-hidden
                 focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-1
                 rounded-sm"
    >
      {/* Brand master 1.0.0. The link's aria-label names it, so both images are decorative. The
          small lockup (141px) gives way to the micro mark where the header's nav needs the room
          (1.4.10 reflow: the old wordmark was hidden below 360px for the same reason, after it ran
          39px past a 320px screen). The visibility classes sit on wrappers because
          TattooOSLogo.css sets the logo's own display. */}
      <span className={swap.full}>
        <TattooOSLogo variant="small" surface={surface} decorative />
      </span>
      <span className={swap.micro}>
        <TattooOSLogo variant="micro" height={20} surface={surface} decorative />
      </span>
    </Link>
  );
}

// ── AuthenticatedNav ────────────────────────────────────────────────────────────
// Single source of truth — shared by DiscoverPage and PublicPageHeader.

interface AuthenticatedNavProps {
  user: { id: string; email: string; name?: string } | null;
  role: Role | null;
}

export function AuthenticatedNav({ user, role }: AuthenticatedNavProps) {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const [open, setOpen]   = useState(false);
  const menuRef           = useRef<HTMLDivElement>(null);

  // Outside-click → close. Approved useEffect: DOM event, not data fetching.
  useEffect(() => {
    function handleOutside(e: MouseEvent) {
      if (menuRef.current && !menuRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    }
    if (open) document.addEventListener("mousedown", handleOutside);
    return () => document.removeEventListener("mousedown", handleOutside);
  }, [open]);

  // Escape key → close. Approved useEffect: keyboard event.
  useEffect(() => {
    function handleEsc(e: KeyboardEvent) {
      if (e.key === "Escape") setOpen(false);
    }
    if (open) document.addEventListener("keydown", handleEsc);
    return () => document.removeEventListener("keydown", handleEsc);
  }, [open]);

  const initials = (user?.name ?? user?.email ?? "?")
    .split(/\s+/)
    .filter(Boolean)
    .map((w) => w[0]?.toUpperCase() ?? "")
    .slice(0, 2)
    .join("") || "?";

  const dashboardPath = role ? getRoleRedirectPath(role) : "/";

  function handleSignOut() {
    dispatch(signOut());
    setOpen(false);
    navigate("/login");
  }

  return (
    <div className="relative" ref={menuRef}>
      <button
        type="button"
        aria-label="Account menu"
        aria-expanded={open}
        aria-haspopup="menu"
        onClick={() => setOpen((v) => !v)}
        // Tokens, not raw violets (LP3): brand violet inside data-theme="public", neutral outside it.
        // FU1: a 44px hit area (min-h-11, the app's standard) around the same 32px circle; -my-1.5 keeps the
        // header's height.
        className="group -my-1.5 flex h-11 w-11 items-center justify-center rounded-full
                   focus-visible:outline-hidden"
      >
        <span
          aria-hidden="true"
          className="h-8 w-8 rounded-full bg-primary/20 border border-primary/40
                     text-link text-xs font-semibold flex items-center justify-center
                     group-hover:bg-primary/30 transition-colors
                     group-focus-visible:ring-2 group-focus-visible:ring-ring"
        >
          {initials}
        </span>
      </button>

      {open && (
        <div
          role="menu"
          aria-label="Account options"
          className="absolute right-0 top-full mt-1.5 w-52 rounded-md border
                     bg-popover shadow-lg z-[200] overflow-hidden py-1"
        >
          {user?.email && (
            <div className="px-3 py-2 text-xs text-muted-foreground truncate
                            border-b border-border/40 mb-1">
              {user.email}
            </div>
          )}
          <Link
            role="menuitem"
            to={dashboardPath}
            onClick={() => setOpen(false)}
            className="flex w-full min-h-11 items-center px-3 py-2 text-sm
                       hover:bg-muted/40 transition-colors"
          >
            Dashboard
          </Link>
          <Link
            role="menuitem"
            to="/book"
            onClick={() => setOpen(false)}
            className="flex w-full min-h-11 items-center px-3 py-2 text-sm
                       hover:bg-muted/40 transition-colors"
          >
            Book appointment
          </Link>
          <Link
            role="menuitem"
            to="/saved"
            onClick={() => setOpen(false)}
            className="flex w-full min-h-11 items-center px-3 py-2 text-sm
                       hover:bg-muted/40 transition-colors"
          >
            Saved
          </Link>
          <div className="border-t border-border/40 mt-1 pt-1">
            <button
              role="menuitem"
              type="button"
              onClick={handleSignOut}
              className="flex w-full min-h-11 items-center px-3 py-2 text-sm
                         text-destructive-text hover:bg-muted/40 transition-colors"
            >
              Sign out
            </button>
          </div>
        </div>
      )}
    </div>
  );
}

// ── PublicPageHeader ────────────────────────────────────────────────────────────
// Self-contained sticky header for public portfolio pages (StudioPortfolioPage,
// ArtistPortfolioPage). Reads auth state from Redux internally — no props needed.
// Not sticky on a short viewport (short-viewport, max-height 30rem; see index.css), like Discover's: at 400%
// zoom (320x256) it and the quick-book bar left a
// 114px band, shorter than a 138px portfolio tile, so a focused tile could never be fully visible (WCAG 2.4.11).
// The quick-book bar stays pinned: it is the booking path.
//
// Not pinned where it wraps either (23 Dec 2026): on a small phone at 200% text it and the cookie notice covered the
// whole page. Text size is what a media query can't see, so this asks the page root, which must be a size container
// (`@container`; src/app/__tests__/headerContainers.test.ts holds every page to it). Measured in Chromium: with the micro mark the
// row needs just under 22rem signed out. Signed in it is only the menu's button and "Discover": 14rem covers every
// width at which those wrap at 200% text, and is no window at 100%.

interface PublicPageHeaderProps {
  /** Passed to BrandMark: "dark" on an ink page (PublicContentLayout's theme="public-ink"). */
  brandSurface?: TattooOSLogoSurface;
}

export function PublicPageHeader({ brandSurface = "auto" }: PublicPageHeaderProps = {}) {
  const token = useAppSelector((s) => s.auth.token);
  const user  = useAppSelector((s) => s.auth.user);
  const role  = useAppSelector((s) => s.auth.role);

  return (
    <header
      className={cn(
        "sticky short-viewport:relative top-0 z-[100] border-b bg-background/95 backdrop-blur-sm",
        token ? "@max-[14rem]:relative" : "@max-[22rem]:relative",
      )}
      aria-label="Site header"
    >
      {/* flex-wrap on the row and the nav (LP3): at 200% text on a 320px screen the links ran 233px past the
          screen. Now they drop to another line instead. At 100% text nothing wraps at BRAND_SWAP's measured
          widths, so those still hold. */}
      <div className="flex flex-wrap items-center justify-between gap-y-1 px-4 py-2.5">
        <BrandMark fullFrom={488} surface={brandSurface} />

        <nav className="flex flex-wrap items-center justify-end gap-1" aria-label="Site navigation">
          <Link
            to="/discover"
            className="inline-flex min-h-11 -my-1.5 items-center text-xs text-muted-foreground hover:text-foreground
                       transition-colors px-3 py-2 rounded-md hover:bg-muted/40"
          >
            Discover
          </Link>

          {token ? (
            <AuthenticatedNav user={user} role={role} />
          ) : (
            <>
              <Link
                to="/login"
                className="inline-flex min-h-11 -my-1.5 items-center text-xs text-muted-foreground hover:text-foreground
                           transition-colors px-3 py-2 rounded-md hover:bg-muted/40"
              >
                Sign in
              </Link>
              <Link
                to="/client-register"
                className="inline-flex min-h-11 -my-1.5 items-center text-xs text-muted-foreground hover:text-foreground
                           transition-colors px-3 py-2 rounded-md hover:bg-muted/40"
              >
                Sign up
              </Link>
              {/* The owners' path on a clients-first site (LP1, 2026-12-04): /features ends in "Start your
                  free trial". Narrower than the "Register studio" it replaced, so BRAND_SWAP's measured widths hold.
                  Tokens, not raw violets: brand violet inside data-theme="public", neutral outside it. */}
              <Link
                to="/features"
                // A plain outline, as on Discover since DISCOVER-FIXES 5.2: the page's one filled button is its own.
                // -my-1, not the plain links' -my-1.5: this link is the row's tallest, and the header keeps its 57px.
                className="inline-flex min-h-11 -my-1 items-center text-xs font-medium px-3 py-2 rounded-md
                           border border-border text-foreground hover:bg-accent hover:text-accent-foreground
                           transition-colors
                           focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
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
