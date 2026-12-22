#!/usr/bin/env bash
# OLD-BUILD-FILES-CHAIN (22 Dec 2026). Which frontend image do the browsers that are open right now have their page files
# from? cd.yml's two frontend build jobs run this before the build and mount the answer as the Dockerfile's `previous`
# stage, so merge-previous-assets.ts can carry that image's old files forward.
#
#   1. live      the commit the site's own /version.json names, if its image exists. What browsers really have, also
#                after a rollback by hand, a failed rollout, or merges whose build was red, cancelled or never deployed.
#   2. ancestor  the newest first-parent ancestor (up to 20 back) of the commit being built that has an image.
#   3. none      the build goes on with its own files only, with a warning.
#
# It never stops a build: it always exits 0, and cd.yml runs it with continue-on-error too. The site's answer is data:
# only 40 hex digits are ever read from it.
#
# Environment: VERSION_URL (https://…/version.json), TAG_PREFIX ("" or "staging-"), BUILD_SHA (the commit being built).
# Writes to $GITHUB_OUTPUT: context (the named build context) and source ("live 1234abcd", "ancestor 3 back (1234abcd)").
set -u

IMAGE="ghcr.io/471k/tattooos-frontend"
MAX_BACK=20
tag_prefix="${TAG_PREFIX:-}"

has_image() { docker buildx imagetools inspect "${IMAGE}:${tag_prefix}$1" > /dev/null 2>&1; }

found() { # commit, source
  {
    echo "context=previous=docker-image://${IMAGE}:${tag_prefix}$1"
    echo "source=$2"
  } >> "${GITHUB_OUTPUT:-/dev/stdout}"
  echo "Previous image: $2"
  exit 0
}

# ── 1. The build the site serves now ──
if ! answer="$(curl -fsS --max-time 10 --retry 2 "${VERSION_URL:-}" 2> /dev/null | head -c 4096 | tr -d '\0')" || [ -z "$answer" ]; then
  why_not_live="${VERSION_URL:-no address} can't be read"
elif ! [[ "$answer" =~ \"commit\"[[:space:]]*:[[:space:]]*\"([0-9a-f]{40})\" ]]; then
  why_not_live="${VERSION_URL} names no commit"
elif has_image "${BASH_REMATCH[1]}"; then
  again=""
  [ "${BASH_REMATCH[1]}" = "${BUILD_SHA:-}" ] && again=", this same commit built again"
  found "${BASH_REMATCH[1]}" "live ${BASH_REMATCH[1]:0:8}${again}"
else
  why_not_live="the live build ${BASH_REMATCH[1]:0:8} has no image"
fi
echo "Not the live build: ${why_not_live}. Looking for an ancestor's image."

# ── 2. The newest ancestor with an image ──
back=0
while read -r ancestor; do
  back=$((back + 1))
  has_image "$ancestor" && found "$ancestor" "ancestor ${back} back (${ancestor:0:8}); ${why_not_live}"
done < <(git rev-list --first-parent --max-count="$MAX_BACK" "${BUILD_SHA:-HEAD}^1" 2> /dev/null)

# ── 3. None ──
reason="${why_not_live}; none of the ${back} ancestors read has one"
echo "::warning::No previous image (${reason}): building without old files"
echo "Previous image: none (${reason}). Building without old files." >> "${GITHUB_STEP_SUMMARY:-/dev/stdout}"
exit 0
