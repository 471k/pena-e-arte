# META-PIXEL: a real cookie choice, and studio sign-ups counted by Meta for those who agree

- **Date:** 2026-12-24, Europe/Paris
- **Requester:** Phi. Source: the doc "TattooOS ads: specs for Engineering", Spec 2 (Marketing)
- **Written by:** Claude Desktop (engineering consultation), read-only against the code
- **Checked against:** `origin/main` `47e82832`. If a quoted line has moved, follow the code and say so in the PR.
- **Mode:** fully autonomous, no user present. Phi's paste is the go for **Step A** (build it, switched off, merge and deploy). **Step B publishes the new Privacy Policy and switches Meta on, so it needs its own go** (§9).
- **Order:** Step A after runs 15 to 18; it doesn't need PRIVACY-NOTICE. Step B only after PRIVACY-NOTICE has finished.

## 0. Before you start

1. No other run is open. `/version.json` on the three hosts names the same commit as `origin/main`, and `/health` is healthy.
2. No merge and no deploy on a Tuesday between 04:00 and 08:00 Paris.

```bash
git fetch origin
git worktree add ../wt-meta-pixel -b feat/meta-pixel-2026-12-24 origin/main
# in the worktree: copy this file to docs/claude/ if it isn't there, then the checkpoint commit
git add docs/claude/overnight-prompt-meta-pixel-2026-12-24.md
git commit -m "docs: prompt META-PIXEL (checkpoint before the change)"
```

## 1. What it does

A visitor chooses "Allow ad cookies" or "Essential only". For those who allow, Meta gets a `PageView` on four pages and one `CompleteRegistration` when a studio is created. For everyone else, the browser never contacts Meta.

**One switch:** the build argument `VITE_META_PIXEL_ID`. Without it the site is exactly as today: the old notice, the old Privacy Policy, no footer link, no script. So Step A can go live at any time, and Step B is a small PR that changes everything visible in the same release.

## 2. Decisions

**Made. Don't re-open them.**

| # | Decision | By |
|---|---|---|
| M1 | The notice's words and both Privacy Policy texts (§5.3, §5.5), word for word | Legal, 24 Dec, reported by Phi |
| M2 | Pixel ID `2074314366612327`, in production only. It is visible in the page's code by nature, so it isn't a secret. | Marketing |
| M3 | No choice counts as no. So does a choice that can't be stored or read back. | Phi's doc; Desktop |
| M4 | `cookie-consent = accepted` in local storage covers essential cookies only. Those visitors are asked again. | Phi's doc |
| M5 | **The choice is a cookie on `tattooos.co`, not local storage.** The site runs on `tattooos.co` and `app.tattooos.co`, and local storage isn't shared between them, while Meta's `_fbp` cookie is set for the whole domain. With local storage, someone who withdraws on one address would still be "allowed" on the other. | Desktop |
| M6 | The choice lasts 180 days, yes and no alike; then the visitor is asked again. (CNIL recommends keeping a refusal for six months.) Safari may drop it sooner: then we ask again, which is safe. | Desktop |
| M7 | Both buttons look the same: same size, same outline style, side by side or stacked. No ✕: closing without choosing would be a third, unclear answer. | Phi's doc |
| M8 | The script is fetched only on one of the four pages, and only after a yes. Never on another page, even when allowed. | Desktop |
| M9 | `/embed/*` (a studio's own website) keeps today's notice and never asks about our ads. | Desktop |
| M10 | The Privacy Policy gets its own date and keeps "Version 2". The other three legal pages change nothing. | Phi's doc |
| M11 | Policy, notice and pixel go live in one release. The doc says "publish, then switch the pixel on": in one release, no visitor can meet the pixel without the new text. | Desktop |

**Open. Flag them in the handoff, don't decide:**

- `/` isn't in Marketing's list of pages. Leave it out. If ads lead there, Marketing says so.
- "Version 2" will stand on two different Privacy Policy texts, told apart by the date. Legal said no new number *for the Terms*; ask about the Privacy Policy.
- **An older finding, not part of this change:** `useTrafficBeacon.tsx` keeps a visitor id (`pea_visitor_id`) in local storage for our own traffic numbers, for every visitor, without asking. Section 13 says we only use what is "needed to run the service". Legal should say whether that covers it. Don't change it here.

## 3. Don't touch

- The sign-up requests and their order in `useStudioSignUp.ts`, except the one line in §5.4. `useSoloSignUp.ts`, client sign-up, login.
- `useTrafficBeacon.tsx`, `identityScripts.ts` (read it for the pattern), `sw.js` (it already leaves other origins alone).
- `platformTermsContent.ts`, `clientTermsContent`, the Refund Policy, `LEGAL_VERSION`, `LEGAL_LAST_UPDATED`, `LEGAL_VERSION_HISTORY`.
- The backend. No endpoint, no migration, no Conversions API.
- `cd.yml` and any overlay in Step A. Meta's own dashboards, ever.

## 4. Constraints

- **No new package.** No Meta, consent or cookie library: this is about 150 lines, and a package would decide for itself when to load.
- TypeScript strict, no `any`: type `fbq` as far as we use it. No `console.log`. No `useEffect` for data. The effect that follows the route is not data fetching; `useTrafficBeacon` is the precedent.
- Nothing personal goes to Meta: no name, email, phone, studio name, address, NIPT, studio id or user id. No third argument on `init`, no parameters on events.
- `nginx.conf.template` and the ingress files set no Content-Security-Policy. Check the live response headers (Cloudflare could add one). If there is one, stop and flag it.
- Tests and Help ship with the change. No skipped test, no raised limit. Tenant isolation, endpoints and logging: untouched.

## 5. Build (Step A)

### 5.1 The choice: `frontend/src/shared/ads/adConsent.ts`

```ts
export type AdChoice = "allow" | "essential";
const COOKIE = "tattooos_ad_cookies";
const MAX_AGE_SECONDS = 180 * 24 * 60 * 60;
```

- `readAdChoice(): AdChoice | null`: anything other than the two values is `null`. A browser that throws: `null`.
- `saveAdChoice(choice)`: `Path=/; Max-Age=…; SameSite=Lax`, `Secure` on https, and `Domain=tattooos.co` when the host is `tattooos.co` or ends in `.tattooos.co`. On any other host, no `Domain`. Then **read it back**. If it isn't there, the choice for this page load is `essential` (M3), and the notice still closes.
- A small store with `subscribe`, for `useSyncExternalStore`, so that a choice works at once and without a reload. Ask again when the window gets the focus: the choice may have changed in another tab or on the other address.

The staging site shares the parent domain and will see the cookie. It has no pixel ID, so nothing reads it there.

`frontend/src/shared/ads/adPixelId.ts`: `adPixelId(): string | null` returns `import.meta.env.VITE_META_PIXEL_ID` if it is 10 to 20 digits, else `null`. Everything in this prompt hangs on it.

### 5.2 Meta: `frontend/src/shared/ads/metaPixel.ts`

```ts
const PAGES: ReadonlySet<string> = new Set(["/features", "/pricing", "/faq", "/register"]);
```

Compare paths in lower case and without a trailing slash, because React Router matches both.

**Start**, once per page load, at the first listed page after a yes. Meta's usual queue function first, then exactly this order, and only then the script tag for `https://connect.facebook.net/en_US/fbevents.js`:

```ts
fbq.disablePushState = true;            // no PageView of its own when the route changes
fbq.allowDuplicatePageViews = true;     // see the warning below
fbq("set", "autoConfig", false, id);    // no button clicks, no page details
fbq("consent", "grant");
fbq("init", id);                        // no third argument: Advanced Matching stays off
```

**Warning, check this against the real script.** Meta's [article on single-page apps](https://developers.facebook.com/ads/blog/post/2017/05/29/tagging-a-single-page-application-facebook-pixel/) says that with its history listener off, only one hand-sent `PageView` works per page load. Then someone who opens Features and then Pricing would count once. `allowDuplicatePageViews` is the flag that wrappers use against that, but I found it in no Meta document. §6 has the test that decides. If the flag doesn't work: don't turn the history listener on, because it reports signed-in pages. Keep one `PageView` per page load, write it in the handoff as a known limit, and tell Marketing.

**Sending:**

- `trackPage(pathname)`: only with a yes, only for a listed page, once per visit to that page.
- `trackStudioSignUp()`: `fbq("track", "CompleteRegistration")`, no parameters.
- **Meta reads the page address when it sends, not when we ask.** So nothing may wait in the queue across a route change: until the script's `load` event, remember at most the current page, and on `load` send it only if the visitor is still there. A sign-up that finishes before the script has loaded isn't sent. A missing count is better than a dashboard address at Meta.
- Every call sits in a `try/catch` that does nothing. A blocked, slow or broken Meta script never changes what the visitor sees.

**Withdrawal** (allow → essential): stop our own sending first, then `fbq("consent", "revoke")`, drop anything waiting, delete Meta's cookies. No reload. The script stays in the page and is silent. Allowed again later: `fbq("consent", "grant")`, no second `init`.

`removeMetaCookies()`: `_fbp` and `_fbc`, for `Path=/`, once without `Domain`, once for the host, once for `tattooos.co`. Look at what else the real script leaves in local or session storage, remove that too, and list it in the PR. Also run it at start whenever the choice isn't `allow`: it clears what is left after a withdrawal on the other address.

**Route:** a component `AdPixel` in `main.tsx` beside `<TrafficBeacon />`, with `router.subscribe` as there. Without a pixel ID it renders nothing and subscribes to nothing.

### 5.3 The notice: `CookieConsentBanner.tsx`

Without a pixel ID, or on `/embed/*`: exactly today's component, words, storage and tests. With one:

- Shown while there is no choice, on every page, like today.
- The words, with "Privacy Policy" as the link to `/privacy`:

> We use essential cookies to keep you signed in and remember your preferences. If you agree, we also use Meta’s cookies to see whether our ads bring studios here. See our Privacy Policy.

- Two buttons: **Allow ad cookies** and **Essential only** (M7). In the reading order, the text comes first.
- Keep `data-cookie-banner`, `role="region"`, `aria-label="Cookie consent"` and `--cookie-bar-h`: other parts hang on them. The notice is taller now. It must not cover the sign-up button or the end of a page. The signed-in layouts and `ClientPageLayout` pad their bottom by its height; check `RegisterStudioPage`, `StudioContentLayout`, `PublicContentLayout`, `AccountPageLayout`, Home and Discover, and give the same padding to those that don't.
- Opened from "Cookie settings": the same notice, with a line under the text, "Ad cookies are allowed now." or "Ad cookies are off now.", and the focus moves to it. After a choice, or Escape (which changes nothing), the focus goes back to the link.
- The long code comment asks for a real opt-in "if any analytics or marketing cookie is ever added". Replace it with one that says this is it.

### 5.4 Where it is called

- `SiteFooter.tsx`: with a pixel ID, all three variants get a last item "Cookie settings". It is a `<button type="button">` that looks like the links beside it, because it opens something and doesn't navigate.
- `useStudioSignUp.ts`, in `create()`, right after the `try/catch` around `registerStudioOwner` and before `forgetDraft()`:

```ts
    // The studio and its owner exist now, whatever happens next: sending the form again could only be refused.
    trackStudioSignUp(); // META-PIXEL: once per studio, before the sign-in; nothing without the visitor's yes
    forgetDraft();
```

That is the only place. Email, Google and Apple sign-ups all pass here; step 1, a refused request, a client and an independent artist don't.

### 5.5 The Privacy Policy: `PrivacyPolicyPage.tsx`

Only with a pixel ID. Section 7, a new item after "Meta (Instagram)":

> Meta (advertising): if you agree to ad cookies, Meta receives information about your visit to our pages for studios, such as the page address, your IP address and browser details, and whether a studio sign-up was completed. We do not send Meta your name, email or phone number.

Section 13, a new last paragraph:

> If you agree, we also use Meta’s cookies to see whether our ads bring studios to TattooOS. They are off unless you allow them. You can change your choice at any time under Cookie settings at the bottom of the page.

**The date.** All four pages read `LEGAL_LAST_UPDATED` today. Add to `legalMeta.ts`:

```ts
/** The Privacy Policy's own date, from the day its Meta (advertising) texts were published (META-PIXEL). Null until then:
 *  the page shows LEGAL_LAST_UPDATED like the other three. The Terms keep theirs (Legal, 24 Dec 2026). */
export const PRIVACY_LAST_UPDATED: string | null = null;
```

The page shows `PRIVACY_LAST_UPDATED ?? LEGAL_LAST_UPDATED` with a pixel ID, and `LEGAL_LAST_UPDATED` without. `LegalTextsRun16.test.tsx`, "every legal page shows the new version line", stays as it is for a build without an ID.

### 5.6 Build configuration

- `frontend/Dockerfile`: `ARG VITE_META_PIXEL_ID=""` beside the other `VITE_` arguments.
- `.env.example` and `frontend/.env.example`: `VITE_META_PIXEL_ID=` with a comment: production only, leave it empty.
- `ci.yml` and `cd.yml`: nothing in Step A.
- **Guard test** (Vitest, in `frontend/scripts/__tests__/`, where tests can read files): `cd.yml` has `VITE_META_PIXEL_ID` at most once, in the production image's `build-args` and never in staging's; and it is there **exactly when** `PRIVACY_LAST_UPDATED` isn't null. So nobody can switch Meta on without the policy's new date.

## 6. Tests

**Unit and component**
- `adConsent`: each value, garbage, blocked cookies, the domain for `tattooos.co`, `app.tattooos.co`, `staging.tattooos.co`, `localhost` and `eviltattooos.co` (no match).
- `metaPixel`: the order in §5.2; no script without an ID, without a choice, after "Essential only", on another page; one `PageView` per visit; withdrawal and allowing again; nothing thrown when `fbq` throws or the script fails.
- The notice in all its states, and the old one unchanged without an ID. Focus there and back. The footer in three variants, with and without an ID.
- `useStudioSignUp`: called once for email, Google and Apple; not called after a refused request; not called by the independent artist's form; sign-up still ends on the dashboard when `trackStudioSignUp` throws.
- The Privacy Policy with and without an ID, both texts compared word for word.

**E2E**, a new `ad-cookies.spec.ts` on a second dev server with `VITE_META_PIXEL_ID=000000000000000` (own port, own Playwright project; if two Vite servers fight over the dependency cache, use a build and `vite preview`). The normal suite keeps running without an ID, so its many `cookie-consent = accepted` lines stay as they are. Same method as `pok-card-form-on-click.spec.ts`: record every request to `facebook.com`, `facebook.net` and their subdomains, answer `fbevents.js` with a small stand-in, abort the rest.

1. First visit, and after "Essential only": **no request to a Meta host** on the four pages, Home, `/s/:slug` and `/book`.
2. After "Allow": one `PageView` on each of the four pages, opened one after another without a reload. None on Home, Discover, `/login`, `/s/:slug`, `/book`, `/share/:token`, `/embed/:slug`.
3. A studio sign-up: exactly one `CompleteRegistration`, then nothing on the dashboard, in Settings or in Billing.
4. Allow on `/pricing` with a slow script, then go to `/login` at once: nothing is sent.
5. Withdraw through "Cookie settings": nothing more without a reload; `_fbp` and `_fbc` are gone.
6. The Meta script blocked: the sign-up works.
7. Keyboard only; axe in light and dark; 320px and 390px, 100% and 200% text: at the end of `/register`, the button and the footer are clear of the notice.

Mutation-check 1 and 4: load the script without asking, and remove the "still on that page" check. Both tests must fail.

**Once, by hand, not in CI: the real script.** Fetch the real `fbevents.js` with the made-up ID, and abort every request to `facebook.com/tr`, so no event reaches Meta. Record each aborted request's event name (`ev`) and address (`dl`), and answer in the PR: (a) does a second `PageView` leave after a route change? (b) does anything leave on a click, a form entry or a signed-in page? (c) is `dl` always one of the four pages? (d) what stays in cookies and storage? If (b) or (c) is wrong, Step B is blocked: say so first in the handoff.

## 7. Help, part of done (rule 7)

Help must match what people see, and in Step A they see nothing new. So **Step A changes no article**: say that in the PR, and use `[skip-help-sync]` in the last commit's message, because `ci.yml` watches `features/studios/`. **Step B** makes these changes in `support-kb/en/`, then runs `export-manual.ts`, `validate.ts` and `export-manual.ts --check`:

| Article | New tip |
|---|---|
| `guest-legal` | `We only use Meta's ad cookies if you allow them. To change your choice, scroll to the bottom of a public page and pick "Cookie settings".` |
| `legal-documents` | `Ad cookies are off unless you allow them. To change your choice, open a public page such as the home page and pick "Cookie settings" at the bottom.` Also add `cookies`, `cookie settings`, `ad cookies` and `meta` to the keywords of both. |

**Tours:** no new step. They run on signed-in pages, and nothing there changes. Check that the taller notice doesn't hide a step's target.

## 8. Benchmark and `architecture.md`

**Benchmark (24 Dec 2026):** refusing has to be as easy as accepting ([CNIL](https://cnil.fr/en/node/166405)), and most EU authorities want the refusal beside the "accept" button ([EDPB cookie banner report](https://www.edpb.europa.eu/system/files/2023-01/edpb_20230118_report_cookie_banner_taskforce_en.pdf)). Two equal buttons and a permanent link meet both. **Stricter than usual, on purpose:** many sites load Meta's script first and hold it back with `consent revoke` ([Meta's guide](https://developers.facebook.com/docs/meta-pixel/implementation/gdpr)). We don't fetch it at all before a yes, because even the download tells Meta about the visit.

**`docs/claude/architecture.md`:** a Decisions Log row with M1 to M11, the answers to (a) to (d), and "off until Step B"; a Feature Module Map row. **`frontend.md`:** a short rule that a third-party script loads only through a module like `shared/ads`, never from `index.html`.

**Live check of Step A, read-only:** the old notice, no "Cookie settings", "Last updated: 16 December 2026. Version 2." on `/privacy`, and no request to a Meta host.

Commit message: `feat(ads): a real cookie choice and Meta sign-up tracking, switched off (META-PIXEL) [skip-help-sync]`

## 9. Step B: publish and switch on. **Only with Phi's own go**

Phi's go: `Go META-PIXEL step B. Policy notices says "Everyone has the email". Marketing has set the pixel as listed.`

**All of these first. If one is missing, don't start:**

1. Today, in Tirana, is the `PolicyNotice__EffectiveDate` in the production overlay, or later.
2. Phi's message says that Support → Policy notices shows `AllSent`. With `Incomplete`, Phi and Legal decide.
3. Step A's answers (b) and (c) were clean.
4. Marketing confirms, in Meta's Events Manager for this pixel: automatic events off, automatic advanced matching off, no events added with the Event Setup Tool. These work from Meta's side, and our code may not stop them all.

**One PR**, `feat/meta-pixel-on-<date>`:

- `cd.yml`, the **production** frontend image's `build-args` only: `VITE_META_PIXEL_ID=2074314366612327`.
- `legalMeta.ts`: `PRIVACY_LAST_UPDATED = "<d MMMM yyyy>"`, the day of the release.
- Help (§7). `architecture.md`: on since, and the notice's dates.

**Live check, without pressing "Allow"**, so that no test event lands in Meta's numbers: on both production addresses the new notice with two buttons, "Cookie settings" in the footer, both texts and the new date on `/privacy`, and no request to a Meta host before a choice and after "Essential only". The Terms, Client Terms and Refund Policy still say 16 December. Staging: the old notice, no Meta.

**Phi's or Marketing's checks**, with a Meta sign-in: in Test Events, one `PageView` on each of the four pages after "Allow". The first real studio sign-up shows one `CompleteRegistration`.

**Rollback:** revert the PR. Without the ID the script and the notice are gone at the next load. The Privacy Policy goes back with it, so tell Phi: account holders were told about the change.

Commit message: `feat(ads): the new Privacy Policy, the cookie choice and Meta's pixel go live (META-PIXEL step B)`

## 10. Done

- [ ] Step A merged and live. For visitors, nothing changed. CI and CodeQL green. No package, no backend, no overlay, no `cd.yml` change.
- [ ] Nothing in §3 changed. `git grep -n "facebook" -- frontend/src frontend/index.html` finds only `shared/ads` and its tests, beside the Instagram and social-link code that was there before.
- [ ] Every acceptance point of the doc's Spec 2 has a test, or a named check of Phi's. No blanks.
- [ ] The four answers from the real script are in the PR.
- [ ] Handoff `claude-shared\handoffs\code-to-desktop-meta-pixel-2026-12-24.md`, one `log.md` line: §2's open points first, then what Step B waits for.
