# syntax=docker/dockerfile:1

# OLD-BUILD-FILES (21 Dec 2026): the previous build's image, whose page files this one carries forward (see the merge
# step below). cd.yml points this stage at the image that is live now (scripts/find-previous-image.sh) with a named build context
# (`build-contexts: previous=docker-image://…`), which replaces it. Everywhere else (docker compose, a local build,
# ci.yml's docker-build) it stays this empty stage, and the image holds only its own build's files.
FROM scratch AS previous

FROM node:24-alpine AS build
WORKDIR /src

RUN corepack enable && corepack prepare pnpm@11.5.1 --activate

COPY frontend/package.json frontend/pnpm-lock.yaml frontend/pnpm-workspace.yaml ./
RUN pnpm install --frozen-lockfile

COPY frontend/ ./

ARG VITE_CONTACT_EMAIL
ARG VITE_GOOGLE_CLIENT_ID
ARG VITE_APPLE_CLIENT_ID
ARG VITE_PUBLIC_URL
# META-PIXEL: Meta's pixel id, in the production image only. Empty = no ad cookies, no script, the plain cookie notice.
ARG VITE_META_PIXEL_ID=""
# The commit this image is built from (cd.yml passes it). vite.config.ts's appVersionPlugin bakes it into the
# bundle and writes it to /version.json; an open tab compares the two to know a newer version is live (REL1).
# Empty (docker compose, a local build) switches that check off: no file is written. Declared last, right
# before the build, so a new commit re-runs only this step.
ARG APP_COMMIT_SHA=""
RUN pnpm build

# OLD-BUILD-FILES: add the previous builds' assets/ files (the last three builds in all), so a tab opened before a
# deploy still finds the page code it asks for. Never fails the build: no previous image means no old files.
# A bind mount, not COPY --from: the empty stage has no /usr/share/nginx to copy.
RUN --mount=type=bind,from=previous,target=/previous \
    node scripts/merge-previous-assets.ts dist /previous/usr/share/nginx /src/asset-history.json "$APP_COMMIT_SHA"

FROM nginxinc/nginx-unprivileged:1.27-alpine AS runtime

ENV BACKEND_HOST=api \
    BACKEND_PORT=8080 \
    IS_STAGING=""

COPY frontend/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /src/dist /usr/share/nginx/html
# Which build each file in assets/ belongs to, newest last (merge-previous-assets.ts). Outside the served folder.
COPY --from=build /src/asset-history.json /usr/share/nginx/asset-history.json

EXPOSE 8080

# 127.0.0.1, not localhost: in this image localhost resolves to ::1 first, but nginx listens on
# IPv4 only (nginx.conf.template "listen 8080;"), so the check failed and Docker showed the
# container "unhealthy" while it served fine (G-9). The k8s probes hit the pod IP and are unaffected.
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD wget -q --spider http://127.0.0.1:8080/ || exit 1
