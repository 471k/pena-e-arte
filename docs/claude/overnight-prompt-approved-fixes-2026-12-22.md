# APPROVED-FIXES: four small jobs that were approved or queued and never built

- **From:** Claude Desktop · **Date:** 2026-12-22, 04:40 Europe/Paris
- **Requester:** Phi, 22 Dec 04:31. Decisions of 17 Dec (board H52, H54) plus Code's own build queue
- **Mode:** fully autonomous, no user present. Parts A to D, one PR each, in this order. Each part stands alone: a part that stops doesn't stop the next one.
- **Checked against:** `origin/main` `d25ffcd6`. Branches from `origin/main`, never stacked.

## Common rules

No new package. No new anonymous endpoint. No `useEffect` for data, TypeScript strict, explicit C# types, no PII in logs. Tests and Help ship with each change; where nothing changes for a user, the PR says so and uses `[skip-help-sync]`. Merge-on-green, live check, handoff as in the paste.

---

## Part A: AREA-PHOTO-CATEGORY (Phi, 17 Dec: "Fix; correct the 2 staging rows")

**Fault.** Booking photos marked "Area photo" are stored as `Reference`. `AppointmentAttachmentCategory.AreaPhoto` is 0, the CLR default. `AppointmentAttachmentConfiguration` and `BookingDraftConfiguration` set `.HasDefaultValue(AppointmentAttachmentCategory.Reference)`, so EF Core treats 0 as "not set", leaves the column out of the INSERT, and the database fills in `Reference`.

**Effect.** Staff see the photo of the body area under reference images and an empty "Area photo" section (`AppointmentDetailPage`). Readiness counts it as a reference image (`AppointmentReadinessReader`, line 49), so a booking can look ready without one. The client's limit of 6 reference photos counts it too (`MyAppointmentImageRules`). Every guest booking is affected, because the guest form requires an area photo.

**Fix.** In both configurations add `.HasSentinel(Domain.Enums.AppointmentAttachmentCategory.Reference)`. The entities already start at `Reference`, so "not set" and the database default agree, and `AreaPhoto` is written. Don't renumber the enum and don't remove the column default (old rows and raw inserts rely on it).

`NoPendingModelChangesTests` must stay green. If EF reports a pending change, one migration with **empty** `Up` and `Down` is allowed, only to refresh the snapshot. If a real schema change appears, stop this part.

**Tests.** Integration, against the real database: `AreaPhoto` survives a round trip through `CreateAppointmentCommand`, `CreateGuestAppointmentCommand` and `SaveMyBookingDraftCommand`; `Reference` still does; an area photo alone doesn't satisfy `RequiresReferenceImage`; six reference photos can be added beside one area photo. Mutation-check: remove the sentinel and the first test must fail. Add an architecture test over the EF model: for every enum or bool property with a configured default, EF's own `IProperty.Sentinel` equals that default, so no real value is silently dropped (candidates to look at: `CampaignRecipient.Status`, `Studio`'s artist-pay arrangement, `Subscription.BillingInterval`). Fix only the two photo columns; list any other finding in the handoff and keep it as a named exception in the test.

**Data.** The object's folder says what the person chose: `…/AreaPhoto/…` for signed-in bookings (`BookAppointmentForm.buildUpload`), `appointments/guest-pending/{studioId}/area/…` for guests.

- **Staging:** in one transaction, set `Category = 'AreaPhoto'` where the category is `Reference` and the address has one of those two folders. Expect 2 rows; if the count is above 5, change nothing and report. This is Phi's go for staging only.
- **Production:** count the same rows, read-only (`rosql.sh`). It was 0 photos on 16 Dec. If any exist, **don't change them**; put the count at the top of the handoff.

**Help.** What the forms and staff pages say is already right; the data now matches it. No change; say so.

---

## Part B: two CI guards

1. **CLIENT-REGISTER-CONTRAST-FLAKE.** `accessibility.spec.ts`, "`/client-register` is inside the public accent scope", timed out once in `waitForLoadState("networkidle")`. Likely cause, to confirm first: `index.html` loads Google's and Apple's sign-in scripts from the internet and `mockApiFallback` covers only `/api/v1/**`, so the test waits for a third party. `pages-on-demand.spec.ts` already answers every `https://` request with an empty script. Do the same for the sign-in pages in this file (both lists: `SCOPED_PAGES` and `ONE_H1_PAGES`), in one helper in `helpers.ts`. Don't raise a timeout and don't add retries. If a test needs Google's frame, give it a real light page (`srcdoc`), because Chrome paints nothing behind an empty frame. Prove it: 20 runs of both groups with the network cut, all green.
2. **HOME-JS-LIMIT.** `pages-on-demand.spec.ts`, `HOME_JS_LIMIT_BYTES = 483_000` was measured on 20 Dec plus 10%. Help text has left the first script since then (#724). Measure on this branch, set measured plus 10% rounded up to the next 1,000, and change the date in the comment.

No Help change.

---

## Part C: housekeeping (no code)

1. **Close Dependabot PRs #645, #651 and #652** with: "Staying on the .NET 10 long-term-support line (decision of 17 Dec 2026). .NET 11 ends support on the same day, so moving gains nothing." If Dependabot would reopen them, add `ignore` rules for those majors to `.github/dependabot.yml`. Leave #643 and #714–#719 alone.
2. **PORTABLE-DOC-DRIFT.** `docs/claude/architecture.md`, "Client Portable Profiles (Cross-Tenant)" (line 1713), says the service is injectable only for the client or admin and "Never inject it in owner/artist handlers", and that it is the only second approved use of `IgnoreQueryFilters()`. In fact `GET /api/v1/clients/{userId}/portable-profile` is `ArtistAndAbove` (`ClientEndpoints.cs:41`), and the approved list has over fifty entries. Describe what the code does: staff may read it when the client has opted in, name and tattoo history only, never the body map or health data. Correct rows 1347 and 538 the same way ("Client themselves or AdminOnly", "admin-scoped only"). **Read `GetPortableProfileQuery` first:** if a staff caller can read more than that, or without the opt-in, stop and report it as a security finding instead of documenting it.

---

## Part D: DEV-TOOLS-REFRESH (test and build tools only)

RUN15 found 18 dev-only advisories, one critical: `cross-spawn` 7.0.6, on Windows, so it concerns Phi's PC and not production.

1. `pnpm audit` before, saved to the evidence folder.
2. Lockfile only, within the ranges `package.json` already has: `cross-spawn`, `browserslist`, `source-map-js`, `semver`, `minimatch`, `baseline-browser-mapping`. No edit to `package.json`. Keep `jsdom` on `~31.2.0` and `msw` on 2.
3. **Guard:** `pnpm list --prod --depth Infinity` must be identical before and after. If a production package moves, undo that one update.
4. Compare `sizes.sh` before and after: `browserslist` data can change CSS prefixes. Any difference in the built files must be explained in the PR.
5. `pnpm audit` after, with what is left and why (`ws` waits for a POK SDK release, as decided).

Install in a real worktree install, never through a junction (helpers README, "9 Dec warning"). No Help change.

---

## Done when

- [ ] A: photos keep their category on all three paths; staging corrected; production count reported.
- [ ] B: 20 green runs; the new limit in place.
- [ ] C: three PRs closed; `architecture.md` matches the code.
- [ ] D: production dependency tree unchanged.
- [ ] One handoff, `claude-shared\handoffs\code-to-desktop-approved-fixes-2026-12-22.md`, with a verdict per part; `log.md` lines.

Commit messages: `fix(bookings): area photos keep their category` · `test(e2e): sign-in pages don't wait for third parties; lower the home script limit` · `docs(architecture): the shared client profile as built` · `chore(deps-dev): refresh build and test tools`
