---
id: owner-developer-webhooks
type: article
title: "Get notified instantly with webhooks"
topic: "Reports and tools"
audiences: ["owner"]
keywords: ["webhook", "webhooks", "real-time", "notification", "integration", "zapier", "push", "event", "callback url", "send to my server", "automation", "n8n", "sync new bookings", "live updates to system", "http request"]
related: ["owner-developer-api", "owner-billing"]
status: published
---

## Summary

Instead of your integration repeatedly checking the API for new appointments, give us a URL and we'll POST a signed event to it the instant a booking is created, cancelled, rescheduled, or a new client is added.

## Steps

1. Head to Studio Settings and open "Integrations". You'll find the "Developer — Webhooks" card there.
2. Enter the URL where your tool should get events, then click "Save".
3. Copy the signing secret (it's shown once). Use it to verify the X-Webhook-Signature header on each delivery, so you know the event really came from us.
4. Before you rely on your URL, click "Send test event" to check that it's receiving deliveries correctly.
5. Look at "Recent deliveries" any time to see whether recent events went through or failed, and why.

## Tips

- If a delivery fails, we automatically retry it several times, waiting longer each time. A short outage on your end won't lose the event.
- If an endpoint keeps failing, it's automatically disabled after repeated failures, to stop wasting retries. Save the URL again to reactivate it.
- There's only one webhook URL per studio. Saving a new one replaces the old one (and issues a new signing secret).
- Same plan requirement as the API key above — only available on the Studio Plus plan.
- On a plan without API access (the Free plan, for example), no webhook events are sent. We keep your URL and signing secret, and events go out again as soon as you move to a plan that includes API access. Events from the paused days aren't sent later.
