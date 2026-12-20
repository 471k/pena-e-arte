import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { Provider } from "react-redux";
import { createPath, RouterProvider } from "react-router-dom";
import { Toaster } from "./shared/components/ui/sonner";
import { ErrorBoundary } from "./shared/components/ErrorBoundary";
import { CookieConsentBanner } from "./shared/components/CookieConsentBanner";
import { StagingBanner } from "./shared/components/StagingBanner";
import { TrafficBeacon } from "./shared/hooks/useTrafficBeacon";
import { PinnedChromeScrollPadding } from "./shared/hooks/usePinnedChromeScrollPadding";
import { AppUpdateBar } from "./features/app-version/components/AppUpdateBar";
import { store } from "./app/store";
import { router } from "./app/router";
import { reloadForNewBuild } from "./app/chunkReload";
import "./index.css";
// POK's checkout widget (GuestCheckoutForm) ships its own stylesheet, scoped under
// #pok-payment-container — imported once here per the SDK's own guidance.
import "@nebula-ltd/pok-payments-js/index.css";

// A tab opened before a deploy can't fetch the next page's code: load the new build once (app/chunkReload.ts).
window.addEventListener("vite:preloadError", () => {
  const next = router.state.navigation.location;
  reloadForNewBuild(next ? createPath(next) : null);
});

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <ErrorBoundary>
      <Provider store={store}>
        {/* First in the page: "TattooOS has been updated" with a Reload button, on every layout and public
            page, when a newer version is live. It never reloads by itself (features/app-version). */}
        <AppUpdateBar />
        <StagingBanner />
        <RouterProvider router={router} />
        <Toaster />
        <CookieConsentBanner />
        <TrafficBeacon />
        <PinnedChromeScrollPadding />
      </Provider>
    </ErrorBoundary>
  </StrictMode>
);

// Installable PWA (backlog item 7) — registered after the initial render so it never blocks
// first paint. Caches only the static app shell (see sw.js); never intercepts /api/ or /hubs/.
if ("serviceWorker" in navigator) {
  window.addEventListener("load", () => {
    navigator.serviceWorker.register("/sw.js").catch((err) => {
      console.error("Service worker registration failed:", err);
    });
  });
}
