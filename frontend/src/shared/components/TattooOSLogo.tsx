import type { JSX } from "react";
import { cn } from "@/shared/utils/cn";
import { useColorScheme } from "@/shared/theme/colorScheme";
import "./TattooOSLogo.css";
import { TATTOOOS_LOGO_VARIANTS as VARIANTS, tattooOSLogoSrc, type TattooOSLogoVariant } from "./tattooOSLogoVariants";

export type { TattooOSLogoVariant };

/** The BACKGROUND the logo sits on, not the ink colour. */
export type TattooOSLogoSurface = "auto" | "light" | "dark";

export interface TattooOSLogoProps {
  variant?: TattooOSLogoVariant;
  /** "auto" follows what the app's palette follows: the Theme choice in the account menu, or the device's
   *  `prefers-color-scheme` when the choice is Device. */
  surface?: TattooOSLogoSurface;
  /** Display height in CSS px; the width follows the variant's own aspect ratio. */
  height?: number;
  /** Empty alt, for when an enclosing element already carries the accessible name. */
  decorative?: boolean;
  /** Spacing and placement only. Do not put display utilities here: TattooOSLogo.css sets `display`. */
  className?: string;
}

/**
 * The TattooOS platform logo from the mastered brand package. Presentation only: no link, no
 * button, no handler, never in the tab order. Wrap it in a Link where a destination is wanted and
 * pass `decorative` so the brand is named once, by the wrapper.
 *
 * Tenant branding (studio logos, covers) is a different thing and never goes through this.
 */
export function TattooOSLogo({
  variant = "small",
  surface = "auto",
  height,
  decorative = false,
  className,
}: TattooOSLogoProps): JSX.Element {
  const asset = VARIANTS[variant];
  const displayHeight = height ?? asset.displayHeight;
  const displayWidth = (displayHeight * asset.width) / asset.height;
  const alt = decorative ? "" : variant === "poweredBy" ? "Powered by TattooOS" : "TattooOS";
  // OWNER-DASHBOARD 3.3: a <source media> can't see data-color-scheme. With a choice set, pick the file here; on
  // Device keep the media source, so the first paint already matches the device.
  const { choice, effective } = useColorScheme();
  const followsDevice = surface === "auto" && choice === "device";
  const ink = surface === "auto" ? (followsDevice ? "light" : effective) : surface;

  return (
    // The display size depends on the variant and an optional height, so it cannot be a static
    // Tailwind class; an inline size is the same pattern BillingPage uses for its usage bars.
    <picture className={cn("tattooos-logo", className)} style={{ width: displayWidth, height: displayHeight }}>
      {followsDevice && (
        <source media="(prefers-color-scheme: dark)" srcSet={tattooOSLogoSrc(variant, "dark")} />
      )}
      <img
        src={tattooOSLogoSrc(variant, ink)}
        width={asset.width}
        height={asset.height}
        alt={alt}
        draggable={false}
      />
    </picture>
  );
}
