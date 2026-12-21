# Overnight prompt: OLD-BUILD-FILES, each frontend image also carries the previous builds' page files (21 Dec 2026)

| | |
|---|---|
| Date | 2026-12-20 (for 21 Dec or later), written by Claude Desktop |
| Requester | Phi. Form "After the sign-up run: 6 decisions, 20 Dec" (claude.ai artifact `5faab3c6`), saved 22:49 Paris: **old build files "Yes, own prompt"**. Phi's paste of this prompt is his go on the deploy window (§0). |
| Origin | `claude-shared\handoffs\code-to-desktop-pages-on-demand-2026-12-20.md`, flag 1 (Code's design); `code-to-desktop-session-full-2026-12-20.md` §4 item 2 and §8 |
| Mode | **Fully autonomous, no user present.** One PR, **merged** when green, deployed, checked live across **two** deploys (§8 1.7). |
| Base | `main` as SIGNUP-CLEANUP left it if that ran first; otherwise `6b060e88`. Either works: this touches different files. |
| Hosts | Live checks read **public files only** on `https://tattooos.co`, `https://app.tattooos.co` and `https://staging.tattooos.co`. No sign-in. |

## 0. Before you start

```bash
git fetch origin
git log -1 --format=%H origin/main
gh pr list --state open   # no other run's PR may be open on cd.yml or frontend/Dockerfile
```

- **Deploy window:** any time **outside Tuesday 04:00–08:00** Paris, and not while another run is deploying. This PR changes how every frontend image is built: if its first CD run fails before deploying, production keeps running the last good image (that's how CD fails today), but no new frontend ships until it's fixed or reverted.
- **Worktree:** a **fresh worktree from `origin/main`**.
- CI/CD download failures before any build or test are reruns.

## 1. Goal

| Step | PR | What ships | Who sees it |
|---|---|---|---|
| 1 | `feat/keep-old-build-files-2026-12-21` | Each frontend image (production and staging) contains this build's files **plus the previous two builds' `assets/` files**, so a tab opened before a deploy still finds the page code it asks for | Anyone with a tab open during a deploy: no reload when they move to another page |
| 2 | — | Close: handoff, session file, log | — |

About 2 to 4 hours, most of it waiting for two deploys.

## 2. Decisions already made (do not re-litigate)

| # | Decision | Source |
|---|---|---|
| B1 | **Carry the files in the image** (Code's design), not R2: when CD builds a frontend image, it copies `assets/` out of the **previous build's image** into the new one, skipping names that already exist. The names contain a content hash, so nothing clashes. | Form; Code's flag 1 |
| B2 | **"Previous build" = the image built for the merge commit's first parent** (`git rev-parse <sha>^1`): `tattooos-frontend:<parent-sha>` for production, `tattooos-frontend:staging-<parent-sha>` for staging. Exact tags only; no floating tag is read (cd.yml's own rule: "Exact-sha tag only, no floating 'staging-latest'"). Each image carries its own history forward, so a parent that itself carried files passes them on. | Desktop |
| B3 | **Keep the files of the last three builds** (this one and two before). A small history file lists, per build, the commit and its `assets/` file names; the merge keeps only files named by the last three entries. | Code (two older builds), Desktop (three in all) |
| B4 | **Fail open.** If the parent's image can't be pulled (it was never built, it was deleted, GHCR is slow), the build goes on **without** old files and says so in the job log and the job summary (a warning, not a failure). The reload from PAGES-ON-DEMAND stays as the fallback either way. | Desktop |
| B5 | **Builds without CD don't change:** `docker compose`, a local `docker build`, and `ci.yml`'s `docker-build` job (no registry, no parent) produce today's image, with an empty history. | Desktop |
| B6 | **nginx doesn't change.** `location /assets/` already serves `immutable` files with `try_files $uri =404`; it serves old files the same way. `index.html` and `/version.json` stay this build's. | Desktop |

## 3. Decisions to flag, not make

- **Image size:** report the frontend image size before and after, and the size of one build's `assets/`. The image should grow by about two builds' worth of changed files at most; if it grows by much more, say so. Don't change B3.
- **The API image** isn't touched. If you see the same problem there (it serves no page files), say so; change nothing.
- **Cleaning old images out of GHCR** is a separate question; don't add a retention job.

## 4. Do not touch

- Everything in the REDESIGN-INK prompt's §4 still holds (brand, themes, booking, payments, POK, billing, auth logic, migrations, legal texts, `docs/user-manual.html`, provider dashboards, Vault).
- **This run's exceptions:**
  - `frontend/Dockerfile`;
  - `.github/workflows/cd.yml`: the two frontend build jobs only (`build-and-push`'s frontend step, `build-and-push-frontend-staging`). No change to the deploy jobs, the secrets steps, the API image, or the triggers;
  - a new small script if the merge needs one (for example `frontend/scripts/merge-previous-assets.sh` or `.mjs`), run inside the Dockerfile;
  - tests for that script; `architecture.md` (Decisions Log), `docs/infra/` (the deploy doc, if one describes the frontend image), `frontend.md`.
- **Not** `nginx.conf.template`, `ci.yml`, k8s manifests, kustomize overlays, `vite.config.ts`, the app's code, `AppUpdateBar`, the `vite:preloadError` handler.
- No migration, no new package (npm or a new GitHub Action). No `--admin` merge, no code-scanning dismissal, no rebase of a pushed branch, no force-push.

## 5. Constraints (every run)

- **Packages and actions:** nothing new. Use what cd.yml already uses (`docker/setup-buildx-action@v4`, `docker/login-action@v4`, `docker/build-push-action@v7`) and Docker's own features (build args, named build contexts or `FROM` an image, `COPY --from`).
- **Secrets:** none added or printed. The GHCR login cd.yml already has is the only credential the pull needs.
- **Logging:** the job log and summary say "Carried N old files from <parent short sha> (builds: …)" or "No previous image (<reason>): building without old files". No secret, no token.
- **Tests** ship with the change: the merge script gets unit tests (§8 1.5); mutation-check them.
- **Reproducible:** two builds of the same commit with the same parent give the same file list.

## 6. Read first (live source at `6b060e88`, verified by Desktop)

**`frontend/Dockerfile`:**
```dockerfile
FROM node:24-alpine AS build
WORKDIR /src
RUN corepack enable && corepack prepare pnpm@11.5.1 --activate
COPY frontend/package.json frontend/pnpm-lock.yaml frontend/pnpm-workspace.yaml ./
RUN pnpm install --frozen-lockfile
COPY frontend/ ./
ARG VITE_CONTACT_EMAIL
ARG VITE_GOOGLE_CLIENT_ID
ARG VITE_APPLE_CLIENT_ID
ARG VITE_PUBLIC_URL
ARG APP_COMMIT_SHA=""
RUN pnpm build

FROM nginxinc/nginx-unprivileged:1.27-alpine AS runtime
ENV BACKEND_HOST=api \
    BACKEND_PORT=8080 \
    IS_STAGING=""
COPY frontend/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /src/dist /usr/share/nginx/html
EXPOSE 8080
HEALTHCHECK … CMD wget -q --spider http://127.0.0.1:8080/ || exit 1
```

**`.github/workflows/cd.yml`:**
- `build-and-push` (production): checkout at `github.event.workflow_run.head_sha`, buildx, GHCR login, then "Build and push frontend image" with `context: .`, `file: frontend/Dockerfile`, `push: true`, tags `ghcr.io/471k/tattooos-frontend:${{ github.event.workflow_run.head_sha }}` and `…:latest`, `cache-from/to: type=gha,scope=frontend`, build-args including `APP_COMMIT_SHA=${{ github.event.workflow_run.head_sha }}`.
- `build-and-push-frontend-staging`: `env: SHA: ${{ github.event_name == 'workflow_dispatch' && github.sha || github.event.workflow_run.head_sha }}`, checkout at `env.SHA`, buildx, GHCR login, tag `ghcr.io/471k/tattooos-frontend:staging-${{ env.SHA }}`, `scope=frontend-staging`, staging's own build-args.
- Both checkouts are shallow by default: `git rev-parse <sha>^1` needs `fetch-depth: 2` (or `git fetch --depth=2`).
- `ci.yml`'s `docker-build` job builds `frontend/Dockerfile` with `load: true`, `tags: tattooos-frontend:ci`, no push.

**`frontend/nginx.conf.template`:** `location /assets/ { add_header Cache-Control "public, max-age=31536000, immutable" always; … try_files $uri =404; }`; `location = /version.json` is `no-store`; `location /` is `no-cache` with `try_files $uri $uri.html $uri/ /index.html`.

**PAGES-ON-DEMAND (#711):** a tab that asks for a missing chunk reloads the app once (`vite:preloadError` with a once-per-build guard in `sessionStorage`); if that fails too: "A new version of TattooOS is out." with Reload. `e2e/pages-on-demand.spec.ts` covers it.

## 7. How the step ends: merge, deploy, check, revert

1. **Branch green.** CI (backend + frontend, including `docker-build`) and CodeQL green. Fix a red check, up to three rounds; still red, or a new code-scanning alert: stop (7.6).
2. **Up to date.** If `main` moved, merge `main` in (never rebase) and wait for green.
3. **Merge.** `gh pr merge <n> --merge --delete-branch`. Never `--admin`.
4. **Deploy.** CD: production first, then staging; `gh run watch` both. A failure before any deploy step that is a download or GHCR hiccup: re-run the failed jobs once. Any other failure in a frontend build job: stop (7.6).
5. **Live check (public, read-only)**, within 15 minutes of CD finishing:
   - `/version.json` on the three hosts shows the merge commit; `/health` "Healthy".
   - The live smoke on both hosts, every project. All pass.
   - Plus §8 1.7.
6. **Fail = revert and stop.** `revert/keep-old-build-files`, `git revert -m 1 <merge sha>`, PR, green, merge, watch CD; confirm `/version.json` shows the revert; stop and write the handoff with the evidence at the top. If the revert can't build or deploy, say so at the top of the handoff and in `log.md`; try nothing else on production.
7. **Pass:** one `log.md` line for the merge.

## 8. Steps

### Step 1: carry the previous builds' files

**1.1 The Dockerfile.**
- A build argument for the previous image, for example `ARG PREVIOUS_IMAGE=""`. When it's empty, the result is exactly today's image plus an empty history (B5).
- A way to read `/usr/share/nginx/html/assets/` and the history file out of the previous image when the argument is set: a named build context (`build-contexts: previous=docker-image://…` in cd.yml) or a stage `FROM ${PREVIOUS_IMAGE}`, whichever keeps the empty case working without a registry. Say in the PR which you chose and why.
- A merge step, after `pnpm build` and before the runtime stage copies `dist`: start from the new `dist/assets/`; add each old file **only if its name isn't already there**; write the new history; keep only files named by the last three history entries (B3).
- **The history file** lives **outside** the served folder, for example `/usr/share/nginx/asset-history.json`: `[{ "commit": "<sha>", "builtAt": "<UTC>", "files": ["index-abc123.js", …] }, …]`, newest last, at most three entries. Not served by nginx.
- Files keep their exact bytes and names (they're immutable and already cached in browsers).

**1.2 cd.yml, both frontend build jobs.**
- `fetch-depth: 2` on the checkout; a step that computes the parent: `git rev-parse <sha>^1`.
- A step that checks the parent's image exists (`docker buildx imagetools inspect ghcr.io/471k/tattooos-frontend:<parent>` for production, `…:staging-<parent>` for staging) and sets `PREVIOUS_IMAGE` (or the build context) only if it does. If not: the warning of §5, in the log and in `$GITHUB_STEP_SUMMARY`; the build continues (B4).
- **Manual staging redeploys** (`workflow_dispatch`, `SHA` = `github.sha`): the parent rule is the same.
- No change to tags, cache scopes, build-args, or anything after the build.

**1.3 What a tab sees, before vs after** (write it in the PR in plain words): before, a tab opened on build N that navigates after build N+1 is live asks for a chunk that's gone → 404 → one reload. After: the chunk is still there → the page opens; the update bar still offers the new version as today.

**1.4 Local proof before the PR is opened** (Docker on Code's PC):
1. Build image A from `origin/main` (no previous image).
2. Build image B from a commit with one changed page (a throwaway one-line change in a lazy page, never pushed), with `PREVIOUS_IMAGE` = A.
3. Build image C from a third throwaway commit, with B as previous; then D from a fourth, with C as previous.
4. Check:
   - B contains A's and B's asset files; the history has 2 entries;
   - D contains B's, C's and D's files and **not** A's own (unless a name is shared); the history has 3 entries;
   - `index.html` and `version.json` in each are its own build's;
   - an old chunk is served by nginx in D (`docker run` D, `curl -I /assets/<A-or-B chunk>`: 200 with the `immutable` header for B's; 404 for A-only names).
5. Build with no argument (as `docker-build` does): same files as today, empty history.
Put the commands and outputs in the evidence folder. Delete the throwaway commits and local images after.

**1.5 Tests for the merge script:** no previous files; previous files with some names shared; four builds in a row (the oldest dropped); a corrupt or missing history file (treated as empty, with a message, never a failed build); a file in history but missing from the old folder (skipped with a message). Mutation-check: break the "don't overwrite" rule and the "last three" rule; a test fails each time.

**1.6 Docs.**
- `architecture.md` Decisions Log: "2026-12-21 · Frontend images carry the last three builds' `assets/` files (copied from the parent commit's image, fail-open), so tabs open during a deploy keep working; the reload stays as the fallback (Phi)."
- `frontend.md`, beside the `vite:preloadError` rule: what the image now holds and where the history file is.
- `docs/infra/` deploy doc, if one describes the frontend image: one paragraph.
- **Help sync:** no user-visible feature, no Help text, no manual text, no tour (a tab simply doesn't reload). Say so in the PR.

**1.7 Live check across two deploys (the real proof).**
- **Before merging:** record from production the names of three current chunks (from `index.html` and one lazy page's chunk; fetch `https://app.tattooos.co/` and read the script tags; for a lazy chunk, read the entry script's import map or fetch a known route's module).
- **After this PR's own deploy:** those three names still answer 200 on both production hosts (they're the parent's files, carried into this image). Staging the same with staging's names.
- **After the next deploy** (whichever PR merges next, or a manual staging redeploy for staging): the same three names still answer 200 (two builds back). If no other deploy happens before the handoff, say so and leave this check as the first item of the next run's §0.
- Each check: `curl -sI` for status and `Cache-Control`. No sign-in.

**1.8 PR title:** `feat(cd): frontend images keep the last three builds' page files, so open tabs survive a deploy`.

### Step 2: close

- **The handoff,** `claude-shared\handoffs\code-to-desktop-old-build-files-2026-12-21.md`, with: any stop or revert at the top; the PR, merge sha, CI/CD runs; the build-context choice and why; image sizes before and after; the local proof (1.4); the live check (1.7), including whether the "two builds back" check ran.
- **A session file for Desktop** with the board change (OLD-BUILD-FILES), Phi's queue, and README facts.
- **Evidence** in `claude-shared\handoffs\old-build-files-evidence-2026-12-21\`.
- **`log.md`:** one line for the merge, one for a revert if any, one for the close.

## 9. Industry-standard note (CLAUDE.md rule 6)

- **Version skew after a deploy** is a known problem for code-split single-page apps; Vite's troubleshooting guide names it, and the usual remedies are reloading on a failed import (done in #711) and keeping the previous deploy's assets available for a while (this run). An engineering norm, not measured app by app against the benchmark set.
- **Platform admin:** no admin change.

## 10. Final self-check, then the deliverables

- [ ] The PR merged: CI + CodeQL green, no `--admin`, CD green on both environments, live check passed (1.7, as far as deploys allowed).
- [ ] `git diff <base>..main --stat`: only `frontend/Dockerfile`, the two frontend build jobs in `cd.yml`, the merge script and its tests, the docs in 1.6, and `docs/claude/` (this prompt).
- [ ] `ci.yml`'s `docker-build` and a local `docker build` with no argument give today's image (B5).
- [ ] A missing parent image gives a warning and a normal build, never a failed CD (B4), shown in a test or the local proof.
- [ ] No new package or action, no secret added or printed, no nginx/k8s/ci.yml change.
- [ ] Every new test mutation-checked.

**Deliverables:**
- **The PR, merged.**
- **This prompt**, committed in the PR as `docs/claude/overnight-prompt-old-build-files-2026-12-21.md` (copy it from the shared folder into the worktree).
- **The handoff, the session file, the evidence folder.**
- **`log.md`** lines: `YYYY-MM-DD HH:MM (Europe/Paris) | Claude Code | … | path`.

---

## Paste this into Claude Code (Phi)

```
Run OLD-BUILD-FILES: read and follow claude-shared\handoffs\desktop-prompt-old-build-files-2026-12-21.md from §0 to the
end. Base: main as it is now. Work in a fresh worktree from origin/main.

My go, for this run only, and this paste is my go on the deploy window (any time outside Tuesday 04:00-08:00): change
frontend/Dockerfile and the two frontend build jobs in .github/workflows/cd.yml so each frontend image also carries the
previous two builds' assets files, copied from the parent commit's image, failing open (a missing parent image means a
normal build with a warning, never a failed CD). Prove it locally with four builds first. One PR, without asking me: it
ends MERGED, not open. Merge it when CI and CodeQL are green, let CD deploy it to production and staging, and run the
live check on https://tattooos.co, https://app.tattooos.co and https://staging.tattooos.co (public files, read-only, no
sign-in). If a live check fails, revert the merge, confirm the revert is live, and stop. Stop as well if the change
stays red after three fix rounds, a new code-scanning alert appears, or it turns out to need a new package or action, a
change to nginx, k8s, ci.yml or the deploy jobs, or a new secret. Everything else in the prompt's do-not-touch list and
constraints still applies. Write the handoff at the end, whatever happens.
```
