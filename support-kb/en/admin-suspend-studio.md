---
id: admin-suspend-studio
type: article
title: "Suspend or unsuspend a studio"
topic: "Studios and subscriptions"
audiences: ["admin"]
keywords: ["suspend", "lock out", "reactivate studio", "ban a studio", "block a shop", "deactivate studio", "disable shop account", "freeze account", "unban", "unblock studio"]
status: published
suggested: true
---

## Summary

Temporarily lock a studio out of the platform without deleting anything, or restore access afterward.

## Steps

1. Open the studio's detail page (or find its row in the Studios list).
2. Click "Suspend Studio" (or "Reactivate Studio" if it's already suspended).
3. Read the confirmation message, then click "Confirm".

## Tips

- After you confirm, a green receipt stays on the page until you dismiss it. It shows the studio, its new state, the time (UTC), and a link to the entry in the audit log. If it fails, the message tells you why.
- If POK isn't answering when you suspend a studio paying through POK, the studio is still suspended. The receipt says "POK will be told again automatically": TattooOS keeps trying for several hours and records it in the audit log. If it still can't, an error is logged for the team to cancel it in POK Business. If you reactivate the studio meanwhile, the retries stop.
- Suspended studios don't get payment-reminder emails, and their revenue shows as "paused" on the dashboard.

## Warnings

- Suspending a studio immediately hides it from Discover and closes the app for its owner, artists and clients. They can still sign in, but all they can do is read that the studio is suspended and write to support, and the owner can open Billing. It takes effect right away, but it can be undone anytime with "Reactivate Studio".
- A studio paying by card through POK: POK can't pause a card plan, so suspending cancels it on POK straight away, with no refund. After you reactivate the studio it's on the Free plan, and its owner subscribes again.
