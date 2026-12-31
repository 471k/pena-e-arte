import type { ReactNode } from "react";
import { Link, useNavigate } from "react-router-dom";
import { CalendarPlus, NotebookPen, RotateCw, UserRound } from "lucide-react";
import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { Sheet, SheetContent, SheetTitle, SheetTrigger } from "@/shared/components/ui/sheet";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Role } from "@/shared/types/roles";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { AppointmentStatusBadge } from "@/features/appointments/components/AppointmentStatusBadge";
import { staffBookingPath } from "@/features/appointments/staffBookingLink";
import { ClientNotes } from "@/features/clients/components/ClientNotes";
import { DesignStatusBadge } from "@/features/designs/components/DesignStatusBadge";
import { waitingLabel } from "@/features/designs/designWaiting";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { useGetConversationClientQuery } from "../messagingApi";

interface ClientPanelProps {
  conversationId: string;
  /** The client's name, as the conversation shows it: the panel has its title before the server has answered. */
  name: string;
}

/** Beside the conversation, on a window with room for it. `noteAsks` goes up with each press of "Add a note". */
export function ClientPanel({ conversationId, name, noteAsks }: ClientPanelProps & { noteAsks: number }) {
  return (
    <aside aria-label={`About ${name}`} className="relative w-66 shrink-0 space-y-4 overflow-y-auto border-l p-4">
      <h2 className="text-sm font-medium wrap-anywhere">{name}</h2>
      <ClientDetails conversationId={conversationId} noteAsks={noteAsks} />
    </aside>
  );
}

/** The same behind a button in the conversation's header, on any narrower window. */
export function ClientPanelButton(props: ClientPanelProps) {
  return (
    <ClientSheet {...props}>
      <Button type="button" variant="ghost" className="h-11 min-w-11 shrink-0 gap-1.5 px-2 text-sm">
        <UserRound aria-hidden="true" className="h-4 w-4" />
        {/* A phone has no room for the words beside the client's name. */}
        <span className="max-w-32 truncate max-page-sm:sr-only">About {props.name.split(" ")[0]}</span>
      </Button>
    </ClientSheet>
  );
}

/** Under the message box: a note for the team instead of a message. In the panel beside the conversation when it is there
 *  (`onAsk`), in the sheet otherwise. Each button has a sheet of its own, so the keyboard comes back to the one pressed. */
export function AddNoteButton({ onAsk, ...props }: ClientPanelProps & { onAsk?: () => void }) {
  const button = (
    <Button type="button" variant="ghost" size="sm" className="gap-1.5 px-2 text-xs text-muted-foreground pointer-coarse:h-11" onClick={onAsk}>
      <NotebookPen aria-hidden="true" className="h-3.5 w-3.5" />
      Add a note
    </Button>
  );
  return onAsk ? button : <ClientSheet {...props} noteAsks={1}>{button}</ClientSheet>;
}

function ClientSheet({ conversationId, name, noteAsks, children }: ClientPanelProps & { noteAsks?: number; children: ReactNode }) {
  return (
    <Sheet>
      <SheetTrigger asChild>{children}</SheetTrigger>
      <SheetContent aria-describedby={undefined} className="w-[min(20rem,calc(100vw-3rem))] space-y-4 overflow-y-auto">
        <SheetTitle className="pr-6 text-base wrap-anywhere">About {name}</SheetTitle>
        <ClientDetails conversationId={conversationId} noteAsks={noteAsks} />
      </SheetContent>
    </Sheet>
  );
}

function ClientDetails({ conversationId, noteAsks }: { conversationId: string; noteAsks?: number }) {
  // Asked again each time it opens: the deposit or a form may have come in since.
  const { data, isFetching, isError, refetch } = useGetConversationClientQuery(conversationId, { refetchOnMountOrArgChange: true });
  const { zone } = useStudioZone();
  const navigate = useNavigate();
  const viewer = useAppSelector((s) => s.auth.role) === Role.Artist ? "artist" : "owner";

  if (isError && !isFetching) {
    return (
      <div role="alert" className="space-y-2">
        <p className="text-sm text-destructive-text">Couldn&apos;t load this client&apos;s details.</p>
        <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={() => void refetch()}>
          <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
          Try again
        </Button>
      </div>
    );
  }
  if (!data) {
    return (
      <div className="space-y-4" data-testid="client-panel-loading">
        <Skeleton className="h-4 w-24" />
        <Skeleton className="h-16 w-full" />
        <Skeleton className="h-10 w-full" />
      </div>
    );
  }

  const { nextAppointment: next, latestDesign: design } = data;
  const waiting = design && waitingLabel(design.waitingOn, viewer);
  return (
    <div className="space-y-4 text-sm">
      <PanelLink to={`/clients/${data.clientId}`}>Open profile</PanelLink>

      <Section title="Next appointment">
        {next ? (
          <>
            <p className="font-medium">
              {formatStudioTime(next.startsAt, { weekday: "short", day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", hourCycle: "h23" }, zone)}
            </p>
            <p className="text-muted-foreground wrap-anywhere">
              {[`${next.durationMinutes} min`, next.serviceName, next.artistName].filter(Boolean).join(" · ")}
            </p>
            <AppointmentStatusBadge status={next.status} />
            <PanelLink to={`/appointments/${next.id}`}>Open appointment</PanelLink>
          </>
        ) : (
          <>
            <p className="text-muted-foreground">No appointment coming up.</p>
            <SubscriptionGatedButton
              type="button" variant="outline" size="sm" className="gap-1.5 pointer-coarse:h-11"
              onClick={() => navigate(staffBookingPath({ clientId: data.clientId }))}
            >
              <CalendarPlus aria-hidden="true" className="h-3.5 w-3.5" />
              Book
            </SubscriptionGatedButton>
          </>
        )}
      </Section>

      {next && (
        <Section title="Deposit">
          <p>{next.depositAmount > 0 ? `${formatCurrency(next.depositAmount, next.currency)} · ${next.depositState}` : next.depositState}</p>
        </Section>
      )}

      {design && (
        <Section title="Design">
          <PanelLink to={`/designs/${design.id}`}>{design.title}</PanelLink>
          <DesignStatusBadge status={design.status} />
          {waiting && <p className="text-muted-foreground">{waiting}</p>}
        </Section>
      )}

      {/* Left out by the server for an artist who may not see this client's forms. */}
      {next?.consentState && (
        <Section title="Consent form">
          <p>{next.consentState}</p>
          {next.consentFormId && <PanelLink to={`/forms/consent/${next.consentFormId}`}>Open form</PanelLink>}
        </Section>
      )}

      <Section title="Team notes">
        <ClientNotes clientId={data.clientId} asks={noteAsks} />
      </Section>
    </div>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="space-y-1.5 border-t pt-4">
      <h3 className="text-xs font-medium text-muted-foreground">{title}</h3>
      {children}
    </section>
  );
}

function PanelLink({ to, children }: { to: string; children: ReactNode }) {
  return (
    <Link to={to} className="flex min-h-6 w-fit items-center text-link underline underline-offset-2 wrap-anywhere pointer-coarse:min-h-11">
      {children}
    </Link>
  );
}
