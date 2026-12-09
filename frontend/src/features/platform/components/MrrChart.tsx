import { useState } from "react";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { useGetMrrHistoryQuery } from "../platformApi";
import type { MrrDataPoint } from "../platform.types";

const W      = 480;
const H      = 130;
const PAD_L  = 60;
const PAD_R  = 12;
const PAD_T  = 12;
const PAD_B  = 28;
const PW     = W - PAD_L - PAD_R;
const PH     = H - PAD_T - PAD_B;

function xAt(i: number, n: number) {
  return PAD_L + (n < 2 ? PW / 2 : (i / (n - 1)) * PW);
}

function yAt(val: number, max: number) {
  if (max === 0) return PAD_T + PH;
  return PAD_T + PH - (val / max) * PH;
}

/**
 * B9 (8 Dec 2026): plans are billed in euros or in lek. The two are never drawn on one scale (that would compare
 * amounts in different currencies) and there is no second axis: the chart shows ONE currency at a time and a switch
 * above it picks which. The switch appears only when some month has lek.
 */
type TrendCurrency = "EUR" | "ALL";

interface TrendPoint {
  month:       string;
  value:       number;
  isEstimated: boolean;
}

/** The lek series is always an estimate: the revenue ledger records euro amounts only. */
function seriesFor(data: MrrDataPoint[], currency: TrendCurrency): TrendPoint[] {
  return currency === "ALL"
    ? data.map((d) => ({ month: d.month, value: d.mrrLek ?? 0, isEstimated: true }))
    : data.map((d) => ({ month: d.month, value: d.mrr, isEstimated: d.isEstimated }));
}

function compact(val: number) {
  if (val >= 1_000_000) return `${(val / 1_000_000).toFixed(1)}M`;
  if (val >= 1000) return `${(val / 1000).toFixed(1)}k`;
  return `${Math.round(val)}`;
}

/** Axis ticks. The lek ticks carry no code: the axis label beside them says ALL, and "ALL 86.0k" would not fit. */
function fmtY(val: number, currency: TrendCurrency) {
  return currency === "ALL" ? compact(val) : `€${compact(val)}`;
}

/** The tooltip names the currency itself: it is read away from the axis. */
function fmtTip(val: number, currency: TrendCurrency) {
  return currency === "ALL" ? `ALL ${compact(val)}` : `€${compact(val)}`;
}

function fmtMonth(iso: string) {
  const [year, month] = iso.split("-").map(Number);
  const d = new Date(year, month - 1, 1);
  return d.toLocaleString("en-GB", { month: "short" });
}

interface TooltipData {
  x:           number;
  y:           number;
  value:       number;
  month:       string;
  isEstimated: boolean;
}

interface ChartProps {
  data:          TrendPoint[];
  currency:      TrendCurrency;
  activeTooltip: TooltipData | null;
  onHover:       (t: TooltipData | null) => void;
}

function Chart({ data, currency, activeTooltip, onHover }: ChartProps) {
  const n      = data.length;
  const max    = Math.max(...data.map((d) => d.value), 1);
  const hasRevenue = data.some((d) => d.value > 0);
  // With no revenue the scale is floored at 1, so the mid/top ticks would both read "€1". Show
  // just the €0 baseline then, and never repeat a label.
  const ticks  = hasRevenue ? [0, 0.5, 1] : [0];
  const gridY  = ticks
    .map((t) => ({ val: max * t, y: yAt(max * t, max) }))
    .filter((g, i, all) => all.findIndex((o) => fmtY(o.val, currency) === fmtY(g.val, currency)) === i);

  const points = data.map((d, i) => ({ x: xAt(i, n), y: yAt(d.value, max), d }));

  // A segment is dashed when either end is an estimate — only segments between two recorded
  // points are solid.
  const segments = points.slice(1).map((p, i) => ({
    from:      points[i],
    to:        p,
    estimated: points[i].d.isEstimated || p.d.isEstimated,
  }));

  const areaPath = [
    `M ${points[0].x} ${PAD_T + PH}`,
    ...points.map((p) => `L ${p.x} ${p.y}`),
    `L ${points[n - 1].x} ${PAD_T + PH}`,
    "Z",
  ].join(" ");

  return (
    <svg
      viewBox={`0 0 ${W} ${H}`}
      width="100%"
      aria-label={currency === "ALL" ? "MRR trend in lek" : "MRR trend"}
      role="img"
    >
      {/* Y-axis currency label */}
      <text
        x={10}
        y={PAD_T + PH / 2}
        textAnchor="middle"
        fontSize={8}
        fill="currentColor"
        fillOpacity={0.4}
        transform={`rotate(-90, 10, ${PAD_T + PH / 2})`}
      >
        {currency}
      </text>

      {/* grid lines */}
      {gridY.map(({ val, y }) => (
        <g key={val}>
          <line
            x1={PAD_L} y1={y} x2={W - PAD_R} y2={y}
            stroke="currentColor" strokeOpacity={0.12} strokeWidth={1}
          />
          <text
            x={PAD_L - 6} y={y} dominantBaseline="middle"
            textAnchor="end" fontSize={9}
            fill="currentColor" fillOpacity={0.5}
          >
            {fmtY(val, currency)}
          </text>
        </g>
      ))}

      {/* area fill */}
      <path d={areaPath} style={{ fill: "color-mix(in srgb, var(--color-primary) 8%, transparent)" }} />

      {/* line — solid between recorded months, dashed wherever an estimate is involved */}
      {segments.map(({ from, to, estimated }) => (
        <line
          key={`${from.d.month}-${to.d.month}`}
          x1={from.x} y1={from.y} x2={to.x} y2={to.y}
          style={{ stroke: "var(--color-primary)" }}
          strokeWidth={2}
          strokeLinecap="round"
          strokeDasharray={estimated ? "4 3" : undefined}
        />
      ))}

      {/* dots + x labels */}
      {points.map(({ x, y, d }, i) => (
        <g
          key={d.month}
          onMouseEnter={() => onHover({ x, y, value: d.value, month: d.month, isEstimated: d.isEstimated })}
          onMouseLeave={() => onHover(null)}
          style={{ cursor: "default" }}
        >
          {/* Filled = recorded; hollow = estimated from current subscriptions */}
          <circle
            cx={x} cy={y} r={4}
            data-estimated={d.isEstimated ? "true" : undefined}
            style={{
              fill:        d.isEstimated ? "var(--color-background)" : "var(--color-primary)",
              stroke:      "var(--color-primary)",
              strokeWidth: 1.5,
            }}
          />
          {/* Larger invisible hit area */}
          <circle cx={x} cy={y} r={10} fill="transparent" />
          {(i % 2 === 0 || i === n - 1) && (
            <text x={x} y={H - 4} textAnchor="middle" fontSize={9}
                  fill="currentColor" fillOpacity={0.5}>
              {fmtMonth(d.month)}
            </text>
          )}
        </g>
      ))}

      {/* Tooltip */}
      {activeTooltip && (() => {
        const tipW  = 76;
        const tipH  = activeTooltip.isEstimated ? 38 : 28;
        const tipX  = Math.min(Math.max(activeTooltip.x - tipW / 2, PAD_L), W - PAD_R - tipW);
        const tipY  = activeTooltip.y - tipH - 6;
        return (
          <g>
            <rect x={tipX} y={tipY} width={tipW} height={tipH}
                  rx={4} fill="var(--color-popover)" stroke="var(--color-border)" strokeWidth={0.5} />
            <text x={tipX + tipW / 2} y={tipY + 10} textAnchor="middle" fontSize={9}
                  fill="currentColor" fillOpacity={0.7}>
              {fmtMonth(activeTooltip.month)}
            </text>
            <text x={tipX + tipW / 2} y={tipY + 21} textAnchor="middle" fontSize={10}
                  fontWeight="600" fill="currentColor">
              {fmtTip(activeTooltip.value, currency)}
            </text>
            {activeTooltip.isEstimated && (
              <text x={tipX + tipW / 2} y={tipY + 32} textAnchor="middle" fontSize={8}
                    fill="currentColor" fillOpacity={0.6}>
                estimated
              </text>
            )}
          </g>
        );
      })()}
    </svg>
  );
}

const CURRENCY_CHOICES: { code: TrendCurrency; label: string }[] = [
  { code: "EUR", label: "Euro" },
  { code: "ALL", label: "Lek" },
];

function switchButtonClass(active: boolean) {
  return `text-[11px] px-2 py-0.5 rounded transition-colors ${
    active
      ? "bg-primary text-primary-foreground"
      : "text-muted-foreground hover:text-foreground hover:bg-muted"
  }`;
}

export function MrrChart() {
  const [months, setMonths]   = useState<3 | 6 | 12>(3);
  const [tooltip, setTooltip] = useState<TooltipData | null>(null);
  // Null until the admin picks: the view is then derived from the data (below), never synced into state.
  const [picked, setPicked]   = useState<TrendCurrency | null>(null);
  const { data, isLoading, isError } = useGetMrrHistoryQuery(months);

  const hasLek  = data?.some((d) => (d.mrrLek ?? 0) > 0) ?? false;
  const hasEuro = data?.some((d) => d.mrr > 0) ?? false;
  // With lek and no euro revenue at all, opening on an empty euro chart would hide everything there is to see.
  const currency: TrendCurrency = !hasLek ? "EUR" : picked ?? (hasEuro ? "EUR" : "ALL");
  const series  = data ? seriesFor(data, currency) : [];

  return (
    <Card>
      <CardHeader className="pb-2">
        <div className="flex flex-wrap items-center justify-between gap-x-2 gap-y-1">
          <CardTitle className="text-sm">MRR trend</CardTitle>
          <div className="flex flex-wrap items-center justify-end gap-x-3 gap-y-1">
            {hasLek && (
              <div role="group" aria-label="Currency shown in the MRR trend" className="flex items-center gap-1">
                {CURRENCY_CHOICES.map(({ code, label }) => (
                  <button
                    key={code}
                    type="button"
                    onClick={() => { setPicked(code); setTooltip(null); }}
                    aria-pressed={currency === code}
                    className={switchButtonClass(currency === code)}
                  >
                    {label}
                  </button>
                ))}
              </div>
            )}
            <div className="flex items-center gap-1">
              {([3, 6, 12] as const).map((m) => (
                <button
                  key={m}
                  onClick={() => setMonths(m)}
                  className={switchButtonClass(months === m)}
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
          <Skeleton className="h-[130px] w-full" />
        ) : isError ? (
          <p className="h-[130px] flex items-center justify-center text-xs text-destructive-text" role="alert">
            Couldn't load MRR data — try refreshing.
          </p>
        ) : !data || data.length === 0 ? (
          <p className="h-[130px] flex items-center justify-center text-xs text-muted-foreground">
            No MRR data yet.
          </p>
        ) : (
          <>
            <Chart data={series} currency={currency} activeTooltip={tooltip} onHover={setTooltip} />
            <p className="text-xs text-muted-foreground mt-1">
              {currency === "ALL"
                ? "Lek figures are estimated from current subscriptions. Plan changes aren't reflected."
                : series.some((d) => d.isEstimated)
                  ? "Hollow points and dashed lines are estimated from current subscriptions — plan changes aren't reflected. Solid points are recorded."
                  : "All figures recorded."}
              {hasLek && " Euros and lek are charted apart. The MRR card's euro total is not charted."}
            </p>
          </>
        )}
      </CardContent>
    </Card>
  );
}
