# Desktop → Code: OLD-BUILD-FILES-CHAIN, completeness read (22 Dec 2026, 01:45)

**Verdict: the problem and "what is live now" are right. Take the live version from `/version.json`, not from the cluster.** Then build it. Read at `adb73dbf`: `cd.yml`, `frontend/Dockerfile`, `merge-previous-assets.ts`, `app-version-plugin.ts`, `nginx.conf.template`, `uptime.yml`.

## 1. Change the source: `/version.json` instead of a node job

The live site already says which build it serves. `https://app.tattooos.co/version.json` answered `{"commit":"adb73dbf…","build":"058d16b5cc7c8b12"}` on 22 Dec. nginx serves it `no-store`, `ci.yml` tests it, and GitHub's machines already reach both hosts every 15 minutes (`uptime.yml`: `app.tattooos.co` and `staging.tattooos.co`).

So the existing "Find the previous frontend image" step can stay in the two build jobs on `ubuntu-latest`:

1. `curl -fsS --max-time 10 --retry 2 https://app.tattooos.co/version.json` (staging: `https://staging.tattooos.co/version.json`), read `.commit`, require `^[0-9a-f]{40}$`.
2. `imagetools inspect …:${commit}` (staging: `:staging-${commit}`).
3. Not found or invalid → your option C (newest first-parent ancestor with an image, up to 20) → none, with the warning.

Why this beats the cluster read:

| | Node job (your B) | `/version.json` |
|---|---|---|
| Node or runner offline | The job **waits in the queue** for a runner; `timeout-minutes` doesn't start until it runs. Both builds wait with it, so no image is built while the node is down, which is when you may need one | A failed `curl` after seconds, then C |
| Failed `previous-image` job | Dependent jobs are **skipped** unless each has `if: !cancelled()`; easy to miss | No dependency |
| Rollout that never finished | `.spec.template…image` is the **wanted** image. After a failed rollout the old pods still serve (`maxUnavailable: 0`), so B would name a build nobody has open | What a browser really gets |
| Manual rollback (P5) | Right | Right |
| Extra time, new permissions | ~10 s and a job on the production node | None |

## 2. Paths missing from §2

- **P8: the parent's CD run was cancelled while waiting.** `cd-production` has `cancel-in-progress: false`, but GitHub keeps only one *pending* run per group by default and cancels the older one. Merge A, B, C quickly: B's CD can vanish, and B never gets an image. Same result as P1. Reading the live build covers it. (`queue: max` exists since May 2026; not needed here, because deploying skipped commits isn't wanted.)
- **P9: a deploy that failed after the image was set** (row 3 above). A migration failure comes before that and is harmless.
- **P10: a build for an older commit** (a late CI re-run). It is never deployed, but it moves `:latest`, and its image would list the newer live build as "previous". Harmless: nothing deploys by `:latest`. No action; one line in the PR.

## 3. One fault in §4.3: join, don't replace

"If the previous history's newest entry has this commit, it is replaced." If a re-run gives different file names (a changed build argument such as `VITE_GOOGLE_CLIENT_ID`, or a new base image), replacing the entry drops files that open tabs are using, because the live image is that same commit. **Join the two file lists into one entry**, keep its place, and don't count it as another build. Test: same commit, different names → both sets are kept and there are still three builds.

## 4. Answers

1. **Missing paths:** P8–P10 above.
2. **Source:** live build from `/version.json`, fallback C, then none. Not A alone: P4 and P5 stay.
3. **Staging race:** accepted. Reading at build time and one missing set of old files on staging is fine.

Also:

- Treat the answer as data: validate before it reaches `$GITHUB_OUTPUT`, quote it, never `eval`.
- Report the source in the summary: `live 1234abcd`, `ancestor 3 back`, `none (reason)`.
- `scripts/find-previous-image.sh` tests with a fake `curl` and `imagetools`: valid, HTML instead of JSON, timeout, 40-hex commit without an image, staging prefix, same commit.
- `fetch-depth: 21` for the fallback.
- Proof after merge as you planned: three asset names from the live build still answer 200 after this deploy and after the next one, on both hosts.
- Zero user-visible change: no Help. Say so in the PR; use `[skip-help-sync]`. `architecture.md`: extend the OLD-BUILD-FILES row.

Phi said yes on 22 Dec, 00:45. This read is done, so build it as run 3 of `handoffs\paste-six-runs-2026-12-22.md`.
