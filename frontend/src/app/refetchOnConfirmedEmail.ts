import type { Middleware, UnknownAction } from "@reduxjs/toolkit";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { authApi } from "@/features/auth/authApi";
import { setCredentials } from "@/features/auth/authSlice";
import { clientReferralsApi } from "@/features/client-referrals/clientReferralsApi";
import { clientsApi } from "@/features/clients/clientsApi";
import { designsApi } from "@/features/designs/designsApi";
import { consentFormsApi } from "@/features/forms/consentFormsApi";
import { intakeFormsApi } from "@/features/forms/intakeFormsApi";
import { messagingApi } from "@/features/messaging/messagingApi";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { savedPaymentMethodsApi } from "@/features/saved-payment-methods/savedPaymentMethodsApi";
import { packagesApi } from "@/features/session-packages/packagesApi";
import { waitlistApi } from "@/features/waitlist/waitlistApi";
import type { User } from "@/shared/types/roles";

/** What a studio may already keep for this person, and the requests sent to their address. */
const heldBack = (): UnknownAction[] => [
  appointmentsApi.util.invalidateTags(["Appointment"]),
  authApi.util.invalidateTags(["MyStudios", "JoinInvites"]),
  clientReferralsApi.util.invalidateTags(["ClientReferralCode", "ClientReferralReward"]),
  clientsApi.util.invalidateTags(["Client", "ClientProfile", "TattooRecord"]),
  consentFormsApi.util.invalidateTags(["ConsentForm"]),
  designsApi.util.invalidateTags(["Design"]),
  intakeFormsApi.util.invalidateTags(["IntakeForm"]),
  messagingApi.util.invalidateTags(["Conversation", "UnreadCount"]),
  notificationsApi.util.invalidateTags(["NotificationLog", "NotificationUnreadCount"]),
  packagesApi.util.invalidateTags(["PackagePurchase"]),
  paymentsApi.util.invalidateTags(["Payment"]),
  savedPaymentMethodsApi.util.invalidateTags(["SavedPaymentMethod"]),
  waitlistApi.util.invalidateTags(["WaitlistEntry"]),
];

const userOf = (state: unknown): User | null => (state as { auth: { user: User | null } }).auth.user;

/**
 * A studio's own record joins the account when the email is confirmed, so everything read before that is out of date the
 * moment the session says so, whichever renewal brought it. Only those tags, not every cache as on a studio switch: the
 * person may be in the middle of a form.
 */
export const refetchOnConfirmedEmail: Middleware = (api) => (next) => (action) => {
  if (!setCredentials.match(action)) return next(action);

  const before = userOf(api.getState());
  const result = next(action);
  const after = userOf(api.getState());
  if (before?.emailVerified === false && after?.emailVerified === true && before.id === after.id) {
    for (const refetch of heldBack()) api.dispatch(refetch);
  }
  return result;
};
