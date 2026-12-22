import { useEffect, useState } from "react";
import { Link } from "react-router-dom";
import { Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { GoogleSignInButton } from "@/shared/components/GoogleSignInButton";
import { loadAppleIdentity, loadGoogleIdentity } from "@/shared/auth/identityScripts";
import { useAppleSignIn }     from "@/shared/hooks/useAppleSignIn";
import { apiErrorBody }       from "@/shared/utils/apiError";

/** The API's code for "a valid Google/Apple token, but no TattooOS account can sign in with that email". */
const OAUTH_NO_ACCOUNT = "OAUTH_NO_ACCOUNT";

interface OAuthFailure {
  text: string;
  /** The server said there is no account for this email: offer the sign-up links (when the page passes them). */
  noAccount: boolean;
}

/**
 * What to tell the person when `onToken` rejects (OAUTH-ERROR-HIDDEN, 21 Dec 2026). An API failure arrives as RTK
 * Query's plain `{ status, data }` object, never an `Error`, so it's read with `apiErrorBody`. Before this, every
 * server answer showed "Sign-in failed. Please try again.", including "No account found …".
 */
function oauthFailure(err: unknown): OAuthFailure {
  const body = apiErrorBody(err);
  if (body) {
    if (body.status === "FETCH_ERROR" || body.status === "TIMEOUT_ERROR")
      return { text: "Unable to reach the server. Please try again.", noAccount: false };
    if (body.status === 429)
      return { text: "Too many sign-in attempts. Please try again in a few minutes.", noAccount: false };
    if (body.code === OAUTH_NO_ACCOUNT)
      return { text: body.message ?? "No account found with this email. Please register first.", noAccount: true };
    const serverText = typeof body.status === "number" && body.status < 500 ? body.message ?? body.detail : undefined;
    return { text: serverText ?? "Something went wrong on our side. Please try again, or sign in with your email.", noAccount: false };
  }
  if (err instanceof Error) return { text: err.message, noAccount: false };
  return { text: "Sign-in failed. Please try again.", noAccount: false };
}

interface OAuthButtonsProps {
  onToken: (result: { provider: "google" | "apple"; idToken: string }) => Promise<void>;
  disabled?: boolean;
  /**
   * Where "Sign up" and "Start your free trial" lead when the server says there's no account for the email
   * (`OAUTH_NO_ACCOUNT`). The sign-in page passes its own links, so a studioId survives. Without it, the message
   * shows alone (the sign-up page, which is already the way forward).
   */
  signUpLinks?: { client: string; studio: string };
}

export function OAuthButtons({ onToken, disabled = false, signUpLinks }: OAuthButtonsProps) {
  const [loadingProvider, setLoadingProvider] = useState<"google" | "apple" | null>(null);
  const [error, setError] = useState<OAuthFailure | null>(null);

  const signInWithApple = useAppleSignIn();
  // Unlike GoogleSignInButton, which detects a render failure itself and shows a
  // graceful fallback, this button has no such check — it would otherwise render
  // normally and only fail when clicked. Gate it on a real client ID existing so an
  // unconfigured Apple OAuth app (no credentials provisioned yet) means an absent
  // button, not a visibly broken one.
  const isAppleConfigured = Boolean(import.meta.env.VITE_APPLE_CLIENT_ID);

  // Fetched here and not in index.html: only people who can sign in with them contact Google or Apple.
  useEffect(() => {
    loadGoogleIdentity();
    if (isAppleConfigured) loadAppleIdentity();
  }, [isAppleConfigured]);

  async function handleGoogleCredential(idToken: string) {
    setError(null);
    setLoadingProvider("google");
    try {
      await onToken({ provider: "google", idToken });
    } catch (err) {
      setError(oauthFailure(err));
    } finally {
      setLoadingProvider(null);
    }
  }

  async function handleApple() {
    setError(null);
    setLoadingProvider("apple");
    try {
      const idToken = await signInWithApple();
      await onToken({ provider: "apple", idToken });
    } catch (err) {
      // User-cancelled prompts produce an error we don't surface as an error to the user. Only Apple's own `Error`s
      // are checked; a server answer on Apple's path is shown like Google's.
      const cancelled = err instanceof Error &&
        (err.message.toLowerCase().includes("dismiss") || err.message.toLowerCase().includes("cancel"));
      if (!cancelled) setError(oauthFailure(err));
    } finally {
      setLoadingProvider(null);
    }
  }

  const isLoading = loadingProvider !== null;

  return (
    <div className="space-y-3">
      {/* Divider */}
      <div className="relative">
        <div className="absolute inset-0 flex items-center">
          <span className="w-full border-t border-border/50" />
        </div>
        <div className="relative flex justify-center text-xs">
          {/* text-foreground/50 ≈ 5.2:1 on the dark theme's #09090b background — passes WCAG AA
              (measured 2026-09-05 while adding axe-core e2e coverage; /40 measured 3.63:1). */}
          <span className="bg-card px-2 text-foreground/65">or continue with</span>
        </div>
      </div>

      {/* Google */}
      <div className="relative">
        <GoogleSignInButton onCredential={handleGoogleCredential} disabled={disabled || isLoading} />
        {loadingProvider === "google" && (
          <div className="absolute inset-0 flex items-center justify-center rounded-md bg-card/90">
            <Loader2 className="h-4 w-4 animate-spin" />
          </div>
        )}
      </div>

      {/* Apple — only when a real client ID is configured, see isAppleConfigured above */}
      {isAppleConfigured && (
        <Button
          type="button"
          variant="outline"
          className="w-full gap-2"
          disabled={disabled || isLoading}
          onClick={handleApple}
          aria-label="Continue with Apple"
        >
          {loadingProvider === "apple"
            ? <Loader2 className="h-4 w-4 animate-spin" />
            : (
              <svg role="img" aria-hidden="true" viewBox="0 0 24 24" className="h-4 w-4" fill="currentColor">
                <path d="M12.152 6.896c-.948 0-2.415-1.078-3.96-1.04-2.04.027-3.91 1.183-4.961 3.014-2.117 3.675-.546 9.103 1.519 12.09 1.013 1.454 2.208 3.09 3.792 3.039 1.52-.065 2.09-.987 3.935-.987 1.831 0 2.35.987 3.96.948 1.637-.026 2.676-1.48 3.676-2.948 1.156-1.688 1.636-3.325 1.662-3.415-.039-.013-3.182-1.221-3.22-4.857-.026-3.04 2.48-4.494 2.597-4.559-1.429-2.09-3.623-2.324-4.39-2.376-2-.156-3.675 1.09-4.61 1.09zM15.53 3.83c.843-1.012 1.4-2.427 1.245-3.83-1.207.052-2.662.805-3.532 1.818-.78.896-1.454 2.338-1.273 3.714 1.338.104 2.715-.688 3.559-1.701"/>
              </svg>
            )
          }
          Continue with Apple
        </Button>
      )}

      {error && (
        <div className="space-y-1 text-center">
          <p className="text-xs text-destructive-text" role="alert">
            {error.text}
          </p>
          {error.noAccount && signUpLinks && (
            <p className="text-xs text-foreground/65">
              <Link
                to={signUpLinks.client}
                className="inline-flex min-h-6 items-center underline underline-offset-4 text-link hover:text-foreground"
              >
                Sign up
              </Link>
              <span aria-hidden="true"> · </span>
              <Link
                to={signUpLinks.studio}
                className="inline-flex min-h-6 items-center underline underline-offset-4 text-link hover:text-foreground"
              >
                Start your free trial
              </Link>
            </p>
          )}
        </div>
      )}
    </div>
  );
}
