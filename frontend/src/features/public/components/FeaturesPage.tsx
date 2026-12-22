import type { MouseEvent, ReactNode } from "react";
import { Link } from "react-router-dom";
import {
  BadgePercent, Bell, CalendarPlus, CreditCard, FileSignature, ImageIcon, MapPin, ReceiptText, Store, type LucideIcon,
} from "lucide-react";
import { buttonVariants } from "@/shared/components/ui/button";
import { ROUTE_META } from "@/shared/seo/siteRoutes";
import { cn } from "@/shared/utils/cn";
import {
  FEATURES_FAQ_ACTION, FEATURES_HEADLINE, FEATURES_JUMP_LABEL, FEATURES_PRICING_ACTION, FEATURES_SUBLINE, FEATURE_PICTURES,
  FEATURE_SECTIONS, RUN_HEADING, RUN_ITEMS, RUN_SECTION_ID, RUN_SENTENCE, featuresBandNote, featuresHeroNote,
  type FeatureSection, type FeatureSectionId,
} from "../featuresCopy";
import { TRIAL_CTA, TRIAL_DAYS, TRIAL_HIGHLIGHT } from "../pricingCopy";
import { BIG_HEADING, CONTAINER, DISPLAY, ROW_LINK, SECTION_GAP, STUDIO_H1 } from "../publicLayout";
import { StudioContentLayout } from "./StudioContentLayout";

const DIR = "/images/features";
/** The width from which text and pictures stand side by side. */
const WIDE = "(min-width: 900px)";

const ICONS: Readonly<Record<FeatureSectionId, readonly LucideIcon[]>> = {
  booked:  [Store, MapPin, CalendarPlus],
  paid:    [CreditCard, ReceiptText, BadgePercent],
  prepare: [ImageIcon, FileSignature, Bell],
};

interface ShotProps {
  file: string;
  alt: string;
  width: number;
  height: number;
  className?: string;
}

/** A real screen of the app on invented data (public/images/features/README.md). A thin border, no fake device. */
function Shot({ file, alt, width, height, className }: ShotProps) {
  return (
    <img
      src={`${DIR}/${file}`}
      alt={alt}
      width={width}
      height={height}
      loading="lazy"
      decoding="async"
      className={cn("h-auto w-full rounded-sm border", className)}
    />
  );
}

const PICTURES: Readonly<Record<FeatureSectionId, ReactNode>> = {
  booked: (
    <picture>
      <source media={WIDE} srcSet={`${DIR}/studio-page-1600.webp`} width={1600} height={1037} />
      <Shot file="studio-page-phone-780.webp" alt={FEATURE_PICTURES.studioPage} width={780} height={852} className="max-w-[24rem] min-[900px]:max-w-none" />
    </picture>
  ),
  // A phone shows one picture of the two: the second would be a screen further down, for the same point.
  paid: (
    <div className="grid gap-5 min-[900px]:grid-cols-2">
      <Shot file="services-780.webp" alt={FEATURE_PICTURES.services} width={780} height={896} className="hidden min-[900px]:block" />
      <Shot file="appointment-paid-780.webp" alt={FEATURE_PICTURES.appointment} width={780} height={896} className="max-w-[24rem]" />
    </div>
  ),
  prepare: (
    <div className="grid gap-5 min-[900px]:grid-cols-2">
      <Shot file="design-approval-780.webp" alt={FEATURE_PICTURES.designApproval} width={780} height={1236} className="max-w-[24rem]" />
      <Shot file="consent-form-780.webp" alt={FEATURE_PICTURES.consentForm} width={780} height={1236} className="hidden min-[900px]:block" />
    </div>
  ),
};

const headingId = (sectionId: string): string => `${sectionId}-heading`;
// The pinned header is 65px (57px on a phone); at 200% text it wraps, and the links land a little higher.
const JUMP_TARGET: string = "scroll-mt-20";

/** Like the skip link: moves the focus to the section's heading and leaves the address and the history alone. */
function jumpTo(event: MouseEvent<HTMLAnchorElement>, sectionId: string): void {
  const heading = document.getElementById(headingId(sectionId));
  if (!heading) return;
  event.preventDefault();
  heading.focus({ preventScroll: true });
  document.getElementById(sectionId)?.scrollIntoView?.({ block: "start" });
}

const JUMPS: ReadonlyArray<{ id: string; label: string }> = [
  ...FEATURE_SECTIONS.map(({ id, heading }) => ({ id, label: heading })),
  { id: RUN_SECTION_ID, label: RUN_HEADING },
];

function Section({ section, picturesFirst }: { section: FeatureSection; picturesFirst: boolean }) {
  return (
    <section id={section.id} aria-labelledby={headingId(section.id)} className={cn(CONTAINER, SECTION_GAP, JUMP_TARGET)}>
      <div className="grid items-center gap-x-[clamp(2rem,5vw,5rem)] gap-y-10 min-[900px]:grid-cols-2">
        {/* The text comes first in the document at every width; only the wide layout swaps the sides. */}
        <div className={cn("min-w-0", picturesFirst && "min-[900px]:order-2")}>
          <h2 id={headingId(section.id)} tabIndex={-1} className={`${BIG_HEADING} focus:outline-hidden`}>{section.heading}</h2>
          <p className="mt-5 max-w-[34em] text-xl">{section.sentence}</p>
          <ul className="mt-8 space-y-6">
            {section.rows.map((row, i) => {
              const Icon = ICONS[section.id][i];
              return (
                <li key={row.title} className="flex gap-4">
                  <Icon aria-hidden="true" className="mt-0.5 h-6 w-6 shrink-0 text-link" />
                  <div className="min-w-0">
                    <h3 className="text-lg font-semibold">{row.title}</h3>
                    <p className="mt-1 max-w-[38em] text-muted-foreground">{row.text}</p>
                  </div>
                </li>
              );
            })}
          </ul>
          <Link to={section.link.to} className={`${ROW_LINK} mt-6`}>{section.link.label}</Link>
        </div>
        <div className="min-w-0">{PICTURES[section.id]}</div>
      </div>
    </section>
  );
}

const BAND_LINK: string =
  "inline-flex min-h-11 items-center rounded-sm text-lg font-medium text-primary-foreground underline underline-offset-4 " +
  "focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-primary-foreground";

export function FeaturesPage() {
  return (
    <StudioContentLayout
      title={ROUTE_META["/features"].title}
      description={ROUTE_META["/features"].description}
      canonicalPath="/features"
      bleed
    >
      {/* overflow-x: clip, so the schedule can run off the right edge without a sideways scroll. The titles' long words
          may break when they can't fit (a small phone at 200% text); the rule is inherited, so it is set once. */}
      <div className="overflow-x-clip wrap-break-word">
        <div className={cn(CONTAINER, "grid items-center gap-x-[clamp(2rem,4vw,4rem)] gap-y-10 pt-[clamp(2.5rem,5vw,4.5rem)] min-[900px]:grid-cols-[minmax(0,5fr)_minmax(0,6fr)]")}>
          <div className="min-w-0">
            <h1 className={STUDIO_H1}>{FEATURES_HEADLINE}</h1>
            <p className="mt-5 max-w-[34em] text-[clamp(1.0625rem,1.4vw,1.25rem)] text-muted-foreground">{FEATURES_SUBLINE}</p>
            <div className="mt-8 flex flex-wrap gap-3">
              <Link
                to="/register"
                className={buttonVariants({ variant: "default", wrapLabel: true, className: "min-h-[60px] px-7 text-lg font-semibold" })}
              >
                {TRIAL_CTA}
              </Link>
              <Link
                to="/pricing"
                className={buttonVariants({ variant: "outline", wrapLabel: true, className: "min-h-[58px] self-center px-7 text-lg font-semibold" })}
              >
                {FEATURES_PRICING_ACTION}
              </Link>
            </div>
            <p className="mt-4 text-muted-foreground">{featuresHeroNote(TRIAL_DAYS)}</p>
          </div>
          {/* From 900px: 560px high, cut at the bottom, and wider than its column, so it leaves the window on the right. */}
          <picture className="min-w-0 min-[900px]:h-[560px] min-[900px]:overflow-y-clip">
            <source media={WIDE} srcSet={`${DIR}/schedule-1800.webp`} width={1800} height={1185} />
            <img
              src={`${DIR}/schedule-phone-780.webp`}
              alt={FEATURE_PICTURES.schedule}
              width={780}
              height={906}
              fetchPriority="high"
              decoding="async"
              className="h-auto w-full rounded-sm border min-[900px]:w-[900px] min-[900px]:max-w-none"
            />
          </picture>
        </div>

        <nav aria-label={FEATURES_JUMP_LABEL} className={cn(CONTAINER, "mt-[clamp(2.5rem,5vw,4.5rem)]")}>
          <ul className="grid grid-cols-2 gap-x-6 border-y border-rule py-2 min-[900px]:flex min-[900px]:gap-x-10">
            {JUMPS.map(({ id, label }) => (
              <li key={id} className="min-w-0">
                <a href={`#${id}`} onClick={(event) => jumpTo(event, id)} className={ROW_LINK}>{label}</a>
              </li>
            ))}
          </ul>
        </nav>

        {FEATURE_SECTIONS.map((section, i) => <Section key={section.id} section={section} picturesFirst={i % 2 === 1} />)}

        <section
          id={RUN_SECTION_ID}
          aria-labelledby={headingId(RUN_SECTION_ID)}
          className={cn(CONTAINER, SECTION_GAP, JUMP_TARGET, "pb-[clamp(4rem,8vw,7.5rem)]")}
        >
          <h2 id={headingId(RUN_SECTION_ID)} tabIndex={-1} className={`${BIG_HEADING} focus:outline-hidden`}>{RUN_HEADING}</h2>
          <p className="mt-5 max-w-[34em] text-xl">{RUN_SENTENCE}</p>
          <ul className="mt-10 grid gap-x-10 gap-y-8 min-[600px]:grid-cols-2 min-[900px]:grid-cols-3">
            {RUN_ITEMS.map((item) => (
              <li key={item.title} className="min-w-0 border-t border-rule pt-5">
                <h3 className="text-lg font-semibold">{item.title}</h3>
                <p className="mt-1 text-muted-foreground">{item.text}</p>
              </li>
            ))}
          </ul>
        </section>

        {/* Home's "For studios" band, with the trial as its one button. */}
        <section aria-labelledby="features-trial" className="bg-(--ink-band) text-primary-foreground">
          <div className={cn(CONTAINER, "py-[clamp(3rem,6vw,5.5rem)]")}>
            <h2 id="features-trial" className={`${DISPLAY} max-w-[12em] text-[clamp(2.5rem,5vw,4.5rem)] leading-[1.02] text-balance`}>{TRIAL_HIGHLIGHT}</h2>
            <p className="mt-5 max-w-[40em] text-lg">{featuresBandNote(TRIAL_DAYS)}</p>
            <div className="mt-[clamp(1.75rem,3vw,2.75rem)] flex flex-wrap items-center gap-x-7 gap-y-3">
              <Link
                to="/register"
                className="inline-flex min-h-[60px] items-center rounded-sm bg-background px-7 text-lg font-semibold text-foreground no-underline
                           hover:bg-card focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-primary-foreground
                           focus-visible:ring-offset-2 focus-visible:ring-offset-(--ink-band)"
              >
                {TRIAL_CTA}
              </Link>
              <Link to="/pricing" className={BAND_LINK}>{FEATURES_PRICING_ACTION}</Link>
              <Link to="/faq" className={BAND_LINK}>{FEATURES_FAQ_ACTION}</Link>
            </div>
          </div>
        </section>
      </div>
    </StudioContentLayout>
  );
}
