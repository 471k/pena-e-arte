# STUDIO-PAGES: the six pages for studios, in Home's look, and a new Features page

- **Date:** 2026-12-22, 16:46 Europe/Paris
- **Requester:** Phi ("yes", 16:27), after the audit of `/features` (16:13) and the draft
- **Written by:** Claude Desktop (engineering consultation), read-only against the repo
- **Checked against:** `origin/main` `338eaab8`. The shell, the header and the new look of all six pages were built and measured in a private copy of that commit (§9). The new Features layout was measured as a drawing, not as React.
- **Draft:** canvas "Features page, fixed: audit draft" (https://claude.ai/artifact/URXucj7J3eDGkKZfekMzFX). Where the canvas and this file differ, this file wins; §5.4 lists the differences.
- **Files for this run:** `claude-shared\handoffs\studio-pages-assets-2026-12-22\` (eight pictures, `prototype.patch`, how the pictures were made)
- **Mode:** fully autonomous, no user present. Phi's paste is the go for everything this prompt allows, merge and deploy included, and nothing outside it.

## 0. Before you start

1. The MESSAGES-PAGE run has ended and written its handoff. A step of it that stopped or was reverted doesn't block this run.
2. `/version.json` on tattooos.co, app.tattooos.co and staging.tattooos.co names the same commit as `origin/main`; production and staging are healthy.
3. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

```bash
git fetch origin
git worktree add ../wt-studio-pages-1 origin/main -b feat/studio-pages-<date>
```

Two steps, two PRs. Step 2 starts in a fresh worktree (`perf/sign-in-scripts-<date>`) once Step 1 is live. First commit of Step 1: this prompt, copied to `docs/claude/overnight-prompt-studio-pages-2026-12-22.md`. Never commit to `main` directly.

## 1. What's wrong today

| # | Fault on `/features` (and, where said, its five sisters) | Cause |
|---|---|---|
| C1 | Two sentences aren't true and one is loose. "All in one thread tied to the booking": a design has no appointment (`Design` has no `AppointmentId`). "By email and SMS": the Free plan sends no SMS. "Clients book the artist and time they want": they send a request the studio confirms. | Copy in `FeaturesPage.tsx` |
| C2 | No button is visible on a 1366 × 650 window; on a phone the first one is 1,281px down. "See pricing" is the filled button, the trial is the outlined one. | `MarketingCtaRow` at the end only |
| C3 | The header is made for clients: "Discover", "Sign up" (a client account) and "For studios", which leads to the page you're on. All six pages. | `PublicPageHeader` |
| C4 | The h1 is "Features": nothing says who it is for or what it does. | Copy |
| Q1 | Six cards look like buttons and go nowhere; `/use/booking`, `/use/deposits` and `/use/consent-forms` are linked from no card. | `FeaturesPage.tsx` |
| Q4 | Buttons are 40px high, footer links 16px, no skip link, nothing marks the current page. All six pages. | Shared parts |
| L1 | Home, Discover and `/register` have the dark ink look; the six pages between them don't. Content starts at x = 288 while the logo is at x = 16. | `data-theme="public"`, `max-w-3xl` |
| L4 | Every page, signed in or not, loads scripts from Google and Apple. | `index.html` |

## 2. Decisions already made (don't re-open)

| # | Decision |
|---|---|
| S1 | Six pages change look: `/features`, `/pricing`, `/faq`, `/use/booking`, `/use/deposits`, `/use/consent-forms`. They use `data-theme="public-ink"`, dark on every device, like Home. |
| S2 | Contact, the four legal pages, email preferences, unsubscribe, the shared design page and studio and artist pages keep their look (board row INK-OTHER-PUBLIC-PAGES). |
| S3 | **Only `/features` gets a new layout and new words.** The other five keep every word, price and rule. |
| S4 | The studio header shows Features, Pricing, FAQ, Sign in and "Start your free trial". People looking for a studio find "Find a studio" in the footer of these pages, and the logo still goes to Home. |
| S5 | The trial button is filled and first, everywhere on these pages. "See pricing" is outlined. Two filled trial buttons in one view (header and hero) are fine: they are the same action. |
| S6 | Product pictures are real screens of the app on made-up data. They ship as files; nothing is generated at build time. |
| S7 | New words are marked `TODO(marketing)`, as in `pricingCopy.ts`, and ship. The handoff lists them for Marketing. |
| S8 | No customer numbers, quotes, logos or ratings. No claim that isn't in §5.3. |

## 3. Flag, don't build

- **The page's text in the first HTML** (today only the `<head>` is written per route, so a first visit is blank until the app loads). It needs a server render in the build and is its own run.
- A video or a tour, comparison tables, testimonials, other languages, a menu button on phones.
- Any change to plans, prices, trial length or offers.

## 4. Constraints and "do not touch"

- Frontend and docs only. No C#, endpoint, migration, `k8s/**`, nginx, Dockerfile or workflow. No new npm package.
- TypeScript strict, no `any`. No `useEffect` for fetching. No `console.log`. Tokens only, no raw colours; the band uses `--ink-band` as Home does.
- Tests and Help ship with each step.

| Don't touch | Why |
|---|---|
| `PublicPageHeader`, `PublicContentLayout` (behaviour) | Still used by Home, Contact and the legal pages |
| `HomePage.tsx`'s look and words | Only its shared class strings move out (§5.1) |
| `pricingPlans.ts`, `PlanCard`, `PlanPrice`, `TrialCard`, the two pop-ups, the offer logic | They are built on tokens and need no change (§9) |
| `index.css` colour values | The ink set already covers these pages |
| `GoogleSignInButton`'s waiting and fallback logic (Step 2) | It already waits for the script to arrive |

## 5. Step 1: the six pages (one PR)

### 5.1 Shared parts (new files, so nothing is added to Home's download)

`e2e/pages-on-demand.spec.ts` holds Home under 391,000 bytes. Don't raise it.

- **`features/public/publicLayout.ts`:** move `CONTAINER`, `SECTION_GAP`, `BIG_HEADING`, `ROW_LINK` and `DISPLAY` out of `HomePage.tsx`, unchanged, and import them back. Add `STUDIO_H1`: `${DISPLAY} text-[clamp(2.5rem,4.6vw,4rem)] leading-[1.04] text-balance`.
- **`StudioContentLayout.tsx`:** `useDocumentMeta` as in `PublicContentLayout`; `<div data-theme="public-ink" className="flex min-h-screen flex-col bg-background">`; `SkipToContent`; `StudioPageHeader`; `<main id="main-content" tabIndex={-1}>` (use the `MAIN_CONTENT_ID` constant); `SiteFooter` in its studio form. `bleed` as today; otherwise `main` is `CONTAINER` with `pt-[clamp(2.5rem,5vw,4.5rem)] pb-[clamp(4rem,8vw,7.5rem)]`.
- **`StudioPageHeader.tsx`** (measured in the prototype, §9):
  - sticky as today (`short-viewport:relative`), `border-b border-rule`; the row sits in `CONTAINER`, so the logo and the h1 start on the same line.
  - `BrandMark` with `surface="dark"`; add a swap at 448px: the full lockup from 448, the small mark below.
  - Links: 44px high, `text-sm` below 900px and `text-base` from there. The current page: `aria-current="page"`, text in full colour, a 2px `primary` underline. On the three `/use/*` pages "Features" is marked with `aria-current="true"`.
  - "Start your free trial" → `/register`, filled, 44px, shown **from 700px**. Below that the page's own button is on the first screen.
  - Signed in: the three links and `AuthenticatedNav`; no "Sign in", no trial button.
- **`SiteFooter`:** a `variant="studio"` prop. Left-aligned in `CONTAINER`, "Find a studio" → `/discover` first, then the five policy links, each 44px high and 16px text; the copyright line at the right. The default form doesn't change.
- **`MarketingCtaRow`:** "Start your free trial" first and filled, "See pricing" second and outlined, both at least 52px high. On `/pricing` it stays alone.

### 5.2 The five pages that keep their words

`PricingPage`, `FaqPage` and the three `UseCase…Page` files use `StudioContentLayout`, `STUDIO_H1` for the h1, and:

- Pricing: the full container instead of `max-w-6xl`. Nothing else.
- FAQ: the list in `max-w-[48rem]`; questions 18px. `FaqPage`'s h1 keeps `[overflow-wrap:anywhere]`.
- `/use/*`: paragraphs `mt-5 max-w-[42rem] text-lg text-muted-foreground`.

### 5.3 The Features page

New file `features/public/featuresCopy.ts` for every string below, each new line marked `TODO(marketing)`. `HomePage`'s "For studios" band is the model for the closing band.

**Hero.** h1 "Run your tattoo studio without the DMs". Line: "Bookings, deposits, consent forms and design approvals in one place." Buttons: "Start your free trial" (filled, 60px), "See pricing" (outlined, 58px). Under them: "{trialDays} days free, no card. No commission on bookings.", with `TRIAL_DAYS` from `pricingCopy.ts`; don't fetch the plans for it. From 900px the schedule picture stands to the right and runs off the window's right edge, 560px high, cut at the bottom; below 900px it is under the text.

**Jump links**, `<nav aria-label="On this page">`, one row between two `rule` lines (two by two below 900px): "Get booked", "Get paid", "Prepare the session", "Run the studio". Each goes to the section's id, with `scroll-mt` clearing the header, and moves focus to its h2.

**Three sections**, h2 in `BIG_HEADING`, one 20px sentence, three rows (24px lucide icon in `link`, 18px semibold h3, muted text), one link, pictures. From 900px text and pictures stand side by side; the second section has its pictures on the left. In the DOM the text always comes first.

| Section | Sentence | Rows | Link | Pictures |
|---|---|---|---|---|
| `booked` "Get booked" | "Clients choose an artist and a time and send a request, with no account needed. You confirm it." | **Studio and artist pages:** "Your work, services, hours and reviews, with a booking button. One link to share." **A place on Discover:** "People find your studio by place and style. You can switch the listing off." **Booking on your own site:** "Paste one piece of code and clients can book from the website you already have." | "More about booking" → `/use/booking` | `studio-page` |
| `paid` "Get paid" | "Set your own deposit, as a fixed amount or a percentage. Clients pay your studio directly." | **Deposits by card:** "Connect your payment account once. After that, clients can pay their deposit by card." **Every payment on record:** "Card and cash in one list: paid, waiting or refunded." **No commission:** "We take no cut of your bookings." | "More about deposits" → `/use/deposits` | `services`, `appointment-paid` |
| `prepare` "Prepare the session" | "Clients can approve the design and sign their forms before they arrive." | **Design approvals:** "Artists share each version of a design. Clients approve it or ask for changes, and every answer is kept." **Consent and intake forms:** "Signed on the client's own phone. Each signature is stored with its time and the exact words they agreed to." **Automatic reminders:** "By email on every plan, and by SMS on paid plans and during the trial." | "More about consent forms" → `/use/consent-forms` | `design-approval`, `consent-form` |

**`run` "Run the studio"**, sentence "The rest of the week is in the same place.", then six items in three columns (two, then one on small windows), each with a `rule` line above, h3 and one line:
**Client profiles** "Tattoo history, notes and a body map for each client." · **Messages** "Write to any client or artist in your studio, without your personal number." · **Waitlist** "When an appointment is cancelled, the next client who fits gets an email." · **Reports** "Paid deposits month by month, and by artist." · **Booth rent** "A record of what each artist owes. It never charges anyone." · **Email campaigns** "Write to the clients who agreed to hear from you. On some plans."

**Closing band** (`--ink-band`): h2 in `DISPLAY` "Get your bookings out of the DMs" (`TRIAL_HIGHLIGHT`); "{trialDays} days free. We don't ask for a card, and we don't charge you."; the trial button on the ink ground; "See pricing" and "Read the FAQ" as underlined links, 44px. This replaces the FAQ line and `MarketingCtaRow` on this page.

Before writing the page, check each line in the table once against the code or the Help article it describes. If one isn't true, leave it out and say so in the handoff. Don't reword it into something new.

**Pictures.** Copy the eight files to `frontend/public/images/features/` with a `README.md` (what each shows, that studio, people and prices are invented, that they are the app of `338eaab8`, and that a change to one of these screens needs a new shot). On phones the hero uses `schedule-phone-780.webp` and "Get booked" uses `studio-page-phone-780.webp`, through `<picture media="(min-width: 900px)">`; "Prepare the session" shows only the design on phones, "Get paid" only the appointment. `width` and `height` on every image. Hero: `fetchPriority="high"`, not lazy. The rest: `loading="lazy"`, `decoding="async"`. A 1px `border` around each; no shadow, no fake phone or browser frame.

Alt texts:
- schedule: "The week schedule in TattooOS: confirmed appointments on Tuesday, each with its artist and a paid deposit."
- studio-page: "A studio's public page in TattooOS, with its portfolio, opening hours and a Book an appointment button."
- services: "A studio's list of services. Each one shows its price, its length and its deposit."
- appointment-paid: "A client's appointment: confirmed, with the deposit paid."
- design-approval: "A client looking at version 2 of a design, with buttons to approve it or request changes."
- consent-form: "A consent form on a phone, with the agreement, the appointment and the client's typed signature."

`ROUTE_META["/features"]` stays as it is.

### 5.4 Where this differs from the canvas

- Phones show the small mark in the header, not the full logo, because "Features" is in the row too. That is what fits at 320px with 44px links.
- "Deposits by card" says "their deposit by card", not "as soon as they send a request": card payment opens 50 days before the appointment.

### 5.5 Tests

- **Will fail and need updating** (found by running the prototype against `src/features/public`, `src/shared/__tests__`, `src/shared/seo` and `src/app`: 6 of 797): `FeaturesPage.test.tsx` (headings; two "Start your free trial" links), `PricingPage.test.tsx` "offers a way to start the free trial", the three in `UseCasePages.test.tsx`, and `typography.test.tsx` "exactly one consumer" (the display face now also belongs to `publicLayout.ts`; pin that list instead of loosening the test). `index.css` line 14 names `HomePage.tsx` as the one consumer: correct it.
- **`accessibility.spec.ts`:** move `/features`, `/pricing` and `/faq` from `accentScoped` to the ink checks and add the three `/use/*` pages; the pricing pop-up test expects ring `#6430a8` in light mode and must now expect `#cbb6f3` in both; the signed-in header scan runs on `/features` and `/discover`.
- **New vitest:** header links, order and targets, signed out and signed in; `aria-current` per page; trial first and filled in `MarketingCtaRow`; the four section ids match the jump links; every picture has alt, width and height; none of the old sentences ("tied to the booking", "book the artist and time they want", "email and SMS") is on `/features`; `featuresCopy.ts` names no payment provider.
- **New Playwright** (`e2e/studio-pages.spec.ts`), light and dark, all six pages at 1440, 1024, 768, 390 and 320px: no sideways scroll; logo and h1 share the same left edge from 900px; header one row high (65px from 900px, 57px below); every link and button at least 44px high except links inside a sentence; both hero buttons inside a 1366 × 650 window, the trial button inside 390 × 844; the skip link is the first Tab stop; jump links land with the heading visible under the header; axe finds nothing.
- Keep green: `public-pages-reflow`, `reflow-200-text` (its header test runs on `/pricing`; add `/features`), `pages-on-demand`, `accessibility`, `RouteMetaConsistency`, `renderRouteHtml`.
- Weight of `/features` on a cold load at 390px: images at most 60 KB before scrolling.

### 5.6 Docs and Help

- **Help: no article describes these signed-out pages**, and nothing a signed-in user does changes. Search `helpContent.ts` and the manual for "For studios", "/features", "/pricing" and "/faq" and correct any sentence about the public header or footer that stops being true. Say the result in the PR. Tours: no selector is on these pages; no change.
- `frontend.md`: which pages use `StudioContentLayout`, the header rule, where the pictures live. `architecture.md`: Feature Module Map and Decisions Log.
- `images/features/README.md` as above.

**Live check (read-only):** `/version.json` on the three hosts; the six pages at 1440 and 390px on production; every link in the header, footer and `/features` answers 200; `/`, `/discover`, `/contact` and `/privacy` look as before.

## 6. Step 2: Google and Apple scripts only where people sign in (one PR)

Today `index.html` loads `https://accounts.google.com/gsi/client` and Apple's `appleid.auth.js` on every page. Only `OAuthButtons` uses them (`LoginPage`, `StudioAccountStep`).

- New `src/shared/auth/identityScripts.ts`: `loadGoogleIdentity()` and `loadAppleIdentity()`, each adding its `<script async>` once per page load (a second call does nothing; a tag whose load failed is removed, so opening the page again tries again). Same addresses as today.
- `OAuthButtons` calls Google's on mount, and Apple's only when `VITE_APPLE_CLIENT_ID` is set (its button is hidden without it). Loading a script on mount is a browser side effect, an approved `useEffect`.
- Remove both tags and their comments from `index.html`.
- `GoogleSignInButton` keeps its 8-second wait and its fallback. `useAppleSignIn` keeps "not loaded".
- Tests: one script tag after mounting twice; none on Home, `/features`, `/discover` or a signed-in page; Apple's only with a client id. Playwright: requests to `accounts.google.com` on `/login` and `/register`, none on the other public pages (extend `answerOutsideRequests`). The existing tests of the button, the 8-second failure and `OAUTH_NO_ACCOUNT` stay green.
- **Help:** no visible change; say so. `architecture.md`: Decisions Log. Tell Desktop in the handoff that fewer pages now contact Google and Apple, for Legal's open cookie question.

**Live check:** in a real Chrome, `/login` on production shows Google's button within 3 seconds and `/` makes no request to Google or Apple. If Google's button doesn't appear on `/login`, revert at once.

## 7. Stop rules

- A live check fails → revert that merge, confirm the revert is live, write the handoff, end. If Step 1 is reverted, Step 2 may still run: they share no file but `architecture.md`.
- A step stays red after three fix rounds, a new code-scanning alert appears, or a step needs something §3 or §4 forbids → end with the handoff.
- Never sign in or create anything on a hosted site.

## 8. Final self-check

- [ ] Two PRs merged and live; CI and CodeQL green; only `frontend/` and `docs/` changed.
- [ ] The five other pages have the same words as before (compare the text of each page before and after).
- [ ] Each line on `/features` checked against the code; the ones left out are listed.
- [ ] Numbers in §5.5 measured in a real browser, light and dark. Home's limit not raised.
- [ ] No request to Google or Apple outside `/login` and `/register`.
- [ ] Help, manual and tours checked, with the verdict in the PR.
- [ ] Handoff written: final words for Marketing, before and after screenshots at 1440 and 390px.

## 9. What Desktop built and measured

`prototype.patch` (on `338eaab8`) puts all six pages in the ink look with the new header, inside the existing layout files; it is a proof, not the structure asked for in §5.1. On it: axe (WCAG 2.2 A and AA) found nothing on the six pages at 1440 and 390px, light and dark, pricing with four plans; no sideways scroll at 1440, 600, 448, 390 and 320px; header 57px high from 320 to 899px and 65px from 900px, always one row, with the trial button from 700px (at 600px it wrapped to two rows); logo and h1 both at x = 79 (1440px) and x = 20 (390px). Type check clean. Not run on it: Playwright's own specs.

**Benchmark (checked 22 Dec).** Fresha's feature page for its messaging product puts "Get started now" right under the headline, shows screens of the product and groups features by what they are for (fresha.com/for-business/features/connect). GlossGenius repeats "Start free trial" with "No credit card required" beside it (glossgenius.com/for-team-members). After this run `/features` does the same. Deliberate difference: GlossGenius counts its features ("100+") and both show ratings or customers; we have no numbers we can prove, so none are shown.

## 10. Deliverables

- PR titles: `feat(public): the six studio pages in the ink look, a studio header, and a new Features page` and `perf(auth): load Google and Apple sign-in scripts only where people sign in`.
- `claude-shared\handoffs\code-to-desktop-studio-pages-<date>.md`, an evidence folder, one `log.md` line per change in the shared folder.

**Phi's checks:** (1) open `/features` on the computer and the phone, click the four jump links and the three "More about …" links; (2) open Pricing, FAQ and one detail page: same words, new look; (3) sign out and see Google's button on the sign-in page.
