import { useId, useState } from "react";
import { Link } from "react-router-dom";
import { ImageIcon } from "lucide-react";
import {
  Accordion, AccordionContent, AccordionItem, AccordionTrigger,
} from "@/shared/components/ui/accordion";
import { buttonVariants } from "@/shared/components/ui/button";
import { ImageWithFallback } from "@/shared/components/ImageWithFallback";
import { StoredFileLink } from "@/shared/components/StoredFileLink";
import { cn } from "@/shared/utils/cn";
import { formatSessionSpan } from "@/shared/utils/studioDay";
import { DepositStatusBadge } from "@/features/appointments/components/DepositStatusBadge";
import { AppointmentImageGallery } from "@/features/appointments/components/AppointmentImageGallery";
import { StatusWord } from "@/features/appointments/components/AppointmentStatusBlock";
import { statusNameClass, statusShapeClass, statusTextClass } from "@/features/appointments/components/statusShape";
import { splitAppointmentImages } from "@/features/appointments/appointmentImages";
import { useGetAppointmentPreparationQuery } from "@/features/appointments/appointmentsApi";
import { ReadinessKey, type AppointmentResponse } from "@/features/appointments/appointment.types";
import { SessionPreparation } from "./SessionPreparation";

/** A brief longer than this collapses behind "Show more" inside the disclosure. */
export const BRIEF_PREVIEW_CHARS = 280;
/** The one-line teaser of the brief on the card itself. */
const BRIEF_TEASER_CHARS = 90;

function cutAtWord(text: string, max: number): string {
  if (text.length <= max) return text;
  const cut = text.slice(0, max);
  return `${cut.slice(0, Math.max(cut.lastIndexOf(" "), max - 30)).trimEnd()}…`;
}

function ExpandableBrief({ text }: { text: string }) {
  const [expanded, setExpanded] = useState(false);
  const textId = useId();
  if (text.length <= BRIEF_PREVIEW_CHARS) return <p className="text-sm whitespace-pre-wrap break-words">{text}</p>;
  return (
    <div className="space-y-1">
      <p id={textId} className="text-sm whitespace-pre-wrap break-words">
        {expanded ? text : cutAtWord(text, BRIEF_PREVIEW_CHARS)}
      </p>
      <button
        type="button"
        className="text-xs text-link underline underline-offset-2"
        aria-expanded={expanded}
        aria-controls={textId}
        onClick={() => setExpanded((v) => !v)}
      >
        {expanded ? "Show less" : "Show more"}
      </button>
    </div>
  );
}

/** "Preparation: 2 of 4 done". Nothing when the service configures no requirements (never "0 of 0"). */
function ReadinessLine({ appt, className }: { appt: AppointmentResponse; className?: string }) {
  const r = appt.readiness;
  if (!r) return <span className={cn("text-muted-foreground", className)}>Preparation: not available</span>;
  if (r.required === 0) return null;
  return r.satisfied >= r.required
    ? <span className={cn("text-success-text", className)}>Preparation: all {r.required} done</span>
    : <span className={cn("text-warning-text", className)}>Preparation: {r.satisfied} of {r.required} done</span>;
}

/** The full brief and the itemised preparation, collapsed (E04a §5): unchanged by REDESIGN-INK. */
function BriefAndPreparation({ appt }: { appt: AppointmentResponse }) {
  const { referenceUrls, areaPhotoUrls } = splitAppointmentImages(appt);
  const placement = appt.desiredPlacementLocations ?? [];
  return (
    <Accordion type="single" collapsible>
      <AccordionItem value="prepare" className="border-b-0">
        <AccordionTrigger className="min-h-11 py-2 text-sm">Brief and preparation</AccordionTrigger>
        <AccordionContent className="space-y-3 text-foreground">
          <section aria-label="Brief" className="space-y-2">
            {appt.tattooDescription
              ? <ExpandableBrief text={appt.tattooDescription} />
              : <p className="text-sm text-muted-foreground">No brief was added to this booking.</p>}
            {(appt.style || placement.length > 0) && (
              <dl className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-3 gap-y-1 text-sm">
                {appt.style && (<><dt className="text-muted-foreground">Style</dt><dd>{appt.style}</dd></>)}
                {placement.length > 0 && (<><dt className="text-muted-foreground">Placement</dt><dd>{placement.join(", ")}</dd></>)}
              </dl>
            )}
            <AppointmentImageGallery label="Area photo" imageAlt="Area photo" urls={areaPhotoUrls} />
            <AppointmentImageGallery label="Reference images" imageAlt="Reference image" urls={referenceUrls} />
          </section>
          <SessionPreparation appt={appt} />
          <p className="text-xs text-muted-foreground">
            Notes, safety notes and the forms themselves are on the{" "}
            <Link to={`/appointments/${appt.id}`} className="text-link underline underline-offset-2">appointment page</Link>.
          </p>
        </AccordionContent>
      </AccordionItem>
    </Accordion>
  );
}

function referenceCount(count: number): string {
  return `${count} reference image${count === 1 ? "" : "s"}`;
}

// ── The main card, on paper ───────────────────────────────────────────────────────────────────────────────────────

const KEY_ORDER: readonly ReadinessKey[] = [
  ReadinessKey.DepositPaid, ReadinessKey.IntakeForm, ReadinessKey.ConsentForm, ReadinessKey.ReferenceImage,
];

/**
 * Preparation as segments, one per required item in the server's requirement order: filled (--color-foreground,
 * 15.87:1 on paper) when done, a dashed --color-paper-link outline (7.36:1) with its label in that colour, 600, when
 * not. The line above says how many. While the items load, or if they can't, the line alone (the counts come with the
 * list); the itemised list and its retry stay in "Brief and preparation". No requirements: nothing, as before.
 */
function PreparationSegments({ appt }: { appt: AppointmentResponse }) {
  const { data } = useGetAppointmentPreparationQuery(appt.id, { skip: !appt.readiness || appt.readiness.required === 0 });
  if (appt.readiness?.required === 0) return null;
  const items = data ? [...data.items].sort((a, b) => KEY_ORDER.indexOf(a.key) - KEY_ORDER.indexOf(b.key)) : [];
  return (
    <div className="space-y-3" data-testid="preparation-segments">
      <p><ReadinessLine appt={appt} className="font-semibold text-foreground" /></p>
      {items.length > 0 && (
        <ul aria-label="Preparation steps" className="flex gap-1.5">
          {items.map((item) => (
            <li key={item.key} className="min-w-0 flex-1" data-done={item.satisfied}>
              <span
                aria-hidden="true"
                className={cn(
                  "block h-3 rounded-sm",
                  item.satisfied
                    ? "bg-foreground forced-colors:bg-[CanvasText]"
                    : "border-2 border-dashed border-paper-link",
                )}
              />
              <span className={cn("mt-1.5 block text-sm [overflow-wrap:anywhere]", !item.satisfied && "font-semibold text-paper-link")}>
                {item.label}
                <span className="sr-only">{item.satisfied ? ": done" : ": not done yet"}</span>
              </span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/**
 * The session in progress, or the next one: on paper (--color-paper / --color-paper-foreground) in both schemes, with
 * everything the card showed before. `.paper-scope` re-declares the light palette inside it, so nothing in it reads
 * as a dark-scheme token on ivory.
 */
export function MainSessionCard(
  { appt, timeZone, inProgress }: { appt: AppointmentResponse; timeZone: string | undefined; inProgress: boolean },
) {
  const headingId = useId();
  const { referenceUrls } = splitAppointmentImages(appt);
  const placement = appt.desiredPlacementLocations ?? [];
  const span = formatSessionSpan(appt.date, appt.endDate, timeZone);

  return (
    <article
      aria-labelledby={headingId}
      className="paper-scope -mx-4 space-y-4 px-4 py-6 ring-1 ring-rule page-md:mx-0 page-md:rounded-lg page-md:px-6"
      data-testid="today-main-card"
    >
      <p className="text-sm font-semibold uppercase tracking-[0.12em] text-muted-foreground" data-testid="main-card-eyebrow">
        {inProgress ? "In progress" : "Next"}
      </p>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <p className="text-base font-medium" data-testid="session-span">{span}</p>
        <StatusWord
          status={appt.status}
          className={cn("rounded-sm px-2 py-0.5 text-sm font-semibold", statusShapeClass(appt.status))}
        />
      </div>
      <h2 id={headingId} className="text-[2.75rem] font-semibold leading-[1.05] tracking-tight break-words">
        {appt.clientName ?? "Client"}
      </h2>
      {(appt.serviceName || appt.tattooDescription) && (
        <div className="space-y-1">
          {appt.serviceName && <p className="text-lg break-words">{appt.serviceName}</p>}
          {appt.tattooDescription && (
            <p className="text-muted-foreground break-words">{cutAtWord(appt.tattooDescription, BRIEF_TEASER_CHARS)}</p>
          )}
        </div>
      )}

      {referenceUrls.length > 0 && (
        // The first two, 2-up, each opening full size like the gallery does; all of them are in the disclosure.
        <div className="grid grid-cols-2 border border-foreground" data-testid="main-card-references">
          {referenceUrls.slice(0, 2).map((url, i) => (
            <StoredFileLink
              key={url}
              href={url}
              className={cn("block aspect-square overflow-hidden bg-muted/30", i === 1 && "border-l border-foreground")}
            >
              <ImageWithFallback src={url} alt="Reference image" className="h-full w-full object-cover" />
            </StoredFileLink>
          ))}
        </div>
      )}

      <dl className="grid grid-cols-[auto_minmax(0,1fr)] gap-x-6 gap-y-1">
        <dt className="text-muted-foreground">Placement</dt>
        <dd className="break-words">{placement.length > 0 ? placement.join(", ") : <span className="text-muted-foreground">No placement given</span>}</dd>
        <dt className="text-muted-foreground">References</dt>
        <dd className="flex items-center gap-1">
          <ImageIcon aria-hidden="true" className="h-3.5 w-3.5 text-muted-foreground" />
          {referenceUrls.length > 0 ? referenceCount(referenceUrls.length) : <span className="text-muted-foreground">No reference images</span>}
        </dd>
        {appt.depositAmount > 0 && (
          <>
            <dt className="text-muted-foreground">Deposit</dt>
            <dd><DepositStatusBadge status={appt.depositStatus} /></dd>
          </>
        )}
      </dl>

      <PreparationSegments appt={appt} />

      <Link
        to={`/appointments/${appt.id}`}
        className={cn(buttonVariants(), "min-h-14 w-full text-base font-semibold")}
      >
        Open appointment
      </Link>

      <BriefAndPreparation appt={appt} />
    </article>
  );
}

// ── Compact: before and after the main card ───────────────────────────────────────────────────────────────────────

/**
 * A session before now or after the main one: its span, then a block in its status shape (D13) naming the client and
 * the status, and under it, on the canvas, the same details and actions the card always had.
 */
export function CompactSessionCard({ appt, timeZone }: { appt: AppointmentResponse; timeZone: string | undefined }) {
  const headingId = useId();
  const { referenceUrls } = splitAppointmentImages(appt);
  const placement = appt.desiredPlacementLocations ?? [];
  const span = formatSessionSpan(appt.date, appt.endDate, timeZone);
  const text = statusTextClass(appt.status);

  return (
    <article aria-labelledby={headingId} className="grid grid-cols-[minmax(4.5rem,6.5rem)_minmax(0,1fr)] gap-3" data-testid="today-compact-card">
      <p className="pt-2 text-sm tabular-nums text-muted-foreground break-words" data-testid="session-span">{span}</p>
      <div className="min-w-0 space-y-1.5">
        <div className={cn("rounded-sm px-3 py-2", statusShapeClass(appt.status))}>
          <h2 id={headingId} className={cn("font-semibold break-words", text, statusNameClass(appt.status))}>
            {appt.clientName ?? "Client"}
          </h2>
          <p className={cn("text-sm break-words", text)}>
            {appt.serviceName && <>{appt.serviceName}{", "}</>}
            <StatusWord status={appt.status} className="inline-flex" />
          </p>
        </div>
        {appt.tattooDescription && (
          <p className="text-sm text-muted-foreground break-words">{cutAtWord(appt.tattooDescription, BRIEF_TEASER_CHARS)}</p>
        )}
        <ul className="flex flex-wrap gap-x-4 gap-y-1 text-xs" aria-label="Session details">
          <li>{placement.length > 0 ? <>Placement: {placement.join(", ")}</> : <span className="text-muted-foreground">No placement given</span>}</li>
          <li className="flex items-center gap-1">
            <ImageIcon aria-hidden="true" className="h-3.5 w-3.5 text-muted-foreground" />
            {referenceUrls.length > 0 ? referenceCount(referenceUrls.length) : <span className="text-muted-foreground">No reference images</span>}
          </li>
          {appt.depositAmount > 0 && (
            <li className="flex items-center gap-1">Deposit <DepositStatusBadge status={appt.depositStatus} /></li>
          )}
          {appt.readiness?.required !== 0 && <li><ReadinessLine appt={appt} /></li>}
        </ul>
        <Link to={`/appointments/${appt.id}`} className="inline-flex min-h-11 items-center text-sm text-link underline underline-offset-2">
          Open appointment
        </Link>
        <BriefAndPreparation appt={appt} />
      </div>
    </article>
  );
}
