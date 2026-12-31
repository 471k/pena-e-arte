import { useState } from "react";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { Link } from "react-router-dom";
import { toast } from "sonner";
import { CalendarClock, Check, CreditCard, ImageIcon, Loader2, Trash2, UserX } from "lucide-react";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Button } from "@/shared/components/ui/button";
import { usePermission } from "@/shared/hooks/usePermission";
import { Role } from "@/shared/types/roles";
import { cn } from "@/shared/utils/cn";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { AppointmentStatus, DepositStatus } from "../appointment.types";
import type { AppointmentResponse } from "../appointment.types";
import { AppointmentStatusBadge } from "./AppointmentStatusBadge";
import { DepositStatusBadge } from "./DepositStatusBadge";
import { RescheduleDialog } from "./RescheduleDialog";
import {
  useCancelAppointmentMutation,
  useDeclineAppointmentMutation,
  useConfirmAppointmentMutation,
  useCompleteAppointmentMutation,
} from "../appointmentsApi";
import { NoShowConfirmDialog } from "./NoShowConfirmDialog";
import { Money } from "@/shared/components/Money";
import { RecordLink } from "@/shared/components/RecordLink";
import { RECORD_ACTIONS, RECORD_CONTAINER } from "@/shared/components/recordLinkContract";

interface AppointmentCardProps {
  appointment: AppointmentResponse;
  /**
   * Name the artist, or say "Unassigned" (E05c, O03). The schedule turns this on only when its view spans
   * several artists; one artist's own schedule would just repeat their name on every card.
   */
  showArtist?: boolean;
}

const TERMINAL_STATUSES = new Set<AppointmentStatus>([
  AppointmentStatus.Cancelled,
  AppointmentStatus.Completed,
  AppointmentStatus.NoShow,
]);

const STATUS_BORDER: Record<AppointmentStatus, string> = {
  Confirmed: "border-l-4 border-l-green-500/60",
  Pending:   "border-l-4 border-l-amber-500/60",
  Completed: "border-l-4 border-l-muted-foreground/30 opacity-60",
  Cancelled: "border-l-4 border-l-destructive/30 opacity-50",
  NoShow:    "border-l-4 border-l-destructive/30 opacity-50",
};

// 24 hours in every browser, like opening hours, open times and Messages: never the browser's own "11:00 AM".
const CLOCK: Intl.DateTimeFormatOptions = { hour: "2-digit", minute: "2-digit" };

export function AppointmentCard({ appointment, showArtist = false }: AppointmentCardProps) {
  const isArtistPlus  = usePermission(Role.Artist);
  const canOwner      = usePermission(Role.Owner);
  const [confirmCancel, setConfirmCancel] = useState(false);
  const [rescheduleDialogOpen, setRescheduleDialogOpen] = useState(false);
  // A04: a no-show is confirmed in a dialog that first shows what it does to the deposit.
  const [noShowOpen, setNoShowOpen] = useState(false);

  const [cancel,   { isLoading: cancelling  }] = useCancelAppointmentMutation();
  const [decline,  { isLoading: declining   }] = useDeclineAppointmentMutation();
  const { data: studio } = useGetMyStudioQuery();
  const { zone } = useStudioZone();
  const [confirm,  { isLoading: confirming  }] = useConfirmAppointmentMutation();
  const [complete, { isLoading: completing  }] = useCompleteAppointmentMutation();

  const isTerminal       = TERMINAL_STATUSES.has(appointment.status);
  const isPending        = appointment.status === AppointmentStatus.Pending;
  const isConfirmed      = appointment.status === AppointmentStatus.Confirmed;
  // A booking with no deposit has nothing to charge or show (28 Oct 2026: a no-deposit guest
  // booking read "Deposit: ALL 0 · Pending" on the schedule).
  const hasDeposit       = appointment.depositAmount > 0;
  const showChargeButton =
    canOwner &&
    !isTerminal &&
    hasDeposit &&
    appointment.depositStatus === DepositStatus.Pending;

  const anyLoading = cancelling || declining || confirming || completing;
  const removing   = cancelling || declining;

  // Attachments fall back to the deprecated flat imageUrls for pre-migration appointments.
  const attachmentCount = appointment.attachments?.length ?? appointment.imageUrls?.length ?? 0;

  // A request (Pending) is declined, so the client hears "the studio can't take your request";
  // an accepted booking is cancelled.
  async function handleCancel() {
    if (!confirmCancel) { setConfirmCancel(true); return; }
    const result = isPending ? await decline(appointment.id) : await cancel(appointment.id);
    setConfirmCancel(false);
    if ("data" in result) toast.success(isPending ? "Request declined." : "Appointment cancelled.");
    // The server's own reason (e.g. a card deposit past POK's 55-day refund window: settle it another way).
    else                  toast.error(extractErrorMessage(result.error, isPending ? "Failed to decline the request." : "Failed to cancel appointment."));
  }

  async function handleConfirm() {
    const result = await confirm(appointment.id);
    if ("data" in result) toast.success("Appointment confirmed.");
    else                  toast.error("Failed to confirm appointment.");
  }

  async function handleComplete() {
    const result = await complete(appointment.id);
    if ("data" in result) toast.success("Appointment marked complete.");
    else                  toast.error("Failed to complete appointment.");
  }

  return (
    // S03: the time and client are the card's named link (stretched, so the whole card still opens for a
    // pointer); the actions are siblings above it, never nested in it.
    <Card
      className={cn(
        "hover:border-ring/50 transition-colors",
        RECORD_CONTAINER,
        STATUS_BORDER[appointment.status],
      )}
    >
      {/* S05: below sm the actions get their own row under the details, at 44px (the project's comfortable-target
          goal; WCAG 2.2 AA's minimum is 24x24, which the 28px desktop size already meets). Side by side, they
          squeezed the time range until its "PM" wrapped onto the client's name. */}
      <CardContent className="p-4 flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between sm:gap-4">
        <div className="space-y-1 min-w-0">
          <div className="flex items-center gap-2 flex-wrap">
            <RecordLink to={`/appointments/${appointment.id}`} stretched className="text-sm min-w-0 max-w-full">
              <span className="font-medium whitespace-nowrap">
                {formatStudioTime(appointment.date, CLOCK, zone)} – {formatStudioTime(appointment.endDate, CLOCK, zone)}
              </span>
              {/* Its own line, truncated: beside a time that no longer breaks, a long name ran off a 390px card. */}
              {appointment.clientName && <span className="block truncate"> {appointment.clientName}</span>}
            </RecordLink>
            <span className="text-xs text-muted-foreground">{appointment.durationMinutes} min</span>
            <AppointmentStatusBadge status={appointment.status} />
            {appointment.status === AppointmentStatus.Pending && appointment.artistId === null && (
              <span className="text-[10px] font-medium uppercase tracking-wide rounded-full
                               bg-amber-500/10 text-warning-text px-1.5 py-0.5">
                Needs artist
              </span>
            )}
          </div>
          {showArtist && (
            <p className="text-xs" data-testid="appointment-card-artist">
              {appointment.artistId === null ? (
                <span className="font-medium text-warning-text">Unassigned</span>
              ) : (
                <span className="text-muted-foreground">Artist: {appointment.artistName ?? "Assigned"}</span>
              )}
            </p>
          )}
          {hasDeposit && (
            <div className="text-xs text-muted-foreground flex items-center gap-1.5">
              <span>
                Deposit: {studio ? <Money amount={appointment.depositAmount} currency={studio.currency} /> : appointment.depositAmount}
              </span>
              <DepositStatusBadge status={appointment.depositStatus} />
            </div>
          )}
          {(appointment.tattooDescription || appointment.notes) && (
            <p className="text-xs text-muted-foreground truncate">
              {appointment.tattooDescription || appointment.notes}
            </p>
          )}
          {attachmentCount > 0 && (
            <div className="flex items-center gap-1 text-xs text-muted-foreground">
              <ImageIcon className="h-3 w-3" aria-hidden="true" />
              <span>
                {attachmentCount} {attachmentCount === 1 ? "image" : "images"}
              </span>
            </div>
          )}
        </div>

        {isArtistPlus && !isTerminal && (
          <div className={cn("flex flex-wrap items-center gap-1.5 shrink-0", RECORD_ACTIONS)} data-record-actions>
            {isPending && appointment.artistId !== null && (
              <Button
                variant="outline"
                size="sm"
                disabled={anyLoading}
                onClick={handleConfirm}
                className="h-11 px-3 sm:h-7 sm:px-2 text-xs gap-1"
              >
                {confirming ? <Loader2 className="h-3 w-3 animate-spin" /> : <Check className="h-3 w-3" />}
                Confirm
              </Button>
            )}

            {isConfirmed && (
              <Button
                variant="outline"
                size="sm"
                disabled={anyLoading}
                onClick={handleComplete}
                className="h-11 px-3 sm:h-7 sm:px-2 text-xs gap-1"
              >
                {completing ? <Loader2 className="h-3 w-3 animate-spin" /> : <Check className="h-3 w-3" />}
                Complete
              </Button>
            )}

            <Button
              variant="ghost"
              size="sm"
              disabled={anyLoading}
              onClick={() => setRescheduleDialogOpen(true)}
              className="h-11 w-11 sm:h-7 sm:w-7 p-0 text-muted-foreground"
              title="Reschedule"
              aria-label="Reschedule appointment"
            >
              <CalendarClock className="h-3.5 w-3.5" />
            </Button>

            {!isPending && !isTerminal && (
              <Button
                variant="ghost"
                size="sm"
                disabled={anyLoading}
                onClick={() => setNoShowOpen(true)}
                className="h-11 px-3 sm:h-7 sm:px-2 text-xs gap-1 text-muted-foreground"
                title="Mark no-show"
                aria-label="Mark no-show"
              >
                <UserX className="h-3 w-3" aria-hidden="true" />
              </Button>
            )}

            {showChargeButton && (
              <Button variant="outline" size="sm" asChild className="h-11 px-3 sm:h-7 sm:px-2 text-xs gap-1.5">
                {/* Opens a page, so it's a link (docs/03: "links navigate") — styled as the button beside it. */}
                <Link
                  to={`/payments/new?appointmentId=${appointment.id}&clientId=${appointment.clientId}&amount=${appointment.depositAmount}`}
                >
                  <CreditCard className="h-3 w-3" aria-hidden="true" />
                  Charge
                </Link>
              </Button>
            )}

            {confirmCancel ? (
              <>
                <span className="text-xs text-destructive-text">{isPending ? "Decline?" : "Cancel?"}</span>
                <Button
                  variant="destructive"
                  size="sm"
                  disabled={anyLoading}
                  onClick={handleCancel}
                  className="h-11 px-3 sm:h-7 sm:px-2 text-xs"
                >
                  {removing ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : "Yes"}
                </Button>
                <Button
                  variant="ghost"
                  size="sm"
                  className="h-11 px-3 sm:h-7 sm:px-2 text-xs"
                  onClick={() => setConfirmCancel(false)}
                >
                  No
                </Button>
              </>
            ) : (
              <Button
                variant="ghost"
                size="sm"
                disabled={anyLoading}
                onClick={handleCancel}
                className="h-11 w-11 sm:h-7 sm:w-7 p-0 text-muted-foreground"
                aria-label={isPending ? "Decline request" : "Cancel appointment"}
              >
                {removing ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Trash2 className="h-3.5 w-3.5" />}
              </Button>
            )}
          </div>
        )}
      </CardContent>

      <RescheduleDialog
        appointment={appointment}
        open={rescheduleDialogOpen}
        onOpenChange={setRescheduleDialogOpen}
      />
      {/* The card has no click handler of its own (S03), so a click inside this portal can't open the record. */}
      <NoShowConfirmDialog appointment={appointment} open={noShowOpen} onOpenChange={setNoShowOpen} />
    </Card>
  );
}
