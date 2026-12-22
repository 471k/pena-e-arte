import { useState } from "react";
import { BarChart3, Download } from "lucide-react";
import { toast } from "sonner";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Button } from "@/shared/components/ui/button";
import { useAppSelector } from "@/app/hooks";
import { downloadAuthenticatedFile } from "@/shared/utils/downloadAuthenticatedFile";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { useGetRevenueSummaryQuery } from "../reportsApi";
import { RevenueTrendChart } from "./RevenueTrendChart";
import { MonthlySummaryCard } from "./MonthlySummaryCard";

export function ReportsPage() {
  useDocumentMeta({ title: "Reports — TattooOS", canonical: "/reports" });

  const { data, isLoading, isError, refetch } = useGetRevenueSummaryQuery();
  const { token, tenantId } = useAppSelector((s) => s.auth);
  const [exporting, setExporting] = useState(false);

  async function handleExportCsv() {
    setExporting(true);
    try {
      await downloadAuthenticatedFile("reports/revenue/export.csv", "revenue.csv", token, tenantId);
    } catch {
      toast.error("Couldn't export revenue. Please try again.");
    } finally {
      setExporting(false);
    }
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center justify-between gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="flex items-center gap-2">
          <BarChart3 className="h-5 w-5" aria-hidden="true" />
          <span className="font-semibold tracking-tight">Reports</span>
        </div>
        <Button variant="outline" size="sm" onClick={handleExportCsv} disabled={exporting} className="gap-1.5">
          <Download className="h-3.5 w-3.5" />
          Export CSV
        </Button>
      </header>

      <main className="max-w-3xl mx-auto px-4 py-6 space-y-4">
        <MonthlySummaryCard />

        {isLoading && (
          <div className="space-y-4">
            <Skeleton className="h-[220px] w-full rounded-lg" />
            <Skeleton className="h-40 w-full rounded-lg" />
          </div>
        )}

        {isError && (
          <div className="flex flex-col items-center justify-center gap-3 py-16 text-center">
            <p className="text-sm text-destructive-text">Failed to load revenue report.</p>
            <button
              type="button"
              onClick={() => refetch()}
              className="text-xs underline text-muted-foreground hover:text-foreground"
            >
              Try again
            </button>
          </div>
        )}

        {!isLoading && !isError && data && (
          <>
            {data.excludedOtherCurrencyCount > 0 && (
              <p className="text-xs text-muted-foreground">
                {data.excludedOtherCurrencyCount} payment{data.excludedOtherCurrencyCount !== 1 ? "s" : ""} in
                another currency aren't included in this total.
              </p>
            )}

            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm">Revenue trend (last 12 months)</CardTitle>
              </CardHeader>
              <CardContent className="pt-0">
                {data.monthlyTrend.every((p) => p.revenue === 0) ? (
                  <p className="h-[160px] flex items-center justify-center text-xs text-muted-foreground">
                    No revenue recorded yet.
                  </p>
                ) : (
                  <RevenueTrendChart data={data.monthlyTrend} currency={data.currency} />
                )}
              </CardContent>
            </Card>

            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm">Revenue by artist (last 30 days)</CardTitle>
              </CardHeader>
              <CardContent className="pt-0">
                {data.perArtist.length === 0 ? (
                  <p className="py-8 text-center text-xs text-muted-foreground">
                    No revenue recorded yet.
                  </p>
                ) : (
                  <div className="overflow-x-auto rounded-md border">
                    <table className="w-full text-xs">
                      <thead>
                        <tr className="border-b bg-muted/40 text-left text-muted-foreground">
                          <th className="px-3 py-2 font-medium">Artist</th>
                          <th className="px-3 py-2 font-medium text-right">Revenue</th>
                        </tr>
                      </thead>
                      <tbody>
                        {data.perArtist.map((row) => (
                          <tr key={row.artistId} className="border-b last:border-b-0">
                            <td className="px-3 py-2 font-medium truncate max-w-[220px]">{row.artistName}</td>
                            <td className="px-3 py-2 text-right tabular-nums">{formatCurrency(row.revenue, data.currency)}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </CardContent>
            </Card>
          </>
        )}
      </main>
    </div>
  );
}
