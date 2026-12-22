// Every word on /features (STUDIO-PAGES, 22 Dec 2026). Written by Desktop and shipped as placeholders: Marketing has the
// last word on each line marked TODO(marketing). Each line was checked against the code before it went in; keep it so. No
// plan name, price, customer number or payment company is named here (a test pins the last one).

// TODO(marketing): placeholder
export const FEATURES_HEADLINE: string = "Run your tattoo studio without the DMs";
// TODO(marketing): placeholder
export const FEATURES_SUBLINE: string = "Bookings, deposits, consent forms and design approvals in one place.";
// TODO(marketing): placeholder
export const FEATURES_PRICING_ACTION: string = "See pricing";
// TODO(marketing): placeholder
export function featuresHeroNote(days: number): string {
  return `${days} days free, no card. No commission on bookings.`;
}
// TODO(marketing): placeholder (the landmark's name, for screen readers)
export const FEATURES_JUMP_LABEL: string = "On this page";

export type FeatureSectionId = "booked" | "paid" | "prepare";

export interface FeatureRow {
  title: string;
  text: string;
}

export interface FeatureSection {
  id: FeatureSectionId;
  heading: string;
  sentence: string;
  rows: ReadonlyArray<FeatureRow>;
  link: { label: string; to: string };
}

// TODO(marketing): placeholders, all three sections
export const FEATURE_SECTIONS: ReadonlyArray<FeatureSection> = [
  {
    id: "booked",
    heading: "Get booked",
    sentence: "Clients choose an artist and a time and send a request, with no account needed. You confirm it.",
    rows: [
      { title: "Studio and artist pages", text: "Your work, services, hours and reviews, with a booking button. One link to share." },
      { title: "A place on Discover", text: "People find your studio by place and style. You can switch the listing off." },
      { title: "Booking on your own site", text: "Paste one piece of code and clients can book from the website you already have." },
    ],
    link: { label: "More about booking", to: "/use/booking" },
  },
  {
    id: "paid",
    heading: "Get paid",
    sentence: "Set your own deposit, as a fixed amount or a percentage. Clients pay your studio directly.",
    rows: [
      { title: "Deposits by card", text: "Connect your payment account once. After that, clients can pay their deposit by card." },
      { title: "Every payment on record", text: "Card and cash in one list: paid, waiting or refunded." },
      { title: "No commission", text: "We take no cut of your bookings." },
    ],
    link: { label: "More about deposits", to: "/use/deposits" },
  },
  {
    id: "prepare",
    heading: "Prepare the session",
    sentence: "Clients can approve the design and sign their forms before they arrive.",
    rows: [
      { title: "Design approvals", text: "Artists share each version of a design. Clients approve it or ask for changes, and every answer is kept." },
      { title: "Consent and intake forms", text: "Signed on the client's own phone. Each signature is stored with its time and the exact words they agreed to." },
      { title: "Automatic reminders", text: "By email on every plan, and by SMS on paid plans and during the trial." },
    ],
    link: { label: "More about consent forms", to: "/use/consent-forms" },
  },
];

export const RUN_SECTION_ID = "run";
// TODO(marketing): placeholder
export const RUN_HEADING: string = "Run the studio";
// TODO(marketing): placeholder
export const RUN_SENTENCE: string = "The rest of the week is in the same place.";
// TODO(marketing): placeholders
export const RUN_ITEMS: ReadonlyArray<FeatureRow> = [
  { title: "Client profiles", text: "Tattoo history, notes and a body map for each client." },
  { title: "Waitlist", text: "When an appointment is cancelled, the next client who fits gets an email." },
  { title: "Reports", text: "Paid deposits month by month, and by artist." },
  { title: "Booth rent", text: "A record of what each artist owes. It never charges anyone." },
  { title: "Email campaigns", text: "Write to the clients who agreed to hear from you. On some plans." },
];

// The closing band's display line is marketing's own TRIAL_HIGHLIGHT (pricingCopy.ts).
// TODO(marketing): placeholder
export function featuresBandNote(days: number): string {
  return `${days} days free. We don't ask for a card, and we don't charge you.`;
}
// TODO(marketing): placeholder
export const FEATURES_FAQ_ACTION: string = "Read the FAQ";

/** What each picture shows, for people who can't see it. The pictures: public/images/features/README.md. */
// TODO(marketing): placeholders
export const FEATURE_PICTURES = {
  schedule:       "The week schedule in TattooOS: confirmed appointments on Tuesday, each with its artist and a paid deposit.",
  studioPage:     "A studio's public page in TattooOS, with its portfolio, opening hours and a Book an appointment button.",
  services:       "A studio's list of services. Each one shows its price, its length and its deposit.",
  appointment:    "A client's appointment: confirmed, with the deposit paid.",
  designApproval: "A client looking at version 2 of a design, with buttons to approve it or request changes.",
  consentForm:    "A consent form on a phone, with the agreement, the appointment and the client's typed signature.",
} as const;
