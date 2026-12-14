# Rollback runbook: migrations that must be undone before an app rollback

Written 11 December 2026 (RUN8 Phase 13, Desktop's ruling d1). Until now each feature's rollback note lived in its own
section of `docs/claude/architecture.md` ("Rollback" / "Migrations and rollback"); this file collects the ones where
**rolling back the app alone is not enough**. Add a row whenever a merged migration is one of these.

Most migrations here are additive (a new nullable column, a new table), and the previous build runs fine against the
newer schema, so an app-only rollback (revert the merge commit in a PR; CD deploys the previous build) is safe. The
`tattooos-migrate` job only moves the schema **forward**. It never runs a migration's `Down`. A `Down` is run by hand,
with `dotnet ef database update <the migration before it> --project Pena_e_Arte.Infrastructure` against the target
database, **before** the older build goes live.

## Migrations whose `Down` must run first

| Merged | Migration | Why | What the `Down` does |
|---|---|---|---|
| #632 (11 Dec 2026, `01f037a2`) | `20261211164548_AddRevenueLedgerCurrency` (previous: `AddClientNotificationPreferenceUpdatedAt`) | Rolling back past #632 (`AddRevenueLedgerCurrency`): run the migration's `Down` first, or the admin dashboard shows lek ledger amounts as euros. Nothing else is affected. | Deletes the ledger rows that aren't in euros (`Currency <> 'eur'` or a `PreviousCurrency`), then drops `Currency` and `PreviousCurrency`. The lek rows are lost; applying the migration again restores the starting `New` rows (its backfill) but not later lek movements. |

## Private file storage (RUN10, 14 Dec 2026)

Files live in two buckets since RUN10. A row stores the public address of a public file, and
`https://private.invalid/{key}` for a private one. **A build from before RUN10 cannot read a `private.invalid`
reference**: every such file would show as a broken link, and new uploads would go to the public bucket again. The files
themselves are not lost.

**Putting one kind of file back (no rollback needed).** Add its folder to `CloudflareR2__StillPublicFolders` in both
overlays. New uploads of that kind go to the public bucket again; files already private stay private and still open.

**Rolling the app back past RUN10.** In this order:

1. Add every folder to `CloudflareR2__StillPublicFolders` (`clients,appointments,conduct-reports,consent,designs,feedback,reports`)
   and deploy, so nothing new becomes private.
2. Run the move in reverse, step 1 and then step 2 (below), with the current build still live. It copies each private
   file back to the public bucket, checks size and SHA-256, and points the rows at the public address. It deletes
   nothing. **It makes those files public again**, including ones that were never public (uploaded after the switch), so
   it is a decision for Phi, not a routine step.
3. Check that both `Reverse` runs finished with exit code 0, and that nothing was reported missing.
4. Only then roll the app back.

**Running the move.** An admin runs it from Subscriptions > Data maintenance > Private file storage (check and move only).
Otherwise start a one-off Job from the same image and settings as `k8s/base/migration-job.yaml`, without its two
`Migrations__` overrides, and with:

```yaml
args: ["move-storage", "1", "DryRun"]   # step 1 or 2; DryRun, Move or Reverse
```

It exits 0 when the run finished and 1 when it stopped early, and writes one log line with counts. A `Move` or `Reverse`
also writes an audit entry (`Platform.FilesMovedToPrivateStorage`); from a Job it has no actor.

**If a run stops or dies,** fix the cause and run the same step again. Finished files are recognised, not copied twice.
A page opened before the move and saved after it can put an old public address back in a row; that file then shows as a
broken link until the step is run again, which repairs the row. Run it at a quiet time.

**An old public address can keep working for up to two hours after the move.** The file is gone from the public bucket
at once, but Cloudflare serves the copy it cached if someone opened that address shortly before (measured on staging,
14 Dec 2026: 200 until the copy was two hours old, then 404). A browser that opened it may keep its own copy for four
hours (`max-age=14400`). So check an old address **after** a move, never just before: opening it is what caches it. If
a file must be unreachable at once, purge that address in the Cloudflare dashboard.
