import { Link } from "react-router-dom";
import { buttonVariants } from "@/shared/components/ui/button";
import { TRIAL_CTA } from "../pricingCopy";

// wrapLabel: the label wraps onto a second line on a narrow window or at 200% text instead of running off
// the screen (WCAG 1.4.10); the old raw-class links wrapped by default, buttonVariants alone is nowrap.
const SIZE: string = "min-h-[52px] px-6 text-base font-semibold";
const TRIAL_LINK: string = buttonVariants({ variant: "default", wrapLabel: true, className: SIZE });
const PRICING_LINK: string = buttonVariants({ variant: "outline", wrapLabel: true, className: SIZE });

interface MarketingCtaRowProps {
  /** Hide the pricing link on the pricing page itself. */
  showPricing?: boolean;
}

// Closing call-to-action row shared by the pages for studios (Pricing, FAQ and the /use/* pages). The trial comes first
// and is the filled one (STUDIO-PAGES S5, 22 Dec 2026); it used to be the outlined one, behind "See pricing".
export function MarketingCtaRow({ showPricing = true }: MarketingCtaRowProps) {
  return (
    <div className="mt-10 flex flex-wrap gap-3">
      <Link to="/register" className={TRIAL_LINK}>{TRIAL_CTA}</Link>
      {showPricing && <Link to="/pricing" className={PRICING_LINK}>See pricing</Link>}
    </div>
  );
}
