import { STUDIO_H1, STUDIO_PARAGRAPH } from "../publicLayout";
import { StudioContentLayout } from "./StudioContentLayout";
import { MarketingCtaRow } from "./MarketingCtaRow";
import { ROUTE_META } from "@/shared/seo/siteRoutes";

// Marketing page /use/booking. Copy describes shipped behaviour only (guest checkout,
// artist schedules/time off/closures, waitlist, client self-service cancel/reschedule).
export function UseCaseBookingPage() {
  return (
    <StudioContentLayout
      title={ROUTE_META["/use/booking"].title}
      description={ROUTE_META["/use/booking"].description}
      canonicalPath="/use/booking"
    >
      <h1 className={STUDIO_H1}>Online booking for tattoo studios</h1>

      <p className={STUDIO_PARAGRAPH}>
        Clients choose an artist, pick a time that is actually free and send their idea along
        with reference images. They can book as a guest, without creating an account first,
        and returning clients book from their own profile.
      </p>
      <p className={STUDIO_PARAGRAPH}>
        Every artist keeps their own schedule, time off and studio closures. Availability is
        checked before a booking is confirmed, so the same slot cannot be booked twice, and a
        waitlist picks up the cancellations.
      </p>
      <p className={STUDIO_PARAGRAPH}>
        Clients can cancel or reschedule from their own account, within the window your
        studio sets, without a round of messages.
      </p>

      <MarketingCtaRow />
    </StudioContentLayout>
  );
}
