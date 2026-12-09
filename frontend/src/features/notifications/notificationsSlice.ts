import { createSlice } from "@reduxjs/toolkit";

// The unread count is not kept here: the bell reads the server's count (getUnreadNotificationCount, RT3).
interface NotificationsState {
  isInboxOpen: boolean;
}

const initialState: NotificationsState = {
  isInboxOpen: false,
};

const notificationsSlice = createSlice({
  name: "notifications",
  initialState,
  reducers: {
    toggleInbox: (state) => {
      state.isInboxOpen = !state.isInboxOpen;
    },
  },
});

export const { toggleInbox } = notificationsSlice.actions;
export default notificationsSlice.reducer;
