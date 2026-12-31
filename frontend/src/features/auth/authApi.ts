import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type { RegisterStudioRequest, StudioResponse } from "@/features/studios/studiosApi";

interface LoginRequest {
  email:    string;
  password: string;
}

export interface AuthResponse {
  accessToken:  string;
  refreshToken: string;
  tokenType:    string;
}

/** AUTH-SECOND-STEP: the first step was right, and this account asks for a code. No tokens yet. */
export interface SecondStepAnswer {
  secondStep: { ticket: string; expiresInSeconds: number };
}

export type SignInAnswer = AuthResponse | SecondStepAnswer;

export function needsSecondStep(answer: SignInAnswer): answer is SecondStepAnswer {
  return "secondStep" in answer;
}

/** For signing in right after signing up: a new account never has a second step. */
export function tokensOf(answer: SignInAnswer): AuthResponse {
  if (needsSecondStep(answer)) throw new Error("This account asks for a code. Sign in on the sign-in page.");
  return answer;
}

interface SecondStepRequest {
  ticket:         string;
  code:           string;
  isRecoveryCode: boolean;
}

/** The password, or a new sign-in with the provider for an account without one. */
export type IdentityProof = { password: string } | { provider: "google" | "apple"; idToken: string };

export interface TwoStepStatus {
  isOffered:         boolean;
  on:                boolean;
  since:             string | null;
  recoveryCodesLeft: number;
  canTurnOff:        boolean;
  hasPassword:       boolean;
  /** This account can't work without it. */
  isRequired:        boolean;
}

/** What an authenticator app needs: as a picture (a data address), and as text in groups of four. */
export interface TwoStepSetup {
  qrCode: string;
  key:    string;
}

interface BeginTwoStepRequest {
  proof:           IdentityProof;
  code?:           string;
  isRecoveryCode?: boolean;
}

interface ChangeTwoStepRequest {
  proof:          IdentityProof;
  code:           string;
  isRecoveryCode: boolean;
}

interface RecoveryCodesAnswer {
  codes: string[];
}

interface RegisterUserRequest {
  email:      string;
  password:   string;
  role:       string;
  studioId?:  string;
  firstName?: string;
}

export interface RegisterSoloArtistRequest {
  email:     string;
  password:  string;
  firstName: string;
  lastName:  string;
  countryCode?: string;
  currency?:    string;
  /** IANA zone id; omitted lets the server keep its default. */
  timezone?:    string;
}

/** Studio sign-up in one request: the studio, and a password or a provider with its ID token (never both). */
export interface RegisterStudioOwnerRequest {
  studio:         RegisterStudioRequest;
  password?:      string;
  oAuthProvider?: "google" | "apple";
  oAuthIdToken?:  string;
}

interface OAuthLoginRequest {
  provider: string;
  idToken:  string;
}

/** A client account from Google or Apple. Owners and artists have sign-ups of their own. */
interface RegisterOAuthUserRequest {
  provider:  "google" | "apple";
  idToken:   string;
  role:      "client";
  studioId?: string;
}

interface ResetPasswordRequest {
  email:       string;
  token:       string;
  newPassword: string;
}

interface RefreshTokenRequest {
  refreshToken: string;
}

interface ChangePasswordRequest {
  currentPassword: string;
  newPassword:     string;
}

interface RequestChangeEmailRequest {
  currentPassword: string;
  newEmail:        string;
}

interface SwitchStudioRequest {
  studioId: string;
}

export interface SwitchStudioResponse {
  accessToken:    string;
  refreshToken:   string;
  isNewMembership: boolean;
  tokenType:      string;
}

export interface MyStudioResponse {
  studioId:       string;
  name:           string;
  slug:           string;
  city:           string;
  coverImageUrl:  string | null;
  isStudioActive: boolean;
}

export interface LeaveStudioResponse {
  isLeavingActiveTenant: boolean;
}

export interface ClientNotificationPreferenceItem {
  type:      string;
  channel:   "Email" | "Sms";
  isEnabled: boolean;
}

export interface ClientNotificationPreferencesResponse {
  preferences: ClientNotificationPreferenceItem[];
  /** OPT3: the studio's news and offers switch (the same opt-out the email link sets). Null when the caller has no
   *  client record at this studio (an owner or artist who is also a member). */
  campaignEmails?: boolean | null;
}

export interface MyStudioJoinInviteResponse {
  id:         string;
  studioId:   string;
  studioName: string;
  studioSlug: string;
  studioCity: string;
  expiresAt:  string;
}

/** PB3: one signed-in device of the current user. Device and times only: the server sends no address. */
export interface UserSessionResponse {
  id:           string;
  /** Browser and system, for example "Chrome on Windows". */
  device:       string;
  signedInAt:   string;
  lastActiveAt: string;
  /** The device this request came from. */
  current:      boolean;
}

export const authApi = createApi({
  reducerPath: "authApi",
  baseQuery,
  tagTypes: ["MyStudios", "ClientStudioNotificationPreferences", "JoinInvites", "Sessions", "TwoStep"],
  endpoints: (builder) => ({
    login: builder.mutation<SignInAnswer, LoginRequest>({
      query: (body) => ({ url: "auth/login", method: "POST", body }),
    }),
    finishSecondStep: builder.mutation<AuthResponse, SecondStepRequest>({
      query: (body) => ({ url: "auth/second-step", method: "POST", body }),
    }),
    registerUser: builder.mutation<void, RegisterUserRequest>({
      query: (body) => ({ url: "auth/register", method: "POST", body }),
    }),
    registerSoloArtist: builder.mutation<void, RegisterSoloArtistRequest>({
      query: (body) => ({ url: "auth/register/solo-artist", method: "POST", body }),
    }),
    registerStudioOwner: builder.mutation<StudioResponse, RegisterStudioOwnerRequest>({
      query: (body) => ({ url: "auth/register/studio-owner", method: "POST", body }),
    }),
    oauthLogin: builder.mutation<SignInAnswer, OAuthLoginRequest>({
      query: (body) => ({ url: "auth/oauth/login", method: "POST", body }),
    }),
    registerOAuthUser: builder.mutation<void, RegisterOAuthUserRequest>({
      query: (body) => ({ url: "auth/oauth/register", method: "POST", body }),
    }),
    requestPasswordReset: builder.mutation<{ message: string }, string>({
      query: (email) => ({ url: "auth/forgot-password", method: "POST", body: { email } }),
    }),
    resetPassword: builder.mutation<void, ResetPasswordRequest>({
      query: (body) => ({ url: "auth/reset-password", method: "POST", body }),
    }),
    refreshToken: builder.mutation<AuthResponse, RefreshTokenRequest>({
      query: (body) => ({ url: "auth/refresh", method: "POST", body }),
    }),
    changePassword: builder.mutation<void, ChangePasswordRequest>({
      query: (body) => ({ url: "auth/change-password", method: "PATCH", body }),
      // Changing the password signs every other device out.
      invalidatesTags: ["Sessions"],
    }),
    // AUTH-SECOND-STEP: one's own two-step sign-in. Never served from an old cache either.
    getTwoStepStatus: builder.query<TwoStepStatus, void>({
      query: () => "auth/two-step",
      providesTags: ["TwoStep"],
      keepUnusedDataFor: 0,
    }),
    beginTwoStep: builder.mutation<TwoStepSetup, BeginTwoStepRequest>({
      query: (body) => ({ url: "auth/two-step/setup", method: "POST", body }),
    }),
    confirmTwoStep: builder.mutation<RecoveryCodesAnswer, { code: string }>({
      query: (body) => ({ url: "auth/two-step/confirm", method: "POST", body }),
      // It signs every other device out.
      invalidatesTags: ["TwoStep", "Sessions"],
    }),
    turnOffTwoStep: builder.mutation<void, ChangeTwoStepRequest>({
      query: (body) => ({ url: "auth/two-step/turn-off", method: "POST", body }),
      invalidatesTags: ["TwoStep"],
    }),
    renewRecoveryCodes: builder.mutation<RecoveryCodesAnswer, ChangeTwoStepRequest>({
      query: (body) => ({ url: "auth/two-step/recovery-codes", method: "POST", body }),
      invalidatesTags: ["TwoStep"],
    }),
    // PB3: signed-in devices. Never served from an old cache: the list is about what is true right now.
    getMySessions: builder.query<UserSessionResponse[], void>({
      query: () => "auth/sessions",
      providesTags: ["Sessions"],
      keepUnusedDataFor: 0,
    }),
    revokeMySession: builder.mutation<void, string>({
      query: (id) => ({ url: `auth/sessions/${id}`, method: "DELETE" }),
      invalidatesTags: ["Sessions"],
    }),
    revokeOtherSessions: builder.mutation<{ signedOut: number }, void>({
      query: () => ({ url: "auth/sessions/revoke-others", method: "POST" }),
      invalidatesTags: ["Sessions"],
    }),
    requestChangeEmail: builder.mutation<void, RequestChangeEmailRequest>({
      query: (body) => ({ url: "auth/change-email", method: "POST", body }),
    }),
    resendVerificationEmail: builder.mutation<void, void>({
      query: () => ({ url: "auth/resend-verification", method: "POST" }),
    }),
    switchStudio: builder.mutation<SwitchStudioResponse, SwitchStudioRequest>({
      query: (body) => ({ url: "auth/switch-studio", method: "POST", body }),
      invalidatesTags: ["MyStudios"],
    }),
    getMyStudios: builder.query<MyStudioResponse[], void>({
      query: () => "auth/my-studios",
      providesTags: ["MyStudios"],
    }),
    leaveStudio: builder.mutation<LeaveStudioResponse, { studioId: string }>({
      query: ({ studioId }) => ({
        url:    `auth/my-studios/${studioId}`,
        method: "DELETE",
      }),
      invalidatesTags: ["MyStudios"],
    }),
    getClientStudioNotificationPreferences: builder.query<
      ClientNotificationPreferencesResponse,
      { studioId: string }
    >({
      query: ({ studioId }) => `auth/my-studios/${studioId}/notification-preferences`,
      providesTags: (_result, _err, { studioId }) => [
        { type: "ClientStudioNotificationPreferences", id: studioId },
      ],
    }),
    updateClientStudioNotificationPreferences: builder.mutation<
      void,
      { studioId: string; preferences: ClientNotificationPreferenceItem[]; campaignEmails?: boolean }
    >({
      query: ({ studioId, preferences, campaignEmails }) => ({
        url:    `auth/my-studios/${studioId}/notification-preferences`,
        method: "PUT",
        body:   { preferences, campaignEmails },
      }),
      invalidatesTags: (_result, _err, { studioId }) => [
        { type: "ClientStudioNotificationPreferences", id: studioId },
      ],
    }),
    getMyJoinInvites: builder.query<MyStudioJoinInviteResponse[], void>({
      query: () => "auth/join-invites",
      providesTags: ["JoinInvites"],
    }),
    acceptJoinInvite: builder.mutation<AuthResponse, { inviteId: string }>({
      query: ({ inviteId }) => ({ url: `auth/join-invites/${inviteId}/accept`, method: "POST" }),
      invalidatesTags: ["JoinInvites"],
    }),
    declineJoinInvite: builder.mutation<void, { inviteId: string }>({
      query: ({ inviteId }) => ({ url: `auth/join-invites/${inviteId}/decline`, method: "POST" }),
      invalidatesTags: ["JoinInvites"],
    }),
  }),
});

export const {
  useLoginMutation,
  useFinishSecondStepMutation,
  useGetTwoStepStatusQuery,
  useBeginTwoStepMutation,
  useConfirmTwoStepMutation,
  useTurnOffTwoStepMutation,
  useRenewRecoveryCodesMutation,
  useRegisterUserMutation,
  useRegisterSoloArtistMutation,
  useRegisterStudioOwnerMutation,
  useOauthLoginMutation,
  useRegisterOAuthUserMutation,
  useRequestPasswordResetMutation,
  useResetPasswordMutation,
  useRefreshTokenMutation,
  useChangePasswordMutation,
  useGetMySessionsQuery,
  useRevokeMySessionMutation,
  useRevokeOtherSessionsMutation,
  useRequestChangeEmailMutation,
  useResendVerificationEmailMutation,
  useSwitchStudioMutation,
  useGetMyStudiosQuery,
  useLeaveStudioMutation,
  useGetClientStudioNotificationPreferencesQuery,
  useUpdateClientStudioNotificationPreferencesMutation,
  useGetMyJoinInvitesQuery,
  useAcceptJoinInviteMutation,
  useDeclineJoinInviteMutation,
} = authApi;
