# MESSAGES-REST: search, filters, client panel, saved replies, team notes, photos, and messages in privacy requests

- **Date:** 2026-12-22, 16:46 Europe/Paris
- **Requester:** Phi (16:27: "do not forget to add the rest of these we left here uncovered", with the Messages canvas; three privacy answers after 16:30)
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Checked against:** `origin/main` `338eaab8` (backend and frontend read; nothing of this file was built by Desktop)
- **Draft:** canvas "Messages page, fixed: audit draft", artboard "Later, not in the next run". Where the canvas and this file differ, this file wins; §2 says why.
- **Continues:** `desktop-prompt-messages-page-2026-12-22.md` (MESSAGES-PAGE), whose §3 set these aside
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it.

## 0. Before you start

1. MESSAGES-PAGE's Step 2 is live. If it was reverted or never ran, only Step 1 of this file may run.
2. The STUDIO-PAGES run has ended (the two touch different files; this only keeps one deploy at a time).
3. `/version.json` on the three hosts names the same commit as `origin/main`; production and staging are healthy. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.
4. Read again before writing: `messagingApi.ts`, `MessagesInboxPage.tsx`, `ConversationThread.tsx`. MESSAGES-PAGE changed them after this file was written; the names below are from before it.

Five steps, five PRs, each in its own fresh worktree from `origin/main`, each live and checked before the next starts. First commit of Step 1: this prompt, copied to `docs/claude/overnight-prompt-messages-rest-2026-12-22.md`. Never commit to `main` directly.

| Step | What | Migration |
|---|---|---|
| 1 | Messages in "Export my data", account deletion and the purge | none |
| 2 | Search, filters, mark as unread, close, Try again | `AddConversationStatesAndClientMessageId` |
| 3 | Client panel, saved replies | `AddSavedReplies` |
| 4 | Team notes | `AddClientNotes` |
| 5 | Photos in messages, **switched off in production** | `AddChatMessagePhotos` |

## 1. What's missing today

| # | Gap | Evidence |
|---|---|---|
| **G1** | **A client's messages survive the deletion of their account, for ever, and are not in "Export my data".** The Privacy Policy names "Messages between you and your studio" as data we hold and promises deletion within 30 days. | `ClientDataErasure`, `RetentionPurgeJob` and `ExportMyDataQuery` never touch `Conversations` or `ChatMessages` |
| G2 | No search and no filters in the list. | `GetConversationsQuery` takes no input |
| G3 | Staff leave the conversation to see the next appointment, the deposit, the design or the consent form. | `ConversationResponse` has a user id, no client id |
| G4 | A failed message goes back into the box; a retry after a timeout can store it twice. | No client-side message id |
| G5 | No mark as unread, no way to put a finished conversation away, no saved replies, no notes, no photos. | |

## 2. Decisions already made (don't re-open)

| # | Decision | By |
|---|---|---|
| P1 | When a client deletes their account, the **whole conversation goes, both sides**, 30 days after the request, like their forms and photos. A cancelled request brings it back. Messages join "Export my data". | Phi, 22 Dec |
| P2 | **Photos in messages are kept 12 months after sending.** The text stays. | Phi, 22 Dec |
| P3 | **A team note about a client can be read by the owner and by that client's artists**: exactly `ArtistClientAccess.CanSeeAsync`, the rule for health forms (RUN13, D4). Nobody else gets a hint that it exists (404). | Phi, 22 Dec |
| P4 | Notes belong to the **client**, not to one conversation, and are shown in the side panel and on the client's page, not among the messages as drawn. Conversations are between two people, so the owner never sees an artist's conversation: a note inside it would reach neither the owner nor the client's other artist (P3). It also can't be sent to the client by mistake. | Desktop |
| P5 | Notes are **not** in "Export my data"; the file says so and points to the studio. Whether they must be is with Legal. They **are** deleted with the client's data. | Desktop, Legal to confirm |
| P6 | Closing and unread are **per person**. Closing is for staff only, the client isn't told and keeps the conversation. A new message opens it again by itself. | Desktop, as Fresha |
| P7 | Saved replies are shared by the studio. Owner and artists add them; an artist changes their own, the owner all. Choosing one fills the box and never sends. | Desktop |
| P8 | A message that fails **stays in the conversation** as "Not sent" with "Try again" and "Delete". This replaces MESSAGES-PAGE's rule that puts it back in the box. | Phi's canvas |
| P9 | Photos are built, tested and on in staging, and **off in production** until the Privacy Policy names them and Phi says yes. Turning them on is one line. | Desktop: a new kind of personal data needs its notice first |
| P10 | No admin access of any kind to messages, notes or saved replies (messaging Decision 1). | Existing |

## 3. Flag, don't build

How long the text of messages is kept while the account is open (today: always; with Legal). `PrivacyPolicyPage` and every other legal text (Desktop wrote to Legal: `desktop-to-legal-messages-2026-12-22.md`). Files other than photos, video, voice; group conversations; assigning conversations; automatic or AI replies; placeholders such as the client's name in saved replies; notes on staff; pinning, blocking, editing or deleting a sent message; push notifications; keeping unsent text after a reload.

## 4. Constraints and "do not touch"

- EF Core only; every read behind the tenant filter. `IgnoreQueryFilters()` only where §5 says, each with a row in `architecture.md`'s table (next free number; it was 68 at `338eaab8`).
- MediatR and FluentValidation: no logic in endpoints, a validator for every new command and query with input. Every endpoint `.RequireAuthorization()` with the policy named below. Every read of one conversation goes through `ConversationAccessGuard`.
- Migrations add only: new tables, nullable columns, columns with a default. The version running during the rollout must keep working. A default on an enum or yes/no column needs `HasSentinel` (`DatabaseDefaultSentinelTests`).
- **Never in a log, a metric, an exception text or an address bar:** a message, a note, a saved reply, a search text, a name, a storage key. Ids and counts only.
- C# explicit types, TypeScript strict, no `any`, no `useEffect` for fetching, tokens only, no new package, `TimeProvider` for every "now".
- A suspended or read-only studio and the read-only support view behave as they do for sending a message today.
- Tests, Help and manual ship with each step.

| Don't touch | Why |
|---|---|
| Who may write to whom (`ConversationEligibility`, `StudioOwnerResolver`) | Settled (messaging Decision 4) |
| The new-message email and its once-per-streak rule | Settled (Decision 6) |
| Retention periods of other data, `RetentionOptions`' existing values | Counsel's signed answers |
| Legal pages, `k8s/**` except the two lines in §9.1, workflows | §3 |
| The page's height, scrolling and read rules from MESSAGES-PAGE | Just built |

## 5. Step 1: messages in privacy requests (one PR, `fix(privacy)`)

**5.1 Deletion** (`ClientDataErasure.ExecuteAsync`). When the client has a login: every live conversation, in every studio of `allClients`, where this user takes part **as "client"** (check the role on their side: the same login can be staff elsewhere), and its live messages, get `DeletedAt = now`, the same instant as the other rows. The other person's list no longer has it on the next load.

**5.2 Cancelling** (`CancelDataErasureCommand`): restore conversations and messages with `DeletedAt == requestedAt`, matched like the five kinds there.

**5.3 Purge** (`RetentionPurgeJob`): conversations with `DeletedAt` before the grace cutoff are removed, messages with them (the cascade exists). Two more counts in the job's one log line.

**5.4 Clients deleted before today.** Their conversations are still there: the job sets `Client.UserId = null`, so nothing links them any more. In the same job, soft-delete a conversation whose "client" side has **no** `Client` row with that user id in that studio, soft-deleted rows included; the grace period then applies. `RetentionPurgeJob` is the only code that empties `Client.UserId` (checked at `338eaab8`); check it again, and if anything else does, leave 5.4 out and flag it. Before merging, count such conversations on production, read-only, and put only the number in the handoff. **More than 50, or any whose client can still sign in: leave 5.4 out and ask.**

**5.5 Export** (`ExportMyDataQuery`): each studio section gets `Conversations`: the other person's role and name, and the messages oldest first with time, "you" or the other person, and text. Both sides, because the client can already read both. Same rule as the others: own rows only, nothing already deleted. One query for conversations and one for messages, however many studios.

**5.6 Words.** Add messages to: `DeleteAccountSection` and `EraseClientDataSection` ("… tattoo records, booking photos and messages", all four places), and the notice while a deletion is pending. An open conversation that has gone answers 404: show "This conversation is no longer available." with "Back to all messages".

**5.7 Tests.** Unit: erasure stamps only conversations where the person is the client, in every studio; staff conversations of the same login stay; cancel restores only its own; purge at the exact cutoff; 5.4 with a live, a soft-deleted and no client row; export of two studios, both sides, without another client's. Integration (MySQL): the whole path request → purge leaves no row; request → cancel leaves everything as before, unread counts included.

**5.8 Help.** `client-delete-account` (summary), `client-export-data` (summary and step 3), `owner-clients-erase-data`; the same three places in the manual. Tours: no change. `architecture.md`: rows #29 and #57 and the job's row now name conversations; row for 5.4; Feature Module Map 38 and 40; Decisions Log.

## 6. Step 2: finding, sorting, Try again (one PR)

**6.1 Data.** `ConversationState : TenantEntity` (`conversation_states`): `ConversationId` (cascade), `UserId`, `MarkedUnreadAt?`, `ClosedAt?`; unique on (`ConversationId`, `UserId`). `ChatMessage.ClientMessageId` (`Guid?`), unique on (`ConversationId`, `SenderUserId`, `ClientMessageId`).

**6.2 Endpoints**, in the existing group (`ClientAndAbove`) unless named:

| Endpoint | Does |
|---|---|
| `GET /conversations` | also returns `isMarkedUnread`, `isClosed`. Closed = `ClosedAt` set and no message after it. No extra query per row. |
| `POST /conversations/search` | body `{ q }`, not a query string: web server logs keep addresses. The caller's own conversations only, open and closed. 2 to 100 characters, wildcards escaped, newest first, at most 20: `conversationId`, `messageId`, `createdAt`, `fromMe`, `snippet` (up to 160 characters around the match). It changes nothing; use `builder.query` with method `POST`. "koci" must find "Koçi": prove it on MySQL. |
| `POST /conversations/{id}/unread` | sets `MarkedUnreadAt`. `/read` clears it, also when no message is unread. |
| `POST /conversations/{id}/close`, `/reopen` | `ArtistAndAbove` |
| `POST /conversations/{id}/messages` | optional `clientMessageId`. The same id from the same sender answers with the stored message and does nothing else: no event, no email, no preview change. Two at once: the unique index decides, the loser reads the winner's. |

`GET /conversations/unread-count` counts a marked conversation without unread messages as 1. Each state change sends the caller's own other tabs and devices `ConversationChanged {id}` through `NotifyUserAsync`; `useChatHub` refreshes the list and the count.

**6.3 The list.** A search field on top, "Search names and messages" (16px on touch screens). Names filter as you type, ignoring accents, in the browser. From two characters, after 300 ms, messages are searched too and shown under a "Messages" heading: name, date, snippet with the match in bold. Choosing one opens the conversation at that message: load older pages until it's there, at most 20, then show it in the middle with a short outline; if it isn't reached, stay at the end and say "That message is further back. Scroll up to find it." The search text stays out of the address and is lost on reload.

Filters for staff, one row that scrolls sideways if needed, `aria-pressed` buttons 36px high (44px on touch): owner "All", "Unread {n}", "Clients", "Artists", "Closed"; artist the same without "Artists". "All" leaves closed ones out. The filter is in the address (`?filter=`). Clients see the search field only when they have more than five conversations, and no filters. Empty results have their own words: "No unread messages.", "No closed conversations.", "Nothing matches “{q}”." with "Clear search".

**6.4 In the conversation.** A 44px "More actions" menu: "Mark as unread" (then back to the list with nothing selected, or it would be read again at once), "Close conversation" or "Reopen conversation" (staff). Closing goes back to the list with the toast "Conversation closed" and "Undo".

**6.5 Not sent (P8).** Each send gets a `crypto.randomUUID()`-based id (the repo has `uuid.ts`). No answer, a timeout or a 5xx: the bubble stays in place, outlined, with "Not sent", "Try again" (same id) and "Delete"; the list row reads "Not sent: {text}" in the error colour. A refusal (403, 404, 422) shows the server's reason and only "Delete". Later messages still go. Unsent messages live in memory for the open tab, survive moving between pages, are cleared at sign-out and are never stored. While one exists, closing the tab asks first. Announce a failure once ("Message to {name} not sent").

**6.6 Tests.** Unit: another person's conversations never appear in a search; closed, reopened by a new message from either side; unread per person; the same id twice, also at the same time (integration); validators. Endpoint authorization test for each row above. Component: every filter, empty states, search with accents, opening an old message, Undo, the three "not sent" cases, sign-out clears them. Playwright, light and dark, 1278, 390 and 320px: search, filter, close, mark as unread, offline send then "Try again" gives one message; axe clean; the box stays in the window.

**6.7 Help and manual**, `client-messaging`, `artist-messaging`, `owner-messaging`: searching; the filters; "Mark as unread" and closing ("The client isn't told and still sees the conversation. It opens again when either of you writes."); "Not sent" and "Try again". Remove MESSAGES-PAGE's sentence about the text going back into the box. Keywords: "search messages", "unread", "close conversation", "not sent", "try again". Tours: menu item only, no change.

## 7. Step 3: the client panel and saved replies (one PR)

**7.1 `GET /conversations/{id}/client`** (`ArtistAndAbove`): participant guard, then the other side must be a client with a live `Client` row; anything else 404. Answer:

- `clientId`, first and last name. **No email, phone, birth date, health note or allergy.**
- `nextAppointment?`: the earliest one that is Pending or Confirmed and hasn't ended: id, start, length, service, artist, status, deposit amount and currency, and the deposit's state in the words the preparation card uses.
- `consentForm?`: "Not needed", "Not signed yet" or "Signed" for that appointment, from `AppointmentReadinessReader`; **left out unless `ArtistClientAccess.CanSeeAsync`**.
- `latestDesign?`: id, title, status, whose turn it is, as `GET /designs` works them out.

At most four queries. Appointments and designs are studio-wide for artists (RUN13, D5).

**7.2 Panel.** Only for staff, only with a client. From a 1,280px window: `<aside aria-label="About {name}">`, 264px, right of the conversation, with its own scroll. Below: a 44px "About {first name}" button in the conversation's header opens it as a `Sheet`. Sections as drawn: name and "Open profile" (`/clients/{clientId}`), "Next appointment" with "Open appointment", "Deposit", "Design" (link), "Consent form" (link when there is one). Dates in the studio's time. Nothing coming up: "No appointment coming up." Skeleton while loading; "Couldn't load this client's details." with "Try again". The conversation never waits for the panel.

**7.3 Saved replies.** `SavedReply : TenantEntity` (`saved_replies`): `Title` (80), `Body` (2,000), `CreatedByUserId`; soft-deleted; at most 50 per studio ("You have 50 saved replies, the most a studio can keep. Delete one to add another."). `GET`, `POST`, `PUT /{id}`, `DELETE /{id}` on `/api/v1/saved-replies`, `ArtistAndAbove`; changing someone else's as an artist is 404. Under the box, for staff: "Saved replies" opens a dialog: search by title, choose (the text goes in at the cursor, the box keeps the focus, nothing is sent), "New reply", and Edit and Delete where allowed, Delete after a confirmation. "Save as reply" in the same dialog starts one from the text in the box. Text that would pass 2,000 characters isn't inserted; say why.

**7.4 Tests.** Unit: the panel's answer for owner, own artist, an artist who is no longer the client's (no consent state), a client caller (403) and a non-participant (403); no forbidden field in the JSON; the next appointment at its edges; saved replies per studio, per author, the 50th and 51st. Component: panel states, sheet below 1,280px, insert at the cursor. Playwright at 1440, 1280, 1279, 390 and 320px: no sideways scroll, focus returns to the button when the sheet closes, axe clean.

**7.5 Help and manual:** in `owner-messaging` and `artist-messaging`, what the panel shows; new articles `owner-saved-replies` and `artist-saved-replies` ("Saved replies", route `/messages`, keywords "quick reply", "template", "canned"), linked both ways. Tours: no change.

## 8. Step 4: team notes (one PR)

**8.1 Data and endpoints.** `ClientNote : TenantEntity` (`client_notes`): `ClientId`, `AuthorUserId`, `AuthorRole`, `Body` (2,000), `EditedAt?`; index (`StudioId`, `ClientId`, `CreatedAt`). `GET` (newest first, 20 a page) and `POST /api/v1/clients/{clientId}/notes`, `PUT` and `DELETE …/{noteId}`, all `ArtistAndAbove` and all behind `ArtistClientAccess.CanSeeAsync` (404). Only the author edits; the author or the owner deletes, audited as `Client.NoteDeleted` with ids only.

**8.2 Where it shows.** One `ClientNotes` component: last section of the panel (§7.2), and a "Team notes" card on the client's page, Profile tab. Author, date, "edited", text with line breaks. Add, edit, delete with confirmation. Under the field, always: "Only the owner and this client's artists see notes. Don't write health details here: they belong in the health profile." "Add a note" under the message box, for staff talking to a client, opens the panel with the cursor in the note field. The note field and its button look different from the message box (dashed border, "Save note", no arrow icon).

**8.3 Privacy.** Deleted with the client's data, restored on cancel, purged after the grace period (`ClientDataErasure`, `CancelDataErasureCommand`, `RetentionPurgeJob`), also for clients without a login. Not in "Export my data": the file's note gains "Notes your studio's team wrote about you are not in this file. Ask the studio if you want them." Never in: any answer a client can call, the shared profile, the external API, webhooks, events, emails or the clients' CSV. A test asserts the first two by looking for a marker text.

**8.4 Tests.** Unit and authorization: owner, own artist, other artist (404), client (403), other studio (404), author and owner rules, both deletion paths. Component: states, the fixed line, edit and delete. Playwright: a note added in the panel shows on the client's page; axe clean.

**8.5 Help and manual:** new articles `owner-client-notes` and `artist-client-notes` ("Team notes about a client", route `/clients`): who sees them, no health details, what happens when the client deletes their account, that they aren't in the client's export. Add to `client-export-data`: "Notes the studio's team wrote about you aren't in the file. Ask the studio for them." `EraseClientDataSection` and its article: "… messages and team notes". Tours: no change.

## 9. Step 5: photos in messages (one PR)

**9.1 The switch.** `Messaging:PhotosEnabled`, false unless set, built like `PricingPageSettings`. `Messaging__PhotosEnabled: "true"` in `k8s/overlays/staging/api-config-patch.yaml`, `"false"` in production's, each with a comment saying who may turn it on (Phi, after the Privacy Policy names photos in messages). `GET /conversations/settings` → `{ photosEnabled }`. Off: no photo button, and both write paths answer 422 "Photos in messages aren't available yet."; photos already sent still open.

**9.2 Data.** `ChatMessagePhoto : TenantEntity` (`chat_message_photos`): `ChatMessageId` (cascade), `ConversationId`, `ImageUrl` (2,048), `Width`, `Height`, `Position`. `ChatMessage.PhotoCount` and `Conversation.LastMessagePhotoCount`, `int`, default 0.

**9.3 Sending.**
- `POST /conversations/{id}/photos/upload-url` (content type, size): participant only; the server builds the whole key, `{studioId}/messages/{conversationId}/{guid}.{ext}`, as `GetMyAppointmentImageUploadUrlQuery` does. JPEG, PNG, WebP; `MustBeAnAllowedFileSize`. Client over the storage limit: `ClientUploadStorageCap` (allowed, owner told); staff: refused as elsewhere. The folder isn't in `StorageFolders`' public list, so the files are private; pin that with a test.
- The browser runs `prepareImage(file, { maxEdge: 2048, quality: 0.85, keepTransparency: "never" })`, which removes hidden details such as the place. A picture it can't read is refused; the original is never sent.
- `SendChatMessageRequest.Photos` (up to 6: url, width, height). Each must start with this conversation's own key prefix and not belong to another message. `Body` may be empty only with a photo. The live event carries no photo and no link; the other side reloads as today.

**9.4 Showing.** Links through `GetReadUrls` (they expire); when a picture fails, refetch the messages once, then show "Couldn't load this photo." Up to three squares a row, 150px, cropped, in a button "Open photo 1 of 3 from {name}"; the dialog shows the whole picture, arrow keys and Esc work. In the list: "Photo" or "{n} photos" when there's no text. The photo button (44px) is left of the box, `accept="image/jpeg,image/png,image/webp"`, no `capture`; chosen photos show above the box with "Remove"; at the seventh: "You can send up to 6 photos at a time." A failed upload is a "Not sent" message (§6.5); "Try again" uploads again.

**9.5 Keeping (P2).** `RetentionOptions.MessagePhotos = 365` (days after sending). Pass 1 stamps `DeletedAt`; the hard purge deletes the file first, then the row, like booking photos, with counts in the log line. A message with `PhotoCount` above its photos shows "This photo is no longer kept. Photos in messages are deleted after 12 months." Deleting an account stamps photos with their conversation; the purge deletes their files before the rows go.

**9.6 Every list of stored files must learn the new column**, or the clean-up treats live photos as orphans: `StoredObjectReferenceReader` (source 14), `StoredFileColumn` and `StoredFileRows` (read and replace), the comments that say 13, and the tests that count them. An upload that was never sent is an orphan and goes with the sweep.

**9.7 Export:** the photos of each message as links, like booking photos.

**9.8 Tests.** Unit: prefix of another conversation or studio refused, 7 photos, empty body without photo, switch off on both paths, storage limit for client and staff, retention at the exact day, file first then row, a failed file delete keeps the row, erasure and cancel, the reader and `StoredFileRows`. Integration: migration on data, retry with the same id keeps one message and its photos. Playwright (storage mocked): choose, remove, send, open, keyboard; a JPEG made with `withPhoneDetails` leaves the browser without its place; no sideways scroll at 320px; axe clean.

**9.9 Help and manual**, in the three messaging articles, **only true where the switch is on**, so word it "Where your studio has photos in messages switched on, …": up to 6, hidden details removed, deleted after 12 months. Tours: no change. The handoff repeats that production is off.

**Live check for Step 5:** staging `GET /conversations/settings` can't be called without a sign-in, so check the running config value of both environments the way the Pricing switch was checked, and put the Playwright screenshots in the evidence folder.

## 10. Every step

- **Live check (read-only):** `/version.json` on the three hosts; `https://app.tattooos.co/messages` signed out goes to sign-in and keeps its address; the migration is applied on production and staging; no new error in the logs for 15 minutes; the retention job's next line has the new counts (Step 1; the next morning if it hasn't run).
- **`architecture.md`:** Feature Module Map 38, Decisions Log with P1 to P10, the filters table; `database.md`: new tables; `frontend.md`: unsent messages, the panel.
- **Evidence:** `claude-shared\handoffs\messages-rest-evidence-<date>\`, made-up names only, 1440, 1278 and 390px, light and dark.

## 11. Stop rules

- A live check fails → revert that merge (additive migrations stay), confirm the revert is live, write the handoff, end. Step 1 reverted: stop everything. Step 2 reverted: no Step 5. Step 3 reverted: no Step 4.
- A step stays red after three fix rounds, a new code-scanning alert appears, or a step needs something §3 or §4 forbids → end with the handoff.
- Never sign in, send a message, delete or export anyone's data on a hosted site. Production counts are read-only.

## 12. Final self-check

- [ ] Five PRs merged and live, or the handoff says which and why not. `Messaging__PhotosEnabled` is "false" in production.
- [ ] A deleted client leaves no conversation, message, note, photo row or photo file after the grace period; a cancelled deletion brings all of it back (integration test for the whole path).
- [ ] Every new endpoint: policy, validator, authorization test for client, artist, owner, admin and another studio.
- [ ] No message, note, reply or search text in a log (grep the test output for the marker texts).
- [ ] Help, manual and tours per step, with the verdict in each PR. Words match the screens.
- [ ] Handoff with the final words for Marketing, the count of §5.4 and Phi's checks.

**Phi's checks, signed in:** (1) search a word from an old message and open it; (2) close a conversation, have the client write, see it come back; (3) turn off the network, send, turn it on, "Try again": the client gets one message; (4) open a client's conversation and compare the panel with their appointment; (5) add a note, then look as an artist who isn't that client's: nothing there; (6) on staging, send two phone photos.

**Benchmark (checked 22 Dec).** Fresha moves a closed chat to a Closed list for the team only, leaves the client's history open and reopens the chat when the client writes; it has "Mark as unread", internal notes for the team, the client's history beside the chat, and photos in chat. Square Messages searches the inbox and sends and receives photos. After this run we match these. Deliberate differences: notes sit on the client, not in the chat (P4); photos are deleted after 12 months (P2), where Fresha keeps chat history without a limit.
Sources: fresha.com help centre articles 102320, 102352, 102227; fresha.com/for-business/features/connect; squareup.com/help article 8415.

## 13. Deliverables

- PR titles: `fix(privacy): messages in data export and account deletion`, `feat(messages): search, filters, close, mark as unread, try again`, `feat(messages): client panel and saved replies`, `feat(clients): team notes`, `feat(messages): photos, off in production`.
- `claude-shared\handoffs\code-to-desktop-messages-rest-<date>.md`, the evidence folder, one `log.md` line per change in the shared folder.
