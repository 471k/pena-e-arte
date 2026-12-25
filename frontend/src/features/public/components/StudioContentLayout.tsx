import type { ReactNode } from "react";
import { MAIN_CONTENT_ID, SkipToContent } from "@/shared/components/SkipToContent";
import { SiteFooter } from "@/shared/components/SiteFooter";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { CONTAINER } from "../publicLayout";
import { StudioPageHeader } from "./StudioPageHeader";

interface StudioContentLayoutProps {
  title: string;
  description?: string;
  /** Path fragment used for the canonical URL, e.g. "/pricing". */
  canonicalPath: string;
  /** Let <main> run the full window width with no padding: the page sets its own containers (Features). */
  bleed?: boolean;
  children: ReactNode;
}

/**
 * The shell of the six pages for studios: Features, Pricing, FAQ and the three /use/* pages (STUDIO-PAGES, 22 Dec 2026).
 * Home's ink palette, dark on every device, with a header and a footer for people who run a studio. The pages for
 * clients and the legal pages keep PublicContentLayout.
 */
export function StudioContentLayout({ title, description, canonicalPath, bleed = false, children }: StudioContentLayoutProps) {
  useDocumentMeta({ title, description, canonical: `${SITE_URL}${canonicalPath}` });

  return (
    <div data-theme="public-ink" className="@container flex min-h-screen flex-col bg-background pb-[var(--cookie-bar-h,0px)]">
      <SkipToContent />
      <StudioPageHeader />
      <main
        id={MAIN_CONTENT_ID}
        tabIndex={-1}
        className={cn("flex-1 focus:outline-hidden", bleed ? "w-full" : `${CONTAINER} pt-[clamp(2.5rem,5vw,4.5rem)] pb-[clamp(4rem,8vw,7.5rem)]`)}
      >
        {children}
      </main>
      <SiteFooter variant="studio" />
    </div>
  );
}
