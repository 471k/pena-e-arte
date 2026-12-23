import type { ReactNode } from "react";
import { SiteFooter } from "@/shared/components/SiteFooter";
import { MAIN_CONTENT_ID, SkipToContent } from "@/shared/components/SkipToContent";
import { ClientPageHeader } from "./ClientPageHeader";

/**
 * The shell of the pages a client books on: a studio's page, an artist's page and their loading and error states.
 *
 * - `@container`: the header and the Book bar ask it for its width in rem, which is how they notice large text.
 * - `data-client-page`: parts these pages share with others (reviews, the Verified badge) are bigger inside it, through
 *   Tailwind's `in-data-client-page:` variant, and unchanged everywhere else. A dialog renders outside it.
 * - The bottom padding is the cookie notice's height while it shows, so the end of the page scrolls clear of it.
 */
export function ClientPageLayout({ children, bar }: { children: ReactNode; bar?: ReactNode }) {
  return (
    <div
      data-client-page=""
      className="@container flex min-h-screen flex-col bg-background pb-[var(--cookie-bar-h,0px)] text-foreground"
    >
      <SkipToContent />
      <ClientPageHeader />
      <main id={MAIN_CONTENT_ID} tabIndex={-1} className="flex-1 focus:outline-hidden">{children}</main>
      <SiteFooter variant="account" />
      {bar}
    </div>
  );
}
