/**
 * The session lengths the server takes when no service sets one (BookingContentValidationRules.ValidDurations), in the
 * words every booking form uses.
 */
export const SESSION_LENGTH_OPTIONS: readonly { value: number; label: string }[] = [
  { value: 30,  label: "30 min — Touch-up" },
  { value: 45,  label: "45 min" },
  { value: 60,  label: "1 hour" },
  { value: 90,  label: "1.5 hours" },
  { value: 120, label: "2 hours" },
  { value: 180, label: "3 hours" },
  { value: 240, label: "4 hours" },
  { value: 300, label: "5 hours" },
  { value: 360, label: "6 hours" },
  { value: 480, label: "Full day (8 h)" },
];

export const DEFAULT_SESSION_LENGTH = 60;
