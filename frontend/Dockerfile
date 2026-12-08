# syntax=docker/dockerfile:1

FROM node:24-alpine AS build
WORKDIR /src

RUN corepack enable && corepack prepare pnpm@11.5.1 --activate

COPY frontend/package.json frontend/pnpm-lock.yaml frontend/pnpm-workspace.yaml ./
RUN pnpm install --frozen-lockfile

COPY frontend/ ./

ARG VITE_STRIPE_PUBLISHABLE_KEY
ARG VITE_CONTACT_EMAIL
ARG VITE_GOOGLE_CLIENT_ID
ARG VITE_APPLE_CLIENT_ID
ARG VITE_PUBLIC_URL
# The commit this image is built from (cd.yml passes it). vite.config.ts's appVersionPlugin bakes it into the
# bundle and writes it to /version.json; an open tab compares the two to know a newer version is live (REL1).
# Empty (docker compose, a local build) switches that check off: no file is written. Declared last, right
# before the build, so a new commit re-runs only this step.
ARG APP_COMMIT_SHA=""
RUN pnpm build

FROM nginxinc/nginx-unprivileged:1.27-alpine AS runtime

ENV BACKEND_HOST=api \
    BACKEND_PORT=8080 \
    IS_STAGING=""

COPY frontend/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /src/dist /usr/share/nginx/html

EXPOSE 8080

# 127.0.0.1, not localhost: in this image localhost resolves to ::1 first, but nginx listens on
# IPv4 only (nginx.conf.template "listen 8080;"), so the check failed and Docker showed the
# container "unhealthy" while it served fine (G-9). The k8s probes hit the pod IP and are unaffected.
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD wget -q --spider http://127.0.0.1:8080/ || exit 1
