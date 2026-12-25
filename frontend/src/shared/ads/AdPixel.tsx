import { useEffect } from "react";
import { router } from "@/app/router";
import { subscribeToAdChoice } from "./adConsent";
import { adPixelId } from "./adPixelId";
import { followAdChoice, trackPage } from "./metaPixel";

/** Tells metaPixel.ts which page the visitor is on and what they chose. Mounted once in main.tsx, beside TrafficBeacon,
 *  whose comment says why it asks the router itself. Without a pixel id it does nothing at all. */
export function AdPixel(): null {
  // Acceptable useEffect: it follows the router and the visitor's choice, no data is fetched.
  useEffect(() => {
    if (!adPixelId()) return;
    const followRoute = (): void => trackPage(router.state.location.pathname);
    followAdChoice();
    followRoute();
    const stopRoute = router.subscribe(followRoute);
    const stopChoice = subscribeToAdChoice(followAdChoice);
    return () => {
      stopRoute();
      stopChoice();
    };
  }, []);

  return null;
}
