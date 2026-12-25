---
id: admin-health
type: article
title: "Check production health"
topic: "Watching the platform"
audiences: ["admin"]
route: "/platform/health"
keywords: ["health", "status", "uptime", "outage", "vault", "sealed", "hangfire", "background jobs", "failed jobs", "webhooks", "email failures", "sms failures", "grafana", "is production down", "site down", "server crashed", "system broken", "emails not arriving", "texts not sending", "api errors", "everything stopped working"]
related: ["admin-dashboard", "admin-live-traffic"]
status: published
---

## Summary

One screen, phone-friendly, that says whether production is healthy and what is failing: the core services, background jobs, studio subscriptions, client card deposits, studio webhooks, and email and SMS.

## Steps

1. Open Health from the platform nav (under Observe).
2. Read the six tiles. Each says OK (green), Needs a look (amber) or Failing (red) in words, with one line saying why and the counts behind it. Counts cover the last 24 hours unless the line says otherwise.
3. Core: the database, Redis and Vault, as the API's own health check sees them, and the build that is live. Failing on Vault means Vault is sealed or unreachable and every POK card payment fails: unseal it first (docs/infra/vault-self-hosted-runbook.md). When the tile is red, its line names each check that isn't healthy, with its state (for example "Vault: Degraded" or "Redis: Unhealthy").
4. Background jobs: failed, processing, enqueued and scheduled jobs, the job servers, and the latest failures (job, time and error type). Below the tiles, Recurring jobs lists every scheduled job with its last and next run; one whose last run failed, or that hasn't run for more than twice its interval, is marked Late or failed and listed first. The page reads the latest 500 failures; when all 500 are from the last 24 hours, the count shows "500+" (at least 500), not an exact number.
5. Studio subscriptions: POK subscription events received and how many failed to process, the last reconciliation run, period-end charges by state, and bank-transfer refunds to pay with the oldest due date. A refund past its due date makes this tile red: pay it from the dashboard's Refunds card.
6. Client deposits: studios with POK connected and card deposits taken, refunded and failed. Amber when more card payments failed than went through.
7. Studio webhooks: deliveries to studios' webhook endpoints and how many failed.
8. Email and SMS: messages sent and failed per channel. Red when a channel sent nothing and failed five or more times: the provider is probably down.
9. The page refreshes every minute and shows "Updated hh:mm"; Refresh asks again at once. Error rates, latency and logs are in Grafana: "Open Grafana" works only on a computer with the cluster port-forward running, and Grafana asks for its own login.

## Tips

- What to do first, in this order: Core red (nothing else can be trusted), then Background jobs red (reminders, emails and billing jobs aren't running), then the rest.
- The page shows counts, times and error types only, never a client's or studio's name, an email address or a job's details. To see one failure in full, open the job dashboard or the logs.
- The answer can be up to 30 seconds old: the server keeps it that long so the page stays cheap to refresh.
- If the page itself won't load, the API may be down. Production is also watched from outside: when its health check fails twice in a row, a GitHub issue labelled prod-alert opens and GitHub emails you.
