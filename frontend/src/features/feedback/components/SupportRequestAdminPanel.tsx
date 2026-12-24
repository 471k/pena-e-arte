import type { ReactElement, ReactNode } from "react";
import { toast } from "sonner";
import { useReportReceipt, makeReceipt, AUDIT_ACTIONS } from "@/features/platform/components/receipts";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useAssignFeedbackMutation, useGetPlatformAdminsQuery } from "../feedbackApi";
import { supportReference, type FeedbackReportResponse, type PlatformAdmin } from "../feedback.types";
import { CATEGORY_LABEL, READER_LABEL, SOURCE_LABEL } from "../requestLabels";
import { FilterSelect } from "./FilterField";
import { SupportChatCheck } from "./SupportChatCheck";

/** What only the admin sees of a support request: who reads it, who takes care of it, and the chat it came from. */
export function SupportRequestAdminPanel({ report }: { report: FeedbackReportResponse }): ReactElement {
  const { data: admins = [] } = useGetPlatformAdminsQuery();
  const [assign, { isLoading }] = useAssignFeedbackMutation();
  const reportReceipt = useReportReceipt();

  async function handleAssign(userId: string): Promise<void> {
    if (isLoading) return;
    try {
      await assign({ id: report.id, userId: userId || null }).unwrap();
      // Never an admin's name: a receipt is read in more places than this page.
      reportReceipt(makeReceipt(
        userId ? `${supportReference(report.id)} is assigned.` : `${supportReference(report.id)} is assigned to nobody.`, AUDIT_ACTIONS.feedbackAssigned));
    } catch (error) {
      toast.error(extractErrorMessage(error, "That didn't go through. Try again."));
    }
  }

  return (
    <div className="space-y-3 rounded-md bg-muted/30 p-3">
      <dl className="space-y-1 text-xs">
        <Fact name="Sent with">{SOURCE_LABEL[report.source]}</Fact>
        <Fact name="Read by">
          {READER_LABEL[report.routedTo]}{report.aboutStudioOwner && " (it's about the studio's owner, who doesn't see it)"}
        </Fact>
        <Fact name="About">{CATEGORY_LABEL[report.category]}</Fact>
        {report.guestEmail !== null && <Fact name="Email">{report.guestEmail}</Fact>}
      </dl>
      {report.guestEmail !== null && (
        <p className="text-xs text-muted-foreground">They have no account, so each reply you send goes to this email address.</p>
      )}
      <FilterSelect
        id={`assignee-${report.id}`} label="Assigned to" value={report.assignedToUserId ?? ""} onChange={handleAssign}
        options={[["", "Nobody"], ...withFormer(admins, report.assignedToUserId)]}
      />
      {report.hasChat && <SupportChatCheck requestId={report.id} />}
    </div>
  );
}

/** Beside its name, or under it where that doesn't fit (a small phone, or large text). */
function Fact({ name, children }: { name: string; children: ReactNode }): ReactElement {
  return (
    <div className="flex flex-wrap gap-x-4">
      <dt className="min-w-16 text-muted-foreground">{name}</dt>
      <dd className="min-w-0 [overflow-wrap:anywhere]">{children}</dd>
    </div>
  );
}

/** Whoever it is assigned to stays in the list, also when they are no admin any more. */
function withFormer(admins: PlatformAdmin[], assigned: string | null): [string, string][] {
  const options = admins.map((a): [string, string] => [a.id, a.name]);
  return assigned === null || admins.some((a) => a.id === assigned) ? options : [...options, [assigned, "Another admin"]];
}
