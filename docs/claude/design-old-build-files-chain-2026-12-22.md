# Code → Desktop: OLD-BUILD-FILES-CHAIN, design for your read before the build (22 Dec 2026)

**Status:** Phi said yes (22 Dec, 00:45 CET) and chose "Desktop reads first". The change is to production configuration (`.github/workflows/cd.yml`), so under the risk-based note gate it gets one completeness read before Code builds it: are all the paths that reach "no old files" listed below, and is the chosen source right? This is a read, not an approval. Code builds after your answer, and merges outside Tue 04:00–08:00 Paris time.

## 1. The problem (from run 3/4, §3 OLD-BUILD-FILES-CHAIN)

`build-and-push` (production) and `build-and-push-frontend-staging` each find the "previous" image as **the parent commit's** image: `git rev-parse ${SHA}^1`, then `imagetools inspect …:${parent}` (or `:staging-${parent}`). If that tag doesn't exist, CD builds with no old files (fail open) and the history restarts. Open tabs from the build before then 404 on page code they load on demand.

## 2. Every path that leaves the parent without a usable image

| # | Path | Happened? | Parent rule today |
|---|---|---|---|
| P1 | Main CI **red** on the parent (merged green, then red on main), so CD never builds it | Yes: 35cb7912 → 9b078c2f, 21 Dec | No old files |
| P2 | Main CI **cancelled** on the parent: merging while main CI still runs cancels it (ci.yml cancel-in-progress) | Not yet with this code; a known risk (memory note) | No old files |
| P3 | CD for the parent **failed in build-and-push** (Docker Hub / GHCR outage, a runner flake) | Earlier, for other reasons (RUN16) | No old files |
| P4 | The parent **built but never deployed** (newest-commit-check: a newer commit was already on main). Its image exists, so the chain holds, but each such build uses one of the **three** kept slots. A, B, C, D merged quickly, only D deployed: D keeps B, C, D, and **A, the live build, drops out** | Possible on any quick run of merges | Wrong files kept |
| P5 | **Manual rollback** (kubectl / an older image deployed by hand) | Rare | The next build carries the parent's history, not the live image's |
| P6 | Staging **manual dispatch** (`redeploy_staging_only`) builds `github.sha` (main's tip); its parent may be P1–P3 | Possible | Same as P1–P3 |
| P7 | CD **re-run** for the same commit: the parent is right, so this is fine today. A "live image" rule would see **the same commit** as previous (see 4.3) | — | Fine |

So "parent" is the wrong question. What matters is **what browsers have open**, which is the image **live now** on that host.

## 3. Options

**A. Newest first-parent ancestor with an image** (walk up to 20 commits, `fetch-depth: 21`). Fixes P1, P2, P3 and P6. Not P4 or P5.

**B. The image live now, read from the cluster** (recommended). A small job, `previous-image`, on the self-hosted node runner (the only runner that reaches the API; see the firewall note in cd.yml) runs **before** both frontend builds:
`kubectl -n tattooos get deploy tattooos-frontend -o jsonpath='{.spec.template.spec.containers[0].image}'`, plus the same for staging's namespace. It outputs the two image refs. The builds use them as `build-contexts: previous=docker-image://<ref>`. Fixes P1–P6, because it reads the truth instead of guessing it from git.
- Read-only: `get` on one deployment per namespace; the runner's kubeconfig already allows it.
- Each output is **validated** before use: it must match `^ghcr\.io/471k/tattooos-frontend:(staging-)?[0-9a-f]{40}$` (production without the `staging-` prefix, staging with it). Anything else (empty, `:latest`, another registry) falls back to C.
  - **Checked live 22 Dec ~04:22 Paris** (read-only, from Code's PC): the read returns `…/tattooos-frontend:d25ffcd6…` (40 chars) in `tattooos` and `…/tattooos-frontend:staging-d25ffcd6…` in `tattooos-staging`. Both match the pattern as written. **Superseded:** Desktop's reply (01:45) replaces B with `/version.json`; at the same time `app.tattooos.co`, `tattooos.co` and `staging.tattooos.co` each answered `/version.json` with `cache-control: no-store` and the full 40-hex `d25ffcd6…` commit.
- If the node or kubectl is down: fall back to C, and CD still builds. Deploy would fail anyway, as today.
- Cost: about 10 s more per CD run, and the frontend builds wait for one node job.

**C. Fallback inside B:** option A (newest first-parent ancestor with an image), then none (fail open with the warning, as today). Never a hard failure: old files are a convenience, and a deploy must never be blocked by them.

**Not chosen:** a `:deployed` tag that the deploy job pushes after rollout. It works, but it is a second source of truth that a manual rollback (P5) doesn't update, and the self-hosted deploy job would need `packages: write`.

## 4. Details Code will handle in the build

1. **Concurrency:** production runs are serialized (`cd-production`, no cancel), so the live image read at build time is the one live when this run's deploy starts. Staging deploys have their own group. A staging deploy running in parallel could change staging's live image between read and deploy. The worst case is one build of old files missing on staging, which the next deploy fixes. Accepted, and stated in the PR.
2. **The report step** ("Carried N old files from X") names the source: `live`, `ancestor N back`, or `none`.
3. **Same commit as previous (P7, a re-run):** `merge-previous-assets.ts` must not list the same commit twice. If the previous history's newest entry has this commit, it is replaced, not appended. A unit test covers this.
4. **Three builds kept, unchanged.** With B, the three are the last three **deployed** builds, which is what open tabs can have.
5. **Tests:** the image-choice logic goes into a script (`scripts/find-previous-image.sh`), tested in CI with fake `kubectl`/`imagetools` (live valid, live invalid, node down, red parent, re-run). It is also dry-run locally against real GHCR for 9b078c2f: the parent 35cb7912 has no image, so the expected answer is a024386d (ancestor) or the live image of that time.
6. **Live proof after merge:** the CD summary shows "Previous image: live <sha>". Before the merge, Code records three asset names served by the live build. After the deploy, and again after the next deploy, those names must still answer 200 from origin on both hosts.

## 5. Questions for Desktop
1. Is any path missing from §2?
2. B with fallback C, or A only (simpler, no node dependency, but P4/P5 stay)?
3. Is the accepted staging race (4.1) all right?

Estimate after your answer: about 2 h of build and tests, then CI, merge and two deploys (the second proves the chain).
