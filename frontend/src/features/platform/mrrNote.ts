/**
 * Shown on the admin dashboard's MRR card, always (7 Dec 2026). MRR is computed in the platform currency only
 * (MrrRules.PlatformCurrency = "eur" on the server): a subscription billed in lek is left out of the figure, so a
 * platform whose studios all pay in lek reads 0. Until MRR in lek is built, the card says so instead of showing an
 * unexplained zero. The same sentence is in Help ("admin-dashboard") and the manual; change all three together.
 */
export const MRR_EUR_ONLY_NOTE = "MRR counts EUR subscriptions only for now; lek subscriptions aren't included.";
