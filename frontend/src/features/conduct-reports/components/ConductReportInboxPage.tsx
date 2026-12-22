import { useState } from "react";
import { toast } from "sonner";
import { Loader2, ShieldAlert } from "lucide-react";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { cn } from "@/shared/utils/cn";
import {
  useGetPlatformConductReportsQuery,
  useUpdateConductReportStatusMutation,
} from "../conductReportsApi";
import { REPORT_STATUS, REPORT_CATEGORY, REPORT_CATEGORY_LABEL } from "../conductReports.types";
import type { ConductReportResponse, ReportStatus } from "../conductReports.types";
import { STATUS_BADGE, fmt } from "./conductReportFormat";
import { ReportAttachments, ReportsList } from "./conductReportShared";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { ActionReceiptArea } from "@/features/platform/components/ActionReceipt";
import { AUDIT_ACTIONS, makeReceipt, useReportReceipt } from "@/features/platform/components/receipts";

const STATUS_FILTERS = ["all", ...Object.values(REPORT_STATUS)] as const;
const CATEGORY_FILTERS = ["all", ...Object.values(REPORT_CATEGORY)] as const;
const STATUS_BUTTONS = Object.values(REPORT_STATUS);

function ReportCard({ report }: { report: ConductReportResponse }) {
  const [expanded, setExpanded] = useState(false);
  const [pendingStatus, setPendingStatus] = useState<ReportStatus | null>(null);
  const [updateStatus, { isLoading }] = useUpdateConductReportStatusMutation();
  // D04: the receipt goes to the page; a report can leave the filtered list once its status changes.
  const reportReceipt = useReportReceipt();

  async function handleStatusClick(status: ReportStatus) {
    setPendingStatus(status);
    try {
      await updateStatus({ id: report.id, status }).unwrap();
      reportReceipt(makeReceipt(`The conduct report filed at ${report.studioName} is now ${status}.`, AUDIT_ACTIONS.conductReportStatusUpdated, report.studioId));
    } catch (err) {
      toast.error(extractErrorMessage(err, "Failed to update."));
    } finally {
      setPendingStatus(null);
    }
  }

  return (
    <Card>
      <CardContent className="p-4 space-y-2">
        <button
          type="button"
          onClick={() => setExpanded((e) => !e)}
          className="w-full text-left space-y-1.5"
          aria-expanded={expanded}
        >
          <div className="flex items-center gap-2 flex-wrap">
            {report.isHighSeverity && (
              <span className="text-xs px-1.5 py-0.5 rounded-full font-medium shrink-0 bg-red-500/15 text-red-700 dark:text-red-400 flex items-center gap-1">
                <ShieldAlert className="h-3 w-3" aria-hidden="true" /> High severity
              </span>
            )}
            <span className={cn("text-xs px-1.5 py-0.5 rounded-full font-medium shrink-0", STATUS_BADGE[report.status])}>
              {report.status}
            </span>
            <p className="text-sm font-medium truncate">{REPORT_CATEGORY_LABEL[report.category]}</p>
          </div>
          <p className="text-xs text-muted-foreground">
            {report.studioName}{report.artistName ? ` · About ${report.artistName}` : " · About the studio"} · {fmt(report.createdAt)}
            {report.reporterName && <> · Reported by {report.reporterName}</>}
          </p>
        </button>

        {expanded && (
          <div className="pt-2 space-y-3 border-t">
            <p className="text-sm text-muted-foreground whitespace-pre-wrap">{report.reason}</p>
            {/* `?? []`: a response from before the field existed must not break the card. */}
            <ReportAttachments urls={report.attachmentUrls ?? []} />

            {/* Status controls are always enabled for the admin, regardless of severity. */}
            <div className="flex gap-1.5 flex-wrap">
              {STATUS_BUTTONS.map((status) => (
                <Button
                  key={status}
                  size="sm"
                  variant={report.status === status ? "default" : "outline"}
                  className="h-7 px-2.5 text-xs"
                  disabled={isLoading}
                  onClick={() => handleStatusClick(status)}
                >
                  {isLoading && pendingStatus === status
                    ? <Loader2 className="h-3 w-3 animate-spin" />
                    : status}
                </Button>
              ))}
            </div>
          </div>
        )}
      </CardContent>
    </Card>
  );
}

export function ConductReportInboxPage() {
  useDocumentMeta({ title: "Conduct Reports — TattooOS", canonical: "/platform/conduct-reports" });

  const [statusFilter, setStatusFilter]     = useState<(typeof STATUS_FILTERS)[number]>("all");
  const [categoryFilter, setCategoryFilter] = useState<(typeof CATEGORY_FILTERS)[number]>("all");

  const { data: reports, isLoading, isError, refetch } = useGetPlatformConductReportsQuery({
    status:   statusFilter === "all" ? undefined : statusFilter,
    category: categoryFilter === "all" ? undefined : categoryFilter,
  });

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <ShieldAlert className="h-5 w-5" />
        <span className="font-semibold tracking-tight">Conduct Reports</span>
        {reports && (
          <span className="ml-1 text-xs px-1.5 py-0.5 rounded-full bg-muted text-muted-foreground font-medium">
            {reports.length}
          </span>
        )}
      </header>

      <main className="max-w-3xl mx-auto px-4 py-4 space-y-3">
        <div className="flex flex-col gap-2">
          <div className="flex gap-1 flex-wrap">
            {STATUS_FILTERS.map((s) => (
              <button
                key={s}
                onClick={() => setStatusFilter(s)}
                className={cn(
                  "text-xs px-2.5 py-1 rounded-full border transition-colors",
                  statusFilter === s
                    ? "bg-primary text-primary-foreground border-primary"
                    : "hover:bg-muted border-border"
                )}
              >
                {s === "all" ? "All Statuses" : s}
              </button>
            ))}
          </div>
          <div className="flex gap-1 flex-wrap">
            {CATEGORY_FILTERS.map((c) => (
              <button
                key={c}
                onClick={() => setCategoryFilter(c)}
                className={cn(
                  "text-xs px-2.5 py-1 rounded-full border transition-colors",
                  categoryFilter === c
                    ? "bg-primary text-primary-foreground border-primary"
                    : "hover:bg-muted border-border"
                )}
              >
                {c === "all" ? "All Categories" : REPORT_CATEGORY_LABEL[c]}
              </button>
            ))}
          </div>
        </div>

        <ActionReceiptArea>
        <ReportsList
          reports={reports}
          isLoading={isLoading}
          isError={isError}
          onRetry={refetch}
          emptyMessage="No conduct reports."
          skeletonCount={5}
          renderCard={(report) => <ReportCard key={report.id} report={report} />}
        />
        </ActionReceiptArea>
      </main>
    </div>
  );
}
