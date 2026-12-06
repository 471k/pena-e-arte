# Alerting runbook

**Owner:** Phi · **Related:** `k8s/observability/grafana-alerting-configmap.yaml`,
`docs/infra/secrets-rotation-runbook.md`

Before 2026-09-05 nothing paged anyone — no `AlertRule`/Alertmanager config existed anywhere in
`k8s/`, and a production outage would only surface when a person happened to look at Grafana or a
customer complained. This is the first real alerting for this cluster.

## What exists

Seven Grafana Alerting rules, provisioned as code via
`k8s/observability/grafana-alerting-configmap.yaml` (same file-provisioning mechanism
`grafana-configmap.yaml` already uses for dashboards/datasources — mounted at
`/etc/grafana/provisioning/alerting/alerting.yaml`), evaluated every 1 minute, all routed to one
contact point.

| Alert | Source | Condition | Why this threshold |
|---|---|---|---|
| API pod not ready | Prometheus (`up{service="tattooos-api"}`, the same series `api-overview.json`'s "Scrape target up" panel already renders) | `< 1` for 5 minutes | A normal rolling deploy replaces a pod in well under 2 minutes end to end (kubelet's default readiness/liveness periods plus rollout time); 5 continuous minutes unreachable is a real outage, not deploy noise. |
| API 5xx error rate spike | Prometheus, the same percent formula as the dashboard's "Error rate (5xx as % of total)" panel | `> 5%` for 5 minutes | Comfortably above the background noise of a handful of isolated/retried requests at low traffic, low enough to catch a real regression before it compounds. First-cut threshold — tune once real production traffic gives a baseline. |
| Hangfire job failure rate | Loki, `sum(count_over_time({namespace="tattooos"} \|= "HangfireJobFailed" [15m]))` (instant query → reduce → threshold) | `>= 1` in 15 minutes | The log line is emitted only when a job lands in its final `Failed` state, i.e. after Hangfire's automatic retries (10 attempts) are exhausted — so a single line already means a job is dead, not a transient blip. The threshold was `>= 3` until 2026-10-03, which could never fire for one broken daily/monthly job (that is how `industry-report`'s R2 upload failure on 2026-10-01 went unnoticed). This alert only became possible on 2026-09-05: see "Why a new log line was needed" below. |
| Vault sealed or unreachable | Loki, `sum(count_over_time({namespace="tattooos"} \|~ "VaultHealthCheckFailed\|Secrets store unavailable" [15m]))` (instant query → reduce → threshold) | `>= 1` in 15 minutes, severity critical | Added 2026-10-15 (go-live blocker C-8). Production Vault is single-node and manually unsealed (ADR-0002), so it stays sealed after any restart and every POK card payment returns 503 until someone unseals it. `VaultHealthCheckJob` probes `/v1/sys/health` every 5 minutes and logs `VaultHealthCheckFailed` on anything but healthy (since 2026-10-21 also when the app's own token is rejected, can't be renewed, or lacks permissions on the studios' POK keys — it renews the token itself before it runs out), so the alert fires within ~6 minutes even with no payment traffic; real payments that hit a dead Vault log `Secrets store unavailable`. What to do: `docs/infra/vault-self-hosted-runbook.md`, "When the 'Vault sealed or unreachable' alert fires". |
| Database queries timing out | Loki, `sum by (environment) (count_over_time({namespace=~"tattooos\|tattooos-staging", container=~"api\|migrate"} \|~ "Lock wait timeout exceeded\|Command Timeout expired" [3h]))` | `>= 1` in 3 hours, per environment, severity critical | Added 2026-10-29. Production **and** staging, one alert per environment (the email names it). An orphaned prepared XA transaction held locks on staging's `hangfire_Set` from 15 to 29 Oct and nothing alerted; its only trace was the queries it blocked, which MySqlConnector ends with "Command Timeout expired" before MySQL's 50 s lock wait does (18-54 a day on staging, zero on either environment before 15 Oct and after the rollback). The 3-hour window is there because those came only ~1-2 an hour: a short window would fire and resolve over and over. |
| Admin platform reads are slow (uid `admin-list-p95-slow`; titled "Admin studio list is slow" until 2026-11-30) | Prometheus, p95 of `http_server_request_duration_seconds` for `POST /api/v1/platform/studios/search`, `GET /api/v1/platform/subscriptions` and `GET /api/v1/platform/plan-usage-report` over 1 hour, counted only for a route with at least 3 requests in that hour, `max()` of the three | `> 1 s`, severity warning | **Since 2026-11-30 it also watches `GET /api/v1/platform/plan-usage-report`** (Phi's decision: watch it now, page it later if this fires). That report is **unbounded by design for now**: it loads every studio as a full entity with its Subscription and Plan, unpaged and unprojected, so it is the heaviest unbounded read in the product. If the alert fires on it, the agreed next step is to project and page it the way D08 did the studio list. The route values match the templates Prometheus emits (checked against the live series on 30 Nov: no trailing slash on any of the three). **Since 2026-11-29 a latency alert, not a paging trigger.** D08 put the admin studio list on server paging (`POST /api/v1/platform/studios/search`) and deleted `GET /api/v1/studios`, the read that returned every studio, so there is no studio-count trigger any more either. What to check when it fires: the list's own query (one count plus one page in SQL, plus a count when filtered), and `GET /api/v1/platform/subscriptions`, which without a `studioId` still reads every studio (the admin dashboard and Subscriptions oversight call it) and is the likelier cause at scale. *History, kept for the record:* added 2026-11-23 (slice 8 D08), when the list loaded every studio in one response and paged in the browser, and server-side paging was deferred until this fired. It is the p95 half of the paging trigger, "about 300 studios, or the list endpoint's p95 over one second". The count half is read from the admin dashboard's "Total studios", which includes suspended studios, so it matches the list. (On 23 Nov this said the count half had been dropped because the dashboard undercounts the list. That premise was wrong, and both halves were restored 24 Nov.) The 3-request minimum stops one cold request after a deploy from firing it. Silent until those pages get traffic, so it can't fire before launch. **Its silence is not evidence of health (25 Nov):** with no production traffic on those routes it has no series, so it evaluates to no data, which is OK. The same expression run against staging traffic did trip (it returned 10). The p95 can never read above 10, because 10 s is the histogram's top bucket. Measured on staging: `GET /api/v1/studios` passes 1 s at about 20 studios (slice 8's end-of-slice report, backlog). |
| Deploy failed at the database migration | Loki, `` sum by (environment) (count_over_time({namespace=~"tattooos\|tattooos-staging", container="migrate"} \|= `"@l":"Fatal"` [1h])) `` | `>= 1` in 1 hour, per environment, severity critical | Added 2026-10-29. The migration Job logs "Application startup failed" at Fatal when it can't migrate or seed; CD then stops before the API rollout, so the environment quietly stays on its old version (staging, 26-29 Oct: 22 such lines, no alert). Only the `migrate` container: the API also logged Fatal lines at shutdown (Redis UNSUBSCRIBE timeouts during rollouts, until 28 Oct). |

**Receiver:** Grafana's built-in `email` contact point, sent through Resend's SMTP relay
(`smtp.resend.com`, username `resend`, password = the same `RESEND_API_KEY` the app already uses
for transactional email — reused rather than a new credential, since it's the same Resend
account either way). Wired via `GF_SMTP_*` env vars on the Grafana Deployment, sourced from a new
`tattooos-grafana-smtp` Secret (populated by `cd.yml`, same GitHub secret, materialized into
the `monitoring` namespace since K8s Secrets are namespace-scoped and Grafana doesn't live in
`tattooos`).

**Recipient:** `ops@tattooos.co` — a dedicated Google Group under the project's Workspace
domain, created 2026-10-01 and confirmed to receive external mail (tested from a non-Workspace
address). Replaces `phisoftwaresolutions@gmail.com`, which both this contact point and
`k8s/base/cluster-issuer.yaml`'s ACME contact used as a temporary stand-in since 2026-09-03/05
while no dedicated ops inbox existed. Both recipients were swapped together in the same change,
per this entry's own prior note that they're the same open question.

**Change log:** 2026-10-01 — recipient and ACME contact moved from `phisoftwaresolutions@gmail.com`
to `ops@tattooos.co`. The external UptimeRobot monitor's alert contact is configured in its own
dashboard, not in this repo; see `uptime-and-status-page.md`.

**Reload on config change:** Grafana only reads its provisioned files (alert rules and contact points,
datasources, dashboards) at startup. The `deploy` job's "Restart Grafana only if its provisioned config
changed" step hashes the four `tattooos-grafana-*` ConfigMaps into a `checksum/grafana-config` pod-template
annotation, so Grafana restarts on its own exactly when one of them changes and is left alone otherwise.
The Deployment is `Recreate`, so expect about a minute of Grafana downtime on such a deploy. Before this
step existed (2026-10-01), a changed recipient needed a manual `kubectl rollout restart`.

## Why a new log line was needed

The Hangfire rule above depends on a structured log line that did not exist before this runbook
was written. Before 2026-09-05, only two jobs (`GuestPendingUploadCleanupJob`,
`ManualReminderJob`) had their own internal `try`/`catch` + `LogWarning` — every other job's
unhandled exception was visible only in the Hangfire dashboard itself, never in Loki, so no
Loki-based "a Hangfire job failed" alert could actually have fired on anything. A global
`IApplyStateFilter` (`Pena_e_Arte.Infrastructure/Jobs/HangfireJobOutcomeLogFilter.cs`) now emits
one `LogError` (job id, type, failure reason) whenever *any* job transitions to Hangfire's
`Failed` state — that's the `"HangfireJobFailed"` line the Loki query above matches.

Since 2026-11-17 the same filter (renamed from `HangfireJobFailureLogFilter`) also logs
`"HangfireJobSucceeded" {Type}.{Method} {DurationMs}` for every job, and each job writes its own
one-line outcome, zero included (`docs/claude/architecture.md` "Jobs: one line per run"). To check
that a job ran: `{namespace="tattooos"} |= "HangfireJobSucceeded" |= "RetentionPurgeJob"`. No alert
uses the success line yet. A "no success in 26 h" rule is a later, one-line addition if wanted.

## What a responder should do first

1. **API pod not ready** — `kubectl get pods -n tattooos`. If a pod is `CrashLoopBackOff`,
   `kubectl logs` it and check whether the last deploy is the cause (`kubectl rollout history
   deployment/tattooos-api -n tattooos`); `kubectl rollout undo` if so. If pods look
   healthy but the alert still fired, check Prometheus itself
   (`kubectl get pods -n monitoring`) — the scrape target, not the app, may be down.
2. **API 5xx error rate spike** — open the "TattooOS API Overview" Grafana dashboard, filter
   by `http_route` to find which endpoint is failing, then check recent logs in Loki
   (`{namespace="tattooos", container="tattooos-api"}`) for the actual exception. Roll
   back the last deploy if the timing lines up.
3. **Hangfire job failure rate** — query Loki for `{namespace="tattooos"} |= "HangfireJobFailed"`
   to see which job type and exception is recurring, then check
   `https://app.tattooos.co/hangfire` (Basic Auth via `HANGFIRE_DASHBOARD_USERNAME`/
   `HANGFIRE_DASHBOARD_PASSWORD`) for the specific failed job instances and their retry history.
   - **`PokCancelOnSuspensionJob`** (W1 S4a): a suspended studio's POK card subscription couldn't be cancelled after
     10 tries. Its line before the failure reads "POK cancel after suspension gave up for studio {StudioId}". POK may
     still charge that card: cancel the subscription in POK Business (find it by the studio's subscription prefix on
     the admin Subscriptions page), then press **Re-sync with POK** on the studio. Nothing to do if the studio was
     reactivated meanwhile (the job skips those and succeeds).
4. **Database queries timing out** — look for a long-open transaction and its locks, read-only
   (`information_schema.INNODB_TRX`, `performance_schema.data_locks`) from a throwaway `mysql:8.0`
   pod in the affected namespace that reads `ConnectionStrings__Default` from `tattooos-api-secrets`
   and runs `SET SESSION TRANSACTION READ ONLY` first. A transaction with `trx_mysql_thread_id = 0` that never
   ends is an orphaned prepared XA transaction: `doadmin` cannot see or roll it back (no
   `XA_RECOVER_ADMIN` on DigitalOcean managed MySQL), so open a DigitalOcean support ticket asking
   them to run `XA RECOVER` / `XA ROLLBACK` for it, and ask for no restart or failover (production
   and staging share the cluster). 2026-10-29: DigitalOcean did exactly that within ~4 hours,
   ticket #12950916. Hangfire no longer uses XA since PR #316, so a new one should not happen.
   With no such transaction, look in Loki for which query timed out (a slow query, not a lock).
5. **Deploy failed at the database migration** — `kubectl logs job/tattooos-migrate -n <namespace>`
   for the exception, and the failed CD run in GitHub Actions. Fix the cause, then re-run the
   failed CD jobs (`gh run rerun <run id> --failed`). If the exception is a command timeout, see 4.

   **The migrate Job's log has a short life in Kubernetes.** Every CD run deletes and recreates
   `tattooos-migrate` (`cd.yml`, "Run migration Job"). So `kubectl logs` shows only the latest
   deploy's migration, and the next merge to `main` replaces it. This matters for successful
   deploys too. "Job complete" doesn't say which migrations ran; the pod log's
   `Applying migration '<name>'` line (EF EventId 20402) does. When a report needs that line as
   evidence, read it before the next merge.

   If the pod is already gone, Loki still has the log, because Alloy ships every pod's stdout,
   short Jobs included:
   `{namespace="tattooos", container="migrate"} |= "Applying migration"` (Grafana → Explore → Loki,
   or `/loki/api/v1/query_range` via `kubectl port-forward -n monitoring svc/tattooos-loki 13100:3100`).
   The `pod` label names each run. Checked on 2026-11-15:
   - The deleted pod `tattooos-migrate-jk9xh` was still there, with all 12 of its lines.
   - Migrate lines go back to at least 1 Nov.
   - So the `retention_period: 48h` in `loki-configmap.yaml` isn't being enforced; Loki is bounded by
     its disk instead.

   Don't count on that, because it changes if retention starts being enforced. Treat Loki as the
   fallback and the live pod log as the primary source.

6. **Admin platform reads are slow** (uid `admin-list-p95-slow`) — not an outage, a capacity
   signal. One of three admin reads took over a second at the 95th percentile in the last hour.
   First check which route on the API Overview dashboard's "Request duration — p50 / p95 / p99 by
   route" panel:
   - `GET /api/v1/platform/plan-usage-report`: unbounded by design for now (every studio, full
     entities). The agreed next step is to project and page it the way D08 did the studio list.
     Schedule that work.
   - `GET /api/v1/platform/subscriptions`: without a `studioId` it reads every studio (kept
     unbounded by decision on 30 Nov). Bring the fact back to that decision.
   - `POST /api/v1/platform/studios/search`: already paged on the server (D08, 29 Nov), so look at
     its count and page queries rather than at paging.

## Querying Loki: `| json` silently matches nothing

**Rule: a Loki "we found nothing" is only evidence if the query used a raw line filter (`|=`, `|~`).**

Every line from the API and job containers is stored with the container runtime's CRI prefix in front of the JSON:

```
2026-11-19T23:26:48.99223891Z stdout F {"@t":"2026-11-19T23:26:48.9916993Z","@mt":"HTTP {RequestMethod} ...","StatusCode":200,...}
```

LogQL's `| json` parser can't parse a line that starts with `… stdout F`, so a filter such as
`| json | StatusCode >= 400` **drops every line and returns zero results, with no error**. A query that fails this
way gives a confident wrong answer, which is worse than one that errors. On 2026-11-20 three such queries
"showed" no 4xx responses at all in 30 days; the raw filter below found them at once.

- **Use raw filters on the stored text**, e.g. 4xx request lines:
  `{namespace="tattooos", container="api"} |= "RequestLoggingMiddleware" |~ "\"StatusCode\":4[0-9][0-9]"`.
  To read fields, export the lines and parse the JSON after the `stdout F ` prefix.
- **Before trusting zero results, prove the query can match**: run it with the filter loosened to a line you
  know exists (for example `"RequestPath":"/health/live"`).
- **Every alert above uses raw filters**, so none of them is affected. Keep it that way: never build an alert or
  dashboard panel on `| json` against these streams until the fix below is in.
- **Earlier Loki evidence in this project found lines** (the guest-pending runs, the jobs audit), so it stands.
  The trap only invalidates negative results.
- **The fix is hosting, not repo:** a `stage.cri` step in the Alloy log pipeline would strip the prefix. That
  config isn't in this repository.

## Manual verification

**Verified end-to-end live on 2026-09-05, with Phi's explicit go-ahead for real downtime.**

First deploy surfaced a real bug: `api-pod-not-ready` and `api-5xx-error-rate` both sat in
`health=error` ("invalid format of evaluation results ... looks like time series data, only
reduced data can be alerted on") — the single-stage "classic condition" query model doesn't
reduce a Prometheus range query correctly in this Grafana version. Fixed in a follow-up PR by
switching to the standard three-stage reduce→threshold expression pipeline; confirmed via
Grafana's own `/api/prometheus/grafana/api/v1/rules` that all three rules report `health=ok`
before running the live test.

**Live test:** scaled `tattooos-api` to 0 replicas at 11:41:14 AM, confirmed via
`/api/prometheus/grafana/api/v1/rules` polling that the alert transitioned
`inactive → pending → firing` at exactly the 5-minute mark (11:47:12 AM, matching the rule's
`for: 5m`), confirmed the fired alert in Alertmanager's `/api/alertmanager/grafana/api/v2/alerts`
routed to the `ops-email` receiver, then restored the API to 2 replicas immediately (total
downtime ~7 minutes, `/health/live` confirmed `200` again afterward). **The email itself
arrived** — `notifications@tattooos.co` → `phisoftwaresolutions@gmail.com`, subject
`[FIRING:1] API pod not ready ...`, delivered 33 seconds after the alert fired, correct summary
and label values — confirming the full chain (Prometheus → Grafana alert rule → Alertmanager →
Resend SMTP relay → inbox) actually works, not just that the YAML looks right. The `[RESOLVED]`
notification also arrived once the API came back healthy, confirming the full fire → recover →
resolve → notify lifecycle, not just the initial fire.

**2026-10-16: the two Loki rules had the same bug, hidden.** They kept the single-stage form
because it "worked" for Loki. It didn't: `count_over_time` returns one series per log stream (one
per API pod), so as soon as matching lines existed the rule evaluated to `health=error` ("frame
cannot uniquely be identified by its labels: has duplicate results with labels {}") and fired
only because `execErrState: Alerting`. With no matching lines it showed `health=ok`, which is why
nobody noticed. Found by the real C-8 test: production Vault was sealed after a node reboot
(~13 Oct), the alert emails did arrive at ops@, but each one carried `grafana_state_reason:
Error`. Both rules now use `sum(...)` as an instant query plus reduce → threshold, the same
pipeline as the Prometheus rules; checked first with Grafana's `/api/v1/eval` against live Loki
(sealed Vault → `C = 1`, no matching lines → no data → OK). After any change to these rules,
check `/api/prometheus/grafana/api/v1/rules` for `health=ok` **while the condition is true**,
not only while it is quiet.

**2026-10-29: the two new rules were checked the same way before merging.** `/api/v1/eval` against
live Loki: with their real windows both return no data (OK; the staging lock was gone). With the
window widened to 14 days, so it covers the lock, each returns one series, `environment="staging"`,
and `C = 1` (470 timed-out queries, 22 failed migrations); production returns nothing. Their email
summaries use `{{ $labels.environment }}`. The first version wrote it `$$labels` on the assumption that
file provisioning expands `$name` as an environment variable; it doesn't for these alert annotations (Grafana
13.1.1 kept `$$labels` literally, which would have broken the email text), so a plain `$` is right here.
