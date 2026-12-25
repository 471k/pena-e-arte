import { useEffect, useRef, type ReactNode } from "react";
import { CONTAINER } from "@/features/public/publicLayout";
import { GuestAuthHeader } from "@/shared/components/GuestAuthHeader";
import { SiteFooter } from "@/shared/components/SiteFooter";
import { MAIN_CONTENT_ID, SkipToContent } from "@/shared/components/SkipToContent";

/** Home's three moths: stencil (a new account), lines (a password), the finished piece (sign-in). */
export type AccountArt = "stencil" | "line" | "shade";

interface AccountPageLayoutProps {
  title: string;
  intro?: ReactNode;
  art: AccountArt;
  children: ReactNode;
}

/**
 * The shell of every account page but /register: Home's ink look, dark on every device. The form always starts at the
 * same height, whatever is shown inside it, so a message never moves the fields above it.
 * TODO(marketing): the titles, intros and button words the pages pass are new, as is accountCopy.ts.
 */
export function AccountPageLayout({ title, intro, art, children }: AccountPageLayoutProps) {
  const headingRef = useRef<HTMLHeadingElement>(null);
  const shownTitle = useRef(title);

  // One step replaced another ("Check your email"): the button that had the keyboard is gone, so the new title takes it,
  // unless a field of the new step already did. Acceptable useEffect: focus, not data.
  useEffect(() => {
    if (shownTitle.current === title) return;
    shownTitle.current = title;
    if (document.activeElement === document.body) headingRef.current?.focus();
  }, [title]);

  return (
    <div className="@container flex min-h-screen flex-col bg-background text-foreground pb-[var(--cookie-bar-h,0px)]">
      <SkipToContent />
      <GuestAuthHeader />
      <main id={MAIN_CONTENT_ID} tabIndex={-1} className={`${CONTAINER} flex flex-1 gap-20 pt-8 pb-10 focus:outline-hidden min-[900px]:pt-12`}>
        <div className="min-w-0 max-w-[400px] flex-1 basis-[400px]">
          <h1 ref={headingRef} tabIndex={-1} className="focus:outline-hidden text-3xl leading-[1.2] font-semibold tracking-[-0.01em] text-balance wrap-break-word">{title}</h1>
          {intro && <div className="mt-2.5 text-muted-foreground">{intro}</div>}
          <div className="mt-6">{children}</div>
        </div>
        <div className="hidden min-w-0 flex-1 basis-0 justify-center pt-6 min-[1000px]:flex">
          {/* lazy: below 1000px the box isn't drawn, and a browser doesn't fetch a lazy picture that isn't. */}
          <img
            src={`/images/home/how/${art}-1280.webp`}
            srcSet={`/images/home/how/${art}-640.webp 640w, /images/home/how/${art}-1280.webp 1280w`}
            sizes="(min-width: 1440px) 620px, 45vw"
            alt=""
            width={1280}
            height={1200}
            loading="lazy"
            decoding="async"
            className="h-auto w-full max-w-[620px] self-start"
          />
        </div>
      </main>
      <SiteFooter variant="account" />
    </div>
  );
}
