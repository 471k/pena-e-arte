import { useState } from "react";
import { Loader2, Send, X } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Textarea } from "@/shared/components/ui/textarea";
import { ToggleSwitch } from "@/shared/components/ui/toggle-switch";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter,
  DialogHeader, DialogTitle,
} from "@/shared/components/ui/dialog";
import { Skeleton } from "@/shared/components/ui/skeleton";
import {
  Select, SelectContent, SelectItem, SelectTrigger, SelectValue,
} from "@/shared/components/ui/select";
import { useAppSelector } from "@/app/hooks";
import { Role } from "@/shared/types/roles";
import { useGetArtistsQuery } from "@/features/artists/artistsApi";
import {
  useCreateManualReminderMutation,
  useGetManualRemindersQuery,
  useCancelManualReminderMutation,
} from "../remindersApi";
import { ReminderStatusBadge } from "./ReminderStatusBadge";
import { FAILURE_REASON_LABELS } from "../reminder.types";
import { PhoneInput } from "@/shared/components/ui/phone-input";
import { asPhoneCountry } from "@/shared/utils/phoneCountries";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { checkStudioTime, studioTimeProblem, toStudioInputValue } from "@/shared/utils/studioDay";
import { StudioDateTimeNote } from "@/shared/components/StudioDateTimeNote";
import { isValidE164Phone, PHONE_ERROR_MESSAGE } from "@/shared/utils/phoneValidation";

interface ReminderDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** Send tied to an appointment's linked client — recipient is implicit. */
  appointmentId?: string;
  /** Send tied to an existing Client record — recipient is implicit. */
  clientId?: string;
  /** Only honored for owner/admin callers acting on another artist's behalf. */
  artistId?: string;
}

// History times on the studio's wall clock (S01), like every other session time in the app.
const REMINDER_TIME: Intl.DateTimeFormatOptions = {
  day: "numeric", month: "short", hour: "2-digit", minute: "2-digit",
};

// The "send at" input runs on the studio's wall clock (S01), like booking and rescheduling: its default,
// its minimum and what it means as an instant all go through the studio's zone, never the browser's.
const DEFAULT_LEAD_MS = 60 * 60 * 1000;

export function ReminderDialog({ open, onOpenChange, appointmentId, clientId, artistId }: ReminderDialogProps) {
  // Preselects the studio's own country in the phone field (the API call is cached app-wide).
  const { data: myStudio } = useGetMyStudioQuery();
  const { zone, retry: retryZone } = useStudioZone();
  const studioTz = zone.status === "ready" ? zone.timeZone : null;
  const isRawContact = !appointmentId && !clientId;

  // A client with no assigned artist has no authoritative artist source, and an
  // owner/admin caller (unlike an artist, who is always resolved from their own
  // account) must supply one explicitly — mirrors CreateManualReminderCommand's
  // RequireExplicitArtistAsync fallback for exactly this case.
  const role = useAppSelector((s) => s.auth.role);
  const needsArtistPicker = !!clientId && !artistId && role !== Role.Artist;
  const { data: artists } = useGetArtistsQuery(undefined, { skip: !needsArtistPicker });

  const [recipientName, setRecipientName]   = useState("");
  const [recipientPhone, setRecipientPhone] = useState("");
  const [message, setMessage]               = useState("");
  const [pickedArtistId, setPickedArtistId] = useState("");
  const [scheduleLater, setScheduleLater]   = useState(false);
  // null = untouched: the field shows an hour after the dialog opened on the studio's clock, derived once the
  // zone is known. The moment is captured once (state), not read during render.
  const [editedFor, setEditedFor]           = useState<string | null>(null);
  const [openedAt, setOpenedAt]             = useState(() => Date.now());
  const scheduledFor = editedFor ?? (studioTz ? toStudioInputValue(new Date(openedAt + DEFAULT_LEAD_MS), studioTz) : "");
  const sendAt = checkStudioTime(scheduledFor, zone);

  const [createReminder, { isLoading: isSending }] = useCreateManualReminderMutation();
  const [cancelReminder] = useCancelManualReminderMutation();

  // Linked mode lists this appointment's or client's reminders. Raw-contact ("Quick Reminder") mode has
  // no parent record, so it lists the caller's own quick reminders instead (newest 50), fetched only while
  // the dialog is open because the Schedule page mounts this component all the time.
  const { data: history, isLoading: historyLoading } = useGetManualRemindersQuery(
    { appointmentId, clientId, quick: isRawContact || undefined, artistId: isRawContact ? artistId : undefined },
    { skip: isRawContact && !open },
  );

  function resetForm() {
    setRecipientName("");
    setRecipientPhone("");
    setMessage("");
    setPickedArtistId("");
    setScheduleLater(false);
    setEditedFor(null);
    setOpenedAt(Date.now());
  }

  async function handleSubmit() {
    if (scheduleLater && !sendAt.ok) {
      toast.error(studioTimeProblem(sendAt.reason, "Pick a time in the future to schedule for."));
      return;
    }

    const result = await createReminder({
      appointmentId,
      clientId,
      artistId: artistId ?? (needsArtistPicker ? pickedArtistId : undefined),
      recipientName:  isRawContact ? recipientName.trim() : undefined,
      recipientPhone: isRawContact ? recipientPhone.trim() : undefined,
      message: message.trim() || undefined,
      scheduledFor: scheduleLater && sendAt.ok ? sendAt.instant.toISOString() : undefined,
    });

    if ("data" in result) {
      toast.success(scheduleLater ? "Reminder scheduled." : "Reminder sent.");
      // Stays open for a raw contact too, so the artist sees the new row (and later its delivery status)
      // in the history below, exactly like the appointment- and client-linked dialogs.
      resetForm();
    } else {
      const errMsg =
        (result.error as { data?: { message?: string } } | undefined)?.data?.message
        ?? "Failed to send reminder.";
      toast.error(errMsg);
    }
  }

  async function handleCancel(id: string) {
    const result = await cancelReminder(id);
    if ("error" in result) {
      toast.error("Failed to cancel reminder.");
      return;
    }
    toast.success("Reminder cancelled.");
  }

  const canSubmit = (isRawContact
    ? recipientName.trim().length > 0 && isValidE164Phone(recipientPhone) && recipientPhone.trim().length > 0
    : needsArtistPicker
    ? pickedArtistId.length > 0
    : true) && (!scheduleLater || sendAt.ok);

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-w-md">
        <DialogHeader>
          <DialogTitle>Send Reminder</DialogTitle>
          <DialogDescription>
            {isRawContact
              ? "Send a one-off SMS reminder to a phone number — no client record is created."
              : appointmentId
              ? "Send a one-off SMS reminder about this appointment."
              : "Send this client a text message."}
          </DialogDescription>
        </DialogHeader>

        <div className="space-y-3 py-2">
          {isRawContact && (
            <>
              <div className="space-y-1.5">
                <Label htmlFor="reminder-recipient-name">Name</Label>
                <Input
                  id="reminder-recipient-name"
                  value={recipientName}
                  onChange={(e) => setRecipientName(e.target.value)}
                  placeholder="e.g. Wendy"
                  maxLength={200}
                />
              </div>
              <div className="space-y-1.5">
                <Label htmlFor="reminder-recipient-phone">Phone</Label>
                <PhoneInput
                  id="reminder-recipient-phone"
                  defaultCountry={asPhoneCountry(myStudio?.countryCode)}
                  value={recipientPhone}
                  onChange={setRecipientPhone}
                  aria-invalid={recipientPhone.length > 0 && !isValidE164Phone(recipientPhone)}
                  aria-describedby={
                    recipientPhone.length > 0 && !isValidE164Phone(recipientPhone)
                      ? "reminder-recipient-phone-error"
                      : undefined
                  }
                />
                {recipientPhone.length > 0 && !isValidE164Phone(recipientPhone) && (
                  <p id="reminder-recipient-phone-error" className="text-xs text-destructive-text">
                    {PHONE_ERROR_MESSAGE}
                  </p>
                )}
              </div>
            </>
          )}

          {needsArtistPicker && (
            <div className="space-y-1.5">
              <Label htmlFor="reminder-artist">Artist</Label>
              <Select value={pickedArtistId} onValueChange={setPickedArtistId}>
                <SelectTrigger id="reminder-artist" aria-label="Artist">
                  <SelectValue placeholder="This client has no assigned artist — pick one" />
                </SelectTrigger>
                <SelectContent>
                  {artists?.map((a) => (
                    <SelectItem key={a.id} value={a.id}>
                      {a.firstName} {a.lastName}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
          )}

          <div className="space-y-1.5">
            <Label htmlFor="reminder-message">Message (optional)</Label>
            <Textarea
              id="reminder-message"
              rows={3}
              value={message}
              onChange={(e) => setMessage(e.target.value)}
              placeholder="Hi, this is a reminder from your studio about your upcoming appointment."
              maxLength={320}
              className="resize-none"
            />
            <p className="text-xs text-muted-foreground text-right">{message.length}/320</p>
          </div>

          <div className="flex items-center justify-between py-1">
            <span className="text-sm font-medium">Schedule for later</span>
            <ToggleSwitch
              checked={scheduleLater}
              onChange={() => setScheduleLater((v) => !v)}
              aria-label="Schedule for later"
            />
          </div>

          {scheduleLater && (
            <div className="space-y-1.5">
              <Label htmlFor="reminder-scheduled-for">
                Send at {studioTz && <span className="font-normal text-muted-foreground">(studio time, {studioTz})</span>}
              </Label>
              <Input
                id="reminder-scheduled-for"
                type="datetime-local"
                disabled={!studioTz}
                min={studioTz ? toStudioInputValue(new Date(), studioTz) : undefined}
                value={scheduledFor}
                onChange={(e) => setEditedFor(e.target.value)}
                aria-describedby="reminder-scheduled-for-note"
              />
              <StudioDateTimeNote id="reminder-scheduled-for-note" zone={zone} value={scheduledFor} onRetry={retryZone} />
            </div>
          )}

          <div className="pt-2 border-t space-y-2">
            <p className="text-xs font-medium text-muted-foreground">
              {isRawContact ? "Recent quick reminders" : "History"}
            </p>
            {historyLoading && <Skeleton className="h-10 w-full" />}
            {!historyLoading && (history ?? []).length === 0 && (
              <p className="text-xs text-muted-foreground">
                {isRawContact ? "No quick reminders sent yet." : "No reminders sent yet."}
              </p>
            )}
            {!historyLoading && (history ?? []).map((r) => (
              <div key={r.id} className="text-xs py-1 space-y-0.5">
                <div className="flex items-center justify-between gap-2">
                  <div className="flex items-center gap-2 min-w-0">
                    <ReminderStatusBadge status={r.status} />
                    {isRawContact && (
                      <span className="font-medium truncate">{r.recipientName}</span>
                    )}
                  </div>
                  <div className="flex items-center gap-1 shrink-0">
                    <span className="text-muted-foreground">{formatStudioTime(r.scheduledFor, REMINDER_TIME, zone)}</span>
                    {r.status === "Scheduled" && (
                      <Button
                        variant="ghost"
                        size="icon"
                        className="h-6 w-6 shrink-0"
                        aria-label="Cancel reminder"
                        onClick={() => handleCancel(r.id)}
                      >
                        <X className="h-3.5 w-3.5" />
                      </Button>
                    )}
                  </div>
                </div>
                {r.status === "Failed" && r.failureReason && (
                  <p className="text-muted-foreground">
                    {FAILURE_REASON_LABELS[r.failureReason] ?? "Couldn't be sent"}
                  </p>
                )}
              </div>
            ))}
          </div>
        </div>

        <DialogFooter>
          <Button variant="outline" onClick={() => onOpenChange(false)} disabled={isSending}>
            Close
          </Button>
          <Button onClick={handleSubmit} disabled={isSending || !canSubmit} className="gap-2">
            {isSending ? <Loader2 className="h-4 w-4 animate-spin" /> : <Send className="h-4 w-4" />}
            {scheduleLater ? "Schedule reminder" : "Send now"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
