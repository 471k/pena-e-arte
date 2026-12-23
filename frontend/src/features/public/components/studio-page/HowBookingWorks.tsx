import { SectionHeading } from "./SectionHeading";

const PHOTOS_READY = "Have a photo of the area and a reference image ready.";

function firstStep(artists: number, hasServices: boolean): { title: string; text: string } {
  const oneArtist = artists === 1;
  if (oneArtist && !hasServices) return { title: "Choose a time", text: `Describe your idea. ${PHOTOS_READY}` };
  return {
    title: hasServices ? "Choose a service and a time" : "Choose an artist and a time",
    text:  oneArtist ? PHOTOS_READY : `Pick an artist, or let the studio choose. ${PHOTOS_READY}`,
  };
}

/**
 * What happens when someone books, as the code does it: a request is saved as Pending and nothing is charged; the
 * studio answers by email, which can also be a no, so it "replies" and never "confirms"; a deposit is a separate
 * payment. It never says that a deposit holds or secures the time, because it doesn't. Kept on its own so the
 * cancellation terms can go under it once Legal has approved the words (L36). TODO(marketing): new words.
 */
export function HowBookingWorks({ artists, hasServices, depositPossible }: {
  artists: number; hasServices: boolean; depositPossible: boolean;
}) {
  const steps = [
    firstStep(artists, hasServices),
    { title: "Send your request", text: "You pay nothing when you send it." },
    {
      title: "The studio replies within 24 hours",
      text:  depositPossible ? "By email. If there’s a deposit, you pay it separately." : "You get the answer by email.",
    },
  ];

  return (
    <section aria-labelledby="how-booking-works-heading">
      <SectionHeading id="how-booking-works-heading">How booking works</SectionHeading>
      {/* role="list": Safari drops an ordered list's semantics once its own numbers are hidden. */}
      <ol role="list" className="mt-5 grid list-none grid-cols-1 gap-5 page-md:grid-cols-3 page-md:gap-8">
        {steps.map((step, i) => (
          <li key={step.title} className="flex gap-4 page-md:flex-col page-md:gap-3">
            <span
              aria-hidden="true"
              className="flex h-8 min-w-8 shrink-0 items-center justify-center self-start rounded-md bg-accent px-1
                         font-semibold text-accent-foreground"
            >
              {i + 1}
            </span>
            <div className="min-w-0 pt-1 page-md:pt-0">
              <h3 className="font-semibold">{step.title}</h3>
              <p className="mt-1 text-muted-foreground">{step.text}</p>
            </div>
          </li>
        ))}
      </ol>
    </section>
  );
}
