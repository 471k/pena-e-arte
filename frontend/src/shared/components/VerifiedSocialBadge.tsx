import { BadgeCheck } from "lucide-react";
import { cn } from "@/shared/utils/cn";

interface VerifiedSocialBadgeProps {
  platform: string;
  className?: string;
}

/**
 * Same badge variant/color language as ReviewSection.tsx's "Verified client" badge —
 * a checkmark that means something backed by real data, not a new visual system.
 * Bigger on the pages a client books on (`data-client-page`, ClientPageLayout), where no text is under 14px.
 */
export function VerifiedSocialBadge({ platform, className }: VerifiedSocialBadgeProps) {
  return (
    <span
      className={cn(
        "inline-flex items-center gap-0.5 text-[10px] font-medium text-link px-1.5 py-0.5 rounded-full bg-primary/10 border border-primary/20",
        "in-data-client-page:gap-1 in-data-client-page:px-2 in-data-client-page:text-sm",
        className,
      )}
      title={`We've directly confirmed this ${platform} account belongs to them.`}
    >
      <BadgeCheck className="h-2.5 w-2.5 in-data-client-page:h-3.5 in-data-client-page:w-3.5" aria-hidden="true" />
      Verified
    </span>
  );
}
