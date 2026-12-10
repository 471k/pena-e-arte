import { useState, type ReactNode } from "react";
import { X, TrendingUp } from "lucide-react";
import { Link } from "react-router-dom";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { clearPlanLimitError } from "@/features/ui/uiSlice";
import { Role } from "@/shared/types/roles";

/** E9 gap 1 (9 Dec 2026): shown to the owner while the studio is over its plan's storage limit. */
const STORAGE_OVER_CAP_MESSAGE =
  "You're over your storage limit. Clients can still book with photos, but you can't upload new files until you free space or upgrade.";

interface PlanLimitBannerProps {
  /** E9 gap 1: the studio's stored files have reached its plan's storage limit (GET billing/usage,
   *  storageOverCap). Only the owner layout passes it; the line shows to the owner only. */
  storageOverCap?: boolean;
}

/**
 * A plan limit, in one banner. Two lines can show: the refusal of the last action (a 403 PLAN_LIMIT_EXCEEDED, kept in
 * ui state until dismissed), and, for the owner, the standing storage-limit notice while the studio is over it. The
 * storage line can be dismissed for the rest of the visit; it comes back on the next load while still over.
 */
export function PlanLimitBanner({ storageOverCap = false }: PlanLimitBannerProps) {
  const message  = useAppSelector((s) => s.ui.planLimitError);
  const role     = useAppSelector((s) => s.auth.role);
  const dispatch = useAppDispatch();
  const [storageDismissed, setStorageDismissed] = useState(false);

  const isOwner     = role === Role.Owner;
  const showStorage = storageOverCap && isOwner && !storageDismissed;

  if (!message && !showStorage) return null;

  return (
    <>
      {message && (
        <BannerLine onDismiss={() => dispatch(clearPlanLimitError())}>
          {message}{" "}
          {isOwner ? (
            <Link to="/billing" className="font-medium underline underline-offset-4">
              Manage subscription
            </Link>
          ) : (
            "Ask the studio owner to upgrade the plan."
          )}
        </BannerLine>
      )}
      {showStorage && (
        <BannerLine testId="storage-over-cap-banner" onDismiss={() => setStorageDismissed(true)}>
          {STORAGE_OVER_CAP_MESSAGE}{" "}
          <Link to="/billing" className="font-medium underline underline-offset-4">
            Manage subscription
          </Link>
        </BannerLine>
      )}
    </>
  );
}

function BannerLine({
  children,
  onDismiss,
  testId,
}: {
  children: ReactNode;
  onDismiss: () => void;
  testId?: string;
}) {
  return (
    <div
      data-testid={testId}
      className="flex items-center gap-3 px-4 py-2.5 bg-primary/10 border-b border-primary/30 text-link text-sm"
    >
      <TrendingUp className="h-4 w-4 shrink-0" />
      <span className="flex-1">{children}</span>
      <button
        type="button"
        aria-label="Dismiss"
        onClick={onDismiss}
        className="p-0.5 rounded hover:bg-primary/20 transition-colors"
      >
        <X className="h-4 w-4" />
      </button>
    </div>
  );
}
