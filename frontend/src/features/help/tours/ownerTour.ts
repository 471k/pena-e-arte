import { settingsSectionHref } from "@/features/studios/settingsGroups";
import type { TourStep } from "@/shared/components/OnboardingTour";

// Exactly one of these two steps applies to a given owner: the "become an artist" call to action only renders
// for an owner without their own artist profile, and the Owner/Artist switch only for an owner with one.
const BECOME_ARTIST_CTA = '[data-tour="owner-become-artist-cta"]';
const ARTIST_MODE_SWITCH = '[data-tour="owner-artist-mode-switch"]';
const SOLO_PUBLISH_BANNER = '[data-tour="owner-solo-publish-banner"]';
const JOIN_INVITE_BELL = '[data-tour="owner-join-invite-bell"]';

/** What OwnerLayout knows about whether each conditional step's target will render. Every field is decided by
 * the same value that renders the target, so the tour and its targets can't disagree. */
export type OwnerTourFacts = {
  /** GET /artists/me found the owner's own artist profile: the Owner/Artist switch renders, the CTA doesn't. */
  hasArtistProfile: boolean;
  /** SoloStudioPublishBanner renders: a solo studio, not yet published, banner not dismissed this session. */
  showsPublishBanner: boolean;
  /** StudioJoinInviteBell renders: a solo studio's owner with at least one pending join invite. */
  hasJoinInvite: boolean;
};

/** The owner tour for what is known about this owner. Each conditional target depends on an async query, so
 * the tour leaves out a step that can't apply instead of polling for it. OnboardingTour's poll-then-skip can't
 * tell "not rendered yet" from "never will be": with a slow /artists/me it silently skipped the switch step
 * (owner-phone-navigation e2e, flaky since #415; reproduced 22 Nov by delaying /artists/me 5 s), and for the
 * common owner (not solo, no invite) the banner and bell steps each cost a 1 s wait before being skipped. */
export function getOwnerTourSteps(facts: OwnerTourFacts): TourStep[] {
  const notApplicable = new Set<string>([facts.hasArtistProfile ? BECOME_ARTIST_CTA : ARTIST_MODE_SWITCH]);
  if (!facts.showsPublishBanner) notApplicable.add(SOLO_PUBLISH_BANNER);
  if (!facts.hasJoinInvite) notApplicable.add(JOIN_INVITE_BELL);
  return ownerTourSteps.filter((step) => !notApplicable.has(step.targetSelector));
}

/** Every owner step, both artist-profile variants included. Use getOwnerTourSteps to show a tour. */
export const ownerTourSteps: TourStep[] = [
  {
    targetSelector: '[data-tour="owner-dashboard-nav"]',
    title: "Your dashboard",
    // OWNER-DASHBOARD 2.13: in the page's real order (four numbers, then setup, then today by artist, then "Needs you").
    body: "Starts with four numbers for today and this week, then anything left to set up, today by artist, what needs you and this week. The needle shows the time now.",
  },
  {
    targetSelector: '[data-tour="owner-add-artist-nav"]',
    title: "Add your artists",
    body: "Manage your studio's artists here, or add a new one. New artists start with your studio's opening hours, so clients can book them straight away.",
  },
  {
    targetSelector: '[data-tour="owner-messages-nav"]',
    title: "Message any artist or client",
    body: "Send a real-time message to any artist or client at your studio, right from here.",
  },
  {
    targetSelector: BECOME_ARTIST_CTA,
    title: "Also work as an artist?",
    body: "If you tattoo yourself, enable your own artist profile here — no second account needed.",
    route: "/artists",
  },
  {
    targetSelector: ARTIST_MODE_SWITCH,
    title: "Switch between Owner and Artist",
    body: "Once your own artist profile is enabled, jump between your Owner dashboard and your Artist profile from here anytime.",
    // In the header from sm up; on a phone the same switch sits at the top of the menu.
    inNavDrawerBelowSm: true,
  },
  {
    targetSelector: SOLO_PUBLISH_BANNER,
    title: "Get discoverable",
    body: "Add a real city and location in Studio Settings to appear on the Studio Map and in Discover. Only shown for a solo studio that hasn't published yet.",
    route: "/artists",
  },
  {
    targetSelector: JOIN_INVITE_BELL,
    title: "Studio join invites",
    body: "If another studio invites you to join them as an artist, it shows up here. Only appears when you have a pending invite.",
  },
  {
    targetSelector: '[data-tour="owner-services-nav"]',
    title: "Build your service catalog",
    body: "Add bookable services like \"New Tattoo Session\" or \"Touch-Up\" — clients pick one when booking, and each drives its own duration and, optionally, its own deposit.",
  },
  {
    targetSelector: '[data-tour="owner-deposit-rules-nav"]',
    title: "Set up deposit rules",
    body: "Deposit rules decide how much clients pay upfront to secure a booking.",
  },
  {
    targetSelector: '[data-tour="owner-waitlist-nav"]',
    title: "Waitlist",
    body: "See everyone waiting for a slot — clients are notified automatically, in order, when one opens up.",
  },
  {
    targetSelector: '[data-tour="owner-studio-profile-nav"]',
    title: "Your studio profile",
    body: "Studio Settings is grouped by job: Business details, Public page, Hours and closures, Payments and artist pay, Online booking, Notifications, Integrations, Referral programme and Recent activity. Click a group's name to open it.",
  },
  {
    targetSelector: '[data-tour="owner-studio-hours-card"]',
    title: "Set your hours",
    body: "Set your weekly opening hours — clients can only book within these hours, regardless of any individual artist's own working hours. A default Mon–Fri, 9am–6pm schedule is applied automatically; adjust it here anytime. Clients see them on your page once you keep or save them.",
    // Studio Settings is grouped (E05c): the link opens the group that holds this card.
    route: settingsSectionHref("hours"),
  },
  {
    targetSelector: '[data-tour="owner-studio-currency-card"]',
    title: "Your currency",
    body: "Prices and payments use this currency. Set it before your first payment — it locks after that.",
    // Studio Settings is grouped (E05c): the link opens the group that holds this card.
    route: settingsSectionHref("money"),
  },
  {
    targetSelector: '[data-tour="owner-studio-pay-model-card"]',
    title: "How artists get paid",
    body: "Choose commission, booth rent, a flat fee per session or salaried, so each artist's My Earnings shows their real share. It starts as commission with no rate until you set one.",
    // Studio Settings is grouped (E05c): the link opens the group that holds this card.
    route: settingsSectionHref("money"),
  },
  {
    targetSelector: '[data-tour="owner-pok-card"]',
    title: "Take card deposits with POK",
    body: "Connect your studio's own POK merchant account to let clients pay deposits by card. Copy the key ID, key secret and merchant ID from POK Business → API Keys — we check them with POK before saving. Without it, clients pay deposits in cash.",
    // Studio Settings is grouped (E05c): the link opens the group that holds this card.
    route: settingsSectionHref("money"),
  },
  {
    targetSelector: '[data-tour="owner-billing-nav"]',
    title: "Billing & subscription",
    body: "Check your trial status, plan usage, and manage your subscription here. Before your first payment, add your business details for the tax invoice here too.",
  },
  {
    targetSelector: '[data-tour="owner-reports-nav"]',
    title: "Revenue reports",
    body: "See your monthly revenue trend and a breakdown by artist here.",
  },
  {
    targetSelector: '[data-tour="owner-conduct-reports-nav"]',
    // OWNER-DASHBOARD D4: "Client conduct" in Manage studio (the step opens the group, as it does for Billing).
    title: "Client conduct",
    body: "If a client ever reports a serious issue with your studio or an artist, it lands here, under Manage studio.",
  },
  {
    targetSelector: '[data-tour="owner-quick-search-nav"]',
    title: "Find anything fast",
    body: "Press Ctrl K (⌘K on a Mac) from anywhere, or choose Search here, to find a client, an upcoming appointment, a page or a help article.",
  },
  {
    targetSelector: '[data-tour="owner-help-button"]',
    title: "Need help?",
    body: "Open this any time for searchable guides and FAQ — or press Shift+? from anywhere.",
  },
];
