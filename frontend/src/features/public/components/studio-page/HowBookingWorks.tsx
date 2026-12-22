import { CalendarCheck } from "lucide-react";
import { SectionHeading } from "./SectionHeading";

/**
 * What happens when someone books, as the code does it: a request is saved as Pending and nothing is charged; staff
 * confirm it by hand and the client gets an email; a deposit is a separate payment. It never says that a deposit
 * holds or secures the time, because it doesn't. Kept on its own so the cancellation terms can go under it once Legal
 * has approved the words (L36).
 */
export function HowBookingWorks({ hasServices, depositPossible }: { hasServices: boolean; depositPossible: boolean }) {
  const steps: string[] = [
    hasServices
      ? "Choose a service, an artist and a time, and describe your idea."
      : "Choose an artist and a time, and describe your idea.",
    "Send your request. Nothing is charged when you send it.",
    depositPossible
      ? "The studio confirms by email. If there’s a deposit, you pay it separately, after sending your request."
      : "The studio confirms by email.",
  ];

  return (
    <section aria-labelledby="how-booking-works-heading">
      <SectionHeading id="how-booking-works-heading" icon={CalendarCheck}>How booking works</SectionHeading>
      {/* role="list": Safari drops an ordered list's semantics once its own numbers are hidden. */}
      <ol role="list" className="grid list-none grid-cols-1 gap-4 page-md:grid-cols-3">
        {steps.map((step, i) => (
          <li key={step} className="flex gap-3 text-sm text-muted-foreground page-md:flex-col page-md:gap-2">
            <span
              aria-hidden="true"
              className="flex h-7 min-w-7 shrink-0 items-center justify-center self-start rounded-md bg-accent px-1
                         text-sm font-semibold text-accent-foreground"
            >
              {i + 1}
            </span>
            <span className="min-w-0 pt-1 page-md:pt-0">{step}</span>
          </li>
        ))}
      </ol>
    </section>
  );
}
