# PORTFOLIO-PHOTOS: make portfolio photos smaller and remove their hidden details before upload

- **From:** Claude Desktop · **Date:** 2026-12-22, 01:45 Europe/Paris
- **Requester:** Phi, 22 Dec 01:28: "yes" (board PB12)
- **Mode:** fully autonomous, no user present. One PR, merged and live-checked.
- **Checked against:** `origin/main` `adb73dbf`. **Runs after STUDIO-PAGE step 3**, which creates `frontend/src/shared/uploads/prepareImage.ts`.

## 0. Start

1. STUDIO-PAGE is merged and live, and `prepareImage.ts` exists. If STUDIO-PAGE stopped before step 3, build the helper here from its §7.1 and say so.
2. Not Tuesday 04:00–08:00 Paris for a merge or a deploy. Branch `feat/portfolio-photo-prepare-2026-12-22`, from a clean worktree of `origin/main`. First commit: this prompt, copied to `docs/claude/overnight-prompt-portfolio-photos-2026-12-22.md`.

## 1. What's wrong today

- `ArtistDetailPage.tsx`, `openImagePicker` (line 373) uploads the file exactly as it was picked. `{studioId}/portfolio/` is the one public folder (`StorageFolders.IsPublic`), so anyone can download the original: up to 25 MB, with whatever the phone wrote into it, which can include **where the photo was taken**. For an artist who works from home, that is their address.
- Every visitor downloads that original in the grid and in the lightbox.
- `input.accept = "image/*"` offers files the server refuses (`GetPresignedUploadUrlValidator` takes JPEG, PNG and WebP only). The artist then sees only "Image upload failed."

Checked on 22 Dec, read-only: the public photo feed is empty, and neither public studio page we know has a photo. **So nothing public needs repairing, and this run has no clean-up job.** If that has changed when you start, say so; don't rewrite stored files.

## 2. Decisions already made

| # | Decision |
|---|---|
| P1 | Prepared in the browser with `prepareImage`, before the upload URL is asked for (the size is signed into that URL). No package, no server image library. |
| P2 | Longest side at most **2,400px**, never enlarged. JPEG at 0.85. A PNG or WebP with transparent parts stays a PNG, so flash designs don't get a black background. |
| P3 | Always re-encode, also when the picture is already small: redrawing is what removes the hidden details. The turn the phone recorded is applied first (`imageOrientation: "from-image"`). |
| P4 | A picture that can't be read is **refused with a message**. Never fall back to the original file. |
| P5 | Applies to all three categories (Fresh, Healed, Design). |

**Flag, don't build:** the same clean-up for designs (`UploadRevisionPage`; flash designs are shown publicly by signed link), booking reference photos, body photos and tattoo records; choosing several photos at once; a server-side check that refuses files still carrying a location. Desktop has put the first to Phi.

## 3. Constraints and "do not touch"

No new package, no `useEffect` for this, TypeScript strict, no `any`. No backend change, no migration. Don't touch `R2Service.cs`, `StorageFolders.cs`, `usePresignedUpload.ts` beyond what STUDIO-PAGE already did, the other upload screens, or the booking forms. Never log a file name or address.

## 4. Build

1. `prepareImage`: if STUDIO-PAGE's version lacks them, add options `{ maxEdge, quality, keepTransparency }`. Detect transparency on a copy scaled to at most 200px, not on the full picture. Close the bitmap when done. Reject zero-sized pictures and a null `toBlob`.
2. `openImagePicker`: `accept` = the keys of `ACCEPTED_IMAGE_TYPES`; then size check (as today, on the picked file), prepare, upload, save. The object key's ending follows the prepared type.
3. One busy state from the pick to the save. Today `isUploading || isSavingPf` starts only with the upload; include preparing, and block a second pick meanwhile. The button says "Adding…" in an `aria-live="polite"` region.
4. Messages: unreadable → "We couldn’t read this picture. Try a JPEG, PNG or WebP." Upload refused → the server's reason through `extractErrorMessage` (for example the storage limit), else "Image upload failed."

**Tests:** landscape and portrait limits; small picture not enlarged but still re-encoded; orientation option passed; opaque PNG → JPEG, transparent PNG → PNG; unreadable file → message and **no** upload request; the presign request carries the prepared size and type; busy state; `accept`. In Playwright, a fixture JPEG **with a GPS tag and orientation 6** (made for the test, not a real photo): the body sent to the upload URL holds no `Exif` segment, and its width and height are swapped.

## 5. Help, part of done

- `owner-artist-portfolio`, step 2: add "Photos are made smaller and details hidden in the file, such as where it was taken, are removed before upload. JPEG, PNG or WebP." Keep the 25 MB sentence.
- Manual, `#artist-profile` "Portfolio" line (2429) and the owner's copy: the same sentence.
- Tours: no step describes uploading. No change; say so in the PR.
- `architecture.md`: Decisions Log entry, and a note that this is done in the browser and isn't enforced by the server.

**Benchmark:** no source found that says how the comparison products treat hidden photo details. Present this as our own privacy choice, not as an industry standard.

## 6. Live check and done

Read-only: `/version.json` names the merge commit on both hosts, and `/s/ali-kreku` still renders. The upload itself needs a sign-in, so it goes in Phi's checks: add one phone photo to Ali's portfolio, open it on the public page, save it, and look at its details: no place.

- [ ] One PR merged and live; CI and CodeQL green; no backend change.
- [ ] No path uploads the original portfolio file.
- [ ] Help and manual updated; handoff `claude-shared\handoffs\code-to-desktop-portfolio-photos-2026-12-22.md`; one `log.md` line.

Commit message: `feat(portfolio): shrink photos and remove hidden details before upload`
