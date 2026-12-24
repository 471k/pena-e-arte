# SMALL-REPAIRS: pinned headers, dialogs that lose your place, the client page at 320px, saved old files, and the open updates

- **Date:** 2026-12-23, Europe/Paris
- **Requester:** Phi, form "Checks and decisions, 23 Dec", 19:18, answers 6 ("replace the newest saved version when the page files are the same") and 7 (all four small repairs)
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Checked against:** `origin/main` `d1adf24b`. Runs 11 and 12 are merged before this one. If a quoted line has moved, follow the code and say so.
- **Files for this run:** `claude-shared\handoffs\repairs-assets-2026-12-23\` (one hook and its trial test, §2.2)
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it.

## 0. Before you start

1. Runs 11 and 12 are finished, live and handed over. No other run is open.
2. `/version.json` on all three hosts names the same commit as `origin/main`; production and staging are healthy.
3. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

Three steps, three PRs, one deploy at a time, each in a fresh worktree from `origin/main` once the one before is live: `fix/headers-dialogs-client-page-<date>`, `chore/same-files-one-build-<date>`, `chore/dependency-updates-<date>`. First commit of step 1: this prompt, copied to `docs/claude/overnight-prompt-small-repairs-2026-12-23.md`. The repo is public: no real studio, artist or client in it.

## 1. Constraints and what not to touch

- No migration, no change in `k8s/**`, nginx, secrets or dashboards. No new package (step 3 updates existing ones only). TypeScript strict, no `any`, tokens only.
- **Don't touch:** the signed-in shells' own headers (`OwnerLayout`, `ArtistLayout`, `ClientLayout`, `AdminLayout`: 56px, one row at 200% text, measured before); `GuestAuthHeader`, the studio, artist and booking pages' header (runs 10 and 11 did them); any word on a page; the deploy steps in `cd.yml` and `find-previous-image.sh`.
- Tests ship with every change. No `continue-on-error`, no skipped test, no raised limit.

## 2. Step 1: headers, dialogs, the client page

### 2.1 HEADER-PINNED-200

**Today.** At 200% text on a 320 × 568 window the pinned header wraps, and with the cookie notice open nothing of the page stays visible (Code measured Features, Pricing and Discover on production, 23 Dec 19:03).

**Where.** Three headers, all `sticky short-viewport:relative top-0`:

| Header | Pages | Page root |
|---|---|---|
| `StudioPageHeader.tsx` line 37 | Features, Pricing, FAQ and the three "for studios" pages, through `StudioContentLayout` | `StudioContentLayout` line 29 |
| `DiscoverPage.tsx` line 315 | Discover | the page's own root |
| `PublicPageHeader.tsx` line 213 | Home, Contact and the legal pages through `PublicContentLayout`; also `EmailPreferencesPage`, `WaitlistClaimPage`, `BookingDraftResumePage`, and what run 11 left | `PublicContentLayout` line 51 and those pages' own roots |

**Do.** Exactly what `GuestAuthHeader` does: the page's root becomes a size container (`@container`), and the header gets `@max-[…]:relative` at the width, in `rem`, under which its own row no longer fits. Measure that width for each header, signed out **and** signed in (the signed-in one is wider), at 100% text, and write it in the header's comment as `GuestAuthHeader` does. A page that uses `PublicPageHeader` without a container root would keep the fault without any error, so give the class to every root in the table and add a test that finds a page with the header and no container above it.

Before you add `@container` to a root, look for `fixed` descendants inside it: in some browsers they're then placed in the container and not in the window. Move such an element out, or make it `sticky` (run 11, `QuickBookBar`). Discover's filter sheet and the map are the ones to check. Dialogs and toasts are rendered in `<body>` and aren't affected.

**Test** in `reflow-200-text.spec.ts`: for `/`, `/features`, `/pricing`, `/faq`, `/discover`, `/privacy`, at 320 × 568 and 390 × 664, text at 100% and 200%, cookie notice open and closed: scroll to the middle, and the height not covered by the header and the notice is at least 200px at 100% text and at least 96px at 200%. At 100% text and 390px the header is still pinned.

### 2.2 DIALOG-FOCUS

**Today.** After closing most dialogs (37 of 44), the keyboard starts again at the top of the page. The cause is known: Radix gives focus back to the dialog's own `Trigger`, and when a dialog is opened from state there is none. `DialogContentModal` then calls `event.preventDefault()` and focuses nothing (`@radix-ui/react-dialog` 1.3.4, `dist/index.mjs` line 194), so focus falls to `<body>`.

**Do.** One hook, `frontend/src/shared/components/ui/useReturnFocus.ts` (in the assets folder), used by `DialogContent`, `AlertDialogContent` and `SheetContent`:

- on opening, it remembers what had the focus; for an item of a menu, the button that opened that menu (the item is gone by then);
- on closing, it goes back there; if that element no longer exists (its row was deleted), to the page's heading;
- a dialog that handles closing itself, with `event.preventDefault()` in its own `onCloseAutoFocus` (`QuickSearch`, `MessagePhotos`, `SavedReplies`, `NewConversationDialog`), keeps doing so.

In each of the three components take `onOpenAutoFocus` and `onCloseAutoFocus` out of the props and pass `{...useReturnFocus(onOpenAutoFocus, onCloseAutoFocus)}` to Radix's `Content`. Desktop tried this in `dialog.tsx` in a private copy: with the hook a dialog opened from state, from a menu and with an opener that disappears all give focus back, and so does one with a `Trigger`; without it the first three fail. The trial test is in the assets folder; make it the real one, for all three components.

Then remove what became needless in the four dialogs above only if their tests stay green without it. Leave the rest.

**Test:** the four cases for each component; one Playwright pass with the keyboard on a real page of each role (open, Escape, the focus is on the button that opened it).

### 2.3 CLIENT-PAGE-320

**Today.** `/clients/{id}` is 68px wider than a 320px window (Code's measure). Desktop's reading, not measured: the page's own header row, `ClientDetailPage.tsx` line 273, holds "Clients", "Send Reminder" and "Edit Profile" in one `flex items-center justify-between` that can't wrap: about 388px with its padding.

**Do.** Let that row and the group of buttons in it wrap (`flex-wrap`, `gap-2`), here and in the loading state (line 237). Check that nothing else is wider, at 320px with 100% and 200% text, with long names, a long email, notes and a health section. The row is pinned: when it wraps it must let go, as in §2.1.

**Test:** `page-breakpoints.spec.ts`, the client page at 320, 360 and 390px as owner and as artist: `scrollWidth` equals the window's width.

### 2.4 Live check for step 1

Version on all three hosts; `/`, `/features`, `/discover` at 320 × 568 in the cloud browser or Playwright against production, text at 200%, cookie notice open: something of the page is visible (screenshots in the handoff). No console error.

## 3. Step 2: a deploy that doesn't change the pages keeps the old files (OLD-BUILD-FILES-IDENTICAL)

**Today.** `scripts/merge-previous-assets.ts` keeps the files of this build and the two before it. A deploy that changes only the API makes a build with the same page files and still takes one of the three places. On 22 Dec, five quick deploys pushed out files that open pages still needed; those pages reloaded once.

**Do.** In `mergePreviousAssets`, an older entry whose file list equals this build's is replaced by this build:

```ts
const sameFiles = (a: readonly string[], b: readonly string[]): boolean =>
  a.length === b.length && new Set([...a, ...b]).size === a.length;

const older = previous
  .filter((entry) => entry.commit !== commit && !sameFiles(entry.files, own))
  .slice(1 - KEEP_BUILDS);
```

Nothing is lost by it: the files are this build's own. It applies to every older entry, not only the newest, so that a revert to an earlier build doesn't count twice. `parent` stays the previous image's commit. Extend the comment at the top of the file, and `summary` says it: "Same page files as {commit}: that build's place is reused."

**Tests** (beside the existing ones for this script): the same files as the newest; the same as an older one (A, B, A); different by one name; the same commit built again with other names (today's rule wins); a history that already holds three equal entries becomes one, plus what the previous image still has; an empty history. Assert the carried files on disk, not only the history.

**Live check:** `asset-history.json` in the live image isn't public, so read the build's log line in the CD run. A second deploy without a page change in step 3 or later shows the new sentence.

Docs: the line about old build files in `architecture.md` (Decisions Log, and wherever "last three builds" is explained). No Help change: nobody sees a difference.

## 4. Step 3: the open updates from Dependabot

| PR | What | Do |
|---|---|---|
| #743 | 21 small frontend updates (Radix, lucide, react-hook-form, react-router-dom 7.18.8, Playwright 1.66, Vite, ESLint, jsdom), red | Rebase, find what is red, take everything that is green after at most small test changes. Hold a single package back with its reason instead of holding all 21. The dialog tests of §2.2 are the check for Radix. lucide: look at the icons used in the app header and the status shapes for changed drawings |
| #744 | 11 server updates (OpenTelemetry 1.22, StackExchange.Redis 3.6, AWSSDK.S3, QRCoder, Resend 0.33, Twilio 8.3.1, test packages), green | Rebase and take. Read the release notes of Resend (a 0.x version: small steps can break) and StackExchange.Redis; the integration tests for sessions, limits and the sign-in waits of run 12 must be green with it |
| #715 | msw 2 → 3, a major version, tests only, red | Do the migration if it's only in test files and done within about an hour. Otherwise leave it open and write what it needs |
| #718 | Microsoft.Bcl.Cryptography 10 → 11, green | **Don't take.** It is pinned by hand for a CVE fix while the app is on .NET 10 (`Pena_e_Arte.Infrastructure.csproj`, the comment above it); version 11 belongs to .NET 11. Close it with `@dependabot ignore this major version`, and check that 10.0.x still gets its updates |
| #717, #719 | EF Core 10, red | **Don't touch.** They're RUN19 |

One PR for #743 and one for #744 if both are clean; Dependabot's own PRs may be merged as they are after a rebase. CI's checks for known vulnerabilities stay on. After each merge: `/version.json`, sign-in page and booking page load, no new error type in the API's log in the first 15 minutes, and one email in `NotificationLog` sent successfully after the Resend update (the next real one, or a scheduled one; don't cause one).

No Help change: say so in the PR.

## 5. Benchmark

WCAG 2.2: focus isn't lost or hidden when something closes (2.4.3 Focus Order, 2.4.11 Focus Not Obscured), and a page works at 320px and at 200% text without sideways scrolling and without content being covered (1.4.4, 1.4.10). The dialog pattern of the ARIA Authoring Practices says that focus returns to the element that opened the dialog, unless it no longer exists; then to a place that makes sense for the task. That is §2.2.

## 6. Flag, don't build

- The signed-in shell's header on windows under 320px, landscape phones: nothing found, no change.
- `PublicPageHeader` and `StudioPageHeader` could be one component. Not now.
- Anything found while measuring that isn't in §2 to §4: name it.

## 7. Stop rules

- A live check fails: revert that merge, confirm the revert is live, write the handoff, and start no further step.
- §2.1: if a container root moves anything else on a page (compare screenshots at 1440, 768 and 390px before and after), leave that page as it was and name it.
- Step 3: a package that needs changes in application code is held back.

## 8. Self-check

- [ ] Every page with `PublicPageHeader` or `StudioPageHeader` has a container root; the test proves it.
- [ ] Screenshots before and after are the same at 100% text on 1440, 768 and 390px.
- [ ] All three dialog components use the hook; the four special dialogs still do what they did.
- [ ] Client page: no sideways scroll at 320px, both roles, 100% and 200% text.
- [ ] The old-files script: seven cases green, the comment says the rule.
- [ ] Updates: a table in the handoff with every package, taken or held back, and why.
- [ ] Help: none changed, and each PR says why.

## 9. What you hand over

`claude-shared\handoffs\code-to-desktop-small-repairs-<date>.md`: PRs, commits, deploy times; the measured widths; what differs from this prompt; the updates table; before and after pictures of §2.1 and §2.3; Phi's checks; board changes. One line in `log.md`. Decisions Log: one entry per step.

**Phi's checks:** (1) on his phone with the largest text size, Home, Pricing and Discover: he can read the page under the header. (2) On a computer, in Clients, open "Send Reminder" with the keyboard and press Escape: the outline is back on that button. (3) A client's page on his phone doesn't move sideways.
