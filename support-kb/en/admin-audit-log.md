---
id: admin-audit-log
type: article
title: "Review the platform audit log"
topic: "Watching the platform"
audiences: ["admin"]
route: "/platform/audit-log"
keywords: ["audit log", "admin actions", "compliance", "who did what", "activity history", "change history", "who changed it", "who deleted it", "track changes", "past actions", "who suspended them"]
related: ["admin-impersonation"]
status: published
---

## Summary

A searchable, cross-tenant log of every trust-sensitive action taken on the platform — studio suspensions, subscription changes, plans created, edited or deleted, referral codes generated or changed, industry reports queued, feedback reports updated, and more.

## Steps

1. Open Audit Log from the platform nav.
2. Filter by action, target type, studio, or a date range. Action and target type are lists of every action the platform records. "Clear filters" resets them all.
3. Each row shows when it happened (in UTC), what happened, what it targeted, which studio by name (or "Platform-wide" for actions with no single studio target), and who did it: a staff member's name and role, "Client" for a client, or "Deleted user" when the account no longer exists.
4. Click the arrow at the start of a row to see its details: the full target, studio and actor ids, and the details recorded with the action. From there, "Only this actor's actions" or "Only this studio" narrows the log to them.
5. With more than 50 entries, use "Older" and "Newer" below the table. Your filters stay as they are.

## Tips

- The receipts on the admin pages link here, filtered to that action (and to the studio, when there is one).
- Times are in UTC. The From and To dates are whole UTC days, both included, so To = 14 Nov covers all of 14 Nov.
- The filters and the page are in the page's address. So if you reload, go back, or send the link to another admin, the same view opens. Only ids, dates and the named choices go in the address, never a name.
- Entries never store names, emails, or free text, only IDs, roles, and structural values. So this log is safe to reference without exposing personal data. The studio's name and a staff actor's name are looked up when you view the log, so you see the current name. If someone was renamed since, they show up under their new name. A client is never named here, only "Client" and an id. The name is the first name on the person's account, so "No name on file" means the account has none.
- An impersonation session's own actions show as actor role "admin-impersonating". That sets them apart from a normal admin action, even though the actor id is the same real admin.
- When you run a Data maintenance backfill on the Subscriptions page, it's recorded here too, as a platform-wide entry (target "Platform") named Platform.BilledAmountsBackfilled or Platform.RevenueLedgerBackfilled. Moving files to private storage is recorded as Platform.FilesMovedToPrivateStorage, with counts only. A Check isn't recorded. Re-running the owners' monthly summaries for a month is recorded the same way, as Platform.OwnerMonthlyReportsRerun, with the month and how many summaries were created or overwritten.
- Changing a feedback report's status or internal note is recorded as Feedback.StatusUpdated under that report's studio. The details say whether the internal note changed, never what it says. Assigning a request is Feedback.Assigned, and reading the chat behind it is Support.ChatRead, without the reason you gave. A deleted plan's entry keeps the plan's name, since the plan itself is gone.
