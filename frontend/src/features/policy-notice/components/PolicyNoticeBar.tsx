import { useRef, type ReactElement } from "react";
import { ScrollText } from "lucide-react";
import { toast } from "sonner";
import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { usePublishedHeight } from "@/shared/hooks/usePublishedHeight";
import { useDismissPolicyNoticeMutation, useGetPolicyNoticeQuery, type PolicyNotice } from "../policyNoticeApi";

/** The bar's height while it shows. index.css takes it off --page-min-h, so a short page still fits the window. */
const POLICY_NOTICE_HEIGHT_VAR = "--policy-notice-h";

/**
 * Says in all four signed-in layouts that a legal text changes soon, until the person closes it or the day comes
 * (PRIVACY-NOTICE). Nothing shows while it loads or when it can't: the next page load asks again. An admin looking at a
 * studio sees none, because the notice would be that admin's own.
 */
export function PolicyNoticeBar(): ReactElement | null {
  const isAsking = useAppSelector((s) => s.auth.role !== null && !s.auth.impersonation);
  const { data: notice } = useGetPolicyNoticeQuery(undefined, { skip: !isAsking });
  const [dismiss] = useDismissPolicyNoticeMutation();
  if (!isAsking || !notice?.message) return null;

  async function close(key: string): Promise<void> {
    try {
      await dismiss({ key }).unwrap();
    } catch {
      toast.error("Couldn't save that. Please try again.");
    }
  }

  return <Bar notice={notice} onClose={() => void close(notice.key)} />;
}

function Bar({ notice, onClose }: { notice: PolicyNotice; onClose: () => void }): ReactElement {
  const bar = useRef<HTMLDivElement>(null);
  usePublishedHeight(bar, POLICY_NOTICE_HEIGHT_VAR, true);

  return (
    <div
      ref={bar}
      role="status"
      data-policy-notice=""
      className="flex flex-wrap items-center gap-x-4 gap-y-2 border-b border-border bg-card px-4 py-2 text-sm sm:px-6"
    >
      <ScrollText className="size-5 shrink-0" aria-hidden="true" />
      {/* Beside the button where there is room, above it on a phone or at large text. */}
      <p className="min-w-0 flex-1 basis-48 [overflow-wrap:anywhere]">{notice.message}</p>
      <Button type="button" variant="outline" className="min-h-11" onClick={onClose}>Got it</Button>
    </div>
  );
}
