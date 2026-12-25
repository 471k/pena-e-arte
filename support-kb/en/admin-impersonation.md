---
id: admin-impersonation
type: article
title: "Impersonate a studio for support"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform/studios"
keywords: ["impersonate", "view as", "support session", "troubleshoot", "sudo", "act as owner", "login as studio", "log in as owner", "see their account", "enter studio account", "see what they see", "access without password"]
related: ["admin-audit-log", "admin-studio-detail"]
status: published
suggested: true
---

## Summary

Open a temporary, read-only view of a studio the way its owner sees it. Use it to look into a support ticket ("why can't this studio see appointment X") without needing their password.

## Steps

1. Open the studio's detail page and click "Impersonate".
2. Type a short reason for the session (it's required, e.g. "Investigating ticket #123") and click "Start impersonating".
3. You land on the studio's schedule and can look at its appointments, artists, clients and settings. A purple banner stays pinned to the top of every page for the whole session. It shows "Viewing as {studio}", a "Read-only" label, the reason you gave, and the time left.
4. Pages whose only job is to change something (new artist, new client, new design, new service, new deposit rule, booking, the intake form builder) show a short note that the session is read-only instead of the form.
5. On the pages you can open, buttons that would change something (confirm, cancel or reschedule an appointment, edit or archive a client, edit or delete an artist or a deposit rule, every Save in Studio Settings) stay visible but turned off. Hover over one, or move to it with the Tab key, and it tells you why: it's a read-only support session. Reading still works: tabs, filters and the schedule's dates.
6. When you're done, click "End session" in the banner, or just let it run out. Sessions hard-expire after 45 minutes either way.

## Tips

- When you end a session, you land on that studio's page with a receipt that links to its entry in the audit log. While a session runs, the banner at the top is its record: the studio, the reason you gave and the time left. If the server can't record the end, you still get your own session back, and the message tells you why.
- The session is strictly read-only — every create/edit/delete action is blocked, so you can look around freely without any risk of changing the studio's data.
- Client medical/PII (profile, tattoo records, intake and consent forms) and every financial surface (payments, billing, revenue reports) are hidden entirely, even to look at, for the whole session.
- If you try something that isn't allowed, you'll see a small dismissible notice under the banner saying it isn't available while impersonating. That's expected, not a bug.
- Screen readers announce the time left only at 10, 5 and 1 minutes and when the session expires, not every second.
- Opened the studio in a second tab? That tab shows "Reason: not available in this tab". The reason is still recorded on the session.

## Warnings

- Every session is recorded in the platform audit log with your own admin account as the actor, distinguishable from your normal admin actions. Impersonation isn't anonymous.
