// Google's and Apple's sign-in scripts, fetched where people sign in and nowhere else (STUDIO-PAGES step 2, 22 Dec 2026).
// index.html used to load both on every page, so everyone who opened Home told Google and Apple about it.

const GOOGLE_IDENTITY_SRC = "https://accounts.google.com/gsi/client?hl=en"; // the app is in English; without `hl` Google follows the browser
const APPLE_IDENTITY_SRC = "https://appleid.cdn-apple.com/appleauth/static/jsapi/appleid/1/en_US/appleid.auth.js";

/** Adds the script once per page load. A tag that failed is removed, so opening the page again tries again. */
function loadOnce(src: string): void {
  if (Array.from(document.scripts).some((script) => script.src === src)) return;
  const script = document.createElement("script");
  script.src = src;
  script.async = true;
  script.addEventListener("error", () => script.remove(), { once: true });
  document.head.append(script);
}

/** Google Identity Services: `window.google` exists some time after this. GoogleSignInButton waits for it. */
export function loadGoogleIdentity(): void {
  loadOnce(GOOGLE_IDENTITY_SRC);
}

/** Sign in with Apple JS: `window.AppleID`. Only worth calling when VITE_APPLE_CLIENT_ID is set. */
export function loadAppleIdentity(): void {
  loadOnce(APPLE_IDENTITY_SRC);
}
