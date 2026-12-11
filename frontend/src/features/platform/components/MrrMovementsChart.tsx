import { useState } from "react";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { useGetMrrMovementsQuery } from "../platformApi";
import type { MrrMovementAmounts, MrrMovementsDataPoint } from "../platform.types";
import { formatLek } from "../mrrDisplay";
import { chartButtonClass } from "../chartButtonClass";
import { CurrencySwitch, type RevenueCurrency } from "./CurrencySwitch";

const W      = 480;
const H      = 150;
const PAD_L  = 60;
const PAD_R  = 12;
const PAD_T  = 12;
const PAD_B  = 28;
const PW     = W - PAD_L - PAD_R;
const PH     = H - PAD_T - PAD_B;

// Upward segments stack in shades of the success accent, downward ones in the danger accent.
// Each pairs a light-mode and a dark-mode fill so the segments stay distinguishable in both.
const SEGMENTS = [
  { key: "new",          label: "New",          cls: "fill-emerald-700 dark:fill-emerald-600", swatch: "bg-emerald-700 dark:bg-emerald-600" },
  { key: "expansion",    label: "Expansion",    cls: "fill-emerald-500 dark:fill-emerald-500", swatch: "bg-emerald-500" },
  { key: "reactivation", label: "Reactivation", cls: "fill-emerald-300 dark:fill-emerald-400", swatch: "bg-emerald-300 dark:bg-emerald-400" },
  { key: "contraction",  label: "Contraction",  cls: "fill-red-400 dark:fill-red-400",         swatch: "bg-red-400" },
  { key: "churn",        label: "Churn",        cls: "fill-red-700 dark:fill-red-600",         swatch: "bg-red-700 dark:bg-red-600" },
] as const;

// MRR2 (11 Dec 2026): a studio moving between euros and lek. Down in the currency it left, up in the one it joined, and
// grey because it is neither a gain nor a loss. In the legend only when there is one to see.
const CURRENCY_CHANGE = {
  key: "currencyChange", label: "Currency change", cls: "fill-slate-500 dark:fill-slate-400", swatch: "bg-slate-500 dark:bg-slate-400",
} as const;

const ALL_SEGMENTS = [...SEGMENTS, CURRENCY_CHANGE];

/** One month's movements in the currency shown. */
interface MovementPoint extends Required<MrrMovementAmounts> {
  month: string;
}

const NO_MOVEMENT: MrrMovementAmounts = { new: 0, expansion: 0, reactivation: 0, contraction: 0, churn: 0, net: 0 };

/** The lek amounts are missing only from an older API: then there are none to show. */
function seriesFor(data: MrrMovementsDataPoint[], currency: RevenueCurrency): MovementPoint[] {
  return data.map((d) => {
    const amounts = currency === "EUR" ? d : d.lek ?? NO_MOVEMENT;
    return { ...amounts, currencyChange: amounts.currencyChange ?? 0, month: d.month };
  });
}

/** Axis labels. The lek ones carry no code: the axis label beside them says ALL. */
function fmtAxis(val: number, currency: RevenueCurrency) {
  const abs = Math.abs(val);
  const sign = val < 0 ? "-" : "";
  const unit = currency === "EUR" ? "€" : "";
  if (abs >= 1000) return `${sign}${unit}${(abs / 1000).toFixed(1)}k`;
  return `${sign}${unit}${Math.round(abs)}`;
}

/** The tooltip names the currency itself: it is read away from the axis. */
function fmtExact(val: number, currency: RevenueCurrency) {
  const sign = val < 0 ? "-" : "";
  return sign + (currency === "EUR" ? `€${Math.abs(val).toFixed(2)}` : formatLek(Math.abs(val)));
}

function fmtMonth(iso: string) {
  const [year, month] = iso.split("-").map(Number);
  return new Date(year, month - 1, 1).toLocaleString("en-GB", { month: "short" });
}

function hasAnyMovement(data: MovementPoint[]): boolean {
  return data.some((d) => ALL_SEGMENTS.some((seg) => d[seg.key] !== 0));
}

function Chart({ data, currency }: { data: MovementPoint[]; currency: RevenueCurrency }) {
  const n = data.length;
  const sumOf = (d: MovementPoint, sign: 1 | -1) =>
    ALL_SEGMENTS.reduce((sum, seg) => sum + Math.max(d[seg.key] * sign, 0), 0);
  const positives = data.map((d) => sumOf(d, 1));
  const negatives = data.map((d) => sumOf(d, -1));
  const netExtent = data.map((d) => d.net);

  // The scale must contain every stack AND the net line, which can sit outside both.
  const maxUp   = Math.max(...positives, ...netExtent, 1);
  const maxDown = Math.max(...negatives, ...netExtent.map((v) => -v), 0);
  const span    = maxUp + maxDown;

  const zeroY  = PAD_T + (maxUp / span) * PH;
  const scale  = PH / span;
  // A small loss beside a large gain (or the other way round) puts the zero line against an end of the scale: its label
  // would be drawn over that end's label.
  const zeroHasRoom = zeroY - PAD_T > 12 && (maxDown === 0 || PAD_T + PH - zeroY > 12);
  const slotW  = PW / n;
  const barW   = Math.min(slotW * 0.55, 36);
  const xMid   = (i: number) => PAD_L + slotW * i + slotW / 2;

  const netPoints = data.map((d, i) => `${xMid(i)},${zeroY - d.net * scale}`).join(" ");

  return (
    <svg
      viewBox={`0 0 ${W} ${H}`}
      width="100%"
      aria-label={currency === "ALL" ? "MRR movements by month in lek" : "MRR movements by month"}
      role="img"
    >
      {/* y-axis currency label */}
      <text
        x={10} y={PAD_T + PH / 2} textAnchor="middle" fontSize={8}
        fill="currentColor" fillOpacity={0.4}
        transform={`rotate(-90, 10, ${PAD_T + PH / 2})`}
      >
        {currency}
      </text>

      {/* zero baseline + top/bottom scale labels */}
      <line x1={PAD_L} y1={zeroY} x2={W - PAD_R} y2={zeroY} stroke="currentColor" strokeOpacity={0.3} strokeWidth={1} />
      {zeroHasRoom && (
        <text x={PAD_L - 6} y={zeroY} dominantBaseline="middle" textAnchor="end" fontSize={9} fill="currentColor" fillOpacity={0.5}>
          {fmtAxis(0, currency)}
        </text>
      )}
      <text x={PAD_L - 6} y={PAD_T} dominantBaseline="middle" textAnchor="end" fontSize={9} fill="currentColor" fillOpacity={0.5}>
        {fmtAxis(maxUp, currency)}
      </text>
      {maxDown > 0 && (
        <text x={PAD_L - 6} y={PAD_T + PH} dominantBaseline="middle" textAnchor="end" fontSize={9} fill="currentColor" fillOpacity={0.5}>
          {fmtAxis(-maxDown, currency)}
        </text>
      )}

      {data.map((d, i) => {
        const x = xMid(i) - barW / 2;
        let up = zeroY;
        let down = zeroY;
        const rects: { key: string; cls: string; y: number; h: number }[] = [];

        for (const seg of ALL_SEGMENTS) {
          const value = d[seg.key];
          if (value === 0) continue;
          const h = Math.abs(value) * scale;
          if (value > 0) {
            up -= h;
            rects.push({ key: seg.key, cls: seg.cls, y: up, h });
          } else {
            rects.push({ key: seg.key, cls: seg.cls, y: down, h });
            down += h;
          }
        }

        return (
          <g key={d.month}>
            <title>
              {`${d.month} — ` + [
                ...SEGMENTS,
                ...(d.currencyChange !== 0 ? [CURRENCY_CHANGE] : []),
                { key: "net", label: "Net" } as const,
              ].map((seg) => `${seg.label} ${fmtExact(d[seg.key], currency)}`).join(", ")}
            </title>
            {rects.map((r) => (
              <rect key={r.key} x={x} y={r.y} width={barW} height={r.h} className={r.cls} />
            ))}
            {/* Larger invisible hit area so the <title> tooltip is easy to reach */}
            <rect x={PAD_L + slotW * i} y={PAD_T} width={slotW} height={PH} fill="transparent" />
            {(i % 2 === 0 || i === n - 1) && (
              <text x={xMid(i)} y={H - 4} textAnchor="middle" fontSize={9} fill="currentColor" fillOpacity={0.5}>
                {fmtMonth(d.month)}
              </text>
            )}
          </g>
        );
      })}

      {/* net line overlay */}
      {n > 1 && (
        <polyline
          points={netPoints}
          fill="none"
          style={{ stroke: "var(--color-primary)" }}
          strokeWidth={2}
          strokeLinejoin="round"
          strokeLinecap="round"
        />
      )}
      {data.map((d, i) => (
        <circle key={d.month} cx={xMid(i)} cy={zeroY - d.net * scale} r={3} style={{ fill: "var(--color-primary)" }} />
      ))}
    </svg>
  );
}

export function MrrMovementsChart() {
  const [months, setMonths] = useState<3 | 6 | 12>(6);
  // Null until the admin picks: the view is then derived from the data (below), as in the MRR trend.
  const [picked, setPicked] = useState<RevenueCurrency | null>(null);
  const { data, isLoading, isError } = useGetMrrMovementsQuery(months);

  const hasEuro = hasAnyMovement(seriesFor(data ?? [], "EUR"));
  const hasLek  = hasAnyMovement(seriesFor(data ?? [], "ALL"));
  // With lek and no euro movements, opening on an empty euro chart would hide everything there is to see.
  const currency: RevenueCurrency = !hasLek ? "EUR" : picked ?? (hasEuro ? "EUR" : "ALL");
  const series   = seriesFor(data ?? [], currency);
  const legend   = series.some((d) => d.currencyChange !== 0) ? ALL_SEGMENTS : SEGMENTS;

  return (
    <Card>
      <CardHeader className="pb-2">
        <div className="flex flex-wrap items-center justify-between gap-x-2 gap-y-1">
          <CardTitle className="text-sm">MRR movements</CardTitle>
          <div className="flex flex-wrap items-center justify-end gap-x-3 gap-y-1">
            {hasLek && (
              <CurrencySwitch label="Currency shown in the MRR movements" value={currency} onChange={setPicked} />
            )}
            <div className="flex items-center gap-1">
              {([3, 6, 12] as const).map((m) => (
                <button
                  key={m}
                  onClick={() => setMonths(m)}
                  aria-pressed={months === m}
                  className={chartButtonClass(months === m)}
                >
                  {m}m
                </button>
              ))}
            </div>
          </div>
        </div>
      </CardHeader>
      <CardContent className="pt-0">
        {isLoading ? (
          <Skeleton className="h-[150px] w-full" />
        ) : isError ? (
          <p className="h-[150px] flex items-center justify-center text-xs text-destructive-text" role="alert">
            Couldn't load MRR movements — try refreshing.
          </p>
        ) : !hasEuro && !hasLek ? (
          <p className="h-[150px] flex items-center justify-center text-xs text-muted-foreground text-center px-4">
            No revenue movements recorded yet. Movements are recorded from the moment a subscription changes.
          </p>
        ) : (
          <>
            {hasAnyMovement(series) ? (
              <Chart data={series} currency={currency} />
            ) : (
              <p className="h-[150px] flex items-center justify-center text-xs text-muted-foreground text-center px-4">
                No movements in {currency === "ALL" ? "lek" : "euros"} in these months.
              </p>
            )}
            <ul className="flex flex-wrap gap-x-3 gap-y-1 mt-1" aria-label="Legend">
              {legend.map((seg) => (
                <li key={seg.key} className="flex items-center gap-1 text-[10px] text-muted-foreground">
                  <span aria-hidden="true" className={`inline-block h-2 w-2 rounded-sm ${seg.swatch}`} />
                  {seg.label}
                </li>
              ))}
              <li className="flex items-center gap-1 text-[10px] text-muted-foreground">
                <span aria-hidden="true" className="inline-block h-0.5 w-3 bg-primary" />
                Net
              </li>
            </ul>
            {hasLek && (
              <p className="text-xs text-muted-foreground mt-1">Euros and lek are charted apart. Nothing is converted.</p>
            )}
          </>
        )}
      </CardContent>
    </Card>
  );
}
