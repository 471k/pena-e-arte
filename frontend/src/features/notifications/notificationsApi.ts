import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type {
  NotificationLogResponse,
  NotificationPreferenceItem,
  NotificationPreferencesResponse,
  NotificationsFilter,
  UnreadNotificationCountResponse,
} from "./notification.types";

export const notificationsApi = createApi({
  reducerPath: "notificationsApi",
  baseQuery,
  tagTypes: ["NotificationLog", "NotificationPreferences", "NotificationUnreadCount"],
  endpoints: (builder) => ({
    // RT3: the bell's badge. The server counts the caller's own rows created since they last opened their
    // notifications; a realtime push (and the catch-up after a reconnect) invalidates this tag.
    getUnreadNotificationCount: builder.query<UnreadNotificationCountResponse, void>({
      query: () => "notifications/unread-count",
      providesTags: ["NotificationUnreadCount"],
    }),
    // Opening the bell's panel or the full list: everything up to now counts as seen. The badge clears at once
    // (optimistic) and then reads the server again.
    markNotificationsSeen: builder.mutation<void, void>({
      query: () => ({ url: "notifications/seen", method: "POST" }),
      async onQueryStarted(_arg, { dispatch, queryFulfilled }) {
        const patch = dispatch(
          notificationsApi.util.updateQueryData("getUnreadNotificationCount", undefined, (draft) => {
            draft.count = 0;
          }),
        );
        try {
          await queryFulfilled;
        } catch {
          patch.undo();
        }
      },
      invalidatesTags: ["NotificationUnreadCount"],
    }),
    getNotifications: builder.query<NotificationLogResponse[], NotificationsFilter>({
      query: ({ recipientId, channel, from, to } = {}) => {
        const params = new URLSearchParams();
        if (recipientId) params.set("recipientId", recipientId);
        if (channel)     params.set("channel",     channel);
        if (from)        params.set("from",        from);
        if (to)          params.set("to",          to);
        const qs = params.toString();
        return qs ? `notifications?${qs}` : "notifications";
      },
      providesTags: ["NotificationLog"],
    }),
    getNotificationPreferences: builder.query<NotificationPreferencesResponse, void>({
      query: () => "notifications/preferences",
      providesTags: ["NotificationPreferences"],
    }),
    updateNotificationPreferences: builder.mutation<void, NotificationPreferenceItem[]>({
      query: (preferences) => ({
        url:    "notifications/preferences",
        method: "PUT",
        body:   { preferences },
      }),
      invalidatesTags: ["NotificationPreferences"],
    }),
  }),
});

export const {
  useGetUnreadNotificationCountQuery,
  useMarkNotificationsSeenMutation,
  useGetNotificationsQuery,
  useGetNotificationPreferencesQuery,
  useUpdateNotificationPreferencesMutation,
} = notificationsApi;
