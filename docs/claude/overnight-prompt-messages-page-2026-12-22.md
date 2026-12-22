# MESSAGES-PAGE: the Messages page and the height of every signed-in page

- **Date:** 2026-12-22, 05:16 Europe/Paris
- **Requester:** Phi ("sure", 05:01), after the audit of `/messages` (04:46) and the draft
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Checked against:** `origin/main` `d25ffcd6`. The height fix in §5 was built and measured in a private copy of that commit with made-up data; the CSS there is what passed.
- **Draft:** canvas "Messages page, fixed: audit draft". The artboard called "Later, not in the next run" is not part of this. Where the canvas and this file differ, this file wins.
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it.

## 0. Before you start

Start only when all of these are true; otherwise write down which one failed and end:

1. The six-run session (`paste-six-runs-2026-12-22.md`) has ended and written its session file. Runs 1, 2 and 4 change pages this prompt also changes, so don't run beside them. A run of it that stopped or was reverted doesn't block this one.
2. `/version.json` on tattooos.co, app.tattooos.co and staging.tattooos.co names the same commit as `origin/main`, and production and staging are healthy.
3. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

```bash
git fetch origin
git worktree add ../wt-messages-1 origin/main -b fix/signed-in-page-height-<date>
```

Two steps, two PRs. Step 2 starts in a fresh worktree (`feat/messages-page-<date>`) from `origin/main` once Step 1 is live. First commit of Step 1: this prompt, copied to `docs/claude/overnight-prompt-messages-page-2026-12-22.md`. Never commit to `main` directly.

## 1. What's wrong today (reproduced in Chrome on `d25ffcd6`)

| # | Fault | Cause |
|---|---|---|
| C1 | Every signed-in page is 56px taller than the window. On Messages the Send button is cut off; on scroll the page's own header ("Messages", "New message") slides under the top bar. Measured on 18 of 22 owner pages. | Page roots are `min-h-screen` inside a shell that already has a 56px header; page headers are `sticky top-0 z-10` under the shell's `sticky top-0 z-20`. |
| C1b | On 15 admin and billing pages the header is pinned 8px too low, so content shows through the gap. | `--admin-nav-height: 64px` in `index.css`; the shell header is `h-14`, 56px. |
| C2 | A conversation opens at its oldest loaded message, and the message box leaves the window (45 messages: page 2,187px tall in a 1,113px window). Messages before the last 30 can't be reached. | Nothing scrolls to the end; the page grows instead of the thread; `getMessages` accepts `before` and nothing passes it. |
| C3 | A message that arrives in the open conversation stays unread, so the sender never sees "Read". | `markRead` runs only when `conversation.id` changes. |
| C4 | After sending, the box loses focus. | `disabled={isSending}` on the textarea. |
| C5 | A long link makes a phone scroll 772px sideways. | No word wrapping in the bubble; the thread's section has no `min-w-0`. |
| C6 | When contacts can't be loaded, "New message" says "No one available to message yet." | `NewConversationDialog` never reads `isError`. |
| C7 | Picking a name shows an empty conversation at the top of the list, for **both** people. | The inbox lists conversations that have no messages. |
| Z1 | iPhones zoom the whole page into a text box when it's tapped (known Safari behaviour under 16px; not tried on a device). | `Input` and `Textarea` are `text-sm`, 14px. |

## 2. Decisions already made (don't re-open)

| # | Decision |
|---|---|
| M1 | The shell owns the window's height, in one place, for all four roles. No page subtracts pixels itself. |
| M2 | Page headers stay pinned, directly under the top bar, and unpin on a short window. `frontend.md` already settled that this is a **height** rule (`short-viewport`), not a width rule. |
| M3 | Messages fills the window exactly; only the list and the thread scroll. Below 30rem of height it goes back to a normal scrolling page. |
| M4 | **C7 is fixed by hiding conversations without messages from the list, not by moving their creation.** Picking a name still creates the row, as today, but nobody sees it until a message is sent. That also hides the empty rows that already exist, for both people, and needs no server change. |
| M5 | **No artist photos.** `Artist.AvatarUrl` is never written (`StoredObjectReferenceReader`, sources 9-10), so there is nothing to show. Desktop's report to Phi was wrong on this. The list says "Client", "Artist" or "Owner" beside each name instead. |
| M6 | Times and days in a conversation follow the reader's own clock, as today. Appointment labels keep the studio's time. |
| M7 | Return on a touch screen adds a line; the button sends. |
| M8 | An unsent draft is still discarded when the conversation changes (S07). |
| M9 | "Read" means the message was on screen: the tab visible and the thread at its end. |

## 3. Flag, don't build

Search and filters in the list, the client side panel, a link from the name to the client's profile (`ConversationResponse` has a user id, not a client id), photos in messages, team notes, mark as unread, close, saved replies, a retry button on each failed message, drafts kept per person, larger icons in the top bar (32px; `useHeaderFold` is measured around them), `interactive-widget` in the viewport tag. If something seems to need a server change, a package or a migration, stop that part and write it down.

## 4. Constraints and "do not touch"

- **No backend change of any kind**: no C#, endpoint, contract or migration. No new npm package.
- No `useEffect` for fetching; RTK Query for every read. Marking as read, focus, scroll position and media queries are the approved kind (DOM and browser side effects).
- TypeScript strict, no `any`. Structured logs only: no `console.log`. Never log a message, a name or a conversation id.
- Tokens only, no colour value changes. Any dark rule in `index.css` is written both ways (`darkTwins.test.ts`); this run needs none.
- Tests and Help ship with each step.

| Don't touch | Why |
|---|---|
| Pages outside the signed-in shell (`features/public/**` except `NotFoundPage`, sign-in, `/register`, `/payment-result`, gift-card purchase) | They own their height; `min-h-screen` is right there |
| `usePinnedChromeScrollPadding.ts`, the `data-pinned-shell` floor in `index.css` | They already measure the new positions |
| `StagingBanner`, `AppUpdateBar`, `ImpersonationBanner`, `CookieConsentBanner`, `useHeaderFold`, `HeaderActions` | Not this run |
| `useChatHub.ts`, `appointmentLabel.ts`, `MessageAppointmentLabel.tsx` | Used as they are |
| `.github/**`, `k8s/**`, nginx, Dockerfiles | Not this run |

## 5. Step 1: the height of every signed-in page, and 16px text boxes (one PR)

### 5.1 `index.css`

After the `short-viewport` variant:

```css
/* A page root: fills what the signed-in shell leaves (--page-min-h), or the whole window where there is no shell. */
@utility min-h-page {
  min-height: var(--page-min-h, 100vh);
}
```

Unlayered, just above the comment that introduces the `@layer base` block:

```css
[data-app-shell] {
  --shell-top: 3.5rem; /* the layouts' h-14 header */
  --page-min-h: calc(100dvh - 3.5rem - var(--cookie-bar-h, 0px));
}
#root:has(> [data-app-shell]) {
  display: flex;
  flex-direction: column;
  min-height: 100dvh;
}
/* A page that fills the window and scrolls inside itself (Messages). A flex chain rather than a sum, so the notices
   that can sit above the shell or its header are allowed for whatever their height. */
@media not (max-height: 30rem) {
  #root:has(> [data-app-shell] [data-fill-viewport]) { height: 100dvh; min-height: 0; }
  [data-app-shell]:has([data-fill-viewport]) { min-height: 0; }
  [data-app-shell]:has([data-fill-viewport]) [data-app-sidebar] { height: auto; align-self: stretch; }
  [data-app-shell]:has([data-fill-viewport]) #main-content { display: flex; flex-direction: column; min-height: 0; }
  [data-fill-viewport] { flex: 1 1 0%; min-height: 0; }
}
/* iPhones zoom the page into a text box smaller than 16px. Only touch screens, only boxes set smaller than that. */
@media (pointer: coarse) {
  :is(input:not([type="checkbox"], [type="radio"], [type="range"], [type="file"]), textarea, select):is(.text-sm, .text-xs) {
    font-size: max(1rem, 16px);
  }
}
```

Remove `--admin-nav-height` and its comment.

### 5.2 Layouts and sidebar

- `OwnerLayout`, `ClientLayout`, `ArtistLayout`, `AdminLayout`: `<div data-theme="after-hours" className="min-h-screen flex flex-col bg-background">` becomes `<div data-theme="after-hours" data-app-shell className="flex flex-1 flex-col bg-background">`.
- `AppSidebar`: add `data-app-sidebar`; `h-[calc(100vh-3.5rem)]` becomes `h-[calc(100dvh-3.5rem)]`.

### 5.3 The pages

For every page file that `router.tsx` loads under `<AppRoot />`, plus `PageFallback.tsx`, `NotFoundPage.tsx` and `BookingWidget.tsx`:

- `min-h-screen` → `min-h-page`
- `sticky top-0 z-10`, `sticky short-viewport:relative top-0 z-10` and `sticky top-[var(--admin-nav-height)] z-10` → `sticky short-viewport:relative top-[var(--shell-top,0px)] z-10`

Both fall back to today's values outside the shell, so pages used in both places (`BookPage`, `WaitlistClaimPage`) keep working. Do it with a script from the router's own import list, not from a list of file names, because the six runs move code. At `d25ffcd6` that is 82 files, 77 of them changed, 102 and 77 replacements.

By hand:
- `AdminStudioDetailPage`'s side column: `page-lg:top-[72px]` → `page-lg:top-[calc(var(--shell-top,0px)+4rem)]`. Today its top hides under the page header when scrolled.
- `SettingsGroup`: `scroll-mt-16` (two places) adds to a measured padding that now clears both bars. Check where `/studios/me?section=…` lands; `scroll-mt-4` should be enough.
- `SchedulePage`: update its comment (the header now sits under the bar, so 56 + 137px).

### 5.4 Tests

- **Guard (vitest):** read the router's import list as above; fail when one of those files holds `min-h-screen`, `sticky top-0` or `--admin-nav-height`. Fail when a layout lacks `data-app-shell`.
- **New `e2e/signed-in-shell.spec.ts`,** light and dark, API mocked, window 1440 × 1400, for each role: every page that renders short content has `scrollHeight - clientHeight === 0`; with a 3,000px spacer added and the page scrolled, its pinned header's top is 56px. Cover all list pages, `/billing`, one admin page, and an empty and a loading state. Desktop measured 0 and 56 on every page that loaded with empty data.
- The same with the cookie bar showing, and at 844 × 390 (the header is not pinned).
- Text boxes: on a phone emulation (`isMobile`, `hasTouch`), every visible text field on `/login`, `/messages`, `/clients/new` and `/notifications` computes to at least 16px, with no sideways scroll at 320 and 390px. On a desktop pointer they stay 14px.
- Keep green: `pinned-chrome-floor`, `mobile-header`, `reflow-200-text`, `narrow-screens`, `artist-profile-page`, `app-update-bar`, `studio-settings-mobile`, `owner-phone-navigation`, `public-page-breakpoints`, `accessibility`. With §5.1 to §5.3's script changes on `d25ffcd6`, Desktop ran these in dark, plus `page-breakpoints` and `shared-chrome-and-state` but not `accessibility` (11 files, 134 tests), and the vitest folders `layouts`, `features/messaging`, `shared/hooks` and `shared/theme` (373 tests): all passed. Not run: light, `accessibility`, and the three hand edits.

### 5.5 Docs and Help

- `frontend.md`: the rule ("a signed-in page root is `min-h-page`; its pinned header uses `--shell-top`; a page that scrolls inside itself carries `data-fill-viewport`; never `min-h-screen` or `top-0` inside the shell"), and the cookie-bar paragraph that mentions the `min-h-screen` shell. `architecture.md`: Decisions Log entry.
- **Help: no change in this step.** Nothing a user is told to do changes. Say so in the PR. Tours: no selector changes; run each role's tour in the e2e.

**Live check (read-only, no sign-in):** `/version.json` names the merge on all three hosts; `/`, `/discover`, `/s/ali-kreku`, `/pricing` and `/login` look as before at 1440 and 390px; on a phone emulation `/login`'s fields compute to 16px.

## 6. Step 2: Messages (one PR)

Files: `messagingApi.ts`, `MessagesInboxPage.tsx`, `ConversationThread.tsx`, `NewConversationDialog.tsx`, and small new ones for dates, message text and the touch check.

### 6.1 Loading (C2)

`getMessages` becomes an infinite query, like `getPortfolioFeedPages` in `publicApi.ts`:

```ts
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
```

`MESSAGE_PAGE_SIZE` is 30. The server answers oldest first within a page, and `before` is a message id. Show the pages in reverse order, flattened, each id once. The live connection and `sendMessage` keep invalidating the same tag: RTK Query then fetches the loaded pages again, in order.

`sendMessage` puts the server's answer into the newest page as soon as it arrives (`updateQueryData`, once per id), so the message doesn't blink out between the send and the refetch. `createConversation` does the same for the inbox list, so a picked person opens without a flash of the empty pane.

### 6.2 The page (`MessagesInboxPage`)

- Root: `<div data-fill-viewport className="min-h-page bg-background flex flex-col">`. The thread's `<section>` gains `min-w-0`; `ConversationThread`'s root is `flex flex-1 min-h-0 flex-col` instead of `h-full`.
- Header: `MessageCircle` (the menu's icon) in place of `MessagesSquare`; the title is an `<h1>`.
- **Selection lives in the address.** `?conversation=<id>` already opens a conversation; picking a row now sets it too, and the state copy with its sync goes. From no conversation to one: a new history entry, so a phone's Back button returns to the list. From one to another: replace.
- **Rows.** Only conversations with `lastMessageAt`, except that the selected one is always found (M4). Remove `aria-label` and `aria-describedby`: the row's own text is its name. Initials through `InitialsGlyph`. Name, then the role ("Client", "Artist", "Owner") in muted `text-xs`; date and unread badge share one right-hand column, so dates line up with and without a badge. Date: the time for today, else "21 Dec", with the year when it isn't this year, `text-xs`. Unread: name `font-semibold`, preview in the text colour and `font-medium`; the badge is `aria-hidden` with a visually hidden "{n} unread" (the real number, also past 9). Selected: `aria-current="true"`, `bg-muted`, a 3px `--color-primary` inner edge on the left, the avatar on `bg-background` so its circle stays visible, and an outline in forced colours.
- **Nothing selected** (wide windows): "Choose a conversation, or start a new one." and a "New message" button.
- **No conversations:** "No conversations yet", one line by role, and the button. Client: "Message your artist or the studio. Replies arrive here." Artist: "Message a client or the studio owner. Replies arrive here." Owner: "Message a client or an artist in your studio. Replies arrive here."
- **Below `page-md` with a conversation open:** the page header is hidden except its `<h1>`, which stays for screen readers. The thread's header is one row: a 44px back arrow named "Back to all messages", initials, name, role. The first message then starts at 112px, not 240px. Focus goes to the back arrow on opening and to the same row on going back.

### 6.3 The conversation (`ConversationThread`)

- **Scrolling.** The message area is the only scroller, at every size: `flex-1 min-h-0 overflow-y-auto overscroll-contain short-viewport:max-h-[70vh]`, with `tabIndex={0}`, `role="region"` and the name "Messages with {name}". Not `role="log"`: older pages added at the top would be read out.
- It opens at the newest message before the first paint. A new message of mine scrolls to the end. One from the other person scrolls to the end only if the reader is there already; otherwise a 44px button above the box says "1 new message" / "{n} new messages" and goes there. "At the end" comes from an `IntersectionObserver` on an element after the last message.
- **Older messages** load when the top comes into view, and from a "Load older messages" button for keyboards. While loading: "Loading older messages…" (`role="status"`). Failed: "Couldn't load older messages." and "Try again". The message being read must not move: set `overflow-anchor: none` and correct the scroll position by the height added. At the beginning: "This is the start of your conversation."
- **Read (C3, M9).** Mark as read when the newest message from the other person has no `readAt`, the tab is visible and the thread is at its end; also when the tab becomes visible again. Once per message id, so the unread copy in the cache can't cause a loop.
- **Bubbles.** `w-fit max-w-[75%] rounded-md px-3 py-2 text-sm wrap-anywhere`. The time sits at the end of the last line when it fits, `text-xs`, in full `text-primary-foreground` on mine (5.14:1 dark, 6.18:1 light; today 3.3:1 and 3.7:1). 4px between messages of one person, 12px when the person changes.
- **Days.** One line between days: "Today", "Yesterday", "Monday 21 December", with the year when it isn't this year. Bubbles then show only the time. The day changes at midnight without a reload (`useMinuteClock`).
- **Read mark:** the word "Read" under my last message, instead of the 12px ticks.
- **Links (C5).** `http://` and `https://` addresses become links: the full address as text, `target="_blank" rel="noopener noreferrer"`, underlined, with a visually hidden "(opens in a new tab)". Closing punctuation stays outside. Build React nodes, never HTML. Nothing else is turned into a link.
- **Sending (C4).** The box is never disabled. On send: take the text, empty the box, keep the focus, show the text as the last bubble with "Sending…" for its time. Messages sent quickly go one after the other, in order. If one fails, its text goes back into the box, in front of anything typed since, with the toast "Your message to {name} wasn't sent. It's back in the box." Ignore Enter while `isComposing`.
- **Touch (M7).** A small `useCoarsePointer` hook on `(pointer: coarse)`: Enter adds a line, the hint isn't shown and isn't referenced by `aria-describedby`, and the box starts at one line (44px) and grows to five.
- Send button 44 × 44px. The 2,000-character limit stays; from 1,800 show "{n} of 2,000".
- A message arriving in the open conversation is announced once with `LiveAnnouncement` ("{name}: {text}", cut at 120 characters). Not on opening, not for older pages, not for mine.
- Keep: the appointment label above a run, the two load errors with "Try again", "No messages yet — say hello.", the draft rule.

### 6.4 "New message" (`NewConversationDialog`)

- Title "New message", like the button.
- A search field on top, "Search by name": filters the loaded contacts, ignoring case and accents ("koci" finds "Koçi"). At most 50 shown, then "Showing 50 of {n}. Type a name to narrow it down." Nothing found: "No one matches that name." Announce counts with `useResultCountAnnouncement`. On a touch screen, focus the title on opening, not the field, so the keyboard doesn't cover the list.
- Loading: four skeleton rows. **Failed (C6):** "Couldn't load your contacts." with "Try again". "No one available to message yet." only when the list loaded and is empty.
- Rows at least 44px high.

### 6.5 Tests

- **API:** the second page's request carries `before` = the oldest loaded id; no request past a short page; order and no repeats after an invalidation with two pages loaded.
- **Page:** empty conversations hidden, the selected empty one still open; row names contain name, role, date, preview and unread count; `aria-current`; today, this year, another year; the address changes and Back works; empty states by role.
- **Thread:** opens at the end; the reader's place kept when older messages load; the new-messages button; read marked on arrival when visible and at the end, not in a hidden tab, not while scrolled up, once per message; focus kept after sending; two quick messages in order; a failure gives the text back in front of new text; Enter on touch and with a keyboard; days around midnight with a **fixed clock**; links with closing punctuation, `javascript:` and `data:` left as text; a 300-character word.
- **Dialog:** search with accents, no match, over 50, error and retry, empty.
- **Playwright,** light and dark, 45 messages: at 1278 × 1113, 1366 × 640, 390 × 844 and with the cookie bar showing, the page doesn't scroll and the box and Send are inside the window; the last message is visible on opening; scrolling up reaches message 1; at 844 × 390 and 320 × 256 the page scrolls and every control can be reached; no sideways scroll with a long link at 320px; axe finds nothing on the list, a conversation and the dialog. Add `/messages` to `accessibility.spec.ts`.
- Existing tests look rows up by "Conversation with …" and expect "New conversation": update them. Update `page-breakpoints.spec.ts` if it depends on either.

### 6.6 Help, part of done

`helpContent.ts`, in `client-messaging`, `artist-messaging` and `owner-messaging` (keep each one's rule on who can be messaged):

- The "New message" step gains: "Type a name to find someone." and "The conversation shows in the list once the first message is sent."
- The sending step or tip gains: "On a phone, Return starts a new line and the Send button sends."
- New tips: "Scroll up to load older messages. If someone writes while you're reading them, a button takes you to the newest one." and "\"Read\" under your last message means the other person has had it on their screen. Web links in a message open in a new tab."
- Keywords: "older messages", "read", "seen", "search contact", "new line".

Manual (`frontend/public/user-manual/index.html`): the same in `#client-messaging`, `#artist-messaging` and `#owner-messaging`; in the client section's drawing, bubbles as wide as their text.

Tours: the three "Messages" steps point at the menu item and stay true. No change; say so in the PR.

`architecture.md`: Feature Module Map row 38 (paged thread, empty conversations hidden from the inbox, selection in the address), Decisions Log. `frontend.md`: the read rule (M9) and `useCoarsePointer`.

**Live check (read-only):** `/version.json`; `https://app.tattooos.co/messages` signed out goes to the sign-in page and keeps the address to come back to. The page itself needs a sign-in, so its proof is the Playwright run: put screenshots at 1278 and 390px, light and dark, in `claude-shared\handoffs\messages-page-evidence-<date>\`, made-up names only.

## 7. Stop rules

- A live check fails → revert that merge, confirm the revert is live, write the handoff, end.
- A step stays red after three fix rounds, a new code-scanning alert appears, or a step needs something §3 or §4 forbids → end with the handoff. If Step 1 is reverted, don't start Step 2.
- Never sign in, send a message or create anything on a hosted site.

## 8. Final self-check

- [ ] Two PRs merged and live; CI and CodeQL green; no file outside `frontend/` and `docs/` changed.
- [ ] No page inside the shell uses `min-h-screen`, `sticky top-0` or `--admin-nav-height`, and the guard fails when one does (prove it once).
- [ ] Every number in §5.4 and §6.5 measured in a real browser, light and dark.
- [ ] No message text, name or conversation id in a log line.
- [ ] Help and manual match the page's words exactly; tours checked; `architecture.md` and `frontend.md` updated.
- [ ] Handoff written, with the final words for Marketing and Phi's checks.

**Phi's checks, signed in:** (1) Messages on the computer: the box and Send always visible, "New message" always reachable; (2) write two messages in a row without clicking; (3) on the iPhone: tap the box and see that the page doesn't zoom, that the box stays above the keyboard, and that Back returns to the list; (4) have someone answer while the conversation is open: the badge goes and they see "Read"; (5) scroll any long page, for example Payments or Billing: its title stays under the top bar with no gap.

## 9. Deliverables

- PR titles: `fix(shell): signed-in pages fit the window, page headers pin under the top bar, 16px text boxes on touch` and `feat(messages): newest first, older on scroll, read on arrival, search in New message`.
- `claude-shared\handoffs\code-to-desktop-messages-page-<date>.md`, the evidence folder, one `log.md` line per change in the shared folder.

**Benchmark.** Square's messages can be searched by keyword, name, phone or email; Fresha shows the client's details and recent appointments beside the chat, and lets staff mark as unread, close and add notes. After this run those stay open as the later step (§3). What this run fixes is not a gap against them but basic behaviour every chat has: open at the newest, reach the oldest, keep the cursor in the box.

## Paste block

```
Run MESSAGES-PAGE: claude-shared\handoffs\desktop-prompt-messages-page-2026-12-22.md, from its §0 to its end, with its
own handoff. Start only after the six-run session has ended and written its session file.

My go, for this run only, without asking me:
- Step 1: every signed-in page, for all four roles, fits the window; page headers stay pinned right under the top bar
  and unpin on short windows; text boxes use at least 16px on touch screens. Classes and index.css only, with a test
  that fails when a page breaks the rule.
- Step 2: the Messages page as in the prompt: it fills the window and only the list and the conversation scroll; opens at
  the newest message and loads older ones on scroll; marks a message read when it is on screen; the box keeps the
  cursor; links wrap and open in a new tab; conversations without a message are hidden from both lists; search by name
  in "New message" and an honest message when contacts can't be loaded; a day line between messages; one header row on
  phones; the open conversation in the address.
No backend change, no migration, no new package. Help and the manual ship in step 2 as the prompt lists.

Every PR ends MERGED: merge each to main when CI and CodeQL are green, let CD deploy it to production and staging, and
run the live check (public pages and /version.json only: no sign-in, no message sent). No merge and no deploy between
Tuesday 04:00 and 08:00 Paris. If a live check fails, revert that merge, confirm the revert is live, and stop. Stop as
well if a step stays red after three fix rounds, a new code-scanning alert appears, or a step needs something the
prompt doesn't allow. Write the handoff whatever happens, with the final words for Marketing and my sign-in checks.
```
