import { useEffect, useRef, useState } from "react";
import { StatusMessage } from "@/shared/components/ui/status-message";

interface GoogleSignInButtonProps {
  onCredential: (credential: string) => void;
  disabled?: boolean;
}

type GoogleAccountsId = NonNullable<Window["google"]>["accounts"]["id"];

/** How long Google gets to size its button before we call it failed. */
const RENDER_CHECK_DELAY_MS = 2500;
/** How often we look for the SDK and then the sized button while waiting. Production renders in ~300 ms. */
const RENDER_POLL_MS = 100;
/** How long Google's async script gets to arrive before we call it failed (a blocker, or no network to Google). */
const SDK_WAIT_MS = 8000;

/**
 * Renders Google's own "Sign in with Google" button.
 * Required for the built-in popup fallback: Google's button tries FedCM/One Tap
 * first, then opens a real login popup when the browser has no active Google
 * session. A custom-styled button driven by google.accounts.id.prompt() alone
 * cannot do this — prompt() silently no-ops if there's no existing session.
 *
 * renderButton() has no success/failure callback — if the button iframe fails
 * (e.g. a misconfigured or not-yet-propagated OAuth client origin), it leaves
 * the container empty with no visible sign that anything went wrong. We poll
 * for a rendered iframe and surface a fallback message if none appears in time.
 *
 * Until Google has sized its iframe, our container is `inert` and see-through
 * (`opacity-0`). `inert` keeps the Tab stop out (release gate, 25 Nov): in Google's
 * refusal state the iframe is 0x0 but still tabbable, and keyboard users used to meet
 * an invisible stop for up to 2.5 s. `opacity-0` keeps the layout, so the width we
 * pass to renderButton() is real and the page doesn't jump when the button appears.
 *
 * Never `visibility: hidden` (`invisible`) or `display: none` while waiting: Google's
 * FedCM button, which a real Chrome uses, doesn't size its frame inside a hidden
 * container. Measured in a real Chrome 158 on 20 Dec: invisible, never sized in 6 s;
 * opacity-0 + inert, sized in 0.65 s with the frame unable to take focus. While
 * it was `invisible` (25 Nov to 21 Dec), such browsers showed the failure line.
 *
 * On a dark page (the ink pages, and since COLOR-SCHEME-NATIVE every page whose dark
 * set applies: Device on a dark device, or Dark chosen), Chrome paints an opaque light
 * backdrop beside Google's light-scheme frame: white bars at its sides.
 * `color-scheme: light` on the frame, on every page, removes them (on a light page it
 * changes nothing). We only style our own container and select the frame with CSS;
 * Google's injected markup is never changed.
 */
export function GoogleSignInButton({ onCredential, disabled = false }: GoogleSignInButtonProps) {
  const containerRef = useRef<HTMLDivElement>(null);
  const [status, setStatus] = useState<"loading" | "ready" | "failed">("loading");

  // Keep the latest callback in a ref rather than the effect's dependency array — callers
  // rarely memoize inline handlers, and re-running the effect on every new function identity
  // calls google.accounts.id.initialize() again, which logs "called multiple times ... only
  // the last initialized instance will be used" and can drop in-flight sign-in attempts.
  const onCredentialRef = useRef(onCredential);
  useEffect(() => {
    onCredentialRef.current = onCredential;
  }, [onCredential]);

  useEffect(() => {
    const container = containerRef.current;
    if (!container) {
      setStatus("failed");
      return;
    }

    const isRendered = (): boolean => {
      const iframe = container.querySelector("iframe");
      return iframe !== null && iframe.clientWidth > 0 && iframe.clientHeight > 0;
    };

    // Google's script is asked for when the sign-in buttons mount (identityScripts.ts), so it arrives AFTER this
    // component mounts. It used to be in index.html, `async`, and could be late there too. Measured on
    // production 25 Nov: in 4 of 5 loads the component mounted 17-25 ms before window.google existed, and the old
    // "SDK missing at mount means failed" check turned Google sign-in off for good. So we wait for the SDK
    // (SDK_WAIT_MS), then give Google RENDER_CHECK_DELAY_MS to size its button. The container stays inert and
    // see-through (opacity-0, never invisible: see above) throughout, so waiting adds no Tab stop.
    const mountedAt = Date.now();
    let renderedAt: number | null = null;

    const startRender = (id: GoogleAccountsId): void => {
      id.initialize({
        client_id:             import.meta.env.VITE_GOOGLE_CLIENT_ID as string,
        callback:              ({ credential }) => onCredentialRef.current(credential),
        auto_select:           false,
        cancel_on_tap_outside: true,
      });

      const width = Math.min(container.clientWidth || 300, 400);
      id.renderButton(container, {
        type:  "standard",
        theme: "filled_black",
        size:  "large",
        text:  "continue_with",
        shape: "rectangular",
        locale: "en",
        width,
      });
      renderedAt = Date.now();
    };

    // Returns true when polling should stop.
    const tick = (): boolean => {
      if (renderedAt === null) {
        const id = window.google?.accounts?.id;
        if (id) {
          startRender(id);
        } else if (Date.now() - mountedAt >= SDK_WAIT_MS) {
          setStatus("failed");
          return true;
        }
        return false;
      }
      if (isRendered()) {
        setStatus("ready");
        return true;
      }
      if (Date.now() - renderedAt >= RENDER_CHECK_DELAY_MS) {
        setStatus("failed");
        return true;
      }
      return false;
    };

    if (tick()) return;
    const pollTimer = window.setInterval(() => {
      if (tick()) window.clearInterval(pollTimer);
    }, RENDER_POLL_MS);

    return () => window.clearInterval(pollTimer);
  }, []);

  return (
    <div>
      <div
        ref={containerRef}
        data-testid="google-signin-button"
        data-status={status}
        inert={status !== "ready"}
        className={[
          // min-h-10: the 40px of Google's large button, kept free from the start so the page doesn't jump when it comes.
          "flex min-h-10 w-full justify-center",
          // White bars on dark pages, see the comment above the component.
          "[&_iframe]:[color-scheme:light]",
          disabled ? "pointer-events-none opacity-50" : "",
          status === "loading" ? "opacity-0" : "",
          status === "failed" ? "hidden" : "",
        ].filter(Boolean).join(" ")}
      />
      {status === "failed" && (
        <StatusMessage kind="info">
          Google's button didn't load. An ad blocker may be stopping it. You can use your email instead.
        </StatusMessage>
      )}
    </div>
  );
}
