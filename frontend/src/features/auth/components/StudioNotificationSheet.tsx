import { Loader2, Save }       from "lucide-react";
import { toast }               from "sonner";
import { Button }              from "@/shared/components/ui/button";
import { ToggleSwitch }        from "@/shared/components/ui/toggle-switch";
import { useEditBuffer }       from "@/shared/hooks/useEditBuffer";
import {
  Sheet, SheetContent, SheetHeader, SheetTitle, SheetDescription,
} from "@/shared/components/ui/sheet";
import {
  useGetClientStudioNotificationPreferencesQuery,
  useUpdateClientStudioNotificationPreferencesMutation,
} from "@/features/auth/authApi";
import type {
  ClientNotificationPreferenceItem, ClientNotificationPreferencesResponse,
} from "@/features/auth/authApi";

/**
 * OPT1: the two reminder emails a client can turn off, by email only. Reminder texts are not a preference.
 * OPT3 (10 Dec 2026): plus the studio's news and offers switch, the same opt-out the email link and one-click
 * unsubscribe set, and the sheet reads what the link set (latest change wins), so both show the same thing.
 * OPT2 (9 Dec 2026): these are the sheet's only switches. The five older ones (created, confirmed, cancelled,
 * deposit, refund) changed nothing, because those emails are transactional and always go; they left the sheet.
 * Their stored rows are kept, and the API still accepts them from an older open tab and ignores them.
 */
const REMINDER_EMAIL_TYPES: { value: string; label: string; description: string }[] = [
  {
    value:       "AppointmentReminder",
    label:       "Automatic reminder emails",
    description: "The email this studio sends 48 and 24 hours before your appointment. Reminder texts still come.",
  },
  {
    value:       "ManualReminder",
    label:       "Reminder emails from the studio",
    description: "The email you get when the studio sends you a reminder and it can't go by text.",
  },
];

/** OPT3: the same label and description as the email-preferences page (EmailPreferencesPage). */
const CAMPAIGN_SWITCH = {
  label:       "News and offers",
  description: "Marketing emails the studio sends to its clients, such as flash days and offers.",
};

type PreferenceMap = Record<string, boolean>;

function prefKey(type: string, channel: string) {
  return `${type}:${channel}`;
}

function buildMap(items: ClientNotificationPreferenceItem[]): PreferenceMap {
  const map: PreferenceMap = {};
  for (const item of items) {
    map[prefKey(item.type, item.channel)] = item.isEnabled;
  }
  return map;
}

interface EditState {
  local: PreferenceMap;
  /** Null when there is no campaign switch for this studio (no client record there). */
  campaignEmails: boolean | null;
  dirty: boolean;
}

function toEditState(data: ClientNotificationPreferencesResponse): EditState {
  return { local: buildMap(data.preferences), campaignEmails: data.campaignEmails ?? null, dirty: false };
}

interface Props {
  studioId:   string;
  studioName: string;
  open:       boolean;
  onClose:    () => void;
}

export function StudioNotificationSheet({ studioId, studioName, open, onClose }: Props) {
  const { currentData, isLoading, isError, refetch } = useGetClientStudioNotificationPreferencesQuery(
    { studioId },
    { skip: !open },
  );
  const [update, { isLoading: saving }] = useUpdateClientStudioNotificationPreferencesMutation();

  // Filled each time the sheet opens, never on a refetch, so a toggle survives one (A07a cleanup,
  // finding 2). Closing the sheet drops unsaved toggles; the next open starts from what's saved.
  const [edit, setEdit] = useEditBuffer(currentData, open && currentData ? studioId : undefined, toEditState);
  const local = edit?.local ?? {};
  const campaignEmails = edit?.campaignEmails ?? null;
  const dirty = edit?.dirty ?? false;

  function toggle(type: string) {
    const key = prefKey(type, "Email");
    // Unsaved preferences show as on (`?? true` below), so flip from that, not from undefined.
    setEdit((prev) => prev && { ...prev, local: { ...prev.local, [key]: !(prev.local[key] ?? true) }, dirty: true });
  }

  function toggleCampaign() {
    setEdit((prev) =>
      prev && prev.campaignEmails !== null ? { ...prev, campaignEmails: !prev.campaignEmails, dirty: true } : prev);
  }

  async function handleSave() {
    const preferences: ClientNotificationPreferenceItem[] = REMINDER_EMAIL_TYPES.map(({ value: type }) => ({
      type,
      channel: "Email" as const,
      isEnabled: local[prefKey(type, "Email")] ?? true,
    }));
    try {
      await update({ studioId, preferences, campaignEmails: campaignEmails ?? undefined }).unwrap();
      setEdit((prev) => prev && { ...prev, dirty: false });
      toast.success("Notification preferences saved.");
      onClose();
    } catch {
      toast.error("Failed to save preferences.");
    }
  }

  return (
    <Sheet open={open} onOpenChange={(o) => !o && onClose()}>
      <SheetContent
        side="right"
        className="w-full sm:max-w-md flex flex-col"
        onOpenAutoFocus={(event) => event.preventDefault()}
      >
        <SheetHeader>
          <SheetTitle>Notifications — {studioName}</SheetTitle>
          <SheetDescription>
            Choose which emails this studio sends you.
          </SheetDescription>
        </SheetHeader>

        <div className="flex-1 overflow-y-auto mt-4">
          {isLoading ? (
            <div className="flex items-center gap-2 text-muted-foreground text-sm py-8 justify-center">
              <Loader2 className="h-4 w-4 animate-spin" />
              Loading…
            </div>
          ) : isError && !currentData ? (
            // Without the saved values every switch would show as on, which may not be true: say so instead.
            <p className="text-center text-sm text-destructive-text py-8" role="alert">
              Couldn&apos;t load your notification settings.{" "}
              <button type="button" className="underline" onClick={() => refetch()}>
                Try again
              </button>
            </p>
          ) : (
            <div className="space-y-4">
              <section aria-labelledby="reminder-emails-heading" className="rounded-md border divide-y">
                <h3 id="reminder-emails-heading" className="px-3 py-2 text-sm font-medium text-muted-foreground bg-muted/40">
                  Reminder emails
                </h3>
                {REMINDER_EMAIL_TYPES.map(({ value: type, label, description }) => {
                  const descriptionId = `reminder-email-${type}-description`;
                  return (
                    <div key={type} className="flex items-start justify-between gap-3 px-3 py-2.5">
                      <div className="min-w-0 space-y-0.5">
                        <p className="text-sm text-foreground">{label}</p>
                        <p id={descriptionId} className="text-xs text-muted-foreground">{description}</p>
                      </div>
                      <ToggleSwitch
                        checked={local[prefKey(type, "Email")] ?? true}
                        onChange={() => toggle(type)}
                        aria-label={label}
                        aria-describedby={descriptionId}
                      />
                    </div>
                  );
                })}
              </section>

              {campaignEmails !== null && (
                <section aria-labelledby="campaign-emails-heading" className="rounded-md border divide-y">
                  <h3 id="campaign-emails-heading" className="px-3 py-2 text-sm font-medium text-muted-foreground bg-muted/40">
                    Marketing emails
                  </h3>
                  <div className="flex items-start justify-between gap-3 px-3 py-2.5">
                    <div className="min-w-0 space-y-0.5">
                      <p className="text-sm text-foreground">{CAMPAIGN_SWITCH.label}</p>
                      <p id="campaign-emails-description" className="text-xs text-muted-foreground">
                        {CAMPAIGN_SWITCH.description}
                      </p>
                    </div>
                    <ToggleSwitch
                      checked={campaignEmails}
                      onChange={toggleCampaign}
                      aria-label={CAMPAIGN_SWITCH.label}
                      aria-describedby="campaign-emails-description"
                    />
                  </div>
                </section>
              )}

              <p className="text-xs text-muted-foreground">
                Booking confirmations, changes, cancellations and receipts always come by email.
              </p>
            </div>
          )}
        </div>

        <div className="border-t pt-4 pb-2">
          <Button
            className="w-full gap-2"
            onClick={handleSave}
            disabled={saving || !dirty || isLoading || !currentData}
          >
            {saving ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Save className="h-3.5 w-3.5" />}
            Save preferences
          </Button>
        </div>
      </SheetContent>
    </Sheet>
  );
}
