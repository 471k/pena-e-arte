import { STUDIO_H1, STUDIO_PARAGRAPH } from "../publicLayout";
import { StudioContentLayout } from "./StudioContentLayout";
import { MarketingCtaRow } from "./MarketingCtaRow";
import { ROUTE_META } from "@/shared/seo/siteRoutes";

// Marketing page /use/consent-forms. Copy matches the ConsentForm entity: a signature,
// a signed-at timestamp and a snapshot of the exact consent text, plus PDF export.
export function UseCaseConsentFormsPage() {
  return (
    <StudioContentLayout
      title={ROUTE_META["/use/consent-forms"].title}
      description={ROUTE_META["/use/consent-forms"].description}
      canonicalPath="/use/consent-forms"
    >
      <h1 className={STUDIO_H1}>Digital consent forms</h1>

      <p className={STUDIO_PARAGRAPH}>
        Clients receive your studio&apos;s intake and consent forms before the appointment and
        sign them on any device. Nothing to print and nothing to lose.
      </p>
      <p className={STUDIO_PARAGRAPH}>
        Every signed form is timestamped and keeps the exact wording the client agreed to, so
        later edits to a template never change what was signed.
      </p>
      <p className={STUDIO_PARAGRAPH}>
        Signed forms sit on the client&apos;s record next to the appointment, and can be
        exported as a PDF when you need a copy.
      </p>

      <MarketingCtaRow />
    </StudioContentLayout>
  );
}
