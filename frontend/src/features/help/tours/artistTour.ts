import type { TourStep } from "@/shared/components/OnboardingTour";

export const artistTourSteps: TourStep[] = [
  {
    targetSelector: '[data-tour="artist-today-nav"]',
    title: "Start your day here",
    body: "Today shows the sessions assigned to you today, with the brief, the references and how much of each session's preparation the client has done.",
  },
  {
    targetSelector: '[data-tour="artist-schedule-nav"]',
    title: "Your schedule",
    body: "See your appointments for the week here, organized by day.",
  },
  {
    targetSelector: '[data-tour="artist-availability-link"]',
    title: "Your working hours and time off",
    body: "Set your weekly hours and book time off here. Before time off is added you see which booked sessions fall inside it; it never moves or cancels them.",
    route: "/schedule",
  },
  {
    targetSelector: '[data-tour="artist-clients-nav"]',
    title: "Your clients",
    body: "Find a client's profile and tattoo history here. Health details and forms show for clients assigned to you or who have a booking with you.",
  },
  {
    targetSelector: '[data-tour="artist-messages-nav"]',
    title: "Message a client or the studio owner",
    body: "Send a real-time message to a client you have an appointment with, or to the studio owner, right from here.",
  },
  {
    targetSelector: '[data-tour="artist-create-design-button"]',
    title: "Upload a design",
    body: "Start a new design project here to upload artwork for a client to review.",
    route: "/designs",
  },
  {
    targetSelector: '[data-tour="artist-notifications-bell"]',
    title: "Notifications",
    body: "New bookings, form submissions, and other alerts show up here.",
  },
  {
    targetSelector: '[data-tour="artist-waitlist-nav"]',
    title: "Waitlist",
    body: "See who's waiting for a slot near you — clients are notified automatically when one opens up.",
  },
  {
    targetSelector: '[data-tour="artist-earnings-nav"]',
    title: "Your earnings",
    body: "See your share of each payment under how your studio pays you (commission, booth rent, a flat fee or salaried), month by month, with what the client paid beside it. If your studio hasn't set it yet, the page says so instead of guessing.",
  },
  {
    targetSelector: '[data-tour="artist-conduct-reports-nav"]',
    title: "Reports about you",
    body: "If a client ever files a conduct report about you, you can read it here — their identity is never shown to you.",
  },
  {
    targetSelector: '[data-tour="artist-quick-search-nav"]',
    title: "Find anything fast",
    body: "Press Ctrl K (⌘K on a Mac) from anywhere, or choose Search here, to find a client, an upcoming appointment, a page or a help article.",
  },
  {
    targetSelector: '[data-tour="artist-help-button"]',
    title: "Need help?",
    body: "Open this any time for searchable guides and FAQ — or press Shift+? from anywhere.",
  },
];
