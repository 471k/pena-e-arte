import { useMemo, useState, type ReactNode } from "react";
import { useLocation } from "react-router-dom";
import type { FetchBaseQueryError } from "@reduxjs/toolkit/query";
import { Mail } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { ToggleSwitch } from "@/shared/components/ui/toggle-switch";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useEditBuffer } from "@/shared/hooks/useEditBuffer";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { PublicPageHeader } from "@/features/public/components/PublicPageHeader";
import {
  useGetEmailPreferencesByLinkQuery,
  useUpdateEmailPreferencesByLinkMutation,
  type EmailPreferencesByLink,
} from "@/features/public/marketingApi";
import { readPreferenceTokenFromHash } from "@/features/public/emailPreferencesLink";

function statusOf(error: unknown): number | string | undefined {
  return typeof error === "object" && error !== null && "status" in error
    ? (error as FetchBaseQueryError).status
    : undefined;
}

type SwitchKey = "automaticReminderEmails" | "studioReminderEmails" | "campaignEmails";
type Switches = Record<SwitchKey, boolean>;

const SWITCHES: { key: SwitchKey; label: string; description: string }[] = [
  {
    key:         "automaticReminderEmails",
    label:       "Automatic reminder emails",
    description: "The email the studio sends 48 and 24 hours before your appointment. Reminder texts still come.",
  },
  {
    key:         "studioReminderEmails",
    label:       "Reminder emails from the studio",
    description: "The email you get when the studio sends you a reminder and it can't go by text.",
  },
  {
    key:         "campaignEmails",
    label:       "News and offers",
    description: "Marketing emails the studio sends to its clients, such as flash days and offers.",
  },
];

function toSwitches(data: EmailPreferencesByLink): Switches {
  return {
    automaticReminderEmails: data.automaticReminderEmails ?? true,
    studioReminderEmails:    data.studioReminderEmails ?? true,
    campaignEmails:          data.campaignEmails ?? false,
  };
}

/**
 * OPT2: where the "Change your email preferences" link in a reminder or campaign email lands. No sign-in: the
 * signed token in the URL fragment names one client at one studio and opens only these three switches. An expired
 * link shows the studio's name and nothing else.
 */
export function EmailPreferencesPage() {
  useDocumentMeta({ title: "Email preferences — TattooOS", canonical: "/email-preferences" });
  const { hash } = useLocation();
  const token = useMemo(() => readPreferenceTokenFromHash(hash), [hash]);

  const { currentData, isLoading, isError, error, refetch } = useGetEmailPreferencesByLinkQuery(token ?? "", {
    skip: !token,
  });

  let body: ReactNode;
  if (!token) {
    body = <Message title="This link is incomplete">
      Open the link straight from the email. If you copied it, make sure you copied all of it.
    </Message>;
  } else if (isLoading) {
    body = <div className="space-y-3" aria-label="Loading your email preferences">
      <Skeleton className="h-6 w-2/3" />
      <Skeleton className="h-24 w-full" />
    </div>;
  } else if (isError && (statusOf(error) === 400 || statusOf(error) === 404)) {
    body = <Message title="This link isn't valid">
      Open it straight from the email. If you copied it, make sure you copied all of it.
    </Message>;
  } else if (isError || !currentData) {
    body = <Message title="We couldn't load your email preferences">
      <button type="button" className="underline" onClick={() => refetch()}>Try again</button>
    </Message>;
  } else if (currentData.status === "Expired") {
    body = <Message title="This link has expired">
      Use the link in a newer email from {currentData.studioName}.
    </Message>;
  } else {
    body = <PreferencesForm token={token} data={currentData} />;
  }

  return (
    <div className="@container min-h-screen bg-background flex flex-col pb-[var(--cookie-bar-h,0px)]">
      <PublicPageHeader />
      <div className="flex-1 flex items-start justify-center px-4 py-12">
        <div className="w-full max-w-md">
          <Card>
            <CardHeader className="pb-2">
              <div className="flex items-center gap-2">
                <Mail className="h-4 w-4 text-info-text" aria-hidden="true" />
                <h1 className="text-base font-semibold tracking-tight">Email preferences</h1>
              </div>
            </CardHeader>
            <CardContent>{body}</CardContent>
          </Card>
        </div>
      </div>
    </div>
  );
}

function Message({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="space-y-2" role="status">
      <p className="text-sm font-medium">{title}</p>
      <p className="text-sm text-muted-foreground">{children}</p>
    </div>
  );
}

function PreferencesForm({ token, data }: { token: string; data: EmailPreferencesByLink }) {
  const [update, { isLoading: saving }] = useUpdateEmailPreferencesByLinkMutation();
  // Filled once per link, never on the refetch after a save, so a toggle is never reverted under the reader.
  const [switches, setSwitches] = useEditBuffer(data, token, toSwitches);
  const [outcome, setOutcome] = useState<"saved" | "expired" | "failed" | null>(null);
  const current = switches ?? toSwitches(data);

  function toggle(key: SwitchKey) {
    setSwitches((prev) => prev && { ...prev, [key]: !prev[key] });
    setOutcome(null);
  }

  async function save() {
    try {
      await update({ token, ...current }).unwrap();
      setOutcome("saved");
    } catch (err: unknown) {
      setOutcome(statusOf(err) === 410 ? "expired" : "failed");
    }
  }

  if (outcome === "expired") {
    return <Message title="This link has expired">
      Use the link in a newer email from {data.studioName}.
    </Message>;
  }

  return (
    <div className="space-y-4">
      <p className="text-sm">
        Choose which emails <span className="font-medium">{data.studioName}</span> sends you.
      </p>

      <section aria-label="Emails you can turn off" className="rounded-md border divide-y">
        {SWITCHES.map(({ key, label, description }) => {
          const descriptionId = `email-preference-${key}-description`;
          return (
            <div key={key} className="flex items-start justify-between gap-3 px-3 py-2.5">
              <div className="min-w-0 space-y-0.5">
                <p className="text-sm text-foreground">{label}</p>
                <p id={descriptionId} className="text-xs text-muted-foreground">{description}</p>
              </div>
              <ToggleSwitch
                checked={current[key]}
                onChange={() => toggle(key)}
                aria-label={label}
                aria-describedby={descriptionId}
              />
            </div>
          );
        })}
      </section>

      <p className="text-xs text-muted-foreground">
        Booking confirmations, changes, cancellations and receipts always come by email.
      </p>

      <Button className="w-full" onClick={save} loading={saving}>Save preferences</Button>

      <LiveAnnouncement className="text-sm text-success-text">
        {outcome === "saved" ? "Your email preferences are saved." : ""}
      </LiveAnnouncement>
      <LiveAnnouncement className="text-sm text-destructive-text" politeness="assertive">
        {outcome === "failed" ? "Couldn't save. Try again." : ""}
      </LiveAnnouncement>
    </div>
  );
}
