# Secrets rotation runbook

**Owner:** Phi · **Related:** `docs/infra/ADR-0002-secrets-management.md`, EPIC-0001 Phase 5

**First real drill: proposed 2026-09-19.** This runbook has existed but never been exercised
end-to-end. Proposed first drill: rotate a low-stakes secret (Resend API key or the Hangfire
dashboard credentials — either has an easy, safe rollback and no user-facing blast radius if
something goes wrong) live, with Phi present, following the General procedure below exactly as
written to see whether it actually holds up in practice. Not scheduled as an automated reminder
per Phi's 2026-09-05 decision — noted here as the next real step instead.

Rotating a secret = issue a new value at the provider, update it wherever the app reads it,
redeploy/restart, then revoke the old value. **This is a founder action** — an automated session
cannot rotate live values (no access to the real `.env` or the external accounts). Do these in
order and never commit a real value (the pre-commit gitleaks hook + CI gitleaks + GitHub push
protection all guard against it, but do not rely on them as your only line).

## Where each secret is read

- **Local / container:** the `api` service `environment:` block in `docker-compose.yml`, fed
  from `.env` (never committed; see `.env.example` for the variable names).
- **Production (once it exists):** the secrets backend behind `ISecretsProvider` (Vault by
  default — see ADR-0002), *not* `.env`.

## General procedure

1. Generate a new value at the provider (see per-secret notes below).
2. Add the new value alongside the old where possible (dual-run) so there is no downtime.
3. Update `.env` (local) and/or write the new value to the secrets backend (prod).
4. Restart/redeploy the API so it re-reads config.
5. Verify the integration works with the new value.
6. **Revoke/delete the old value** at the provider.
7. Record the rotation date somewhere durable (not in git).

## Per-secret notes

| Secret | Env var(s) | Where to rotate | Notes |
|---|---|---|---|
| JWT signing key | `JWT_SECRET_KEY` | Self-generated (`openssl rand -base64 48`) | Min 32 bytes (startup guard enforces). Rotating invalidates all live JWTs → users must re-login; do it in a low-traffic window. Keep issuer/audience stable. |
| Cloudflare R2 access key | `R2_ACCESS_KEY_ID`, `R2_SECRET_ACCESS_KEY` | Cloudflare Dashboard → R2 → Manage API tokens | Create a new token, deploy, then delete the old token. `R2_ACCOUNT_ID`/`R2_BUCKET_NAME`/`R2_PUBLIC_URL` are not secret. Optional `R2_LEGACY_PUBLIC_URL` (and `STAGING_R2_LEGACY_PUBLIC_URL`) holds the bucket's previous public address: the database stores full file URLs, so after a move files uploaded earlier keep the old one and the app must still recognise it (`R2Options.LegacyPublicUrls`). Since 12 Nov 2026 the public address is `media.tattooos.co` (`media-staging.tattooos.co` on staging), an R2 custom domain; the earlier `workers.dev` Worker is the legacy address and must keep running while stored URLs point at it. Since 14 Nov 2026 this is the token `tattooos-prod-app`, scoped to Object Read & Write on `pena-e-arte-prod` **and** `pena-e-arte-prod-private` (the private bucket for private-storage phase 1; empty until that ships). It has no access to the backup bucket, deliberately (see the `R2_BACKUP_ACCESS_KEY_ID` row below for why). **Rotating it does affect `R2ExportJob`:** the job downloads from the primary bucket with this credential and only uploads with the backup token, so after a rotation confirm the next nightly export listed, downloaded and uploaded (object count in its log), rather than waiting for the failure-rate alert. This secret is write-only (GitHub Actions secrets cannot be read back), so follow **Write-only secrets** below. |
| Resend API key | `RESEND_API_KEY` | Resend Dashboard → API Keys | Create new, deploy, revoke old. |
| Twilio auth token | `TWILIO_AUTH_TOKEN` | Twilio Console → Account → Auth tokens (promote secondary) | Twilio supports a primary/secondary token so you can rotate with zero downtime. `TWILIO_ACCOUNT_SID`/`TWILIO_FROM_NUMBER` are identifiers, not secrets. |
| Instagram app secret | `INSTAGRAM_APP_SECRET` | Meta App Dashboard → Settings → Basic → Reset | Resetting invalidates existing OAuth exchanges; re-connect flows afterwards. |
| Instagram token-encryption key | `INSTAGRAM_TOKEN_ENCRYPTION_KEY` | Self-generated | Rotating this re-keys stored Instagram tokens — plan a re-encryption/reconnect step; do not rotate casually. |
| Data Protection key-ring encryption key | `DATA_PROTECTION_KEY_ENCRYPTION_KEY` (production), `STAGING_DATA_PROTECTION_KEY_ENCRYPTION_KEY` (staging); env var `DataProtection__KeyEncryptionKey` | Self-generated, 32 random bytes, base64 (`openssl rand -base64 32`); Phi keeps a copy in KeePass | **Added RUN18 (17 Dec 2026).** Encrypts every Data Protection key stored in the `DataProtectionKeys` table (AES-256-GCM, `AesGcmXmlEncryptor`), so a database copy alone no longer opens what those keys protect: stored personal numbers (RUN17) and every emailed link (password reset, set password, email confirmation, waitlist claim, booking-draft resume). Production and Staging refuse to start without it (`KeyRingRotation.EnsureMode`). **Never rotate casually, and never generate a new one over an existing ring:** a pod with a different key cannot read the encrypted keys, so every stored personal number and every link issued under them stops working. A real rotation means decrypting the ring with the old key and re-encrypting it with the new one (a planned change, not this runbook's general procedure). Losing it means the same. Separate from `INSTAGRAM_TOKEN_ENCRYPTION_KEY`, which stays as it is. Write-only: follow **Write-only secrets** below. |
| MediatR licence key | `MEDIATR_LICENSE_KEY` (one secret for production and staging); env var of the same name, read by MediatR itself | luckypennysoftware.com, account owner Phi; Community edition | **Added RUN18 (17 Dec 2026).** Without it MediatR still works and only logs a licence warning at startup. With it, the startup log has MediatR's valid-licence message (category `LuckyPennySoftware.MediatR.License`), which also states when the licence expires: renew before that date, set the new key as the GitHub secret, then redeploy. The migration job does not need it. Write-only: follow **Write-only secrets** below. |
| Staging test admin password | `STAGING_TEST_ADMIN_PASSWORD` (staging only); env var `StagingTestAdmin__Password` | Self-generated, piped straight from a generator into `gh secret set` (`docs/infra/staging-environment.md`, "Staging test admin") | **Added 18 Dec 2026 (STAGING-TEST-ADMIN).** The password of the staging-only CI admin; nobody needs to know it, so there is no copy in KeePass. Rotate any time: set the secret, redeploy staging, and `StagingTestAdminSeeder` re-applies it, ends the old sessions and audits `Admin.StagingTestAdminRotated`. Never in production: CD passes it only in the staging step (`StagingTestAdminProductionSettingTests`). An empty secret locks the account. Write-only: follow **Write-only secrets** below. |
| Vault token | `VAULT_TOKEN` (prod) | Vault (revoke + issue new AppRole/token) | Local dev-mode uses the root dev token (`VAULT_DEV_ROOT_TOKEN`), never used in production. |
| Hangfire dashboard creds | `HANGFIRE_DASHBOARD_USERNAME`, `HANGFIRE_DASHBOARD_PASSWORD` (production); `STAGING_HANGFIRE_DASHBOARD_USERNAME`, `STAGING_HANGFIRE_DASHBOARD_PASSWORD` (staging) | Self-generated | Basic-auth for `/hangfire`; rotate like any password. **Since 30 Nov 2026 staging has its own pair.** Before that, CD filled both environments from the same two secrets, so one exposure covered both dashboards. Both are reachable from the public internet behind this password alone, so rotate on any exposure. CD rebuilds `tattooos-api-secrets` from these GitHub secrets on every deploy, so a change to the k8s Secret alone is reverted by the next deploy: set the GitHub secret **and** the k8s Secret, then `kubectl rollout restart deployment/tattooos-api`. Never pass the value as a command-line argument: `gh secret set NAME` reads it from stdin. Verify with status codes only: 401 for the old pair, 200 for the new. |
| Grafana admin password | `PROD_GRAFANA_ADMIN_USER`, `PROD_GRAFANA_ADMIN_PASSWORD` | Self-generated | **Corrected 2026-09-05** — this row previously said `GRAFANA_ADMIN_PASSWORD` / "local observability stack only," which went stale once the production `monitoring` namespace shipped (Phase 7); these are the real production Grafana admin credentials. |
| Grafana alert-email SMTP password | reuses `RESEND_API_KEY` | Resend Dashboard → API Keys | **Added 2026-09-05** — Grafana's alerting email contact point authenticates via Resend's SMTP relay using the same key as the app's transactional email (materialized into a second K8s Secret, `tattooos-grafana-smtp`, since Secrets don't cross namespaces). Rotating `RESEND_API_KEY` per the row below also rotates this — no separate step needed, but redeploy Grafana (`kubectl rollout restart deployment/tattooos-grafana -n monitoring`) too, since it doesn't watch the Secret for changes. |
| Production DB connection string | `PROD_DB_CONNECTION_STRING` | DigitalOcean → `pena-e-arte-prod-db` → reset user password, or rotate via Users & Databases | Contains the DB password inline (MySQL connection-string format) — treat rotation of this the same as a password rotation. **Added 2026-09-05, updated 2026-09-06**: also carries `Maximum Pool Size=50` — the instance's real `max_connections` is 151 (resized 2026-09-06 from a 75-connection tier; see `docs/infra/load-test-baseline-2026-09-03.md`'s third follow-up), shared with staging. Preserve this parameter when rotating the password; don't just replace the whole string with a bare DigitalOcean-provided connection string, which won't have it. |
| Staging DB connection string | `STAGING_DB_CONNECTION_STRING` | Same DigitalOcean cluster, staging's own user/database | Same handling as the production connection string above. **Added 2026-09-05, updated 2026-09-06**: also carries `Maximum Pool Size=25` — deliberately small relative to production, on the same shared 151-connection instance, so staging can never meaningfully compete with production for connections. Preserve this parameter when rotating. |
| Cloudflare API token (DNS-01 solver) | `CLOUDFLARE_API_TOKEN` | Cloudflare Dashboard → API Tokens | Used by `cert-manager`'s `letsencrypt-prod-dns01` ClusterIssuer, lives in the `cert-manager` namespace (not `tattooos`) — see `k8s/base/cluster-issuer.yaml`. Rotating does not require reissuing existing certs. |
| Staging R2 access key | `STAGING_R2_ACCESS_KEY_ID`, `STAGING_R2_SECRET_ACCESS_KEY` | Cloudflare Dashboard → R2 → Manage API tokens | Same handling as the production R2 row above, separate bucket/token. Since 14 Nov 2026: token `tattooos-staging-app`, Object Read & Write on `pena-e-arte-staging` and `pena-e-arte-staging-private`. |
| Social-verification credentials | `FACEBOOK_APP_ID`/`FACEBOOK_APP_SECRET`/`FACEBOOK_REDIRECT_URI`, `X_CLIENT_ID`/`X_CLIENT_SECRET`/`X_BEARER_TOKEN`/`X_REDIRECT_URI`, `YOUTUBE_CLIENT_ID`/`YOUTUBE_CLIENT_SECRET`/`YOUTUBE_API_KEY`/`YOUTUBE_REDIRECT_URI`, `TIKTOK_CLIENT_KEY`/`TIKTOK_CLIENT_SECRET`/`TIKTOK_REDIRECT_URI` | Each platform's own developer console | All config-gated — the app degrades gracefully if any of these are unset. Not previously listed in this runbook at all (drift found 2026-09-05). |
| Social OAuth state signing key | `SOCIAL_STATE_SIGNING_KEY` | Self-generated | Signs the OAuth `state` parameter across all social-connect flows above; rotating invalidates any in-flight OAuth redirect (users just retry). Not previously listed (drift found 2026-09-05). |
| Google / Apple sign-in client IDs | `VITE_GOOGLE_CLIENT_ID`, `VITE_APPLE_CLIENT_ID` | Google Cloud Console / Apple Developer | Public client identifiers, not secret, but listed here since they're part of the same `tattooos-api-secrets` bundle and breakage here looks identical to a secret-rotation incident. Not previously listed (drift found 2026-09-05). |
| Forwarded-headers trusted proxy CIDR | `FORWARDED_HEADERS_TRUSTED_PROXY_CIDR` | Self-known value (`10.42.0.0/16`, the K3s pod CIDR) | Not a secret, but a wrong value here silently breaks client-IP resolution (GeoIP, rate limiting) across the whole app — listed for that reason. Not previously listed (drift found 2026-09-05). |
| Vault address | `VAULT_ADDR` | Self-known value (in-cluster Service DNS) | Not a secret, kept alongside `VAULT_TOKEN` above for consistency — same reasoning as the CIDR row. Not previously listed (drift found 2026-09-05). |
| Private bucket name | None: `CloudflareR2__PrivateBucketName` is a plain line in each overlay's `api-config-patch.yaml` | The overlay itself | **Added 2026-12-14** (RUN10). Configuration, not a secret: never in Vault or GitHub secrets. The bucket has no public address and is reached with the same R2 token as the public one, so a rotated token must cover **both** buckets. Without the name, saving a private file fails loudly; nothing falls back to the public bucket. |
| R2 backup bucket name | `R2_BACKUP_BUCKET_NAME` | Cloudflare Dashboard → R2 → bucket name (not a credential itself) | **Added 2026-09-05** alongside `R2ExportJob` — production-only, deliberately unset on staging. Not secret, but the bucket must actually exist before this is set to a real value, or the job just no-ops (harmless, logged as a warning, not an error). |
| R2 backup token | `R2_BACKUP_ACCESS_KEY_ID`, `R2_BACKUP_SECRET_ACCESS_KEY` | Cloudflare Dashboard → R2 → Manage API tokens → token named `pena-e-arte-prod-backup` | **Added 2026-09-05.** Deliberately a SEPARATE Account API token from the primary R2 credentials above, scoped to "Object Read & Write" on ONLY the `pena-e-arte-prod-backup` bucket — not the primary bucket. This is why `R2ExportService` downloads via the primary client and uploads via this one instead of using R2's server-side `CopyObject` (which would need one credential with access to both buckets). Rotate the same way as the primary R2 token; if the new token loses access to the backup bucket, `R2ExportJob` fails loudly (a total-failure run throws deliberately), caught by the Hangfire-failure-rate alert in `docs/infra/alerting-runbook.md` — not silent. |
| MaxMind GeoIP account/license key | `MAXMIND_ACCOUNT_ID`, `MAXMIND_LICENSE_KEY` | MaxMind Account Portal → My License Keys → Generate new key | **Added 2026-09-06** alongside the K8s `.mmdb` population CronJob (production only — see `docs/claude/architecture.md`'s "K8s `.mmdb` population" entry). Only the `tattooos-geoip-update` CronJob's own container reads these (via `GeoIpUpdate__AccountId`/`GeoIpUpdate__LicenseKey` in the same `tattooos-api-secrets` Secret) — the API container itself never reads a MaxMind credential, only the resulting `.mmdb` file path. Rotating is low-risk: generate the new key, update the GitHub secret, no redeploy needed (the CronJob picks up the current Secret value on its next scheduled run), then revoke the old key once one successful run with the new key is confirmed (`kubectl get jobs -n tattooos | grep tattooos-geoip-update` / check the CronJob's most recent Job status). |
| POK Subscriptions merchant id | `POK_SUBSCRIPTIONS_ACTIVE_MERCHANT_ID` (production only) | POK Business dashboard (the `/merchants/{id}/` part of its request URLs) or KeePass | **Added 2026-12-03** (W1 S2). Not a secret, but never written in the repo, handoffs or logs (public repo; named by its 8-character prefix elsewhere). CD writes it into `tattooos-api-secrets` as `PokSubscriptions__ActiveMerchantId`. It changes only if platform billing moves to another POK business, which needs the 15 plans provisioned there first. The platform key itself is in Vault (`secret/platform/pok-merchants/{merchantId}`), not GitHub. |

## Write-only secrets (rule since 14 Nov 2026)

Step 2 of the general procedure assumes you can keep the old value to fall back on. For a **write-only** secret you
often can't: a GitHub Actions secret cannot be read back, and the only other copy (the cluster Secret) is reachable
only through a firewall change and by printing a production secret on screen — both worse risks than the one they
protect against. So for write-only secrets, "record the current value" is replaced by:

1. **Prove the new credential before writing it anywhere the app reads.** Exercise it against every resource it
   must reach (for R2: write, read back and compare, delete, in each bucket). Only then write it. The R2 helper
   (`claude-shared/r2-token-swap/r2-token-check.ps1`, kept outside the repo) refuses to set the GitHub secret unless
   that check passed, so a bad paste can't reach the cluster.
2. **Make create-new the undo path.** Create a new credential beside the old one instead of editing or rolling the
   old one, swap it in, verify, and only then delete the old one. Until the delete, putting the old pair back is
   possible only if you saved it; after the delete, the undo is "create another one".
3. **Staging first, all the way through,** including deleting the old staging credential, before production.

**R2 edit vs rotate is an inference, not a tested fact.** Cloudflare's docs say R2's S3 credentials derive from the
token id and a hash of the token value, and list *Roll* as the separate action that changes the value. They have no
sentence saying that editing a token's bucket scope keeps its value. The 14 Nov swap used create-new precisely so it
never depended on that, which means nobody has tested it. Treat "editing scope keeps the value" as unproven until
someone tries it on a staging token.

Record of the first use: `claude-shared/r2-token-swap/README.md` (steps, times, key-id and secret fingerprints only).

## After any rotation

- Confirm no real value landed in git: `git log -p -S '<fragment>'` should return nothing, and
  the pre-commit hook would have blocked a staged secret anyway (`.githooks/pre-commit`).
- If a secret was ever exposed, treat it as compromised: rotate immediately and audit access logs
  at the provider.
