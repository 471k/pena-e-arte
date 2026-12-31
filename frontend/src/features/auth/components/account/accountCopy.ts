// The words of the account pages (ACCOUNT-PAGES, 23 Dec 2026), in one place. TODO(marketing): every line here is new.
import { TRIAL_DAYS } from "@/features/public/pricingCopy";

export const ACCOUNT_COPY = {
  keepSignedIn:     "Keep me signed in",
  keepSignedInHelp: "Turn this off on a shared tablet or computer.",
  capsLock:         "Caps Lock is on.",
  tooManyTries:     "Too many tries. Wait a minute, then try again.",
  offline:          "We can't reach TattooOS. Check your connection, then try again.",
  serverFault:      "Something went wrong on our side. Try again in a moment.",
  signedOut:        "You were signed out. Sign in again to go on.",
  passwordChanged:  "Your password is changed. Sign in with the new one.",
  emailConfirmed:   "Your email is confirmed. You can sign in.",
  emailChanged:     "Your email is changed. Sign in with the new one.",
  passwordRules:    "At least 8 characters, with an uppercase letter, a lowercase letter and a number.",
  newHere:          "New to TattooOS?",
  clientLine:       "Book and manage your appointments",
  sameEmail:        { google: "Uses the same Google email", apple: "Uses the same Apple email" },
  creating:         "Creating your account…",
  studioLine:       `${TRIAL_DAYS} days free, no card needed`,
  secondStep: {
    app: {
      title:   "Enter your code",
      intro:   "Open your authenticator app and type the six digits for TattooOS.",
      label:   "Code",
      missing: "Type the six digits from your app.",
      other:   "Use a recovery code instead",
    },
    recovery: {
      title:   "Use a recovery code",
      intro:   "Type one of the codes you saved when you turned on two-step sign-in. Each one works once.",
      label:   "Recovery code",
      missing: "Type a recovery code.",
      other:   "Use the app instead",
    },
    submit:    "Sign in",
    checking:  "Checking your code…",
    back:      "Back to sign in",
    lostBoth:  "Lost your phone and your recovery codes?",
    contact:   "Contact us",
  },
} as const;

/** Why someone was sent here, as the page's title. Longer paths come first. */
const REASONS: ReadonlyArray<readonly [prefix: string, title: string]> = [
  ["/my-appointments/", "Sign in to see your appointment"],
  ["/my-appointments",  "Sign in to see your bookings"],
  ["/appointments/",    "Sign in to see this appointment"],
  ["/booking-drafts/",  "Sign in to go on with your booking"],
  ["/book",             "Sign in to book"],
  ["/messages",         "Sign in to see your messages"],
  ["/s/",               "Sign in to leave a review"],
  ["/artist/",          "Sign in to leave a review"],
];

export function signInTitle(redirect: string): string {
  return REASONS.find(([prefix]) => redirect.startsWith(prefix))?.[1] ?? "Sign in";
}
