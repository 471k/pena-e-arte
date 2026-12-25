import { useState, type ReactElement } from "react";
import { Bot, CircleHelp, Coins, LifeBuoy, MessagesSquare, ThumbsUp } from "lucide-react";
import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { LineAreaChart } from "@/shared/components/charts/LineAreaChart";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetSupportFiguresQuery } from "../platformApi";
import type { SupportFigures, SupportFiguresPeriod } from "../platform.types";
import { KpiCard, KpiSkeleton } from "./KpiCard";

const PERIODS: SupportFiguresPeriod[] = [7, 30, 90];
const ICON = "h-5 w-5";

/** "38%", or a dash while there is nothing to divide. */
const share = (part: number, whole: number): string => (whole === 0 ? "–" : `${Math.round((part / whole) * 100)}%`);
const dollars = (amount: number): string => `$${amount.toFixed(2)}`;
const count = (n: number, one: string, many: string): string => `${n} ${n === 1 ? one : many}`;
/** A UTC day as it comes from the server ("2026-12-24"), never shifted to the browser's day. */
const day = (date: string): string => new Date(`${date}T00:00:00Z`).toLocaleDateString("en-GB", { day: "numeric", month: "short", timeZone: "UTC" });

/** How support is doing: chats, answers, requests, cost, and what the articles don't answer yet (SUPPORT-ASSISTANT 17.2). */
export function SupportFiguresPage(): ReactElement {
  useDocumentMeta({ title: "Support figures — Platform Admin", canonical: "/platform/support-figures" });
  const [days, setDays] = useState<SupportFiguresPeriod>(7);
  const { data, isFetching, isError, refetch } = useGetSupportFiguresQuery(days);

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Bot className={ICON} aria-hidden="true" />
        <h1 className="font-semibold tracking-tight">Support figures</h1>
      </header>
      <main className="max-w-4xl mx-auto px-4 py-4 space-y-6">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <p className="text-sm text-muted-foreground">How the assistant and the requests are doing. Days are UTC days, today included.</p>
          <div role="group" aria-label="Period" className="flex flex-wrap gap-1">
            {PERIODS.map((period) => (
              <Button
                key={period} type="button" size="sm" className="min-h-10" variant={days === period ? "default" : "outline"}
                aria-pressed={days === period} onClick={() => setDays(period)}
              >
                {period} days
              </Button>
            ))}
          </div>
        </div>

        {isError ? (
          <div className="flex flex-col items-center gap-3 py-16">
            <p role="alert" className="text-sm text-destructive-text">The figures didn&apos;t load.</p>
            <Button size="sm" variant="outline" className="min-h-10" onClick={() => refetch()}>Try again</Button>
          </div>
        ) : data ? (
          <div aria-busy={isFetching} className="space-y-6"><Figures figures={data} /></div>
        ) : (
          <div className="grid gap-3 sm:grid-cols-2 page-md:grid-cols-3">{[1, 2, 3, 4, 5, 6].map((i) => <KpiSkeleton key={i} />)}</div>
        )}
      </main>
    </div>
  );
}

function Figures({ figures }: { figures: SupportFigures }): ReactElement {
  const asked: number = figures.answered + figures.noAnswer;
  const thumbs: number = figures.helpful + figures.notHelpful;
  return (
    <>
      {figures.state === "Off" && (
        <StatusMessage kind="info">The assistant is switched off. People see the Help articles and can still write to a person.</StatusMessage>
      )}
      {figures.state === "Paused" && (
        <StatusMessage kind="wait">
          The assistant reached {dollars(figures.costCeilingUsd)} this month and is paused until the month ends. People can still write to a person.
        </StatusMessage>
      )}

      <div className="grid gap-3 sm:grid-cols-2 page-md:grid-cols-3">
        <KpiCard label="Chats" value={figures.chats} icon={<MessagesSquare className={ICON} />} subtitle={`In the last ${figures.days} days`} />
        <KpiCard
          label="Solved without a person" value={share(figures.chats - figures.chatsWithRequest, figures.chats)} icon={<Bot className={ICON} />}
          subtitle="Chats that didn't lead to a request"
        />
        <KpiCard
          label="Questions without an answer" value={share(figures.noAnswer, asked)} icon={<CircleHelp className={ICON} />}
          subtitle={`${figures.noAnswer} of ${asked}. Fixed replies and serious messages don't count`}
        />
        <KpiCard
          label="Thumbs up" value={share(figures.helpful, thumbs)} icon={<ThumbsUp className={ICON} />}
          subtitle={`${figures.helpful} up, ${figures.notHelpful} down`}
        />
        <KpiCard
          label="Support requests" value={figures.requests} icon={<LifeBuoy className={ICON} />} href="/platform/feedback?reader=any&status=all"
          subtitle="From a chat or not, for the team or a studio"
        />
        <KpiCard
          label="Cost this month" value={dollars(figures.costThisMonthUsd)} icon={<Coins className={ICON} />}
          accent={figures.costThisMonthUsd >= figures.costAlertUsd ? "warning" : "default"}
          subtitle={`An email goes out at ${dollars(figures.costAlertUsd)}, and it pauses at ${dollars(figures.costCeilingUsd)}`}
          note={`${count(figures.modelCalls, "call", "calls")} to the model in ${figures.days} days, ${figures.failedCalls} failed`}
        />
      </div>

      <section aria-labelledby="chats-a-day" className="space-y-2">
        <h2 id="chats-a-day" className="text-sm font-medium">Chats a day</h2>
        <Card>
          <CardContent className="p-4">
            {figures.chats === 0
              ? <p className="py-6 text-center text-sm text-muted-foreground">No chats in these {figures.days} days.</p>
              : <ChatsADay figures={figures} />}
          </CardContent>
        </Card>
      </section>

      <section aria-labelledby="unanswered" className="space-y-2">
        <h2 id="unanswered" className="text-sm font-medium">Asked most, without an answer</h2>
        <p className="text-sm text-muted-foreground">
          The last 7 days, whatever the period above. Email addresses, links, account names and long numbers are taken out. A new or better
          article is what helps here. <Link to="/platform/help-insights" className="underline underline-offset-2">Help Insights</Link> shows what
          people searched for.
        </p>
        {figures.unanswered.length === 0 ? (
          <p className="rounded-md border py-8 text-center text-sm text-muted-foreground">Nothing. Every question got an answer, or nobody asked.</p>
        ) : (
          // Focusable, so the keyboard can scroll it (axe: scrollable-region-focusable).
          <div
            role="region" aria-labelledby="unanswered" tabIndex={0}
            className="overflow-x-auto rounded-md border focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
          >
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b bg-muted/40 text-left text-xs text-muted-foreground">
                  <th scope="col" className="px-3 py-2 font-medium">Question</th>
                  <th scope="col" className="px-3 py-2 font-medium">Times</th>
                </tr>
              </thead>
              <tbody>
                {figures.unanswered.map((question) => (
                  <tr key={question.text} className="border-b last:border-b-0 align-top">
                    <td className="px-3 py-2 [overflow-wrap:anywhere]">{question.text}</td>
                    <td className="px-3 py-2 tabular-nums">{question.count}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}

function ChatsADay({ figures }: { figures: SupportFigures }): ReactElement {
  const busiest = figures.chatsByDay.reduce((most, d) => (d.chats > most.chats ? d : most));
  const summary = `Most on ${day(busiest.date)}: ${count(busiest.chats, "chat", "chats")}.`;
  // About six dates fit under the line, whatever the period.
  const step: number = Math.ceil(figures.chatsByDay.length / 6);
  return (
    <>
      <LineAreaChart
        data={figures.chatsByDay} valueOf={(d) => d.chats} ariaLabel={`Chats a day in the last ${figures.days} days. ${summary}`}
        labelOf={(d, i) => (i % step === 0 ? day(d.date) : null)}
      />
      <p className="mt-2 text-xs text-muted-foreground">{summary}</p>
    </>
  );
}
