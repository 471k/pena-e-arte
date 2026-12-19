import { Link } from "react-router-dom";
import { buttonVariants } from "@/shared/components/ui/button";

// wrapLabel: the label wraps onto a second line on a narrow window or at 200% text instead of running off
// the screen (WCAG 1.4.10); the old raw-class links wrapped by default, buttonVariants alone is nowrap.
const PRIMARY_LINK: string = buttonVariants({ variant: "default", wrapLabel: true });
const SECONDARY_LINK: string = buttonVariants({ variant: "outline", wrapLabel: true });

interface MarketingCtaRowProps {
  /** Hide the pricing link on the pricing page itself. */
  showPricing?: boolean;
}

// Closing call-to-action row shared by the marketing pages (Features, Pricing, use-case
// pages). Styled through the button tokens, so inside PublicContentLayout's
// data-theme="public" scope the filled link is brand violet (LP1, 2026-12-04).
export function MarketingCtaRow({ showPricing = true }: MarketingCtaRowProps) {
  return (
    <div className="mt-10 flex flex-wrap gap-3">
      {showPricing && (
        <Link to="/pricing" className={PRIMARY_LINK}>
          See pricing
        </Link>
      )}
      <Link to="/register" className={showPricing ? SECONDARY_LINK : PRIMARY_LINK}>
        Start your free trial
      </Link>
    </div>
  );
}
