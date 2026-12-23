import { Camera, Image, Phone, type LucideIcon } from "lucide-react";
import { studioAddress } from "@/features/public/components/studio-page/studioAddress";
import { StudioTile } from "@/features/public/components/studio-page/StudioTile";
import type { PublicStudioResponse } from "@/features/public/publicApi";
import { cn } from "@/shared/utils/cn";

// Under 20rem of page (large text on a small phone) "appointment" is wider than the screen at the full size.
const PAGE_HEADING =
  "text-[1.75rem] leading-[1.15] font-semibold tracking-[-0.02em] text-balance @max-[20rem]:text-[1.25rem] page-md:text-[2.5rem]";

/** The top of the signed-out booking page. `lead` names the artist and the studio, or says what is missing. */
export function GuestBookingHeading({ lead }: { lead?: string }) {
  return (
    <div className="pt-2 pb-6 page-lg:pb-8">
      <h1 className={PAGE_HEADING}>Book an appointment</h1>
      {lead && <p className="mt-2 text-muted-foreground [overflow-wrap:anywhere]">{lead}</p>}
    </div>
  );
}

// TODO(marketing): these words are new.
const READY: { icon: LucideIcon; what: string; why: string }[] = [
  { icon: Camera, what: "A photo of the area", why: "So your artist sees the skin, the size and the place" },
  { icon: Image,  what: "A reference image",   why: "The style or idea you have in mind" },
  { icon: Phone,  what: "Your phone number",   why: "So the studio can reach you" },
];

/** What the form asks for that a visitor may have to fetch first: beside the form from page-lg up, above it on a phone. */
export function HaveTheseReady({ studio, className }: { studio: PublicStudioResponse; className?: string }) {
  return (
    <aside aria-labelledby="ready-heading" className={cn("rounded-lg border border-rule bg-card p-4 page-lg:p-6", className)}>
      <div className="mb-5 flex items-center gap-4 border-b border-rule pb-5 max-page-lg:hidden">
        <StudioTile name={studio.name} logoUrl={studio.logoUrl} className="h-14 w-14 text-lg" />
        <div className="min-w-0 [overflow-wrap:anywhere]">
          <p className="font-semibold">{studio.name}</p>
          <p className="text-muted-foreground">{studioAddress(studio)}</p>
        </div>
      </div>
      <h2 id="ready-heading" className="font-semibold">Have these ready</h2>
      <ul className="mt-3 space-y-3">
        {READY.map(({ icon: Icon, what, why }) => (
          <li key={what} className="flex gap-3">
            <Icon className="mt-[3px] h-[18px] w-[18px] shrink-0 text-link" aria-hidden="true" />
            <div className="min-w-0">
              <p className="font-medium">{what}</p>
              <p className="text-muted-foreground">{why}</p>
            </div>
          </li>
        ))}
      </ul>
    </aside>
  );
}

/** Instead of the form, once the request is sent. It takes the focus: the button that sent it is gone. */
export function GuestBookingSent() {
  return (
    <div className="max-w-prose pt-4">
      <h1 ref={focusOnce} tabIndex={-1} className={cn(PAGE_HEADING, "rounded-sm focus:outline-hidden")}>Check your email</h1>
      <p className="mt-3 text-muted-foreground">
        We&apos;ve sent an email with next steps. If this is your first booking with us,
        it confirms your request and helps you set up your account. If you already have an
        account, it explains how to log in and book from there — you can also use
        &ldquo;Forgot password&rdquo; any time with this email address.
      </p>
    </div>
  );
}

// Outside the component, so React calls it when the heading appears and not on every render.
function focusOnce(heading: HTMLHeadingElement | null): void {
  heading?.focus();
}
