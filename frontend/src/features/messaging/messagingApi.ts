import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type {
  ConversationResponse,
  ChatMessageResponse,
  ConversationClient,
  ConversationContactResponse,
  MessageSearchResult,
  SavedReply,
} from "./messaging.types";

/** How many messages one request brings: the newest first, then the ones before them as the reader scrolls up. */
export const MESSAGE_PAGE_SIZE = 30;

/** With an id of our own, sending twice is safe, so a request that hangs is given up and can be tried again. */
const SEND_TIMEOUT_MS = 20_000;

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

export interface PhotoToSend {
  url:    string;
  width:  number;
  height: number;
}

type SavedReplyText = Pick<SavedReply, "title" | "body">;

/** The list shows a mark before the server has answered; the caller takes it back when the answer is no. */
const withMarks = (id: string, marks: Pick<ConversationResponse, "isMarkedUnread" | "isClosed">) =>
  (list: ConversationResponse[]): void => {
    const conversation = list.find((c) => c.id === id);
    if (conversation) Object.assign(conversation, marks);
  };

export const messagingApi = createApi({
  reducerPath: "messagingApi",
  baseQuery,
  tagTypes: ["Conversation", "Messages", "UnreadCount", "SavedReply"],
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
    getMessagingSettings: builder.query<{ photosEnabled: boolean }, void>({
      query: () => "conversations/settings",
    }),
    getPhotoUploadUrl: builder.mutation<
      { uploadUrl: string; publicUrl: string },
      { conversationId: string; contentType: string; sizeBytes: number }
    >({
      query: ({ conversationId, ...body }) => ({ url: `conversations/${conversationId}/photos/upload-url`, method: "POST", body }),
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
    // A POST that changes nothing: a server's log keeps addresses, and what somebody looks for is theirs.
    searchMessages: builder.query<MessageSearchResult[], { q: string }>({
      query: (body) => ({ url: "conversations/search", method: "POST", body }),
      providesTags: ["Conversation"],
    }),
    sendMessage: builder.mutation<
      ChatMessageResponse,
      { conversationId: string; body: string; appointmentId?: string; clientMessageId?: string; photos?: PhotoToSend[] }
    >({
      query: ({ conversationId, body, appointmentId, clientMessageId, photos }) => ({
        url: `conversations/${conversationId}/messages`,
        method: "POST",
        body: {
          body, ...(appointmentId && { appointmentId }), ...(clientMessageId && { clientMessageId }), ...(photos?.length && { photos }),
        },
        ...(clientMessageId && { timeout: SEND_TIMEOUT_MS }),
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
    getConversationClient: builder.query<ConversationClient, string>({
      query: (conversationId) => `conversations/${conversationId}/client`,
    }),
    getSavedReplies: builder.query<SavedReply[], void>({
      query: () => "saved-replies",
      providesTags: ["SavedReply"],
    }),
    createSavedReply: builder.mutation<SavedReply, SavedReplyText>({
      query: (body) => ({ url: "saved-replies", method: "POST", body }),
      invalidatesTags: ["SavedReply"],
    }),
    updateSavedReply: builder.mutation<SavedReply, SavedReplyText & { id: string }>({
      query: ({ id, ...body }) => ({ url: `saved-replies/${id}`, method: "PUT", body }),
      invalidatesTags: ["SavedReply"],
    }),
    deleteSavedReply: builder.mutation<void, string>({
      query: (id) => ({ url: `saved-replies/${id}`, method: "DELETE" }),
      invalidatesTags: ["SavedReply"],
    }),
    markConversationRead: builder.mutation<void, string>({
      query: (conversationId) => ({ url: `conversations/${conversationId}/read`, method: "POST" }),
      invalidatesTags: ["Conversation", "UnreadCount"],
    }),
    markConversationUnread: builder.mutation<void, string>({
      query: (conversationId) => ({ url: `conversations/${conversationId}/unread`, method: "POST" }),
      invalidatesTags: ["Conversation", "UnreadCount"],
      async onQueryStarted(id, { dispatch, queryFulfilled }): Promise<void> {
        const patch = dispatch(messagingApi.util.updateQueryData("getConversations", undefined, withMarks(id, { isMarkedUnread: true })));
        await queryFulfilled.catch(() => { patch.undo(); });
      },
    }),
    closeConversation: builder.mutation<void, string>({
      query: (conversationId) => ({ url: `conversations/${conversationId}/close`, method: "POST" }),
      invalidatesTags: ["Conversation"],
      async onQueryStarted(id, { dispatch, queryFulfilled }): Promise<void> {
        const patch = dispatch(messagingApi.util.updateQueryData("getConversations", undefined, withMarks(id, { isClosed: true })));
        await queryFulfilled.catch(() => { patch.undo(); });
      },
    }),
    reopenConversation: builder.mutation<void, string>({
      query: (conversationId) => ({ url: `conversations/${conversationId}/reopen`, method: "POST" }),
      invalidatesTags: ["Conversation"],
      async onQueryStarted(id, { dispatch, queryFulfilled }): Promise<void> {
        const patch = dispatch(messagingApi.util.updateQueryData("getConversations", undefined, withMarks(id, { isClosed: false })));
        await queryFulfilled.catch(() => { patch.undo(); });
      },
    }),
  }),
});

export const {
  useGetConversationsQuery,
  useGetContactsQuery,
  useGetUnreadCountQuery,
  useGetMessagingSettingsQuery,
  useCreateConversationMutation,
  useGetMessagesInfiniteQuery,
  useSendMessageMutation,
  useMarkConversationReadMutation,
  useMarkConversationUnreadMutation,
  useCloseConversationMutation,
  useReopenConversationMutation,
  useSearchMessagesQuery,
  useGetConversationClientQuery,
  useGetSavedRepliesQuery,
  useCreateSavedReplyMutation,
  useUpdateSavedReplyMutation,
  useDeleteSavedReplyMutation,
} = messagingApi;
