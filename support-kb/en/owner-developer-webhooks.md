---
id: owner-developer-webhooks
type: article
title: "Get notified instantly with webhooks"
topic: "Reports and tools"
audiences: ["owner"]
keywords: ["webhook", "webhooks", "real-time", "notification", "integration", "zapier", "push", "event"]
related: ["owner-developer-api", "owner-billing"]
status: published
---

## Summary

Instead of your integration repeatedly checking the API for new appointments, give us a URL and we'll POST a signed event to it the instant a booking is created, cancelled, rescheduled, or a new client is added.

## Steps

1. Go to Studio Settings and open "Integrations". The "Developer — Webhooks" card is there.
2. Enter the URL your tool should receive events at, then click "Save".
3. Copy the signing secret shown once — use it to verify the X-Webhook-Signature header on each delivery, so you know the event really came from us.
4. Click "Send test event" to confirm your URL is receiving deliveries correctly before relying on it.
5. Check "Recent deliveries" any time to see whether recent events succeeded or failed, and why.

## Tips

- We automatically retry a failed delivery several times with increasing delay — a brief outage on your end won't lose the event.
- If an endpoint keeps failing, it's automatically disabled after repeated failures to stop wasting retries — re-saving the URL reactivates it.
- Only one webhook URL per studio; saving a new one replaces the old one (and issues a new signing secret).
- Same plan requirement as the API key above — only available on the Studio Plus plan.
- On a plan without API access (the Free plan, for example), no webhook events are sent. Your URL and signing secret are kept, and events are sent again as soon as you move to a plan that includes API access. Events from the paused days are not sent later.
