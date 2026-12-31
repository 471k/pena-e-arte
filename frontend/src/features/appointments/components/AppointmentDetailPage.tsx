import { Link, useNavigate, useParams } from "react-router-dom";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useGoBack } from "@/shared/hooks";
import {
  ArrowLeft, CalendarClock, CalendarDays, Check, CreditCard, Download, Loader2, MessageCircle, Send, Trash2, UserRound, UserX,
} from "lucide-react";
import { useState } from "react";
import { toast } from "sonner";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter,
  DialogHeader, DialogTitle,
} from "@/shared/components/ui/dialog";
import {
  Select, SelectContent, SelectItem, SelectTrigger, SelectValue,
} from "@/shared/components/ui/select";
import { Separator } from "@/shared/components/ui/separator";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { usePermission } from "@/shared/hooks/usePermission";
import { Role } from "@/shared/types/roles";
import { useGetArtistsQuery, useGetMyArtistQuery } from "@/features/artists/artistsApi";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { formatStudioTime, type StudioZone } from "@/shared/utils/formatInStudioTimezone";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { useAppointmentCalendarDownload } from "../useAppointmentCalendarDownload";
import { useAppSelector } from "@/app/hooks";
import { useCreateConversationMutation } from "@/features/messaging";
import { AppointmentStatus, DepositStatus, ReferralSource } from "../appointment.types";
import { AppointmentImageGallery as ImageGallery } from "./AppointmentImageGallery";
import { splitAppointmentImages } from "../appointmentImages";
import { AppointmentStatusBadge } from "./AppointmentStatusBadge";
import { DepositStatusBadge } from "./DepositStatusBadge";
import { RescheduleDialog } from "./RescheduleDialog";
import { NoShowConfirmDialog } from "./NoShowConfirmDialog";
import { ClientCommunicationCard } from "./ClientCommunicationCard";
import { ReminderDialog } from "@/features/reminders/components/ReminderDialog";
import {
  useGetAppointmentQuery,
  useCancelAppointmentMutation,
  useDeclineAppointmentMutation,
  useConfirmAppointmentMutation,
  useCompleteAppointmentMutation,
  useAssignAppointmentArtistMutation,
} from "../appointmentsApi";
import { Money } from "@/shared/components/Money";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { SUPPORT_VIEW_READ_ONLY_REASON, useSupportView } from "@/shared/hooks/useSupportView";

// S01: the studio's zone or a pending mark. The appointment and the studio load separately, so a fallback to the
// browser's zone painted a wrong time first for anyone viewing from elsewhere.
function formatDateTime(dateStr: string, zone: StudioZone): string {
  return formatStudioTime(dateStr, {
    weekday: "long",
    day:     "numeric",
    month:   "long",
    year:    "numeric",
    hour:    "2-digit",
    minute:  "2-digit",
  }, zone);
}

function Row({ label, value }: { label: string; value: React.ReactNode }) {
  return (
    <div className="flex justify-between items-center py-2 gap-4">
      <span className="text-sm text-muted-foreground">{label}</span>
      <span className="text-sm font-medium text-right">{value}</span>
    </div>
  );
}

const REFERRAL_SOURCE_LABELS: Record<string, string> = {
  [ReferralSource.Instagram]:        "Instagram",
  [ReferralSource.TikTok]:           "TikTok",
  [ReferralSource.YouTube]:          "YouTube",
  [ReferralSource.FriendsAndFamily]: "Friends & family",
  [ReferralSource.Other]:            "Somewhere else",
};

const TERMINAL_STATUSES = new Set<AppointmentStatus>([
  AppointmentStatus.Cancelled,
  AppointmentStatus.Completed,
  AppointmentStatus.NoShow,
]);

function AppointmentDetailSkeleton() {
  return (
    <main className="max-w-lg mx-auto px-4 py-6 space-y-4" aria-label="Loading appointment">
      <div className="rounded-xl border bg-card p-4 space-y-3">
        {Array.from({ length: 5 }).map((_, i) => (
          <div key={i} className="flex justify-between py-1.5">
            <Skeleton className="h-4 w-24" />
            <Skeleton className="h-4 w-32" />
          </div>
        ))}
      </div>
      <Skeleton className="h-9 w-full rounded-md" />
    </main>
  );
}

export function AppointmentDetailPage() {
  useDocumentMeta({ title: "Appointment — TattooOS", canonical: "/appointments" });

  const { id }       = useParams<{ id: string }>();
  const navigate     = useNavigate();
  // Opened from an email or notification there's no in-app page behind it (G-15).
  const goBack       = useGoBack("/schedule");
  const isArtistPlus = usePermission(Role.Artist);
  const canOwner     = usePermission(Role.Owner);
  const role         = useAppSelector((s) => s.auth.role);
  const [cancelDialogOpen, setCancelDialogOpen] = useState(false);
  const [rescheduleDialogOpen, setRescheduleDialogOpen] = useState(false);
  const [reminderDialogOpen, setReminderDialogOpen] = useState(false);
  const { download: downloadIcs, downloading: downloadingIcs } = useAppointmentCalendarDownload();
  const { data: studio } = useGetMyStudioQuery();
  const { zone } = useStudioZone();

  const { data: appt, isLoading, isError } = useGetAppointmentQuery(id ?? "", {
    skip: !id,
  });

  const { data: artists } = useGetArtistsQuery(undefined, { skip: !canOwner });
  // An artist may only mark their own sessions as a no-show (Phi, 2026-11-05); the server enforces it
  // (404 otherwise), so the button isn't offered on a colleague's session.
  const { data: myArtist } = useGetMyArtistQuery(undefined, { skip: role !== Role.Artist });

  const [cancel,   { isLoading: cancelling   }] = useCancelAppointmentMutation();
  const [decline,  { isLoading: declining    }] = useDeclineAppointmentMutation();
  const [confirm,  { isLoading: confirming   }] = useConfirmAppointmentMutation();
  const [complete, { isLoading: completing   }] = useCompleteAppointmentMutation();
  // A04: a no-show is confirmed in a dialog that first shows what it does to the deposit.
  const [noShowOpen, setNoShowOpen] = useState(false);
  const [assignArtist, { isLoading: assigning }] = useAssignAppointmentArtistMutation();
  // D05 4b: in a support session the picker stays visible, disabled, and says why (a Select isn't a Button).
  const supportView = useSupportView();
  const [createConversation, { isLoading: startingConversation }] = useCreateConversationMutation();

  // Admin can view this page but is not a valid messaging participant (see messaging
  // Decision 1) — only artist/owner get the "Message client" entry point.
  const canMessageClient = (role === Role.Artist || role === Role.Owner) && !!appt?.clientUserId;

  async function handleMessageClient() {
    if (!appt?.clientUserId) return;
    try {
      const conversation = await createConversation({ recipientUserId: appt.clientUserId }).unwrap();
      navigate(`/messages?conversation=${conversation.id}`);
    } catch {
      toast.error("Failed to start conversation.");
    }
  }

  // Attachments fall back to the deprecated flat imageUrls (all treated as Reference, matching
  // its pre-Category-split meaning) for appointments created before this migration.
  const { areaPhotoUrls, referenceUrls } = splitAppointmentImages(appt);

  const isTerminal  = appt ? TERMINAL_STATUSES.has(appt.status) : false;
  const isPending   = appt?.status === AppointmentStatus.Pending;
  const canMarkNoShow = role !== Role.Artist || (!!myArtist && appt?.artistId === myArtist.id);
  const isConfirmed = appt?.status === AppointmentStatus.Confirmed;
  const anyLoading  = cancelling || declining || confirming || completing;
  const removing    = cancelling || declining;

  // A request (Pending) is declined, so the client hears "the studio can't take your request";
  // an accepted booking is cancelled.
  async function handleCancelConfirmed() {
    const result = isPending ? await decline(appt!.id) : await cancel(appt!.id);
    setCancelDialogOpen(false);
    if ("data" in result) {
      toast.success(isPending ? "Request declined." : "Appointment cancelled.");
      goBack();
    } else {
      // The server's own reason (e.g. a card deposit past POK's 55-day refund window: settle it another way).
      toast.error(extractErrorMessage(result.error, isPending ? "Failed to decline the request." : "Failed to cancel appointment."));
    }
  }

  async function handleConfirm() {
    const result = await confirm(appt!.id);
    if ("data" in result) toast.success("Appointment confirmed.");
    else                  toast.error("Failed to confirm appointment.");
  }

  async function handleComplete() {
    const result = await complete(appt!.id);
    if ("data" in result) toast.success("Appointment marked complete.");
    else                  toast.error("Failed to complete appointment.");
  }


  async function handleAssignArtist(artistId: string) {
    const result = await assignArtist({ id: appt!.id, body: { artistId } });
    if ("data" in result) toast.success("Artist assigned.");
    else                  toast.error("Failed to assign artist.");
  }

  function handleDownloadIcs() {
    if (appt) void downloadIcs(appt.id);
  }


  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-3 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Button variant="ghost" size="icon" onClick={goBack} aria-label="Back">
          <ArrowLeft className="h-4 w-4" />
        </Button>
        <div className="flex items-center gap-2">
          <CalendarDays className="h-5 w-5" />
          <span className="font-semibold tracking-tight">Appointment</span>
        </div>
        {appt && <AppointmentStatusBadge status={appt.status} />}
      </header>

      {isLoading ? (
        <AppointmentDetailSkeleton />
      ) : (
      <main className="max-w-lg mx-auto px-4 py-6 space-y-4">
        {(isError || !appt) && (
          <div className="flex flex-col items-center py-16 gap-3">
            <p className="text-sm text-destructive-text">Appointment not found.</p>
          </div>
        )}

        {appt && (
          <>
            <Card>
              <CardContent className="px-4 py-1">
                {appt.clientName && (
                  <>
                    <Row
                      label="Client"
                      value={
                        <Link
                          to={`/clients/${appt.clientId}`}
                          className="text-link hover:underline"
                        >
                          {appt.clientName}
                        </Link>
                      }
                    />
                    <Separator />
                  </>
                )}
                <Row
                  label="Artist"
                  value={
                    canOwner ? (
                      <>
                      <Select value={appt.artistId ?? undefined} onValueChange={handleAssignArtist} disabled={assigning || supportView}>
                        <SelectTrigger
                          aria-label="Assigned artist"
                          aria-describedby={supportView ? "assign-artist-support-reason" : undefined}
                          className="h-7 w-auto gap-1.5 border-none px-0 shadow-none text-sm ml-auto"
                        >
                          <SelectValue placeholder="Unassigned — pick an artist" />
                        </SelectTrigger>
                        <SelectContent>
                          {artists?.map((a) => (
                            <SelectItem key={a.id} value={a.id}>
                              {a.firstName} {a.lastName}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                      {supportView && (
                        <span id="assign-artist-support-reason" className="sr-only">{SUPPORT_VIEW_READ_ONLY_REASON}</span>
                      )}
                      </>
                    ) : appt.artistName ? (
                      appt.artistName
                    ) : (
                      <span className="flex items-center gap-1 text-warning-text">
                        <UserRound className="h-3.5 w-3.5" aria-hidden="true" />
                        Unassigned
                      </span>
                    )
                  }
                />
                <Separator />
                <Row label="Date &amp; time" value={formatDateTime(appt.date, zone)} />
                <Separator />
                <Row label="Duration"  value={`${appt.durationMinutes} min`} />
                <Separator />
                <Row label="Status"    value={<AppointmentStatusBadge status={appt.status} />} />
                <Separator />
                <Row
                  label="Deposit"
                  value={appt.depositAmount > 0 ? (
                    <span className="flex items-center gap-1.5">
                      {studio ? <Money amount={appt.depositAmount} currency={studio.currency} /> : appt.depositAmount}
                      <DepositStatusBadge status={appt.depositStatus} />
                    </span>
                  ) : "No deposit"}
                />
                {appt.tattooDescription && (
                  <>
                    <Separator />
                    <Row label="What they want" value={appt.tattooDescription} />
                  </>
                )}
                {areaPhotoUrls.length > 0 && (
                  <>
                    <Separator />
                    <ImageGallery label="Area photo" imageAlt="Area photo" urls={areaPhotoUrls} />
                  </>
                )}
                {appt.notes && (
                  <>
                    <Separator />
                    <Row label="Notes" value={appt.notes} />
                  </>
                )}
                {referenceUrls.length > 0 && (
                  <>
                    <Separator />
                    <ImageGallery label="Reference images" imageAlt="Reference image" urls={referenceUrls} />
                  </>
                )}
                {(appt.referralSource || appt.safetyNotes) && (
                  <>
                    <Separator />
                    <div className="py-2 space-y-1.5">
                      <span className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">
                        Intake
                      </span>
                      {appt.referralSource && (
                        <Row
                          label="How they heard about us"
                          value={
                            appt.referralSource === ReferralSource.Other && appt.referralSourceOther
                              ? appt.referralSourceOther
                              : REFERRAL_SOURCE_LABELS[appt.referralSource] ?? appt.referralSource
                          }
                        />
                      )}
                      {appt.safetyNotes && (
                        <div
                          role="alert"
                          className="rounded-md border border-amber-800/40 bg-amber-500/10 dark:bg-amber-950/20 px-3 py-2"
                        >
                          <p className="text-xs font-medium text-warning-text dark:text-amber-400 mb-0.5">
                            Anything your artist should know
                          </p>
                          <p className="text-sm text-foreground dark:text-amber-200">{appt.safetyNotes}</p>
                        </div>
                      )}
                    </div>
                  </>
                )}
                {appt.cancellationReason && (
                  <>
                    <Separator />
                    <Row label="Cancellation reason" value={appt.cancellationReason} />
                  </>
                )}
              </CardContent>
            </Card>

            {/* A08: replaces the old "Aftercare: Sent ✓" row, which showed Sent whenever the aftercare
                step had run, even if every message failed or none was enabled. */}
            <ClientCommunicationCard appt={appt} />

            {canMessageClient && (
              <SubscriptionGatedButton
                variant="outline"
                className="w-full gap-2"
                disabled={startingConversation}
                onClick={handleMessageClient}
              >
                {startingConversation ? <Loader2 className="h-4 w-4 animate-spin" /> : <MessageCircle className="h-4 w-4" />}
                Message {appt.clientName ?? "client"}
              </SubscriptionGatedButton>
            )}

            {/* P-09: Add to Calendar */}
            <button
              type="button"
              onClick={handleDownloadIcs}
              disabled={downloadingIcs}
              className="flex items-center justify-center gap-2 text-sm text-muted-foreground hover:text-foreground transition-colors py-1 disabled:opacity-60"
              aria-label="Add to calendar"
            >
              {downloadingIcs
                ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />
                : <Download className="h-4 w-4" aria-hidden="true" />}
              Add to Calendar (.ics)
            </button>

            {isArtistPlus && !isTerminal && (
              <div className="flex flex-col gap-2">
                {isPending && appt.artistId !== null && (
                  <SubscriptionGatedButton
                    className="w-full gap-2"
                    disabled={anyLoading}
                    onClick={handleConfirm}
                  >
                    {confirming ? <Loader2 className="h-4 w-4 animate-spin" /> : <Check className="h-4 w-4" />}
                    Confirm appointment
                  </SubscriptionGatedButton>
                )}
                {isPending && appt.artistId === null && canOwner && (
                  <p className="text-xs text-muted-foreground text-center">
                    Assign an artist above before this can be confirmed.
                  </p>
                )}

                {isConfirmed && (
                  <SubscriptionGatedButton
                    className="w-full gap-2"
                    disabled={anyLoading}
                    onClick={handleComplete}
                  >
                    {completing ? <Loader2 className="h-4 w-4 animate-spin" /> : <Check className="h-4 w-4" />}
                    Mark as complete
                  </SubscriptionGatedButton>
                )}

                <SubscriptionGatedButton
                  variant="outline"
                  className="w-full gap-2"
                  disabled={anyLoading}
                  onClick={() => setRescheduleDialogOpen(true)}
                >
                  <CalendarClock className="h-4 w-4" />
                  Reschedule
                </SubscriptionGatedButton>

                {appt.artistId !== null && (
                  <SubscriptionGatedButton
                    variant="outline"
                    className="w-full gap-2"
                    disabled={anyLoading}
                    onClick={() => setReminderDialogOpen(true)}
                  >
                    <Send className="h-4 w-4" />
                    Send Reminder
                  </SubscriptionGatedButton>
                )}

                {appt.depositAmount > 0 && appt.depositStatus === DepositStatus.Pending && canOwner && (
                  <SubscriptionGatedButton
                    variant="outline"
                    className="w-full gap-2"
                    onClick={() =>
                      navigate(
                        `/payments/new?appointmentId=${appt.id}&clientId=${appt.clientId}&amount=${appt.depositAmount}`,
                      )
                    }
                  >
                    <CreditCard className="h-4 w-4" />
                    Charge deposit
                  </SubscriptionGatedButton>
                )}

                {!isPending && canMarkNoShow && (
                  <SubscriptionGatedButton
                    variant="ghost"
                    className="w-full gap-2 text-muted-foreground"
                    disabled={anyLoading}
                    onClick={() => setNoShowOpen(true)}
                  >
                    <UserX className="h-4 w-4" aria-hidden="true" />
                    Mark no-show
                  </SubscriptionGatedButton>
                )}

                <SubscriptionGatedButton
                  variant="ghost"
                  className="w-full gap-2 text-destructive-text hover:text-destructive-text"
                  disabled={anyLoading}
                  onClick={() => setCancelDialogOpen(true)}
                >
                  <Trash2 className="h-4 w-4" />
                  {isPending ? "Decline request" : "Cancel appointment"}
                </SubscriptionGatedButton>
              </div>
            )}
          </>
        )}
      </main>
      )}

      <Dialog open={cancelDialogOpen} onOpenChange={setCancelDialogOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>{isPending ? "Decline this request?" : "Cancel appointment"}</DialogTitle>
            <DialogDescription>
              {isPending
                ? "The client is told by email (and text message, if they gave a number) that you can't take this booking request, and any deposit they paid is refunded in full. This can't be undone."
                : "This will cancel the appointment. The client is told by email (and text message, if they gave a number), and any deposit they paid is refunded in full. This can't be undone."}
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => setCancelDialogOpen(false)}>
              Keep
            </Button>
            <Button
              variant="destructive"
              disabled={removing}
              onClick={handleCancelConfirmed}
            >
              {removing ? <Loader2 className="h-4 w-4 animate-spin" /> : isPending ? "Decline request" : "Cancel appointment"}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {appt && (
        <RescheduleDialog
          appointment={appt}
          open={rescheduleDialogOpen}
          onOpenChange={setRescheduleDialogOpen}
        />
      )}

      {appt && <NoShowConfirmDialog appointment={appt} open={noShowOpen} onOpenChange={setNoShowOpen} />}

      {appt && (
        <ReminderDialog
          appointmentId={appt.id}
          artistId={appt.artistId ?? undefined}
          open={reminderDialogOpen}
          onOpenChange={setReminderDialogOpen}
        />
      )}
    </div>
  );
}
