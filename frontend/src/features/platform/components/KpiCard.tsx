import { Link } from "react-router-dom";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";

export type KpiAccent = "default" | "info" | "warning" | "success" | "danger";

const ACCENT_ICON_COLOR: Record<KpiAccent, string> = {
  default: "text-muted-foreground",
  info:    "text-info-text",
  warning: "text-warning-text",
  success: "text-success-text",
  danger:  "text-destructive-text",
};

interface KpiCardProps {
  label:    string;
  value:    string | number;
  /**
   * A second figure that belongs beside the value and cannot be added to it (B9: lek beside euros when no exchange
   * rate is stored). In the foreground colour, so it reads as a figure and not as a caption.
   */
  secondaryValue?: string;
  icon:     React.ReactNode;
  subtitle?: string;
  /** A standing caveat about the figure, on its own line under the subtitle. */
  note?:    string;
  href?:    string;
  accent?:  KpiAccent;
}

export function KpiCard({ label, value, secondaryValue, icon, subtitle, note, href, accent = "default" }: KpiCardProps) {
  const inner = (
    <Card className={href ? "hover:bg-muted/50 transition-colors" : ""}>
      <CardContent className="p-4 flex items-center justify-between gap-4">
        <div>
          <p className="text-xs text-muted-foreground">{label}</p>
          <p className="text-2xl font-semibold tracking-tight">{value}</p>
          {secondaryValue && (
            <p className="text-sm font-semibold tracking-tight [overflow-wrap:anywhere]">{secondaryValue}</p>
          )}
          {subtitle && (
            <p className="text-[10px] text-muted-foreground mt-0.5">{subtitle}</p>
          )}
          {note && (
            <p className="text-[10px] text-muted-foreground mt-1">{note}</p>
          )}
        </div>
        <div className={ACCENT_ICON_COLOR[accent]}>{icon}</div>
      </CardContent>
    </Card>
  );

  return href ? <Link to={href}>{inner}</Link> : inner;
}

export function KpiSkeleton() {
  return (
    <Card>
      <CardContent className="p-4 space-y-2">
        <Skeleton className="h-3 w-20" />
        <Skeleton className="h-8 w-16" />
      </CardContent>
    </Card>
  );
}
