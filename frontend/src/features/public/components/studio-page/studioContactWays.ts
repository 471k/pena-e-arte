import { SOCIAL_PLATFORM_LABEL } from "@/shared/utils/socialPlatforms";
import type { PublicStudioResponse } from "../../publicApi";

/** One way to ask a studio a question: its phone, or one of its social accounts. */
export interface ContactWay {
  key:      string;
  href:     string;
  label:    string;
  /** Opens in a new tab. The phone doesn't. */
  external: boolean;
  /** The platform's name when we have confirmed that the account is theirs. */
  verified: string | null;
}

/** The studio's own phone and accounts, in that order. Never an artist's: those stand on the artist's page. */
export function studioContactWays(studio: Pick<PublicStudioResponse, "phoneNumber" | "socialLinks">): ContactWay[] {
  const phone: ContactWay[] = studio.phoneNumber
    ? [{ key: "phone", href: `tel:${studio.phoneNumber}`, label: `Call ${studio.phoneNumber}`, external: false, verified: null }]
    : [];
  return [
    ...phone,
    ...studio.socialLinks.map((link): ContactWay => {
      const platform = SOCIAL_PLATFORM_LABEL[link.platform] ?? link.platform;
      return {
        key: link.platform, href: link.profileUrl, label: `${platform} @${link.handle}`, external: true,
        verified: link.isVerified ? platform : null,
      };
    }),
  ];
}
