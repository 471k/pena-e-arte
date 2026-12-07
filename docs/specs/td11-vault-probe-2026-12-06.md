# TD11. Vault: should a sealed Vault read "not ready"? And an alert that does not depend on Hangfire

**Status:** spec only. Nothing applied. **Blocked on:** an operations decision (Phi). Any change to the Vault
StatefulSet restarts the pod, and a restart seals Vault.
**Written:** 7 December 2026, everything-buildable run, Phase 14. Follows Phase 5 (#556), which corrected the
comment and parked the alert.

## What

Two separate questions about the one Vault pod (`vault-0`, namespace `tattooos`):

1. **The probe.** Its readiness probe is `/v1/sys/health?standbyok=true&sealedcode=200&uninitcode=200`, so a
   sealed Vault reports **ready**. Should it report not ready instead?
2. **The alert.** The only signal that Vault is sealed is a log line written by `VaultHealthCheckJob`, a Hangfire
   job inside the API. If the API or Hangfire is down, nothing says Vault is sealed. Add a signal that does not
   pass through the application.

## Why it is blocked

- Changing the probe changes what Kubernetes does with the pod: removed from the Service's endpoints while
  sealed. That is the point, and also the risk: **the unseal itself goes through the Service or a port-forward to
  the pod.** If the unseal procedure uses the Service address, a "not ready" pod cannot be reached to unseal it.
  The runbook must be read against this before the probe changes.
- Applying any StatefulSet change restarts `vault-0`, which seals it, which is an outage for anything that reads
  a secret at that moment until someone unseals. It needs a window and a person holding the unseal keys.
- The alert needs a component that does not exist yet (below). Adding it is a monitoring-stack change, small but
  not zero.

## What exists today

- The probe as quoted. Vault with those parameters answers 200 when sealed and when uninitialised.
- `VaultHealthCheckJob` calls `/v1/sys/health?standbyok=true` (no overrides), reads the real state, and logs a
  line the Grafana rule matches.
- Vault has no `telemetry` stanza, so it exposes no `vault_core_unsealed` metric.
- Alloy ships logs only. Prometheus has no remote-write receiver and no blackbox probe.
- The API reads secrets through `VaultSecretsProvider` and `LazyVaultClient`. Which reads are cached and which
  happen on demand decides what a sealed Vault breaks and how fast; this spec did not trace that. Trace it before
  deciding question 1.

## Question 1. The probe

| Option | Effect | Risk |
|---|---|---|
| **Keep `sealedcode=200`** (today) | A sealed pod stays in the Service; `kubectl get pods` shows Ready | The pod list lies about the seal. People must know to check `vault status` |
| **Drop the override** (sealed answers 503) | A sealed pod is Not Ready and leaves the Service; rollouts wait for an unseal | Unseal through the Service stops working; `kubectl rollout status` hangs until a human unseals; anything that waits for "all pods ready" blocks |
| **Keep the probe, add a startup or liveness signal elsewhere** | No routing change | Does not fix the misleading Ready |

**Recommended:** keep the probe as it is and fix the visibility with the alert (question 2). On a single-node
Vault with manual unseal, "not ready while sealed" mostly adds a way to lock yourself out of the unseal path, and
the benefit (routing away from a sealed node) only exists with more than one node. Revisit if Vault gets a second
node or auto-unseal.

If Phi chooses to drop the override: first confirm the unseal procedure uses `kubectl exec` or a port-forward to
the **pod**, not the Service; then apply in a window with the keys at hand, and expect one seal.

## Question 2. The alert

Proposed, as parked in Phase 5:

1. Alloy's built-in `prometheus.exporter.blackbox` with one HTTP module that expects 200 from
   `http://tattooos-vault.tattooos.svc.cluster.local:8200/v1/sys/health?standbyok=true` (no overrides: sealed answers 503, uninitialised
   501).
2. An Alloy `prometheus.scrape` of that exporter and a `prometheus.remote_write` to the in-cluster Prometheus.
3. `--web.enable-remote-write-receiver` on Prometheus (a restart of Prometheus, not of Vault).
4. A Grafana rule on `probe_success == 0` for 2 minutes, and a second on the series being **absent** for
   5 minutes, so a dead probe is not read as a healthy Vault. Same contact point as the existing Vault rule.
5. Keep the log-based rule: two independent signals.

No change to Vault itself, so no seal. No new container image: Alloy already runs. This is a configuration
change to two monitoring components.

**Alternative:** a `telemetry` stanza in Vault's config and a scrape of `/v1/sys/metrics`. It gives richer
metrics, needs a token or unauthenticated metrics access, and needs a Vault restart (a seal). Not recommended as
the first step.

## Migration

None.

## Tests

Not unit-testable. Verification steps for whoever applies it:

- After step 3, `probe_success{job="vault-health"}` is 1 in Prometheus.
- Evaluate the rule in the Grafana pod against a query that returns 0 and confirm it fires (the classic-condition
  trap from earlier work: `sum` plus reduce then threshold).
- The absent-series rule fires when the scrape is stopped for 5 minutes on staging's stack. There is one stack for
  both environments, so "staging" here means a label, not a second Prometheus: do this at a quiet hour.
- Do **not** seal production Vault to test it.

## Help-sync obligations

None: no user-facing change. The Vault runbook gains the alert and what to do when it fires; a Decisions Log
entry when applied.

## Benchmark

An alert on a dependency must not depend on the thing that fails with it; a probe outside the application is the
ordinary way to get that.

## Open questions (for Phi)

1. Keep the probe as recommended, or make sealed mean not ready?
2. May the monitoring change (Alloy config, one Prometheus flag and restart) be applied by Code in a normal PR, or
   does it need a window?
3. Is auto-unseal wanted later? It changes the answer to question 1.
