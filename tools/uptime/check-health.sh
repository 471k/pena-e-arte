#!/usr/bin/env bash
# TD11 (10 Dec 2026): the outside watcher's check, run by .github/workflows/uptime.yml every 15 minutes.
#
# GETs <url> (production's /health). Anything but HTTP 200 with the body "Healthy", or no answer within 20 s, is a
# failure. Two failures in a row open ONE issue labelled prod-alert ("Production /health: <status>"), so GitHub
# emails the repo's watchers; while it stays open, a changed status adds one comment (an unchanged one adds nothing,
# so a long outage is not an email every 15 minutes). The first Healthy answer after that closes the issue with the time.
#
# The previous run's result is read from, and this run's written to, <state-file> (the workflow carries it from run
# to run in the Actions cache). A missing file counts as "healthy last time".
#
# DRY_RUN=1: does everything except create, comment on or close issues (it may still list them), and says what it
# would have done. The workflow dry-runs this against staging on every run and on every PR that changes it.
#
# Needs: curl, gh (with GH_TOKEN; issues: write unless DRY_RUN), GITHUB_REPOSITORY=<owner>/<repo>. No secrets.
# The body is never echoed into an issue: only the status code and one of the three health words.
#
# Usage: check-health.sh <url> <state-file>
set -uo pipefail

url="${1:?usage: check-health.sh <url> <state-file>}"
state_file="${2:?usage: check-health.sh <url> <state-file>}"
dry_run="${DRY_RUN:-0}"
repo="${GITHUB_REPOSITORY:?GITHUB_REPOSITORY must be <owner>/<repo>}"
label="prod-alert"
now=$(TZ=Europe/Paris date '+%d %b %Y %H:%M %Z')

# --- 1. The check -------------------------------------------------------------------------------------------------
body_file=$(mktemp)
trap 'rm -f "$body_file"' EXIT
code=$(curl -sS -o "$body_file" -w '%{http_code}' --max-time 20 -H 'Cache-Control: no-cache' "$url" 2>/dev/null)
curl_exit=$?
body=$(tr -d '\r\n' <"$body_file" | head -c 40)

if [ "$curl_exit" -eq 28 ]; then
  status="no answer within 20 s"
elif [ "$curl_exit" -ne 0 ]; then
  status="no answer (curl exit $curl_exit)"
else
  case "$body" in
    Healthy | Degraded | Unhealthy) status="HTTP $code $body" ;;
    *) status="HTTP $code, not a health answer" ;;
  esac
fi

healthy=0
[ "$status" = "HTTP 200 Healthy" ] && healthy=1

previous="ok"
previous_status=""
if [ -s "$state_file" ]; then
  read -r previous previous_status <"$state_file" || true
fi
mkdir -p "$(dirname "$state_file")"
if [ "$healthy" = 1 ]; then echo "ok" >"$state_file"; else echo "fail $status" >"$state_file"; fi

echo "Checked $url at $now: $status (previous run: $previous${previous_status:+, $previous_status})"

# --- 2. The issue -------------------------------------------------------------------------------------------------
act() { # act <description> <command...>: runs the command, or only describes it in a dry run
  local what="$1"; shift
  if [ "$dry_run" = 1 ]; then echo "DRY RUN: would $what"; return 0; fi
  echo "$what"
  "$@"
}

open_issue=$(gh issue list --repo "$repo" --label "$label" --state open --limit 1 --json number --jq '.[0].number // empty') || {
  echo "::error::could not list $label issues (gh failed)"; exit 1; }

if [ "$healthy" = 1 ]; then
  if [ -n "$open_issue" ]; then
    act "close #$open_issue (recovered)" \
      gh issue close "$open_issue" --repo "$repo" --comment "Recovered at $now: $url answers HTTP 200 Healthy." || exit 1
  else
    echo "Healthy; no open $label issue."
  fi
  exit 0
fi

if [ "$previous" != "fail" ]; then
  echo "First failure; an issue opens if the next run fails too."
  exit 0
fi

if [ -n "$open_issue" ]; then
  if [ "$status" = "$previous_status" ]; then
    echo "Still failing with the same status; #$open_issue is already open, nothing to add."
  else
    act "comment on #$open_issue (status changed)" \
      gh issue comment "$open_issue" --repo "$repo" --body "Still failing at $now, now: **$status** (was: $previous_status)." || exit 1
  fi
  exit 0
fi

issue_body=$(cat <<BODY
Production \`/health\` failed twice in a row (checks 15 minutes apart). Last check: $now, **$status**.

What the status means:
- **HTTP 200 Degraded**: the API runs, but **Vault is sealed or unreachable** (every POK card payment fails with 503) or the API lost Redis. Check Vault first: \`kubectl exec -n tattooos tattooos-vault-0 -- vault status\`, then [docs/infra/vault-self-hosted-runbook.md](https://github.com/$repo/blob/main/docs/infra/vault-self-hosted-runbook.md) "When the Vault sealed or unreachable alert fires".
- **HTTP 503 Unhealthy**: the API can't reach its database (or Redis threw). See [docs/infra/alerting-runbook.md](https://github.com/$repo/blob/main/docs/infra/alerting-runbook.md).
- **HTTP 502 / 504, no answer**: the API pods, the cluster, the node or Cloudflare are down. Check \`kubectl get pods -n tattooos\` and the Hetzner console.
- **HTTP 200, not a health answer**: \`/health\` reached the frontend's page instead of the API (an nginx routing change?).

This issue closes by itself on the first Healthy check. Opened by [.github/workflows/uptime.yml](https://github.com/$repo/blob/main/.github/workflows/uptime.yml); its limits (GitHub can run schedules late or skip them, and stops them after 60 days without repo activity) are in that file's header.
BODY
)

if [ "$dry_run" != 1 ]; then
  gh label create "$label" --repo "$repo" --color B60205 \
    --description "Opened by uptime.yml: production /health failing" >/dev/null 2>&1 || true
fi
act "open an issue: Production /health: $status" \
  gh issue create --repo "$repo" --label "$label" --title "Production /health: $status" --body "$issue_body" || exit 1
