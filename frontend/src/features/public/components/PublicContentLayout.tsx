import type { ReactNode } from "react";
import { PublicPageHeader } from "./PublicPageHeader";
import { SiteFooter } from "@/shared/components/SiteFooter";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { SITE_URL } from "@/shared/constants/legalEntity";

/** The two public palettes (index.css): brand accents on the public palette, or the always-dark ink (REDESIGN-INK). */
export type PublicTheme = "public" | "public-ink";

interface PublicContentLayoutProps {
  title: string;
  description?: string;
  /** Path fragment used for the canonical URL, e.g. "/privacy". */
  canonicalPath: string;
  /** Widen <main> past the reading width, for pages with side-by-side cards (Pricing, LP2). */
  wide?: boolean;
  /** Let <main> run the full window width with no padding: the page sets its own containers (Home, REDESIGN-INK). */
  bleed?: boolean;
  /** "public-ink" for Home only (REDESIGN-INK D1); every other page keeps "public". */
  theme?: PublicTheme;
  children: ReactNode;
}

// Shared shell for the public, unauthenticated content surfaces (Home, the marketing pages
// and the four policy pages). Wraps them in the same PublicPageHeader used by the portfolio
// pages and the site-wide legal SiteFooter, and sets per-page document metadata.
// data-theme="public" scopes the brand accents (index.css, LP1 2026-12-04): primary, ring,
// link and accent only; the canvas stays the public palette. data-theme="public-ink" (Home since
// REDESIGN-INK, 18 Dec 2026) is the whole After Hours ink palette, dark in both colour schemes; the header's
// logo then uses its on-dark files whatever the device's scheme.
export function PublicContentLayout({
  title,
  description,
  canonicalPath,
  wide = false,
  bleed = false,
  theme = "public",
  children,
}: PublicContentLayoutProps) {
  useDocumentMeta({
    title,
    description,
    canonical: `${SITE_URL}${canonicalPath}`,
  });

  const mainClass: string = bleed
    ? "w-full flex-1"
    : `mx-auto w-full ${wide ? "max-w-6xl" : "max-w-3xl"} flex-1 px-4 py-10`;

  return (
    <div data-theme={theme} className="@container flex min-h-screen flex-col bg-background pb-[var(--cookie-bar-h,0px)]">
      <PublicPageHeader brandSurface={theme === "public-ink" ? "dark" : "auto"} />
      <main className={mainClass}>{children}</main>
      <SiteFooter />
    </div>
  );
}
