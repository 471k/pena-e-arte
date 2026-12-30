# AGENTS.md — Tattoo Studio SaaS

> Primary reference for Codex: the mirror of `CLAUDE.md`. The rules and the "never do" list below are the
> same as there; when the two differ, `CLAUDE.md` is right and this file needs fixing. Read this first, then
> load the relevant file from `docs/claude/` for the layer you are working on (one set of per-layer files
> serves every agent; there is no `docs/Codex/` folder).

---

## What This Project Is

Multi-tenant SaaS for tattoo studios. Each studio is a tenant. Four roles:
`client` `artist` `owner` `admin` (platform admin, cross-tenant).

**Core features:** appointment booking + deposits, digital consent forms,
design approval workflow, client profiles + body map, payments + session
splits, automated notifications.

---

## Detailed Instructions

| Working on | Read this file |
|---|---|
| Backend / API | `docs/claude/backend.md` |
| Frontend / React | `docs/claude/frontend.md` |
| Database / EF Core | `docs/claude/database.md` |
| Architecture patterns | `docs/claude/architecture.md` |
| Coding conventions | `docs/claude/conventions.md` |
| Anything with POK or subscription billing | `docs/claude/pok-shared-merchant.md` |

---

## Tech Stack (Quick Reference)

```
Frontend      React 19 · Vite · TypeScript · React Router v7
              Redux Toolkit · RTK Query · Tailwind · shadcn/ui
              @microsoft/signalr · React Hook Form

Backend       ASP.NET Core 10 · C# · Minimal API
              MediatR · FluentValidation · ASP.NET Core Identity
              JWT · Policy-based RBAC · SignalR
              Serilog · OpenTelemetry

Data          MySQL 8.4 · EF Core 9 (Pomelo 9; EF Core 10 waits for a Pomelo build) · Redis

Services      POK (card payments; the only payment provider for studios' clients)
              Stripe.net (subscription billing code, being replaced by POK)
              Resend · Twilio · Hangfire · Cloudflare R2

Infra         Docker · K3s · Traefik · GitHub Actions
              Cloudflare · Hetzner (K3s) · DigitalOcean (managed MySQL) · Vault
              Grafana · Prometheus · Loki · Tempo
```

---

## Project Structure

```
/
├── AGENTS.md
├── docs/
│   └── claude/                      ← per-layer instruction files (shared by every agent)
│       ├── backend.md
│       ├── frontend.md
│       ├── database.md
│       ├── architecture.md
│       ├── conventions.md
│       └── self-promotion-prompts.md ← feature prompts (SP-01 through SP-08)
├── Pena_e_Arte.API/                  ← ASP.NET Core entry point
├── Pena_e_Arte.Application/          ← MediatR handlers, DTOs, validators
├── Pena_e_Arte.Domain/               ← Entities, enums, interfaces
├── Pena_e_Arte.Infrastructure/       ← EF Core, external services, SignalR
├── Pena_e_Arte.Contracts/            ← Shared request/response models
├── frontend/                         ← React + Vite app
│   └── src/
│       ├── app/                      ← store, router
│       ├── features/                 ← feature slices (appointments, clients…)
│       ├── shared/                   ← reusable components, hooks, utils
│       └── layouts/                  ← role-based layout components
└── tests/
    ├── Pena_e_Arte.UnitTests/
    └── Pena_e_Arte.IntegrationTests/
```

---

## Non-Negotiable Rules (Apply Everywhere)

1. **Tenant isolation is mandatory.** Every DB query touching tenant data must
   go through EF Core global query filters. Never query without tenant scope
   unless the role is `admin`.

2. **RBAC at the endpoint.** Every endpoint must have `.RequireAuthorization()`
   with the correct policy. No unprotected endpoints except `/auth`, `/health`, and
   the documented, individually-justified rows in `docs/claude/architecture.md`'s
   "AllowAnonymous Exceptions" table (e.g. public read-only pages, signed-token
   links, provider webhooks). A new `AllowAnonymous` endpoint is not allowed unless
   it is added to that table with its specific mitigation in the same change.

3. **Never log PII.** Logs must include `tenant_id`, `user_id`, `request_id`.
   Never include names, emails, phone numbers, or card data.

4. **Secrets never in source.** All secrets via environment variables or Vault.
   No hardcoded connection strings, API keys, or tokens anywhere.

5. **Structured logs only.** Use Serilog. No `Console.WriteLine`, no
   `console.log` in production paths.

6. **Match current industry standards — for every tenant/role.** Every feature or
   change, backend and frontend alike, must reflect the current standard for this
   product category: vertical booking/scheduling SaaS (Vagaro, Fresha, Boulevard,
   Mindbody, Zenoti, GlossGenius-tier UX and architecture) plus general B2B SaaS
   platform-admin standards for the admin role (org/tenant management, billing,
   audit logs, support tooling). This applies to backend architecture/structure/
   conventions and to frontend UI/UX equally, and must hold for every tenant this
   touches — client, artist, owner, and admin — not just the role the feature was
   built for. See `docs/claude/architecture.md`'s "Industry-Standard Benchmark" note
   for the concrete comparison set and how to verify against it.

7. **Keep Help in sync — every time.** Every feature added or changed must update,
   in the same change: the in-app Help Menu content
   (`frontend/src/features/help/helpContent.ts`), the standalone user manual
   (`frontend/public/user-manual/index.html`), and any onboarding-tour step it
   affects (`frontend/src/features/help/tours/*.ts`). A feature is not done until
   Help describes it correctly. See `docs/claude/architecture.md`'s "In-App Help
   Menu" section for why these three surfaces exist and must stay aligned.

---

## Shared POK Merchant: Coordinate With Vetaura

TattooOS and Vetaura, another product of the same owner, bill through one POK merchant account. They must stay
independent: own API key, own plans, own events, own deployments. Before and after any work on POK, subscription
billing, reconciliation, webhooks, merchant configuration or payment infrastructure:

1. Read `docs/claude/pok-shared-merchant.md` and Vetaura's latest verification and launch-review documents. Where they
   are kept is in the private `claude-shared/handoffs/pok-cross-product-sync.md`. They are read-only.
2. Check the current branch, the working tree and the state of PR #791 yourself. A recorded result, whoever wrote it,
   says nothing about today's code or what is deployed.
3. Look for overlapping work first, so nothing is built twice or against each other.
4. Store and process only events of our own plans. Never change, archive or delete another product's plan, and never
   change the shared retry policy for it. Client payments to studios (Flow A) aren't part of this.
5. Record what changed, how it was checked, what is open and what it means for the other product in
   `docs/claude/pok-shared-merchant.md`. No key and no full POK id, anywhere.
6. Provisioning plans, real payments, merging and deploying each need the owner's go.

---

## Common Commands

```bash
# Backend
dotnet build
dotnet test
dotnet ef migrations add <Name> --project Pena_e_Arte.Infrastructure
dotnet ef database update --project Pena_e_Arte.Infrastructure
dotnet run --project Pena_e_Arte.API

# Frontend
pnpm install
pnpm dev
pnpm build
pnpm test
pnpm lint

# Docker
docker compose up -d
docker compose down
```

---

## What Codex Should Never Do

- Add a new ORM or data access library (EF Core is the only one)
- Bypass global query filters without explicit `admin` role check
- Store state in-memory that should be in Redis (sessions, slots, rate limits)
- Create a REST endpoint without a corresponding FluentValidation validator
- Skip writing a test for business logic in the Application layer
- Use `var` for non-obvious types in C# — be explicit
- Use `any` in TypeScript — always type explicitly
- Ship a user-facing feature/change without updating `helpContent.ts`, the
  standalone manual, and any affected onboarding-tour step in the same change
- Introduce a backend pattern or a frontend UI/UX pattern that falls behind the
  current standard for this SaaS category without flagging the gap explicitly
  (silently shipping a substandard pattern is worse than flagging it and moving on)
