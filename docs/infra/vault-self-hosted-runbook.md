# Self-hosted Vault — init/unseal runbook (founder action, never automated)

**Status:** written but not executed by any Claude Code session · **Date:** 3 Sep 2026
**Related:** `docs/infra/ADR-0002-secrets-management.md` (3 Sep 2026 addendum),
`k8s/base/vault-statefulset.yaml`

---

`vault operator init` is destructive to get wrong: it generates the root token and unseal key
shares exactly once, and losing them means the data is unrecoverable short of wiping and
reinitializing. **No Claude Code session should ever run the commands below, see their output,
or be asked to relay the values anywhere** — this is the same "never paste a real secret into a
chat/doc" rule this project applies to every other production credential, applied here to key
material that's even more sensitive than an API key.

Run these directly against the cluster, by hand, after `k8s/base/vault-statefulset.yaml` is
deployed and the `vault-0` pod is `Running` (but `0/1 Ready` — sealed — which is expected):

```bash
kubectl exec -it tattooos-vault-0 -n tattooos -- vault operator init -key-shares=5 -key-threshold=3
```

Prints 5 unseal key shares and a root token. Record all 6 values somewhere durable and **never**
in git, chat, or any doc in this repo — a password manager or a printed-and-locked-away copy,
same standard as any other production root credential.

**Unseal** (needs 3 of the 5 key shares — run this command 3 times with 3 different shares):

```bash
kubectl exec -it tattooos-vault-0 -n tattooos -- vault operator unseal
```

**Authenticate with the root token, then create a scoped, non-root token for the app to use —
never put the root token itself into a GitHub secret:**

```bash
kubectl exec -it tattooos-vault-0 -n tattooos -- vault login <root-token>
kubectl exec -it tattooos-vault-0 -n tattooos -- vault secrets enable -path=secret kv-v2
kubectl exec -i tattooos-vault-0 -n tattooos -- vault policy write tattooos-app - <<'POLICY_END'
path "secret/data/studios/*" {
  capabilities = ["create", "read", "update", "patch"]
}
path "secret/metadata/studios/*" {
  capabilities = ["delete"]
}
path "secret/data/platform/pok-merchants/+" {
  capabilities = ["read"]
}
path "secret/data/platform/pok-merchants/+/plans/*" {
  capabilities = ["create", "read", "update", "patch"]
}
POLICY_END
kubectl exec -it tattooos-vault-0 -n tattooos -- vault token create -orphan -policy=tattooos-app -period=720h
```

Record the resulting token — this is the value for the `VAULT_TOKEN` GitHub Actions secret.
`-period=720h` makes it a renewable periodic token (30 days) rather than one with a hard expiry.
It expires if nobody renews it within 30 days: `VaultHealthCheckJob` renews it once less than half
of the period is left (see "How the alert works" below).

**`-orphan` is required (2026-12-05).** Without it the app token is a *child* of the root token that created it,
and Vault revokes children with their parent: on 5 Dec at ~15:23 a `vault token revoke -self` of a root token that
had been shown in a screenshot also killed the app's token, and POK card payments returned 503 until a new orphan
token was deployed (~16:00; `VaultHealthCheckJob` alerted from 15:25). Check an existing app token with
`vault token lookup -accessor <accessor>` → `orphan true`.

**Why these capabilities (2026-10-21):** the first version of this policy was `read` on
`secret/data/*`, but connecting POK *writes* the studio's keys to `secret/data/studios/{studioId}/pok`
(`ConnectPokAccountCommand`: KV v2 patch, or a plain create on a studio's first connect) and every
payment reads them. Checked against a dev Vault 1.18.5: with exactly these four capabilities a create,
a patch and a read on that path all succeed.

**Why `delete` on `secret/metadata/studios/*` (2026-12-05):** "Disconnect POK" (#527,
`DisconnectPokAccountCommand`) removes the studio's keys with a KV v2 **metadata** delete, which
removes every version (a plain delete on `data/` only soft-deletes the latest version, so an older key
pair would stay readable with `?version=N`). The metadata path is a different path from `data/`, so the
data-only policy refused it: the first prod disconnect on 5 Dec cleared the database but left the
secret, logging `SecretsStoreUnavailableException`. Phi added the rule on prod the same night and deleted
the leftover secret by hand (see "Changing the app policy on a running Vault"). No `read` or `list` on
metadata is needed.

**Why the two `platform/pok-merchants` rows (W1, 3 Dec 2026; back in this file 2026-12-05):** TattooOS bills
studios through its own POK business. `PokSubscriptionClient` reads the platform merchant's key at
`platform/pok-merchants/{merchantId}` (fields `keyId`, `keySecret`; prefix `PokSubscriptions:CredentialsPathPrefix`)
for every POK login: owner checkout, plan provisioning, the hourly `PokSubscriptionReconciliationJob`.
`ProvisionPokPlansCommand` writes each plan's webhook secret to `platform/pok-merchants/{merchantId}/plans/{pokPlanId}`
(field `webhookSecret`, the same patch-or-create as a studio key), and every subscription webhook reads it. `+` matches
exactly one path segment (the merchant id). The app only **reads** the merchant key: Phi stores it with the root
token. These rows were added on prod on 3 Dec but never written into this file, so the 5 Dec 01:20 rewrite for the
metadata row, done from this file, **dropped them** (`vault policy write` replaces the whole policy), and nothing
alerted. Checked against a dev Vault 1.18.5 on 5 Dec: with exactly the four rows above, `sys/capabilities-self`
answers read on the merchant key and create/read/update/patch on a plan secret; without the last two it answers
`deny` on both.

**Every Vault operation the app makes** (keep this list, the policy above and `VaultHealthCheckJob` in step):

| Path (KV v2, mount `secret`) | Operations | Code |
|---|---|---|
| `data/studios/{studioId}/pok` | create, patch, read | `ConnectPokAccountCommand` (write), `PokAuthClient` (read, every card payment) |
| `metadata/studios/{studioId}/pok` | delete | `DisconnectPokAccountCommand` |
| `data/platform/pok-merchants/{merchantId}` | read | `PokSubscriptionClient` |
| `data/platform/pok-merchants/{merchantId}/plans/{pokPlanId}` | create, patch, read | `ProvisionPokPlansCommand`, `ReceivePokSubscriptionWebhookCommand` |
| `auth/token/lookup-self`, `auth/token/renew-self` | the app's own token | `VaultHealthCheckJob` (Vault's built-in `default` policy) |
| `sys/health` | read, **unauthenticated** (no token sent, so no policy capability) | `VaultHealthCheckJob` (first check), `VaultHealthProbe` (TD11: the API's `/health` and the admin Health page) |

**Capability for `sys/health` (TD11, 10 Dec 2026): none.** `VaultHealthProbe` and `VaultHealthCheckJob` call it
without a token, which Vault allows for this endpoint, so nothing is added to the policy above, and
`VaultHealthCheckJob`'s probe-path list is unchanged.

**Any new Vault call in the app needs this policy checked in the same PR**, plus the table above and
`VaultHealthCheckJob`'s probe paths. Dev runs Vault on a root token and the unit tests fake `ISecretsProvider`, so a
missing capability shows up only in prod (or in the health check's alert).

**GitHub Actions secrets to add from this runbook:**

```
VAULT_ADDR  = http://tattooos-vault.tattooos.svc.cluster.local:8200
VAULT_TOKEN = <the scoped token from `vault token create` above, NOT the root token>
```

## Changing the app policy on a running Vault

Policies are checked on every request, so the app's existing token gets a new capability at once:
no new token, no redeploy. Run it in your own terminal (the root token never goes to a Claude session):

```bash
# PowerShell first: $env:KUBECONFIG = "$HOME\.kube\hetzner-prod.yaml"
kubectl exec -it tattooos-vault-0 -n tattooos -- sh
vault login                         # paste the root token
vault policy read tattooos-app      # FIRST: what's live now (no secrets); compare with the policy above
vault policy write tattooos-app - <<'POLICY_END'
...the full policy from "Authenticate with the root token" above...
POLICY_END
vault policy read tattooos-app      # check it shows every row
rm -f ~/.vault-token                # vault login cached the root token in the pod
exit
```

Write the **whole** policy each time: `vault policy write` replaces it. Read the live policy first: a row that
exists on prod but not in this file would be dropped (5 Dec 2026). The heredoc delimiter must not occur in the
policy text. To finish, either keep the root token (`rm -f ~/.vault-token` only) or retire it with
`vault token revoke -self` (HashiCorp's advice: no root token alive between uses; `vault operator generate-root`
with 3 unseal key shares makes a new one). Revoke it **only if the app token is an orphan** (see above): a
revoked token takes its children with it.

## After every Vault pod restart

Vault re-seals on every restart (crash, node reboot, manual redeploy of the StatefulSet) — this
is a single-node, manually-unsealed deployment with no cloud-KMS auto-unseal (see ADR-0002's 3
Sep 2026 addendum for why). Repeat the `vault operator unseal` step above (3 of the 5 key
shares) before Vault is usable again. Every `ISecretsProvider` call fails closed until this is
done.

**What a sealed Vault breaks now** (POK card deposits read each studio's keys from Vault on every
payment operation): new card deposits, captures, refunds and releases fail with **503 "Card
payments are temporarily unavailable"**, and connecting POK fails with a 503 that says nothing was
changed. Cash, bookings and everything else keep working. No stored key is lost — the data is in
Raft storage and comes back the moment Vault is unsealed. Owners are **not** told to reconnect
(go-live blocker C-8; before that fix a sealed Vault read as "reconnect POK").

### When the "Vault sealed or unreachable" alert fires (ops@ email)

Chosen approach (ADR-0002, C-8): **manual unseal + alert**, no cloud-KMS auto-unseal.

1. Check the state: `kubectl exec -n tattooos tattooos-vault-0 -- vault status` — look at
   `Sealed`. If the pod isn't running, `kubectl get pod -n tattooos tattooos-vault-0` and fix that
   first.
2. If sealed: run `vault operator unseal` three times with three of the five key shares (the step
   above). Key shares never go into chat, tickets or this repo.
3. Confirm: `vault status` shows `Sealed false`. Within 5 minutes `VaultHealthCheckJob` stops logging
   `VaultHealthCheckFailed` and the alert resolves on its own (15-minute window). Within 30 seconds
   `https://app.tattooos.co/health` reads `Healthy` again (it read `Degraded` while sealed), and the next
   `uptime.yml` run closes its `prod-alert` issue, if one was open.
4. If it was unreachable rather than sealed (`unreachable (...)` in the log line): check the pod,
   its PVC and `kubectl logs -n tattooos tattooos-vault-0`.

How the alert works: `VaultHealthCheckJob` (Hangfire, every 5 minutes) calls the unauthenticated
`/v1/sys/health` and logs `VaultHealthCheckFailed: Vault is {sealed|not initialised|unhealthy|
unreachable}` on anything but healthy. When Vault is healthy and the app has a token, it then checks
the token itself (since 2026-10-21 — the production token had silently expired around 7 Oct while
`/sys/health` still said healthy):
- `token/lookup-self`: 403 → `Vault is rejecting the app's token (invalid or expired)`. Fix: see
  "Replace the app's token" below.
- Under half of the token's period left → `token/renew-self`, logged as `VaultTokenRenewed` (info).
  A refused renewal → `Vault is refusing to renew the app's token`.
- `sys/capabilities-self` on every POK-key path in one request (nothing is written): a studio key's
  `data/` and `metadata/`, the platform merchant key and a plan's webhook secret → `Vault is missing
  permissions on the POK keys (...)` lists what the policy lacks: `read`, `create`, `update`, `patch`
  (a studio key's `data/`), `delete on the keys' metadata`, `read on the platform POK key`, `... on the
  plans' webhook secrets`. History: until 2026-12-05 the check asked about `data/` only and stayed green
  while Disconnect POK's delete was refused; the platform paths were added the same day, after the
  policy rewrite dropped them. Fix: see "Changing the app policy on a running Vault"; the existing token
  picks the new policy up at once.

**The outside alert (TD11, built 10 Dec 2026).** The alert above needs the app and Hangfire: its only inputs are log
lines from `VaultHealthCheckJob` (a Hangfire job) and from real payment requests, read by Grafana from Loki, all inside
the cluster. If any of those is down, a sealed Vault raises nothing there. So there is a second, outside check:
- **The `vault` health check on `/health`** (`VaultHealthCheck` → `VaultHealthProbe`): the same unauthenticated
  `sys/health` call as the job, 2-second timeout, answer cached 30 s in Redis. Sealed, not initialised or unreachable
  → `/health` answers **200 `Degraded`** (one word, no detail; database down is 503 `Unhealthy`). It is **not** tagged
  `ready`: the pod probes (`/health/live`, `/health/ready`) and CD's rollout checks don't run it, so a sealed Vault never
  takes a pod out of service (Phi: the readiness probe stays as it is). The frontend nginx proxies exactly `/health`
  to the API (rate-limited per IP); the probe paths are not reachable from outside.
- **`.github/workflows/uptime.yml`** on GitHub's machines, every 15 minutes: anything but 200 `Healthy`, or no
  answer in 20 s, is a failure; **two in a row open one GitHub issue labelled `prod-alert`** ("Production /health:
  <status>"), which GitHub emails to the repo's watchers. A changed status adds one comment; the first `Healthy` check
  closes it with the time. No secrets. **Limits:** GitHub may start a scheduled run late or skip it under load, so an
  alert can take 30-45 minutes or more; GitHub turns schedules off after 60 days without repo activity (re-enable it in
  the Actions tab); nothing runs if GitHub Actions is down. A dedicated uptime service is the industry-standard upgrade.
- `Degraded` also means the API lost Redis (`RedisHealthCheck`), so the issue's first step is `vault status`, then
  Redis.

**Pod readiness says nothing about the seal.** Vault's own readiness probe passes on a sealed Vault
(`sealedcode=200`, see the comment in `k8s/base/vault-statefulset.yaml`), so `kubectl get pods` reads `1/1 Running`
while sealed. Always check `vault status` (or `/health`) after any incident that restarted the node, Vault or the API.

Real payment requests that hit a dead Vault log `Secrets store unavailable`. The Grafana rule `vault-unavailable` (`k8s/observability/grafana-alerting-
configmap.yaml`) emails ops@ when either line appears in production in the last 15 minutes.

Auto-unseal (a cloud KMS, or a second Vault's Transit engine) would remove the manual step but adds
cost and an external dependency; revisit if restarts become frequent.

## Replace the app's token (expired, revoked or leaked)

Founder action — it needs the root token. Vault must be unsealed first.

1. Log in with the root token (`vault login` without an argument prompts for it, hidden) and, if the
   policy is still the old read-only one, re-run the `vault policy write tattooos-app` step above.
2. `vault token create -orphan -policy=tattooos-app -period=720h` and copy the `token` value. Check
   `vault token lookup <token> | grep -E "^(orphan|policies|period) "` → `orphan true`, `720h`,
   `[default tattooos-app]` (only those lines: the full lookup prints the token as `id`).
3. Remove the root token the login saved in the pod: `kubectl exec -n tattooos tattooos-vault-0 -- rm -f /root/.vault-token`
   (`kubectl exec` runs as root with `HOME=/root`; checked 2026-10-21).
4. `gh secret set VAULT_TOKEN` (it prompts for the value — never put it on the command line).
5. The token reaches the pods through `tattooos-api-secrets`, which CD rebuilds from GitHub secrets
   on every run, and the pods read it at start. So: the next deploy picks it up by itself; to apply it
   now, re-run the latest CD run, then `kubectl rollout restart deployment/tattooos-api -n tattooos`.
6. Within 5 minutes `VaultHealthCheckFailed` stops; a token that leaked is revoked with
   `vault token revoke -accessor <accessor>` (the accessor is in `vault list auth/token/accessors`).
