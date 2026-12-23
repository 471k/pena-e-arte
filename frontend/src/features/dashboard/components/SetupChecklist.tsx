import { useRef, useState, type ReactNode } from "react";
import { Link, useNavigate } from "react-router-dom";
import { toast } from "sonner";
import { RotateCw } from "lucide-react";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { useAppSelector } from "@/app/hooks";
import {
  useConfirmStudioHoursMutation,
  useGetMyStudioQuery,
  useGetSetupReadinessQuery,
  useGetStudioHoursQuery,
  useLazyGetStudioQrCodeQuery,
  useMarkBookingPageSharedMutation,
  type SetupAreaKey,
  type SetupAreaResponse,
} from "@/features/studios/studiosApi";
import { useGetArtistsQuery } from "@/features/artists/artistsApi";
import { settingsSectionHref } from "@/features/studios/settingsGroups";
import { saveQrCode } from "@/features/studios/qrCodeDownload";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { summariseHours } from "../setupHours";

/**
 * "Finish setting up" (E05a O02, redone by OWNER-DASHBOARD 2.4). Each area is one of three states from the server:
 * not configured ("To do"), set for the owner but not yet reviewed ("Review"), or reviewed (done). Only "Reviewed"
 * counts as done, so a studio with nothing but registration's seeded rows is never shown as set up. Open steps come
 * first in the order clients need them (STUDIO-ARTIST-BOOK, 23 Dec 2026: someone to book, hours they can see, a way to
 * ask a question); finished ones fold into one line. The owner can hide it per studio.
 */

interface AreaCopy {
  title: string;
  href:  string;
  cta:   string;
  tourId?: string;
  /** Under the title when the area is "To do". */
  todoNote?: string;
  /** Instead of "To do", when clients are waiting for this step. */
  todoBadge?: string;
  /** For an area that can be "set for you, not yet reviewed": the note and the button to change it. */
  review?: { note: string; cta: string; title?: string; badge?: string };
}

const CANT_BOOK_YET = "Clients can't book yet";

/** The studio has an artist, but nobody has a working day (SetupReadiness.NoWorkingHours on the server). */
const NO_WORKING_HOURS = "NoWorkingHours";

const COPY: Record<SetupAreaKey, AreaCopy> = {
  Services: {
    title: "Add your services", href: "/services", cta: "Add services",
    todoNote: "Until a service is active, clients booking online choose a session length themselves.",
  },
  // TODO(marketing): the words of Artists, Hours and Contact (STUDIO-ARTIST-BOOK, 23 Dec 2026).
  Contact: {
    title: "Let clients ask a question", href: settingsSectionHref("profile"), cta: "Add contact",
    todoNote: "Add a phone number or your Instagram. Your page has neither.",
  },
  PortfolioPhotos: {
    title: "Add at least 6 photos of your work", href: "/artists", cta: "Add photos",
    todoNote: "Clients choose an artist by their work; your artists’ photos show on your page.",
  },
  CoverPhoto: {
    title: "Add a cover photo", href: settingsSectionHref("public-page"), cta: "Add photo",
    todoNote: "The first thing clients see on your page.",
  },
  Description: {
    title: "Write a short description", href: settingsSectionHref("public-page"), cta: "Write it",
    todoNote: "Your style, walk-ins and languages, in a few lines.",
  },
  Logo: {
    title: "Add your logo", href: settingsSectionHref("public-page"), cta: "Add logo",
    todoNote: "Shown next to your studio’s name.",
  },
  BookingPage: {
    title: "Share your booking page", href: "/studios/me", cta: "Copy link",
    todoNote: "Put this link in your Instagram bio and messages so clients can book you.",
  },
  Hours: {
    // E05c: Studio Settings is grouped; the link opens the group with the hours in it.
    title: "Set your hours", href: settingsSectionHref("hours"), cta: "Set hours", tourId: "owner-studio-profile-nav",
    review: {
      title: "Check your hours", badge: "Not on your page yet", cta: "Change hours",
      note:  "We've set opening hours for you. Clients see them once you keep or change them.",
    },
  },
  // A07a. No confirm here: every studio starts on commission with no rate, which can't be confirmed (the server
  // refuses terms that give artists no share), so the owner sets it in the form.
  PayModel: {
    title: "Set how artists get paid", href: settingsSectionHref("money"), cta: "Set pay model",
    review: { note: "Artists can't see their earnings until you set their rate.", cta: "Set pay model" },
  },
  // The list, not the form: it holds "New Artist" and the card that turns on the owner's own artist profile.
  Artists: {
    title: "Add your first artist", href: "/artists", cta: "Add artist", todoBadge: CANT_BOOK_YET,
    todoNote: "Your page has no Book button until you do. If you tattoo yourself, add yourself.",
  },
  DepositRules: { title: "Set a deposit rule", href: "/deposit-rules/new", cta: "Set a rule", tourId: "owner-deposit-rules-nav" },
};

/** Open steps are shown in this order: what clients need comes first (Phi, 23 Dec 2026). Nobody can be booked without an
 *  artist, the hours stay off the page until they're kept, and a page without a phone number or Instagram leaves no way
 *  to ask. What else the page shows comes before sharing it (Phi's form of 21 Dec, Q7). */
const ORDER: SetupAreaKey[] = [
  "Artists", "Hours", "Contact", "Services", "PortfolioPhotos", "CoverPhoto", "Description", "Logo", "BookingPage", "PayModel",
  "DepositRules",
];

const ACTION = "min-h-10";

function hiddenKey(studioId: string): string {
  return `tattooos.setupHidden.${studioId}`;
}

function readHidden(studioId: string | null): boolean {
  if (!studioId) return false;
  try {
    return localStorage.getItem(hiddenKey(studioId)) === "1";
  } catch {
    return false; // storage refused: the checklist stays shown
  }
}

function writeHidden(studioId: string, hidden: boolean): boolean {
  try {
    if (hidden) localStorage.setItem(hiddenKey(studioId), "1");
    else localStorage.removeItem(hiddenKey(studioId));
    return true;
  } catch {
    return false;
  }
}

function StateBadge({ area }: { area: SetupAreaResponse }) {
  const copy = COPY[area.area];
  const review = area.state === "DefaultUnreviewed";
  const waiting = review ? copy.review?.badge : copy.todoBadge;
  return (
    <span
      className={cn(
        "inline-flex max-w-full items-center rounded-2xl border px-2 py-0.5 text-xs font-medium",
        review || waiting ? "border-warning-text/60 text-warning-text" : "border-border text-foreground",
      )}
      data-testid="setup-badge"
    >
      {waiting ?? (review ? "Review" : "To do")}
    </span>
  );
}

function titleFor(area: SetupAreaResponse): string {
  const copy = COPY[area.area];
  if (area.detail === NO_WORKING_HOURS) return "Set your artist's working hours";
  return (area.state === "DefaultUnreviewed" ? copy.review?.title : undefined) ?? copy.title;
}

/** The booking-page step's own body: the address, Copy link, QR code and Done. Each marks the step done. */
function BookingPageActions() {
  const { data: studio } = useGetMyStudioQuery();
  const [markShared, { isLoading: marking }] = useMarkBookingPageSharedMutation();
  const [fetchQr, { isFetching: fetchingQr }] = useLazyGetStudioQrCodeQuery();
  const [copyHint, setCopyHint] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  if (!studio) return null;

  const address = `${SITE_URL.replace(/^https?:\/\//, "")}/s/${studio.slug}`;
  const url = `${SITE_URL}/s/${studio.slug}`;

  async function mark() {
    try {
      await markShared().unwrap();
    } catch {
      toast.error("Couldn't save that. Please try again.");
    }
  }

  async function copy() {
    try {
      if (!navigator.clipboard) throw new Error("no clipboard");
      await navigator.clipboard.writeText(url);
    } catch {
      // Refused (no permission, an insecure page): select it so the keyboard copies it.
      inputRef.current?.focus();
      inputRef.current?.select();
      setCopyHint(true);
      return;
    }
    setCopyHint(false);
    toast.success("Link copied");
    await mark();
  }

  async function downloadQr() {
    const result = await fetchQr({ id: studio!.id, format: "png" });
    if (!result.data) {
      toast.error("Couldn't load the QR code. Please try again.");
      return;
    }
    saveQrCode(result.data, studio!.slug, "png");
    await mark();
  }

  return (
    <div className="mt-3 space-y-2">
      <input
        ref={inputRef}
        readOnly
        value={address}
        aria-label="Your booking page's address"
        onFocus={(e) => e.currentTarget.select()}
        className="w-full min-w-0 rounded-md border bg-background px-3 py-2 font-mono text-sm"
        data-testid="booking-page-address"
      />
      {copyHint && <p className="text-sm text-muted-foreground" role="status">Press Ctrl C to copy.</p>}
      <div className="flex flex-wrap gap-2">
        <Button wrapLabel type="button" variant="outline" className={ACTION} onClick={() => void copy()}>Copy link</Button>
        <Button wrapLabel type="button" variant="outline" className={ACTION} disabled={fetchingQr} onClick={() => void downloadQr()}>
          QR code
        </Button>
        <Button wrapLabel type="button" variant="link" className={ACTION} disabled={marking} onClick={() => void mark()}>Done</Button>
      </div>
    </div>
  );
}

/** "Set working hours": straight to the artist's Availability tab when there is one artist, else to the list. */
function WorkingHoursAction() {
  const navigate = useNavigate();
  const { data: artists } = useGetArtistsQuery(undefined);
  const href = artists?.length === 1 ? `/artists/${artists[0].id}?tab=hours` : "/artists";
  return (
    <div className="mt-3">
      <Button wrapLabel variant="outline" className={ACTION} onClick={() => navigate(href)}>Set working hours</Button>
    </div>
  );
}

/** The hours-review note with the hours themselves; the general note when they can't be read. */
function HoursNote({ fallback }: { fallback: string }) {
  const { data: studio } = useGetMyStudioQuery();
  const { data: hours, isError } = useGetStudioHoursQuery(studio?.id ?? "", { skip: !studio?.id });
  const summary = isError ? null : summariseHours(hours);
  if (!summary) return <p className="text-sm text-muted-foreground">{fallback}</p>;
  return (
    <p className="text-sm text-muted-foreground" data-testid="setup-hours-note">
      We set these for you: <strong className="font-semibold text-foreground">{summary}</strong>. Clients see them once
      you keep or change them.
    </p>
  );
}

function Step({ area, index, children }: { area: SetupAreaResponse; index: number; children: ReactNode }) {
  return (
    <li
      className="flex gap-3 border-t border-rule py-4 first:border-t-0 first:pt-0"
      data-testid={`setup-area-${area.area}`}
      data-state={area.state}
    >
      <span
        aria-hidden="true"
        className="flex size-7 shrink-0 items-center justify-center rounded-full border border-border text-sm font-semibold tabular-nums"
      >
        {index}
      </span>
      <div className="min-w-0 flex-1 [overflow-wrap:anywhere]">
        <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
          <h3 className="font-medium [overflow-wrap:anywhere]">{titleFor(area)}</h3>
          <StateBadge area={area} />
        </div>
        {children}
      </div>
    </li>
  );
}

export function SetupChecklist() {
  const navigate = useNavigate();
  const studioId = useAppSelector((s) => s.auth.tenantId);
  const [hidden, setHidden] = useState(() => readHidden(studioId));
  // Refetch on every dashboard visit: adding an artist or a deposit rule happens in other API slices,
  // whose cache tags can't reach this one.
  const { data, isLoading, isError, refetch } =
    useGetSetupReadinessQuery(undefined, { refetchOnMountOrArgChange: true });
  const [confirmHours, { isLoading: confirming }] = useConfirmStudioHoursMutation();

  // Nothing until the answer arrives: a loading checklist would flash "0 of 11" at a set-up studio.
  if (isLoading) return null;

  // A response without an areas list (a broken proxy, a test's catch-all mock) is treated like a failed read:
  // never as "nothing left to set up".
  if (isError || !data || !Array.isArray(data.areas)) {
    return (
      <Card data-testid="setup-checklist">
        <CardContent className="p-4 flex flex-wrap items-center justify-between gap-3">
          <p className="text-sm text-muted-foreground basis-0 grow min-w-[min(8rem,100%)]" role="alert">
            We couldn't check your studio setup just now.
          </p>
          <Button wrapLabel variant="outline" className="min-h-10 shrink-0 gap-1.5" onClick={() => void refetch()}>
            <RotateCw aria-hidden="true" className="size-3.5" />
            Try again
          </Button>
        </CardContent>
      </Card>
    );
  }

  // Only areas this build knows how to show. A newer server can add an area before an open tab has reloaded
  // (or before the frontend finishes rolling out); an unknown key used to crash the dashboard on COPY[key].
  const areas = data.areas.filter((a) => Object.prototype.hasOwnProperty.call(COPY, a.area));
  const done = areas.filter((a) => a.state === "Reviewed");
  const open = ORDER.flatMap((key) => areas.filter((a) => a.area === key && a.state !== "Reviewed"));
  if (open.length === 0) return null;

  function hide(next: boolean) {
    if (!studioId) return;
    // Storage refused: it stays as it is (shown), rather than hiding for this visit only and coming back unexplained.
    if (writeHidden(studioId, next)) setHidden(next);
  }

  if (hidden) {
    return (
      <p data-testid="setup-checklist-hidden">
        <button
          type="button"
          className="min-h-10 text-link underline underline-offset-2"
          onClick={() => hide(false)}
        >
          {`Show setup (${open.length} left)`}
        </button>
      </p>
    );
  }

  const doneKeys = ORDER.filter((k) => done.some((a) => a.area === k));

  async function onConfirmHours() {
    try {
      await confirmHours().unwrap();
      toast.success("Opening hours confirmed");
    } catch {
      toast.error("Couldn't confirm your hours. Please try again.");
    }
  }

  function actionsFor(area: SetupAreaResponse): ReactNode {
    const copy = COPY[area.area];
    const review = area.state === "DefaultUnreviewed";
    if (area.area === "BookingPage") return <BookingPageActions />;
    if (area.detail === NO_WORKING_HOURS) return <WorkingHoursAction />;
    return (
      <div className="mt-3 flex flex-wrap gap-2">
        {area.area === "Hours" && review && (
          <Button wrapLabel variant="outline" className={ACTION} disabled={confirming} onClick={() => void onConfirmHours()}>
            Keep these hours
          </Button>
        )}
        <Button wrapLabel variant="outline" className={ACTION} onClick={() => navigate(copy.href)} data-tour={copy.tourId}>
          {review && copy.review ? copy.review.cta : copy.cta}
        </Button>
      </div>
    );
  }

  function noteFor(area: SetupAreaResponse): ReactNode {
    const copy = COPY[area.area];
    if (area.state === "DefaultUnreviewed" && copy.review) {
      return area.area === "Hours"
        ? <HoursNote fallback={copy.review.note} />
        : <p className="text-sm text-muted-foreground">{copy.review.note}</p>;
    }
    if (area.detail === NO_WORKING_HOURS) {
      return (
        <p className="text-sm text-muted-foreground">
          Clients only see times inside an artist's working hours, and none are set.
        </p>
      );
    }
    if (area.state === "NotConfigured" && copy.todoNote) {
      return <p className="text-sm text-muted-foreground">{copy.todoNote}</p>;
    }
    return null;
  }

  return (
    <section aria-labelledby="setup-heading" data-testid="setup-checklist">
      <Card>
        <CardContent className="p-5">
          <div className="flex flex-wrap items-start justify-between gap-x-4 gap-y-2">
            <div className="min-w-0 basis-0 grow min-w-[min(14rem,100%)]">
              <h2 id="setup-heading" className="text-2xl font-semibold tracking-tight">Finish setting up</h2>
              <p className="mt-1 text-muted-foreground" data-testid="setup-progress-text">
                {`${done.length} of ${areas.length} done.`}
              </p>
            </div>
            <Button wrapLabel variant="ghost" className="min-h-10 shrink-0" onClick={() => hide(true)}>Hide for now</Button>
          </div>
          <div
            role="progressbar"
            aria-label="Setup progress"
            aria-valuemin={0}
            aria-valuemax={areas.length}
            aria-valuenow={done.length}
            aria-valuetext={`${done.length} of ${areas.length} done`}
            className="mt-3 h-2 w-full overflow-hidden rounded-full bg-muted"
          >
            <div
              className="h-full rounded-full bg-primary forced-colors:bg-[Highlight]"
              style={{ width: `${areas.length === 0 ? 0 : (done.length / areas.length) * 100}%` }}
            />
          </div>

          <ol className="mt-5">
            {open.map((area, i) => (
              <Step key={area.area} area={area} index={i + 1}>
                {noteFor(area)}
                {actionsFor(area)}
              </Step>
            ))}
          </ol>

          {done.length > 0 && (
            <details className="mt-4 border-t border-rule pt-3" data-testid="setup-done">
              <summary className="min-h-10 cursor-pointer py-2 text-sm text-muted-foreground">
                {`${done.length} done: ${doneKeys.map((k) => COPY[k].title).join(", ")}`}
              </summary>
              <ul className="space-y-1 pb-1 pl-4 text-sm">
                {doneKeys.map((k) => (
                  <li key={k}>
                    <Link to={COPY[k].href} className="text-link underline underline-offset-2">{COPY[k].title}</Link>
                  </li>
                ))}
              </ul>
            </details>
          )}
        </CardContent>
      </Card>
    </section>
  );
}
