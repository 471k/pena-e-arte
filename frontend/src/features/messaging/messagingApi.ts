import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type {
  ConversationResponse,
  ChatMessageResponse,
  ConversationContactResponse,
} from "./messaging.types";

/** How many messages one request brings: the newest first, then the ones before them as the reader scrolls up. */
export const MESSAGE_PAGE_SIZE = 30;

/**
 * The loaded pages as one conversation, oldest message first. Page 0 is the newest 30, page 1 the 30 before them, and
 * each page is oldest first itself. Each id once: a message written between two requests moves every page by one.
 */
export function messagesInOrder(pages: ChatMessageResponse[][]): ChatMessageResponse[] {
  const seen = new Set<string>();
  return [...pages].reverse().flat().filter((m) => {
    if (seen.has(m.id)) return false;
    seen.add(m.id);
    return true;
  });
}

export const messagingApi = createApi({
  reducerPath: "messagingApi",
  baseQuery,
  tagTypes: ["Conversation", "Messages", "UnreadCount"],
  endpoints: (builder) => ({
    getConversations: builder.query<ConversationResponse[], void>({
      query: () => "conversations",
      providesTags: ["Conversation"],
    }),
    getContacts: builder.query<ConversationContactResponse[], void>({
      query: () => "conversations/contacts",
    }),
    getUnreadCount: builder.query<number, void>({
      query: () => "conversations/unread-count",
      providesTags: ["UnreadCount"],
    }),
    createConversation: builder.mutation<ConversationResponse, { recipientUserId: string }>({
      query: (body) => ({ url: "conversations", method: "POST", body }),
      invalidatesTags: ["Conversation"],
      // Into the list at once, so the person picked opens without a moment of "Choose a conversation".
      async onQueryStarted(_arg, { dispatch, queryFulfilled }): Promise<void> {
        try {
          const { data: created } = await queryFulfilled;
          dispatch(messagingApi.util.updateQueryData("getConversations", undefined, (list) => {
            if (!list.some((c) => c.id === created.id)) list.unshift(created);
          }));
        } catch {
          // The caller says that it failed.
        }
      },
    }),
    // Paged by RTK Query, not by the component: one cache entry holds every page the person has loaded, so a message
    // that arrives refetches them in order and each page starts where the newer one really begins now.
    getMessages: builder.infiniteQuery<ChatMessageResponse[], { conversationId: string }, string | null>({
      infiniteQueryOptions: {
        initialPageParam: null,
        // The first page holds the newest messages; each next one ends where the previous begins.
        getNextPageParam: (lastPage) => (lastPage.length >= MESSAGE_PAGE_SIZE ? lastPage[0].id : undefined),
      },
      query: ({ queryArg, pageParam }) =>
        `conversations/${queryArg.conversationId}/messages?take=${MESSAGE_PAGE_SIZE}${pageParam ? `&before=${pageParam}` : ""}`,
      providesTags: (_result, _err, arg) => [{ type: "Messages", id: arg.conversationId }],
    }),
    sendMessage: builder.mutation<
      ChatMessageResponse,
      { conversationId: string; body: string; appointmentId?: string }
    >({
      query: ({ conversationId, body, appointmentId }) => ({
        url: `conversations/${conversationId}/messages`,
        method: "POST",
        body: appointmentId ? { body, appointmentId } : { body },
      }),
      invalidatesTags: (_result, _err, arg) => [
        { type: "Messages", id: arg.conversationId }, "Conversation", "UnreadCount",
      ],
      // The server's answer takes the place of the bubble that said "Sending…"; without it the message would be gone
      // from the page until the refetch answers.
      async onQueryStarted({ conversationId }, { dispatch, queryFulfilled }): Promise<void> {
        try {
          const { data: sent } = await queryFulfilled;
          dispatch(messagingApi.util.updateQueryData("getMessages", { conversationId }, (cached) => {
            if (!cached.pages.flat().some((m) => m.id === sent.id)) cached.pages[0]?.push(sent);
          }));
        } catch {
          // The caller says that it failed.
        }
      },
    }),
    markConversationRead: builder.mutation<void, string>({
      query: (conversationId) => ({ url: `conversations/${conversationId}/read`, method: "POST" }),
      invalidatesTags: ["Conversation", "UnreadCount"],
    }),
  }),
});

export const {
  useGetConversationsQuery,
  useGetContactsQuery,
  useGetUnreadCountQuery,
  useCreateConversationMutation,
  useGetMessagesInfiniteQuery,
  useSendMessageMutation,
  useMarkConversationReadMutation,
} = messagingApi;
