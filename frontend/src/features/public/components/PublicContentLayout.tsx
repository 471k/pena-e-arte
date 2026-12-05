import type { ReactNode } from "react";
import { PublicPageHeader } from "./PublicPageHeader";
import { SiteFooter } from "@/shared/components/SiteFooter";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { SITE_URL } from "@/shared/constants/legalEntity";

interface PublicContentLayoutProps {
  title: string;
  description?: string;
  /** Path fragment used for the canonical URL, e.g. "/privacy". */
  canonicalPath: string;
  /** Widen <main> past the reading width, for pages with side-by-side cards (Pricing, LP2). */
  wide?: boolean;
  children: ReactNode;
}

// Shared shell for the public, unauthenticated content surfaces (Home, the marketing pages
// and the four policy pages). Wraps them in the same PublicPageHeader used by the portfolio
// pages and the site-wide legal SiteFooter, and sets per-page document metadata.
// data-theme="public" scopes the brand accents (index.css, LP1 2026-12-04): primary, ring,
// link and accent only; the canvas stays the public palette.
export function PublicContentLayout({
  title,
  description,
  canonicalPath,
  wide = false,
  children,
}: PublicContentLayoutProps) {
  useDocumentMeta({
    title,
    description,
    canonical: `${SITE_URL}${canonicalPath}`,
  });

  return (
    <div data-theme="public" className="flex min-h-screen flex-col bg-background">
      <PublicPageHeader />
      <main className={`mx-auto w-full ${wide ? "max-w-6xl" : "max-w-3xl"} flex-1 px-4 py-10`}>{children}</main>
      <SiteFooter />
    </div>
  );
}
