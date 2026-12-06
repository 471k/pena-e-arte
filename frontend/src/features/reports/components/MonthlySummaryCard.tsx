import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { useGetMonthlySummariesQuery } from "../reportsApi";
import type { OwnerMonthlySummary } from "../report.types";
import { monthLabel } from "./monthLabel";

/** Lek is shown whole, as TattooOS shows lek everywhere. */
function amountText(row: OwnerMonthlySummary): string {
  if (!row.currency) return row.depositsKeptAmount.toFixed(2);
  const amount = row.currency.toUpperCase() === "ALL" ? Math.round(row.depositsKeptAmount) : row.depositsKeptAmount;
  return formatCurrency(amount, row.currency);
}

/**
 * W6 (D27): the owner's monthly summary, stored on the 1st for the month before. Recorded numbers only; the
 * definitions below are the Help article's, word for word.
 */
export function MonthlySummaryCard() {
  const { data, isLoading, isError, refetch } = useGetMonthlySummariesQuery();

  return (
    <Card data-testid="monthly-summary-card">
      <CardHeader className="pb-2">
        <CardTitle className="text-sm">Monthly summary</CardTitle>
      </CardHeader>
      <CardContent className="pt-0 space-y-3">
        {isLoading && <Skeleton className="h-24 w-full rounded-md" />}

        {isError && (
          <div className="flex items-center gap-3 py-4 text-xs">
            <p className="text-destructive-text">Couldn't load your monthly summaries.</p>
            <button type="button" onClick={() => refetch()} className="underline text-muted-foreground hover:text-foreground">
              Try again
            </button>
          </div>
        )}

        {!isLoading && !isError && data && data.length === 0 && (
          <p className="py-6 text-center text-xs text-muted-foreground">
            Your first summary arrives on the 1st of next month.
          </p>
        )}

        {!isLoading && !isError && data && data.length > 0 && (
          <div className="overflow-x-auto rounded-md border">
            <table className="w-full text-xs">
              <thead>
                <tr className="border-b bg-muted/40 text-left text-muted-foreground">
                  <th scope="col" className="px-3 py-2 font-medium">Month</th>
                  <th scope="col" className="px-3 py-2 font-medium text-right">Deposits kept</th>
                  <th scope="col" className="px-3 py-2 font-medium text-right">Booked while closed</th>
                  <th scope="col" className="px-3 py-2 font-medium text-right">Reminders sent</th>
                </tr>
              </thead>
              <tbody>
                {data.map((row) => (
                  <tr key={row.month} className="border-b last:border-b-0">
                    <th scope="row" className="px-3 py-2 text-left font-medium whitespace-nowrap">{monthLabel(row.month)}</th>
                    <td className="px-3 py-2 text-right tabular-nums">
                      {row.depositsKeptCount} · {amountText(row)}
                      {row.depositsOtherCurrencyCount > 0 && (
                        <span className="block text-muted-foreground">
                          +{row.depositsOtherCurrencyCount} in another currency
                        </span>
                      )}
                    </td>
                    <td className="px-3 py-2 text-right tabular-nums">{row.afterHoursBookingsCount}</td>
                    <td className="px-3 py-2 text-right tabular-nums">
                      {row.remindersSentSms + row.remindersSentEmail}
                      <span className="block text-muted-foreground">
                        {row.remindersSentSms} text · {row.remindersSentEmail} email
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        <div className="space-y-1 text-[11px] leading-snug text-muted-foreground">
          <p>Recorded numbers only, no estimates. Made on the 1st of each month for the month before.</p>
          <p>
            <strong className="font-medium">Deposits kept:</strong> appointments in the month whose deposit you kept
            because the client didn&apos;t show up or cancelled late, and how much you kept. Counted by the
            appointment&apos;s date. Payments in another currency are left out and counted separately.
          </p>
          <p>
            <strong className="font-medium">Booked while closed:</strong> bookings a client made themselves (signed in
            or as a guest) at a time your studio was closed, by your opening hours. Closed days count. Bookings your
            team made don&apos;t. With no opening hours set, this stays at 0.
          </p>
          <p>
            <strong className="font-medium">Reminders sent:</strong> appointment reminders and the reminders you
            scheduled that went out successfully, by text and by email.
          </p>
        </div>
      </CardContent>
    </Card>
  );
}
