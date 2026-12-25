import { configureStore, combineReducers } from "@reduxjs/toolkit";
import { setupListeners } from "@reduxjs/toolkit/query";
import type { UnknownAction } from "@reduxjs/toolkit";
import { authApi } from "@/features/auth/authApi";
import authReducer, { logout, setCredentials } from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { clientsApi } from "@/features/clients/clientsApi";
import { designsApi } from "@/features/designs/designsApi";
import { filesApi } from "@/shared/api/filesApi";
import { billingApi } from "@/features/billing/billingApi";
import { intakeFormsApi } from "@/features/forms/intakeFormsApi";
import { consentFormsApi } from "@/features/forms/consentFormsApi";
import { depositRulesApi } from "@/features/deposit-rules/depositRulesApi";
import { servicesApi } from "@/features/services/servicesApi";
import { savedPaymentMethodsApi } from "@/features/saved-payment-methods/savedPaymentMethodsApi";
import { promoCodesApi } from "@/features/promo-codes/promoCodesApi";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { publicApi }          from "@/features/public/publicApi";
import { savedImagesApi }     from "@/features/public/savedImagesApi";
import { contactApi }         from "@/features/public/contactApi";
import { platformApi } from "@/features/platform/platformApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { reviewsApi } from "@/features/reviews/reviewsApi";
import { helpApi } from "@/features/help/helpApi";
import { supportApi } from "@/features/support/supportApi";
import { policyNoticeApi } from "@/features/policy-notice/policyNoticeApi";
import supportChatReducer from "@/features/support/supportChatSlice";
import { letGoOfChatPictures } from "@/features/support/letGoOfChatPictures";
import { searchApi } from "@/features/search/searchApi";
import { onboardingApi } from "@/features/help/onboardingApi";
import { reportsApi } from "@/features/reports/reportsApi";
import { socialApi } from "@/features/social/socialApi";
import { conductReportsApi } from "@/features/conduct-reports/conductReportsApi";
import { messagingApi } from "@/features/messaging/messagingApi";
import outboxReducer from "@/features/messaging/outboxSlice";
import { waitlistApi } from "@/features/waitlist/waitlistApi";
import { boothRentApi } from "@/features/booth-rent/boothRentApi";
import { giftCardsApi } from "@/features/gift-cards/giftCardsApi";
import { packagesApi } from "@/features/session-packages/packagesApi";
import { clientReferralsApi } from "@/features/client-referrals/clientReferralsApi";
import { campaignsApi } from "@/features/campaigns/campaignsApi";
import { marketingApi } from "@/features/public/marketingApi";
import { appVersionApi } from "@/features/app-version/appVersionApi";
import appVersionReducer from "@/features/app-version/appVersionSlice";
import { refetchOnConfirmedEmail } from "./refetchOnConfirmedEmail";

const appReducer = combineReducers({
  auth:          authReducer,
  ui:            uiReducer,
  notifications: notificationsReducer,
  appVersion:    appVersionReducer,
  outbox:        outboxReducer,
  supportChat:   supportChatReducer,
  [authApi.reducerPath]:           authApi.reducer,
  [studiosApi.reducerPath]:        studiosApi.reducer,
  [appointmentsApi.reducerPath]:   appointmentsApi.reducer,
  [artistsApi.reducerPath]:        artistsApi.reducer,
  [clientsApi.reducerPath]:        clientsApi.reducer,
  [designsApi.reducerPath]:        designsApi.reducer,
  [filesApi.reducerPath]:          filesApi.reducer,
  [billingApi.reducerPath]:        billingApi.reducer,
  [intakeFormsApi.reducerPath]:    intakeFormsApi.reducer,
  [consentFormsApi.reducerPath]:   consentFormsApi.reducer,
  [depositRulesApi.reducerPath]:   depositRulesApi.reducer,
  [servicesApi.reducerPath]:       servicesApi.reducer,
  [savedPaymentMethodsApi.reducerPath]: savedPaymentMethodsApi.reducer,
  [promoCodesApi.reducerPath]:     promoCodesApi.reducer,
  [notificationsApi.reducerPath]:  notificationsApi.reducer,
  [remindersApi.reducerPath]:      remindersApi.reducer,
  [paymentsApi.reducerPath]:       paymentsApi.reducer,
  [publicApi.reducerPath]:         publicApi.reducer,
  [savedImagesApi.reducerPath]:    savedImagesApi.reducer,
  [contactApi.reducerPath]:        contactApi.reducer,
  [platformApi.reducerPath]:       platformApi.reducer,
  [feedbackApi.reducerPath]:       feedbackApi.reducer,
  [reviewsApi.reducerPath]:        reviewsApi.reducer,
  [helpApi.reducerPath]:           helpApi.reducer,
  [supportApi.reducerPath]:        supportApi.reducer,
  [policyNoticeApi.reducerPath]:   policyNoticeApi.reducer,
  [searchApi.reducerPath]:         searchApi.reducer,
  [onboardingApi.reducerPath]:     onboardingApi.reducer,
  [reportsApi.reducerPath]:        reportsApi.reducer,
  [socialApi.reducerPath]:         socialApi.reducer,
  [conductReportsApi.reducerPath]: conductReportsApi.reducer,
  [messagingApi.reducerPath]:      messagingApi.reducer,
  [waitlistApi.reducerPath]:       waitlistApi.reducer,
  [boothRentApi.reducerPath]:      boothRentApi.reducer,
  [giftCardsApi.reducerPath]:      giftCardsApi.reducer,
  [packagesApi.reducerPath]:       packagesApi.reducer,
  [clientReferralsApi.reducerPath]: clientReferralsApi.reducer,
  [campaignsApi.reducerPath]:      campaignsApi.reducer,
  [marketingApi.reducerPath]:      marketingApi.reducer,
  [appVersionApi.reducerPath]:     appVersionApi.reducer,
});

type AppState = ReturnType<typeof appReducer>;

// Which version of the app is live has nothing to do with who is signed in, so the two version slices are
// carried over both wipes below (sign-out, studio switch). It is not only tidiness: AppUpdateBar is mounted
// above the router and never remounts, and RTK Query stops polling a query whose cache entry has been wiped
// from under it (it only starts again when the component subscribes anew). Wiping these would switch the
// new-version check off for the rest of the tab's life after the first sign-out, and drop a bar already shown.
function keepAppVersion(fresh: AppState, previous: AppState | undefined): AppState {
  if (!previous) return fresh;
  return { ...fresh, appVersion: previous.appVersion, appVersionApi: previous.appVersionApi };
}

// Passing undefined to every slice on logout resets all RTK Query caches,
// preventing stale data from one user's session leaking into the next.
function rootReducer(state: AppState | undefined, action: UnknownAction): AppState {
  if (action.type === logout.type) {
    return keepAppVersion(appReducer(undefined, action), state);
  }

  const prevTenantId = state?.auth.tenantId;
  const nextState     = appReducer(state, action);

  // A multi-studio client can switch their active studio (or log into a
  // different account) without a full page reload. None of the tenant-scoped
  // RTK Query cache keys include tenantId, so every cached response (artists,
  // clients, deposit rules, etc.) is now stale for the new tenant — reset
  // everything except auth/ui/notifications and publicApi (public data is
  // cache-keyed by slug already, not tenant-scoped — resetting it mid-switch
  // just forces a refetch loop against the in-flight studio lookup).
  // Deliberately NOT gated on prevTenantId being truthy: a studio-less client
  // (registered with no studio) can fetch tenant-scoped data against a null
  // tenant BEFORE ever switching (e.g. visiting /book directly), caching an
  // empty/wrong result under a tenant-agnostic cache key — that must also be
  // invalidated the moment they gain their first real tenantId.
  if (
    action.type === setCredentials.type &&
    nextState.auth.tenantId &&
    prevTenantId !== nextState.auth.tenantId
  ) {
    const freshState = appReducer(undefined, action);
    return keepAppVersion({
      ...freshState,
      auth:          nextState.auth,
      ui:            nextState.ui,
      notifications: nextState.notifications,
      publicApi:     nextState.publicApi,
      // The same person at another studio still has the message they couldn't send; somebody else never sees it.
      outbox:        nextState.auth.user?.id === state?.auth.user?.id ? nextState.outbox : freshState.outbox,
    }, nextState);
  }

  return nextState;
}

export const store = configureStore({
  reducer: rootReducer,
  middleware: (getDefault) =>
    getDefault().concat(
      authApi.middleware,
      studiosApi.middleware,
      appointmentsApi.middleware,
      artistsApi.middleware,
      clientsApi.middleware,
      designsApi.middleware,
      filesApi.middleware,
      billingApi.middleware,
      intakeFormsApi.middleware,
      consentFormsApi.middleware,
      depositRulesApi.middleware,
      servicesApi.middleware,
      savedPaymentMethodsApi.middleware,
      promoCodesApi.middleware,
      notificationsApi.middleware,
      remindersApi.middleware,
      paymentsApi.middleware,
      publicApi.middleware,
      savedImagesApi.middleware,
      contactApi.middleware,
      platformApi.middleware,
      feedbackApi.middleware,
      reviewsApi.middleware,
      helpApi.middleware,
      supportApi.middleware,
      policyNoticeApi.middleware,
      searchApi.middleware,
      onboardingApi.middleware,
      reportsApi.middleware,
      socialApi.middleware,
      waitlistApi.middleware,
      boothRentApi.middleware,
      giftCardsApi.middleware,
      packagesApi.middleware,
      conductReportsApi.middleware,
      messagingApi.middleware,
      clientReferralsApi.middleware,
      campaignsApi.middleware,
      marketingApi.middleware,
      appVersionApi.middleware,
      refetchOnConfirmedEmail,
      letGoOfChatPictures,
    ),
});

// Lets a query that asks for it refetch when the window regains focus or the network comes back
// (`refetchOnFocus` / `refetchOnReconnect`), and lets a poll pause while the tab is hidden
// (`skipPollingIfUnfocused`). Both are off by default in every api slice here, so this changes nothing for
// a query that does not opt in; the new-version check (features/app-version) is the first that does.
setupListeners(store.dispatch);

export type RootState = ReturnType<typeof store.getState>;
export type AppDispatch = typeof store.dispatch;
