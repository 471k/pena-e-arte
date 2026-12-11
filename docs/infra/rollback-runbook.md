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
