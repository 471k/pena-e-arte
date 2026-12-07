# PB5. Observability inside the admin page

**Status:** spec only. Not built. **Blocked on:** Phi's decision on how admins sign in to Grafana (embed or link
out, and with which login).
**Written:** 6 December 2026, everything-buildable run, Phase 14.

## What

A platform admin sees the system's health without leaving the admin app: error rate, latency, failing background
jobs, recent errors, and a log search by request id, studio or user. Deep analysis, alert rules and traces stay in
Grafana, one click away.

## Why it is blocked

Grafana (`tattooos-grafana`, a ClusterIP service in the `monitoring` namespace) is reachable only through
`kubectl port-forward`. `k8s/observability/grafana-service.yaml` says a public host needs an authentication
decision first. Every option below depends on that decision:

| Option | Needs |
|---|---|
| **Embed** Grafana panels in the admin page | a public Grafana host, a login the admin does not have to repeat (OAuth against the app, or an auth proxy), and Grafana's embedding setting loosened |
| **Native** pages: the API reads Prometheus and Loki, React draws | no public Grafana; the API is the only client. Most work per view |
| **Link out** only | a public Grafana host with a login |

**Recommended (told to Phi on 25 September):** native pages for the daily view, plus links into Grafana for the
rest. The native part needs no Grafana login at all, so it could be built first if Phi decides "native first, Grafana
stays port-forward only". That is the smallest decision that unblocks this.

## What exists today

- Prometheus, Loki, Tempo and Grafana run in the cluster; staging and production share one stack, separated by an
  `environment` label.
- Six Grafana alert rules (readiness, 5xx, Hangfire, Vault, database timeouts, migrations).
- Admin pages already exist for Live Traffic, Audit Log, Reports, Conduct Reports and Help Insights.
- Logs are structured (Serilog) and carry `tenant_id`, `user_id`, `request_id`.

## Proposed shape (native first)

### Backend

`IObservabilityReader` in Infrastructure, with one implementation that calls the in-cluster Prometheus and Loki
HTTP APIs. No new package: `HttpClient` only. Fixed, named queries; the browser never sends PromQL or LogQL.

| Route | Purpose | Limits |
|---|---|---|
| `GET /api/v1/platform/health/summary?window=1h\|24h\|7d` | request rate, 5xx rate, p50 and p95 latency, active requests, failed and retrying jobs, per environment | window is an enum |
| `GET /api/v1/platform/health/errors?window=…` | the most recent error log lines, grouped by message template | 100 rows at most |
| `GET /api/v1/platform/health/logs?requestId=…` or `studioId=…` or `userId=…`, `from`, `to` | log lines for one request, studio or user | 24 hours at most per query, 500 lines at most, exactly one of the three ids |

All `AdminOnly`, each with a MediatR query and a FluentValidation validator. Not allowed while impersonating (the
data is cross-tenant). Each call is itself audit-logged (who searched which id).

Timeouts and limits protect Loki: a 10-second timeout, the caps above, and the reader refuses a range it would have
to scan for more than a day.

### UI

- **Admin, "System health"** (new nav entry): four stat tiles with a sparkline each, a failing-jobs list, a
  recent-errors table (template, count, last seen, a link to the log search for one occurrence), an environment
  switch (production by default).
- **Log search:** one field for a request id, studio or user; results in a table with time (reader's zone), level,
  message template and properties. Loading, empty ("No log lines for this id in this period") and error states.
- **"Open in Grafana"** links appear only when a public Grafana address is configured.

### Privacy (CLAUDE.md rule 3)

A log viewer raises the stakes of rule 3: before this ships, scan a week of production logs for
names, emails and phone numbers and fix anything found. The reader also drops any property whose name is on a deny list (`email`, `phone`,
`name`, `token`, `password`, `iban`) before returning a line, as a second line of defence.

## Migration

None. Nothing is stored.

## Tests

- Unit: each named query builds the expected PromQL or LogQL (the environment label is always present).
- Integration: the three routes answer 401 without a token, 403 for an owner, 403 while impersonating; validators
  refuse two ids at once, a range over 24 hours and an unknown window.
- The reader against a stub HTTP server: timeout, a 5xx from Loki and an empty result are three distinct answers
  (an error is never shown as "no lines").
- Deny-listed properties never reach the response.
- Frontend: tiles, the three states of each list, the environment switch, the absence of Grafana links when no
  address is configured.

## Help-sync obligations

- `helpContent.ts`: a new admin article ("Check system health and search logs"); `admin-dashboard` links to it.
- Manual: a new admin section.
- Tours: one step in `adminTour.ts` if the page gets a nav entry.

## Benchmark

B2B platforms give operators a summary health view inside the admin tool and keep the full observability product
separate. This claim was not checked against named vendors when it was first made (25 September); check it before
the build.

## Open questions (for Phi)

1. Native first with Grafana left on port-forward, or a public Grafana with a login? If public: OAuth against the
   app's own accounts, or a Traefik BasicAuth middleware?
2. Who may see logs: every platform admin, or a narrower role?
3. Production's log retention (Loki's 48-hour setting is not enforced today; 14 days was recommended on
   15 November). The log search can only reach as far back as retention goes.
4. Should staging be visible from production's admin page at all?
