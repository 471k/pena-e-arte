---
id: owner-developer-api
type: article
title: "Connect your own tools with the API"
topic: "Reports and tools"
audiences: ["owner"]
keywords: ["api", "api key", "developer", "integration", "webhook", "export automatically", "accounting software", "zapier"]
related: ["owner-billing", "owner-developer-webhooks"]
status: published
---

## Summary

Generate an API key to connect your own tools — accounting software, a spreadsheet, a custom booking form on your website — directly to your studio's appointment, client, and revenue data, instead of exporting and re-entering it by hand.

## Steps

1. Go to Studio Settings and open "Integrations". The "Developer — API access" card is there.
2. Click "Generate API key". The full key is shown once — copy it immediately, it can't be viewed again.
3. Give the key to whatever tool or integration you're connecting (it's sent as an X-Api-Key header on each request).
4. If you ever suspect the key has leaked, click "Regenerate" or "Revoke" — the old key stops working immediately.

## Tips

- This is read-only: a connected tool can read your appointments, clients, and revenue, but it can never create, change, or cancel anything in TattooOS.
- Only available on the Studio Plus plan — if you don't see this section, upgrade to unlock it.
- If your studio moves to a plan without API access (the Free plan, for example), your key is kept but paused: each call gets the answer 402 with the code PLAN_NO_API_ACCESS. It works again, with the same key, as soon as you move to a plan that includes API access.
- If you lose the key, there's no way to retrieve it — generate a new one, which immediately replaces (and disables) the old one.
