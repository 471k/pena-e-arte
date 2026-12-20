import { TRIAL_DAYS } from "@/features/public/pricingCopy";

/** The sign-up page's words (SIGNUP-FIXES, 20 Dec 2026), in one place so a change of wording is a change to one file. */
export const REGISTER_COPY = {
  steps:        ["Your account", "Your studio"],
  stepOf:       (step: 1 | 2) => `Step ${step} of 2`,
  promises: {
    studio: [`${TRIAL_DAYS} days free`, "No card needed"],
    solo:   ["Free plan", "No card needed"],
  },
  mode: {
    legend: "Who's signing up?",
    studio: { title: "I run a studio", text: `${TRIAL_DAYS} days to try every feature` },
    solo:   { title: "I'm an independent artist", text: "Start on the Free plan; add studio details later" },
  },
  emailHelp:    "We'll send your receipts and trial reminder here.",
  next:         "Next: your studio",
  webAddress: {
    label:   "Your studio's web address",
    findYou: "Clients find you at",
    help:    "If it's taken, we add a number. You can change it once later in Studio Settings.",
  },
  business: {
    heading:  "Business details",
    line:     "Needed before your first invoice",
    nipt:     "Tax ID (NIPT)",
    optional: "(optional)",
    niptHelp: "A letter, 8 digits and a letter. You can add it later in Studio Settings.",
  },
  submit:       "Start your free trial",
  submitLine:   "No card needed. We'll email you 2 days before your trial ends.",
  mapError:     "Place your studio on the map: type the address, or move the map and choose 'Pin the centre of the map'.",
  fixToContinue: (count: number) => `Fix ${count} ${count === 1 ? "thing" : "things"} to continue`,
  emailTaken:   "This email already has an account. Use another email, or sign in.",
  signInAfter:  "Your studio is ready. Sign in to open it.",
} as const;
