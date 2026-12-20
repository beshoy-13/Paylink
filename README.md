<div align="center">

# ⚡ PayLink

**A bill payment and wallet settlement platform built as a hexagonal modular monolith on .NET 10**

![.NET 10](https://img.shields.io/badge/.NET-10.0%20LTS-512BD4?style=flat-square&logo=dotnet)
![Architecture](https://img.shields.io/badge/Architecture-Hexagonal%20Modular%20Monolith-cyan?style=flat-square)
![PostgreSQL](https://img.shields.io/badge/Database-PostgreSQL%2017-4169E1?style=flat-square&logo=postgresql&logoColor=white)
![RabbitMQ](https://img.shields.io/badge/Broker-RabbitMQ%20%2B%20MassTransit-FF6600?style=flat-square&logo=rabbitmq&logoColor=white)
![Docker](https://img.shields.io/badge/Container-Docker%20Compose-2496ED?style=flat-square&logo=docker&logoColor=white)
![CI](https://img.shields.io/badge/CI%2FCD-GitHub%20Actions-2088FF?style=flat-square&logo=githubactions&logoColor=white)

</div>

---

## Table of contents

- [What PayLink does](#what-paylink-does)
- [Tech stack](#tech-stack)
- [Quick start](#quick-start)
- [Architecture](#architecture)
- [Modules](#modules)
- [Design patterns](#design-patterns)
- [Billers and mocks](#billers-and-mocks)
- [Authentication](#authentication)
- [Configuration](#configuration)
- [Testing](#testing)
- [CI/CD, deployment and rollback](#cicd-deployment-and-rollback)
- [Non-functional targets](#non-functional-targets)
- [Known limitations](#known-limitations)
- [Repository structure](#repository-structure)
- [Documentation index](#documentation-index)

---

## What PayLink does

A customer has a wallet. They top it up, then pay bills (electricity, water, mobile top-up) through external billers. PayLink has to guarantee three things even when billers are slow, down or retried:

1. **No double charge.** A repeated request never charges twice.
2. **No negative balance.** Concurrent payments cannot overspend a wallet.
3. **No wrong refund.** A biller timeout never releases money, because the biller may have processed the payment.

---

## Tech stack

| Area | Choice |
|---|---|
| Runtime and framework | C# on .NET 10 (LTS), ASP.NET Core Web API |
| Architecture | Hexagonal (ports and adapters) modular monolith |
| Database and ORM | PostgreSQL 17, Entity Framework Core (code-first migrations) |
| Money | Exact `decimal` stored as `decimal(18,2)`, balances computed from the ledger |
| Messaging | RabbitMQ with MassTransit and a transactional EF Core outbox |
| Authentication | Self-issued JWT bearer tokens, PBKDF2 password hashing |
| API documentation | OpenAPI and Swagger UI (Development only) |
| Testing | xUnit, FluentAssertions, NSubstitute and Moq, Testcontainers, Coverlet |
| Code quality | `dotnet format`, Roslyn analyzers, nullable reference types |
| Delivery | Multi-stage Dockerfile, Docker Compose, GitHub Actions |

---

## Quick start

**Prerequisites:** Docker with Compose, and the .NET 10 SDK only if you want to run tests or the API outside Docker.

```bash
git clone https://github.com/beshoy-13/Paylink.git
cd Paylink
cp .env.example .env
docker compose up --build
```

Migrations are applied automatically when the API starts, and the first administrator is created from `ADMIN_EMAIL` and `ADMIN_PASSWORD` if no admin exists yet.

Check that it is running:

```bash
curl http://localhost:8080/health
```

Swagger UI is available at `http://localhost:8080/swagger` when `ASPNETCORE_ENVIRONMENT` is `Development` (the Compose default for local use).

Log in as the seeded admin:

```bash
curl -X POST http://localhost:8080/api/v1/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"admin@example.com","password":"change_me_to_a_strong_password"}'
```

Use the returned `accessToken` as `Authorization: Bearer <token>` on protected endpoints.

### Local ports

| Service | URL |
|---|---|
| API | `http://localhost:8080` |
| PostgreSQL | `localhost:5433` |
| RabbitMQ | `localhost:5672`, management UI `http://localhost:15672` |
| ElectroCo mock | `http://localhost:5101` |
| AquaCo mock | `http://localhost:5102` |
| TopUpNet mock | `http://localhost:5103` |

### Running the API outside Docker

Start only the dependencies, then run the API from your IDE or CLI. `appsettings.json` already points at `localhost:5433` and the mock ports.

```bash
docker compose up -d db rabbitmq electroco aquaco topupnet
dotnet run --project src/PayLink.Api
```

To apply migrations manually instead of on startup:

```bash
dotnet ef database update \
  --project src/PayLink.Infrastructure/PayLink.Infrastructure.csproj \
  --startup-project src/PayLink.Api/PayLink.Api.csproj
```

Set `Database__MigrateOnStartup=false` to disable automatic migration.

---

## Architecture

PayLink is **one deployable application divided into business modules** (modular monolith), where **business rules depend on interfaces they own, not on frameworks** (hexagonal).

```
                        ┌──────────────────────────────┐
   HTTP ───────────────▶│  PayLink.Api (host, DI only) │
                        └──────────────┬───────────────┘
                                       │
     ┌─────────┬─────────┬─────────────┼─────────┬────────────┬────────────────┐
     ▼         ▼         ▼             ▼         ▼            ▼                ▼
 Accounts  Payments   Catalog   BillerIntegration  Fees     Fraud    Notifications / Reconciliation
     │         │         │             │         │            │                │
     └─────────┴─────────┴──── ports (interfaces) and events ─┴────────────────┘
                                       │
                        ┌──────────────▼───────────────┐
                        │ PayLink.Infrastructure       │
                        │ EF Core · PostgreSQL ·       │
                        │ MassTransit · hosted services│
                        └──────────────────────────────┘
```

Key decisions:

- **Modular monolith over microservices.** The central workflow (hold funds, call biller, settle) would become a distributed transaction if split. Strong module boundaries keep extraction possible later.
- **Hexagonal dependency rule.** Domain projects never reference EF Core, Npgsql or MassTransit, so business rules are unit-testable without a database or broker.
- **Ledger-first money.** Available and held balances are computed from ledger entries and holds, never stored as a balance column.
- **Strict payment state machine.** Nine allowed transitions. `Completed`, `Rejected` and `Refunded` are final, and `Unknown` can never go directly to `Refunded`.

```
Initiated ─▶ FundsHeld ─▶ SentToBiller ─▶ Completed
    │                          │
    ▼                          ├─▶ Failed ─▶ Refunded
 Rejected                      └─▶ Unknown ─▶ Completed | Failed
```

- **Idempotency.** Requests are fingerprinted. A unique `(AccountId, Key)` database key plus an atomic claim written in the same transaction as the payment prevents double charges across processes. Conflicting replays return HTTP 409.
- **Transactional outbox.** Payment events are written in the same transaction as the payment change and delivered to RabbitMQ afterwards, so a slow SMS provider can never fail a payment.
- **Unknown handling.** A biller timeout leaves the payment `Unknown` with the hold kept. A recovery worker re-queries the biller after 1, 5 and 15 minutes.

Full reasoning is in the [ADRs](docs/adr/).

---

## Modules

| Module | Responsibility |
|---|---|
| `PayLink.Api` | ASP.NET Core host: controllers, authentication, exception handling, OpenAPI. No business logic |
| `PayLink.SharedKernel` | `Money`, `Result`, audit contracts, `ICurrentActor`, integration event contracts |
| `PayLink.Accounts` | Users, password hashing, wallets, ledger entries, holds, top-ups |
| `PayLink.Catalog` | Billers, services, limits and required input fields (configuration-backed) |
| `PayLink.Payments` | Orchestrator, payment state machine, idempotency, recovery of `Unknown` payments |
| `PayLink.BillerIntegration` | Adapters and factory for external billers, duplicate-safe callback handling |
| `PayLink.Fees` | Fee strategies and agent commission rules |
| `PayLink.Fraud` | Rule chain: account status, amount limits, daily limit, temporary block, velocity |
| `PayLink.Notifications` | SMS and push delivery, persisted retries, per-payment deduplication |
| `PayLink.Reconciliation` | Settlement CSV parsing, discrepancy reporting, resolving `Unknown` payments |
| `PayLink.Infrastructure` | EF Core, PostgreSQL, repositories, MassTransit, hosted services, migrations |

---

## Design patterns

| Pattern | Where | Why |
|---|---|---|
| State | Payment lifecycle in `PayLink.Payments` | Illegal transitions are impossible |
| Chain of Responsibility | Fraud rules in `PayLink.Fraud` | Rules are independent and any rule can stop the chain |
| Adapter | One adapter per biller | Hides each biller's protocol behind `IBillerAdapter` |
| Factory | `BillerAdapterFactory` | Payments only knows a biller code |
| Strategy | Fixed, percentage, tiered and promotion fees | Fee rules change without touching payments |
| Observer | Payment events consumed by notification consumers | Payments does not know who listens |
| Command | `DeliverNotificationCommand` and retries | Delivery can be retried and deduplicated |

Per-pattern write-ups are in [`docs/patterns`](docs/patterns/).

---

## Billers and mocks

Each biller speaks a different protocol. Adapters convert them into one contract and one set of statuses: `Succeeded`, `Refused`, `Accepted`, `Unknown`, `NotFound`.

| Biller | Service | Protocol | Notes |
|---|---|---|---|
| ElectroCo | `ELECTRICITY` | REST and JSON (v2 contract) | Field `meterNumber` |
| AquaCo | `WATER` | SOAP-style XML | Field `customerNumber`, configurable delay and failure in the mock |
| TopUpNet | `MOBILE_TOPUP` | REST plus asynchronous callback | Field `phoneNumber`, callback at `POST /api/v1/callbacks/topupnet` |

**Golden rule:** a timeout, server error or unreadable response always maps to `Unknown`, never `Refused`. A refusal releases the hold, so a slow biller must never cause a wrong refund.

Adding a biller means one new adapter, one registration line and configuration. Nothing outside `PayLink.BillerIntegration` changes. This is proven by `NewBillerIntegrationTests` and the [ElectroCo v2 change report](docs/electroco-v2-change-report.md), which records 0 changed files outside the integration.

### Trying the resilience behavior

```bash
docker compose stop electroco
```

Payments to ElectroCo now become `Unknown`, while AquaCo and TopUpNet payments keep working.

---

## Authentication

- `POST /api/v1/auth/login` is anonymous and rate-limited per IP (20 requests per 60 seconds by default).
- Tokens are HMAC-SHA256 JWTs with a 15-minute lifetime, validated on issuer, audience, signature and lifetime.
- Passwords use PBKDF2-SHA256 with 600,000 iterations and constant-time comparison, rehashed on login.
- The API refuses to start if `Jwt:Key` is shorter than 32 bytes, or still contains `change_me` outside Development.
- Out of scope for now: refresh tokens, revocation, ownership checks on every account route.

See [ADR-004: Authentication](docs/adr/ADR-004-authentication.md).

---

## Configuration

Compose reads these from `.env` (copy `.env.example`).

| Variable | Purpose | Default |
|---|---|---|
| `JWT_KEY` | JWT signing key, at least 32 bytes | none, required |
| `JWT_ISSUER` / `JWT_AUDIENCE` | Token issuer and audience | `paylink-dev-issuer` / `paylink-dev-audience` |
| `JWT_ACCESS_TOKEN_MINUTES` | Token lifetime | `15` |
| `ADMIN_EMAIL` / `ADMIN_PASSWORD` | First administrator, password at least 8 characters | none, required on first start |
| `DB_PASSWORD` | PostgreSQL password | `paylink_dev` |
| `RABBITMQ_USER` / `RABBITMQ_PASSWORD` | RabbitMQ credentials | `paylink` / `paylink_dev` |
| `ASPNETCORE_ENVIRONMENT` | Runtime environment | `Development` |

Business settings live in `src/PayLink.Api/appsettings.json`: biller base URLs and timeouts, the catalog, fee rules, payment limits, login rate limit and notification retries.

```bash
openssl rand -base64 48
```

Use that command to generate a real `JWT_KEY`.

---

## Testing

```bash
dotnet test
```

Integration and infrastructure tests start real PostgreSQL containers through Testcontainers, so Docker must be running.

Notable evidence:

- `WalletConcurrencyTests` runs concurrent holds and asserts exactly one succeeds and the balance never goes negative.
- `PaymentOrchestratorPostgresTests` verifies that a biller timeout leaves the payment `Unknown` with the hold kept.
- `PaymentEventMessagingTests` verifies outcome events, duplicate handling and retries.
- Adapter tests use fake HTTP handlers, so no network is needed.

Coverage with Coverlet:

```bash
dotnet test --collect:"XPlat Code Coverage"
```

Check code style exactly as CI does:

```bash
dotnet format --verify-no-changes
```

---

## CI/CD, deployment and rollback

**CI** (`.github/workflows/ci.yml`) runs on pushes to `main` and on pull requests: restore, format check, Release build, tests with coverage, then a Docker Compose build.

**Deploy** (`.github/workflows/deploy.yml`) runs after CI succeeds on `main`, or manually. It uses the `production` environment, validates the secrets, runs `scripts/deploy.sh`, and rolls back automatically on failure.

Add these as secrets in the `production` environment (GitHub: Settings, Environments, production):

| Secret | Required |
|---|---|
| `JWT_KEY` | Yes |
| `ADMIN_EMAIL` | Yes |
| `ADMIN_PASSWORD` | Yes |
| `DB_PASSWORD` | Optional |
| `RABBITMQ_PASSWORD` | Optional |

Optionally set the repository variable `DEPLOY_RUNNER` to run on a self-hosted runner. On GitHub-hosted runners the stack is stopped at the end of the job, so the deploy acts as a verified smoke deployment.

| Script | What it does |
|---|---|
| `scripts/deploy.sh` | Tags the running image as `paylink-api:previous`, runs `docker compose up -d --build`, waits for health |
| `scripts/wait-healthy.sh` | Polls `/health`, fails early if the api container exits |
| `scripts/rollback.sh` | Recreates only the `api` service from `paylink-api:previous`, then re-checks health |

Rollback swaps the image only. Migrations are forward-only, so schema changes must stay backward compatible. Changing `DB_PASSWORD` or `RABBITMQ_PASSWORD` on an existing volume also requires changing the password inside PostgreSQL and RabbitMQ.

See the [deployment comparison](docs/deployment-comparison.md) for Compose versus Azure Container Apps versus AWS ECS.

---

## Non-functional targets

| Attribute | Target | Status |
|---|---|---|
| Correctness | 0 double charges, 0 negative balances | Covered by duplicate-request and concurrency tests |
| Performance | 100 payments per second for 60 seconds | **Target only.** No load test has been run yet |
| Resilience | A biller outage does not stop other billers | Covered by the `Unknown` path, recovery and mocks |
| Modifiability | Adding a biller changes only Biller Integration and configuration | Proven by `NewBillerIntegrationTests` and the ElectroCo v2 report |
| Auditability | Every money movement has an audit record | Audit events and a ledger-to-audit comparison test |
| Testability | At least 70% line coverage on domain logic | Coverage is collected in CI. The threshold is not enforced yet |

---

## Known limitations

- **No load test yet.** The throughput target is unverified.
- **Single instance.** One API container and one PostgreSQL, with no replicas or automatic failover.
- **TopUpNet callbacks are recorded but not applied.** Only a logging callback sink is registered, so payments resolve through the recovery re-query schedule. The callback endpoint also has no signature verification.
- **`/health` is shallow.** It confirms the process is up, not that PostgreSQL or RabbitMQ are reachable.
- **Shared database context.** Module ownership of data is logical, not physically isolated.
- **Partly in-memory state.** Some runtime state, such as fraud runtime state, is process-local.
- **Event delivery is at least once.** Consumers are idempotent, and the outbox is stronger than direct publishing, but not a complete guarantee on every path.

---

## Repository structure

```
Paylink/
├── .github/
│   ├── workflows/
│   │   ├── ci.yml                      Restore, format check, build, test with coverage, Docker build
│   │   └── deploy.yml                  Deploy to the production environment with automatic rollback
│   └── pull_request_template.md        PR checklist, AI disclosure and peer-review verification
├── docs/
│   ├── requirements.md                 Problem summary, stakeholders, functional requirements and NFRs
│   ├── prompt-log.md                   AI usage log with prompt iterations and rejected outputs
│   ├── adr/                            Architecture decision records
│   ├── design/                         PlantUML sources: use case, class, ER, sequence, state
│   ├── patterns/                       One note per design pattern
│   ├── deployment-comparison.md        Compose versus Azure Container Apps versus AWS ECS
│   └── electroco-v2-change-report.md   Evidence for the modifiability requirement
├── mocks/                              ElectroCo, AquaCo and TopUpNet mock billers
├── scripts/                            deploy.sh, rollback.sh, wait-healthy.sh
├── src/
│   ├── PayLink.Api/                    Host: controllers, auth, exception handling
│   ├── PayLink.SharedKernel/           Money, Result, audit and event contracts
│   ├── PayLink.Accounts/               Users, wallets, ledger, holds, top-ups
│   ├── PayLink.Catalog/                Billers, services, limits
│   ├── PayLink.Payments/               Orchestrator, state machine, idempotency, recovery
│   ├── PayLink.BillerIntegration/      Adapters, factory, callbacks
│   ├── PayLink.Fees/                   Fee strategies and commissions
│   ├── PayLink.Fraud/                  Fraud rule chain
│   ├── PayLink.Notifications/          SMS and push delivery with retries
│   ├── PayLink.Reconciliation/         Settlement parsing and discrepancy handling
│   └── PayLink.Infrastructure/         EF Core, migrations, MassTransit, hosted services
├── tests/                              Unit tests per module, plus integration tests with Testcontainers
├── Dockerfile                          Multi-stage .NET 10 SDK to ASP.NET runtime build
├── docker-compose.yml                  API, PostgreSQL 17, RabbitMQ and the three mocks
├── Directory.Build.props               Shared compiler settings, nullable and analyzers
├── global.json                         Pinned .NET SDK version
├── .editorconfig                       Code style rules for IDEs and CI
├── .gitattributes                      LF line endings for Linux containers
├── .env.example                        Template for local environment values
└── PayLink.slnx                        Solution file
```

---

## Documentation index

| Document | Topic |
|---|---|
| [`docs/requirements.md`](docs/requirements.md) | Requirements, user stories and non-functional requirements |
| [ADR-001](docs/adr/ADR-001-architecture-and-design-style.md) | Modular monolith and hexagonal architecture |
| [ADR-002](docs/adr/ADR-002-module-communication.md) | How modules communicate |
| [ADR-003](docs/adr/ADR-003-data-ownership.md) | Data ownership |
| [ADR-004 Authentication](docs/adr/ADR-004-authentication.md) | JWT bearer authentication |
| [ADR-004 Message broker](docs/adr/ADR-004-message-broker.md) | RabbitMQ, MassTransit and the outbox |
| [Notifications and reconciliation](docs/adr/notificationsAndReconciliation.md) | Notification and reconciliation decisions |
| [Quality analysis](docs/adr/quality-analysis.md) | Performance, availability and modifiability |
| [`docs/patterns/`](docs/patterns/) | State, Chain of Responsibility, Adapter, Factory, Strategy, Observer, Command |
| [`docs/design/`](docs/design/) | Architecture and UML diagrams |
