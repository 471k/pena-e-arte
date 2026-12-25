---
id: owner-developer-api
type: article
title: "Connect your own tools with the API"
topic: "Reports and tools"
audiences: ["owner"]
keywords: ["api", "api key", "developer", "integration", "webhook", "export automatically", "accounting software", "zapier", "connect other software", "sync data", "google sheets", "programmer access", "secret token", "pull bookings automatically", "connect my system"]
related: ["owner-billing", "owner-developer-webhooks"]
status: published
---

## Summary

Generate an API key to connect your own tools directly to your studio's appointment, client, and revenue data. That could be accounting software, a spreadsheet, or a custom booking form on your website. It saves you exporting the data and typing it in again by hand.

## Steps

1. Head to Studio Settings and open "Integrations". You'll find the "Developer — API access" card there.
2. Click "Generate API key". The full key is shown once, so copy it right away. It can't be viewed again.
3. Give the key to the tool or integration you're connecting. It's sent as an X-Api-Key header on each request.
4. Think the key has leaked? Click "Regenerate" or "Revoke", and the old key stops working immediately.

## Tips

- This is read-only: a connected tool can read your appointments, clients, and revenue, but it can never create, change, or cancel anything in TattooOS.
- Only available on the Studio Plus plan — if you don't see this section, upgrade to get it.
- If your studio moves to a plan without API access (the Free plan, for example), your key is kept but paused. Each call gets the answer 402 with the code PLAN_NO_API_ACCESS. As soon as you move to a plan that includes API access, it works again with the same key.
- If you lose the key, there's no way to get it back. Generate a new one, which immediately replaces (and disables) the old one.
