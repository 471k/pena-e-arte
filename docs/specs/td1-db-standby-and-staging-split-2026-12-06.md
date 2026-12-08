# TD1. Database: standby node, staging split, restore drill, trusted sources, billing alert

**Status (updated 7 December 2026, afternoon):** the restore drill, the trusted-sources inventory and the billing
alert are **done** (see "Results, 7 December"). The standby is **decided**: it is added when the first paying studio
signs up. The staging split is still **open** (Finance). The text under "What exists today" and "Why it is blocked"
is the state on the morning of 7 December and is kept as the record.
**Written:** 6 and 7 December 2026, everything-buildable run, Phases 12 and 14.

## Results, 7 December

Done with Phi in the DigitalOcean panel. Nothing was changed on the production data.

| Item | Result |
|---|---|
| Restore drill | **Passed**, the first restore ever tested. A copy of the cluster was restored to a new cluster in **about 11.5 minutes** at today's size. 99 tables in both; 95 with identical row counts, including every business table; the 4 that differ are Hangfire's (jobs ran between the two reads). The copy inherited the single trusted source, so it was never open to the internet. Destroyed the same hour; cost a cent or two |
| Recovery point | **Point-in-time recovery to any transaction in the last 7 days** (answers open question 5) |
| Trusted sources | One entry, the Hetzner node. Nothing to change. In the panel the list is under the **Network Access** tab |
| Billing alert | **$60 a month**, notifies at 75% and 100%. Raise it to about $90 when the standby is added |
| Patch upgrade | MySQL 8.4.11 to 8.4.13, applied by hand. The database was unreachable for **73 seconds**; production answered 500 and 502 meanwhile and recovered alone, no pod restarted. On the single node every future patch costs **about a minute of errors** |
| Upgrade window | Moved to **Tuesday 04:00 to 08:00** (Europe/Paris), so that minute falls at night |
| Standby | **Open question 1 is answered: the existing cluster offers "Add one standby node" at +$30.45 a month.** The "about $100 more" branch does not apply. Phi decided on 7 December: add it at the first paying studio |

## What

Five things about the production database, in order of how much they protect:

1. **Restore drill:** prove once that the backup restores, and measure how long it takes.
2. **Standby node:** remove the single point of failure.
3. **Staging off the production cluster:** a staging problem can no longer touch production.
4. **Trusted sources:** only known clients may connect (an inventory, then a change if one is needed).
5. **Billing alert:** a failed card must not take the platform down unnoticed.

## What exists today

- One DigitalOcean Managed MySQL cluster, `pena-e-arte-prod-db` (FRA1, MySQL 8.4, one primary node, no standby),
  holding both `pena_e_arte_prod` and `pena_e_arte_staging`. About $30 a month.
- The application runs on the Hetzner K3s node; the migration Job runs on the same node.
- Both application users are scoped to their own schema since 1 December (`prod_app` to production, `staging_user`
  to staging). Diagnostics still use `doadmin`.
- Trusted sources: on 12 November the cluster's Network Access tab listed one entry, the Hetzner node. A one-off
  read from Phi's PC is done by adding his address temporarily and removing it afterwards.
- `max_connections` is 151, shared by production and staging; the pool caps add up to about 250 (Hangfire has a
  pool of its own).
- A restore has never been tested. The backup's age and the time to restore are unknown: the company's real
  recovery point and recovery time are unmeasured.
- A payment on the hosting account has failed before; nothing warns anyone when it does.

## Why it is blocked

| Item | Blocked on |
|---|---|
| Restore drill | access: needs `doctl` or the control panel. Spend is pre-approved (a few dollars) |
| Standby node | Finance: a recurring cost, and first a fact to establish (see "Standby", below) |
| Staging split | Finance: a recurring cost of about one more smallest cluster |
| Trusted sources | nothing to change if the inventory still shows only the node; the inventory needs a production read, which the run could not make |
| Billing alert | access: `doctl` or the control panel |

## Runbook 1. Restore drill (Phi, about 45 minutes, a few dollars)

The cluster and the backup are production's. Nothing in these steps writes to production.

1. Control panel, Databases, `pena-e-arte-prod-db`, **Backups**. Note the time of the latest backup: its age is
   the recovery point.
2. **Restore from backup** into a **new** cluster: smallest size, FRA1, name `restore-drill-YYYY-MM-DD`. Note the
   time you click, and the time the new cluster reads "Online": the difference is most of the recovery time.
3. Add this PC's address as a trusted source **on the new cluster only**.
4. Connect with the new cluster's `doadmin` and run, read-only:
   - `SELECT MigrationId FROM pena_e_arte_prod.__EFMigrationsHistory ORDER BY MigrationId DESC LIMIT 5;`
     The newest must be a migration that is on main (compare with `Pena_e_Arte.Infrastructure/Migrations`).
   - Row counts for five tables: `Studios`, `Clients`, `Appointments`, `Payments`, `subscriptions`. Compare with
     production's counts read the same hour (through the read-only pod, or a temporary trusted source). They
     differ only by what was written since the backup.
5. **Destroy the new cluster** the same hour. Confirm it is gone from the Databases list and that the next
   invoice preview shows only hours, not a month.
6. Record: backup age, minutes to restore, the five count pairs, the cost.

With `doctl` the same is `doctl databases backups <id>`, `doctl databases create ... --restore-from-cluster-name
... --restore-from-timestamp ...`, `doctl databases delete <new-id>`. Read `doctl databases create --help` for the
exact flags of the installed version before running anything.

**Pass:** the newest migration matches main, counts are plausible, and the restore time is one the business
accepts. **Fail:** anything else; then the backup settings are the next thing to look at, before any other item
here.

## Runbook 2. Trusted sources inventory (read-only)

1. Control panel, the cluster, **Settings**, **Trusted sources**: list every entry.
2. From the read-only pod: `SELECT SUBSTRING_INDEX(host, ':', 1) AS client, user, COUNT(*) FROM
   information_schema.processlist GROUP BY client, user;` Hosts and users only. No query text.
3. Expected: one address, the Hetzner node, with `prod_app`, `staging_user` and (during a deploy) the migration
   Job. Anything else is a client nobody listed: find out what it is **before** changing anything.
4. If the list is already only the node, there is no change to make. If it is open or wider, the change is to
   reduce it to the node's address. **Do not apply it from a runbook:** removing an entry a real client depends on
   is a production outage. A node address change must update `prod_app`'s host and the trusted source together.

## Runbook 3. Billing alert

Control panel, **Billing**, **Billing alerts**: add an alert at **$60** a month (the bill is about $30). Confirm
the email address it goes to is read. Check the backup card is valid. If the standby or the split is approved,
raise the threshold with it.

## Standby node (decision first)

Prices read on 7 December 2026 from DigitalOcean's pricing page and its MySQL pricing documentation. They are a
snapshot; read them again on the day.

| Configuration | Monthly | Source |
|---|---|---|
| 1 GiB, 1 vCPU, single node | $15.15 (pricing page) or $15.00 (documentation; the two differ) | both |
| 2 GiB, 1 vCPU, single node (today's size, by the bill) | $30.45 | pricing page |
| 2 GiB primary with one matching standby | $30.00 + $30.00 | documentation |
| Additional storage, Standard edition | $0.215 per GiB | both |
| Advanced edition, 8 GiB, 2 vCPU (may add two standby nodes) | from $130.00 | documentation |

**Established on 7 December: the standby is offered on the existing cluster, at +$30.45 a month.** The "Offered"
branch below applies; the "Not offered" branch is kept only as the record of what was unknown.

**The fact that had to be established.** The documentation says that since 30 November 2026, **new** Standard
edition clusters "cannot use plans with more than 4 GiB of RAM or add standby or read-only nodes", and points to
the Advanced edition for high availability. It does not say whether an **existing** Standard cluster may still add
a standby. Open the cluster's Settings and look at whether "Add standby node" is offered:

- **Offered:** the standby costs about $30 more a month. Adding it is a control-panel action with no connection
  string change; DigitalOcean fails over on the same host name.
- **Not offered:** high availability means moving to the Advanced edition, from $130 a month, which is a
  migration (new cluster, restore, connection string change, a maintenance window), not a toggle. Then the honest
  options are: accept a single node with a tested restore (runbook 1) until revenue justifies it, or pay for
  Advanced.

Either way the restore drill comes first: a standby protects against a node failing, not against a bad migration
or a deleted row.

## Staging off the production cluster (decision)

| Option | Monthly | Notes |
|---|---|---|
| A smallest separate managed cluster for staging | about $15 | the same engine and version as production; nothing shared |
| MySQL inside K3s for staging only | none | uses the node's memory and disk, which production also runs on; staging data is then not backed up, which is acceptable for staging |

Steps for either: create the database, reseed staging (do not copy production data), change the **staging**
connection-string secret, re-run staging CD and watch the migration Job, run the staging smoke checks, then drop
`pena_e_arte_staging` and `staging_user` from the production cluster and raise production's pool caps to use the
freed connections.

**Recommended:** the separate smallest cluster. It costs about what one month of the smallest plan costs and
removes the last shared limit (`max_connections`) between staging and production. MySQL in K3s is cheaper, but it
moves staging's load onto the node production runs on.

## Tests

None in the repository: these are operations. The drill's record goes into the report and the board.

## Help-sync obligations

None. A Decisions Log entry when any of the five is applied, and `docs/claude/database.md` updated if the
topology changes.

## Benchmark

A tested restore and a second node are the baseline for a managed database behind a product that takes payments.
Shared staging and production clusters are common at this size and are split before paying customers depend on the
system.

## Open questions

1. ~~Does the existing cluster still offer "Add standby node"?~~ **Answered 7 December: yes, +$30.45 a month.**
   Decided the same day: add it when the first paying studio signs up, and raise the billing alert to about $90.
2. Which restore time is acceptable to the business? The drill gave the number, **about 11.5 minutes**; someone
   must still say whether it is good enough.
3. Staging: a separate cluster (about $15 a month) or inside K3s? **Still open (Finance).**
4. ~~Who receives the billing alert, and is the backup card current?~~ **The alert exists since 7 December ($60).**
5. ~~Are backups kept for long enough?~~ **Answered 7 December: point-in-time recovery over 7 days.**
