// The words of "Two-step sign-in" on the page with the signed-in devices (AUTH-SECOND-STEP). TODO(marketing): every line is new.

export type TwoStepAction = "turnOn" | "newPhone" | "newCodes" | "turnOff";

interface ActionWords {
  title: string;
  text: string;
  /** The button of the first step. */
  submit: string;
  /** Said when it is done. */
  done: string;
}

const ACTIONS: Record<TwoStepAction, ActionWords> = {
  turnOn: {
    title: "Turn on two-step sign-in",
    text: "You need your phone with an authenticator app. It takes about two minutes. At the end, your other devices are signed out.",
    submit: "Continue",
    done: "Two-step sign-in is on. Your other devices were signed out.",
  },
  newPhone: {
    title: "Use another phone",
    text: "Your old phone works until the new one is connected. You get new recovery codes, and your other devices are signed out.",
    submit: "Continue",
    done: "Your new phone is connected. The old one doesn't work any more.",
  },
  newCodes: {
    title: "Make new recovery codes",
    text: "The old ones stop working.",
    submit: "Make new codes",
    done: "You have new recovery codes. The old ones don't work any more.",
  },
  turnOff: {
    title: "Turn off two-step sign-in",
    text: "After this, your password alone is enough to sign in.",
    submit: "Turn off",
    done: "Two-step sign-in is off.",
  },
};

export const TWO_STEP_COPY = {
  title:       "Two-step sign-in",
  loadFailed:  "Two-step sign-in couldn't be loaded. Check your connection and try again.",
  required:    "Admins need two-step sign-in. It takes about two minutes.",
  setUp:       "Set it up",
  off:         "It's off. When it's on, signing in takes your password and a code from an app on your phone. Somebody who has only your password can't get in.",
  on:          (since: string): string => `On since ${since}. Signing in takes your password and a code from your app.`,
  codesLeft:   (left: number): string => (left === 1 ? "1 recovery code left." : `${left === 0 ? "No" : left} recovery codes left.`),
  codesFor:    "Use one when you don't have your phone.",
  fewCodes:    "Make new ones while you still have your phone.",
  password:    "Your password",
  noPassword:  "Enter your password.",
  noCode:      "Enter the six digits.",
  noRecovery:  "Enter a recovery code.",
  appCode:     "Code from your app",
  recovery:    "Recovery code",
  useRecovery: "Use a recovery code instead",
  useApp:      "Use a code from the app instead",
  provider:    "Then sign in with Google once more, so we know it's you.",
  onlyProvider: "Sign in with Google once more, so we know it's you.",
  working:     "One moment…",
  cancel:      "Cancel",
  scan: {
    title:   "Connect your app",
    first:   "Open an authenticator app on your phone, for example Google Authenticator, Microsoft Authenticator or 1Password, and scan this code.",
    alt:     "QR code for your authenticator app",
    byHand:  "Can't scan it? Type this key into the app:",
    copyKey: "Copy the key",
    second:  "Then type the six digits the app shows.",
    submit:  "Connect",
  },
  codes: {
    title:     "Save your recovery codes",
    text:      "Each one lets you sign in once without your phone. Keep them somewhere safe, and not only on that phone. We can't show them again.",
    list:      "Recovery codes",
    copy:      "Copy",
    download:  "Download",
    saved:     "I've saved these codes",
    saveFirst: "Save the codes first, then tick the box.",
    done:      "Done",
    file:      "TattooOS recovery codes. Each one works once.",
  },
  copied:    "Copied.",
  notCopied: "It couldn't be copied. Select it and copy it by hand.",
  actions:   ACTIONS,
} as const;
