# MiniWallet Platform

A production-style, event-driven wallet platform built as a .NET take-home assessment. Two independently
deployable services (Users and Wallet) communicate over Azure Service Bus using the **Outbox/Inbox** patterns,
persist to SQL Server through EF Core, and authenticate/authorize every request with Keycloak-issued OIDC tokens.

Everything runs locally with a single command:

```bash
docker compose up -d
```

| | |
|---|---|
| **Users API + Worker** | Player profile CRUD, transactional outbox publishing |
| **Wallet API + Worker** | Wallets, BET/WIN ledger, idempotent wallet provisioning |
| **Infrastructure** | SQL Server 2022, Keycloak 26.8, Azure Service Bus emulator |

---

## Table of contents

1. [Solution structure](#1-solution-structure)
2. [Architecture](#2-architecture)
3. [Technology stack](#3-technology-stack)
4. [Getting started (Docker Compose)](#4-getting-started-docker-compose)
5. [Configuration reference](#5-configuration-reference)
6. [Authentication and authorization](#6-authentication-and-authorization)
7. [API reference](#7-api-reference)
8. [Asynchronous processing: Outbox and Inbox](#8-asynchronous-processing-outbox-and-inbox)
9. [Wallet ledger: BET and WIN](#9-wallet-ledger-bet-and-win)
10. [Data model and concurrency](#10-data-model-and-concurrency)
11. [Running the tests](#11-running-the-tests)
12. [Assumptions, scope and intentional exclusions](#12-assumptions-scope-and-intentional-exclusions)
13. [Troubleshooting](#13-troubleshooting)
14. [Further documentation](#14-further-documentation)

---

## 1. Solution structure

```
MiniWalletPlatform.sln
├── src/
│   ├── Users/
│   │   ├── Users.Api             ASP.NET Core Web API (player profile endpoints)
│   │   ├── Users.Application     Use cases, FluentValidation validators, outbox abstraction
│   │   ├── Users.Domain          Player aggregate, DomainException
│   │   ├── Users.Infrastructure  EF Core + Outbox publisher + Service Bus
│   │   └── Users.Worker          Background service publishing outbox messages
│   └── Wallet/
│       ├── Wallet.Api            ASP.NET Core Web API (wallets + transactions)
│       ├── Wallet.Application    Wallet use cases, provisioning, contracts, errors
│       ├── Wallet.Domain         Wallet and WalletTransaction aggregates, Currency, Money
│       ├── Wallet.Infrastructure EF Core, row-locking transaction helper, Service Bus consumer
│       └── Wallet.Worker         Background service consuming PlayerRegistered
├── tests/
│   ├── Users.Tests               Domain, application, SQL-backed outbox tests
│   └── Wallet.Tests              Domain, application, SQL-backed ledger/concurrency, API auth tests
├── deploy/
│   ├── keycloak/realm/miniwallet-realm.json   Realm import (client, roles, users)
│   ├── servicebus/Config.json                 Emulator topics and subscriptions
│   └── sql/init-databases.sql                 Creates one database per service
├── Dockerfile                    One multi-stage build for all four processes
├── docker-compose.yml            Full local environment
└── .env.example                  Environment template
```

### 1.1 Layer responsibilities

Both services use the same Clean Architecture layering, and the dependency direction never points inward-to-outward:

| Layer | Responsibility | Depends on |
|---|---|---|
| **API** | HTTP endpoints, request binding, `[Authorize]` policies, mapping results to `ProblemDetails` | Application |
| **Application** | Use cases, transactions/orchestration, validators, `Result<T>` and error definitions | Domain |
| **Domain** | Aggregates, invariants, `DomainException`; no framework references | — |
| **Infrastructure** | EF Core `DbContext`, migrations, SQL Server access, Service Bus client, outbox processor | Application, Domain |
| **Worker** | Background `IHostedService` host for outbox publishing (Users) and message consumption (Wallet) | Infrastructure |

The API and Worker are **separate processes with separate entry points**, so they can be deployed and scaled
independently. Each service owns exactly one database; no database foreign key crosses a service boundary.

---

## 2. Architecture

### 2.1 Service responsibilities

| | **Users Service** | **Wallet Service** |
|---|---|---|
| **Owns** | Player identity profile (`Players`) | Wallets (`Wallets`) and the ledger (`WalletTransactions`) |
| **Database** | `MiniWallet_Users` | `MiniWallet_Wallet` |
| **API** | `POST /api/v1/players`, player self-service and admin profile routes | Wallet balances, transaction history, `POST /api/v1/wallets/transactions` (BET/WIN) |
| **Worker** | Publishes `PlayerRegistered` from the outbox | Consumes `PlayerRegistered` and provisions 3 wallets (USD/EUR/BTC) |
| **Identity** | `Player.SubjectId` = OIDC `sub` | `Wallet.SubjectId` = OIDC `sub` (persisted at provisioning) |
| **Idempotency** | Unique `Players.SubjectId`; outbox lease claims | `InboxMessages` primary key; unique `(WalletId, Type, ReferenceId)` |

### 2.2 End-to-end flow

```mermaid
flowchart LR
    subgraph Client
        U[API consumer / Swagger]
    end

    subgraph IdP[Keycloak]
        KC[Realm: miniwallet<br/>roles: player, admin]
    end

    subgraph UsersService[Users Service]
        UA[Users.Api]
        UDB[(MiniWallet_Users)]
        UW[Users.Worker]
    end

    subgraph Broker[Azure Service Bus emulator]
        T[Topic: player-events]
        S[Subscription: wallet-provisioning]
    end

    subgraph WalletService[Wallet Service]
        WA[Wallet.Api]
        WW[Wallet.Worker]
        WDB[(MiniWallet_Wallet)]
    end

    U -->|1. login, get JWT| KC
    U -->|2. Bearer token| UA
    U -->|Bearer token| WA
    UA -->|3. Player + OutboxMessage<br/>one transaction| UDB
    UW -->|4. claim + publish| UDB
    UW -->|5. PlayerRegistered| T
    T --> S
    S -->|6. consume| WW
    WW -->|7. Wallets + InboxMessage<br/>one transaction| WDB
    WA -->|balances + ledger| WDB
```

The two services never call each other over HTTP. The only cross-service interaction is the
`PlayerRegistered` integration event, and it is delivered at-least-once.

Deeper diagrams (sequence diagrams, ERD, outbox lifecycle) are in
[docs/architecture.md](docs/architecture.md).

---

## 3. Technology stack

| Area | Choice |
|---|---|
| Runtime / language | .NET 10 (`net10.0`), C# latest, nullable reference types enabled |
| Web | ASP.NET Core controllers, `ProblemDetails`, Swashbuckle 10.3.1 (OAuth2 PKCE) |
| Data access | EF Core 10.0.12 + SQL Server 2022 (`Microsoft.EntityFrameworkCore.SqlServer`) |
| Validation | FluentValidation 12.2 |
| Identity | Keycloak 26.8 (OIDC, JWT bearer 10.0.12, realm roles) |
| Messaging | Azure.Messaging.ServiceBus 7.21 on the official emulator (`…;UseDevelopmentEmulator=true`) |
| Tests | xUnit 2.9, `Microsoft.AspNetCore.Mvc.Testing` 10.0.12, real SQL Server for concurrency/ledger tests |
| Orchestration | Docker Compose (single `Dockerfile`, 4 app images + 2 migration jobs) |

`global.json` pins the SDK feature band `10.0.100` with `rollForward: latestFeature`.

---

## 4. Getting started (Docker Compose)

### 4.1 Prerequisites

- Docker Desktop (or Docker Engine + Compose v2)
- ~6 GB free disk for images and volumes (the two migration images are ~2.15 GB each because they carry the .NET SDK)

### 4.2 Configure

```bash
cp .env.example .env
```

Edit `.env` and replace **every** placeholder. Only two values are mandatory — the rest have defaults:

| Variable | Required | Notes |
|---|---|---|
| `MSSQL_SA_PASSWORD` | **Yes** | SQL Server SA password; also interpolated into the container connection strings |
| `KEYCLOAK_ADMIN_PASSWORD` | **Yes** | Keycloak bootstrap admin password (development only) |

Use a password that satisfies SQL Server policy (8+ chars, upper/lower/digit/symbol).

### 4.3 Start

```bash
docker compose up -d --build
```

- `--build` builds the four application images and the two migration-runner images.
- Omit `--build` for subsequent starts.
- Add `-d` to run detached; omit it to follow logs.

Monitor progress:

```bash
docker compose ps -a
docker compose logs -f users-api wallet-api
```

### 4.4 What starts

| Service | Image | Host port | Expected end state |
|---|---|---|---|
| `sqlserver` | `mcr.microsoft.com/mssql/server:2022-latest` | `1433` | running, **healthy** |
| `sqlserver-init` | SQL Server image | — | **Exited (0)** — created the two databases |
| `keycloak` | `quay.io/keycloak/keycloak:26.8` | `8080` | running, **healthy** |
| `servicebus-emulator` | `mcr.microsoft.com/azure-messaging/servicebus-emulator` | `5672`, `5300` | running |
| `users-migrations` | `miniwallet-platform-users-migrations` | — | **Exited (0)** |
| `wallet-migrations` | `miniwallet-platform-wallet-migrations` | — | **Exited (0)** |
| `users-api` | `miniwallet-platform-users-api` | `5176` | running, healthy |
| `wallet-api` | `miniwallet-platform-wallet-api` | `5070` | running, healthy |
| `users-worker` | `miniwallet-platform-users-worker` | — | running |
| `wallet-worker` | `miniwallet-platform-wallet-worker` | — | running |

`Exited (0)` is the **correct** state for `sqlserver-init`, `users-migrations` and `wallet-migrations` — they are
one-shot jobs, not long-running services.

### 4.5 Startup order

Compose gates each stage on the previous one:

```mermaid
flowchart LR
    SQL[sqlserver<br/>healthy] --> INIT[sqlserver-init<br/>completed]
    SQL --> SB[servicebus-emulator<br/>started]
    INIT --> UM[users-migrations<br/>completed]
    INIT --> WM[wallet-migrations<br/>completed]
    KC[keycloak<br/>healthy] --> UA[users-api]
    UM --> UA
    UM --> UW[users-worker]
    SB --> UW
    WM --> WA[wallet-api]
    WM --> WW[wallet-worker]
    SB --> WW
    KC --> WA
```

- APIs wait for their own migrations **and** a healthy Keycloak.
- Workers wait for their own migrations **and** a started Service Bus emulator.
- Migrations run `dotnet ef database update --no-build` against the freshly created databases, so a
  fresh environment needs no manual SQL.

### 4.6 Stop, restart and reset

```bash
docker compose stop                 # stop containers, keep volumes
docker compose down                 # remove containers and network, keep volumes
docker compose down -v              # remove containers AND volumes (databases, Keycloak state)
docker compose up -d --build        # rebuild and start again
```

> `down -v` deletes `miniwallet-mssql-data` and `miniwallet-keycloak-data`. The next start recreates the
> databases from migrations and re-imports the Keycloak realm. **All local data is lost — this is intended.**

### 4.7 Scaling

Every application service is defined without `container_name`, so replicas work:

```bash
docker compose up -d --scale wallet-worker=3 --scale users-worker=3
```

Workers are safe to scale: outbox claims are leased, and wallet provisioning is idempotent through the inbox
and unique indexes. The APIs publish fixed host ports, so scaling them on a single host requires distinct ports
or a reverse proxy in front of them.

---

## 5. Configuration reference

### 5.1 `.env` variables

| Variable | Default | Consumed by |
|---|---|---|
| `MSSQL_PID` | `Developer` | `sqlserver` |
| `MSSQL_PORT` | `1433` | host port mapping |
| `MSSQL_SA_PASSWORD` | — | `sqlserver`, `sqlserver-init`, Service Bus emulator, connection strings |
| `KEYCLOAK_PORT` | `8080` | Keycloak port **and** the public `KC_HOSTNAME`/issuer |
| `KEYCLOAK_ADMIN_USERNAME` | `admin` | Keycloak bootstrap admin |
| `KEYCLOAK_ADMIN_PASSWORD` | — | Keycloak bootstrap admin |
| `KEYCLOAK_REALM` | `miniwallet` | Informational only — the realm name is currently hard-coded in `docker-compose.yml` and the realm import |
| `SERVICE_BUS_AMQP_PORT` | `5672` | host port mapping |
| `SERVICE_BUS_MANAGEMENT_PORT` | `5300` | host port mapping (health endpoint) |
| `USERS_API_PORT` | `5176` | host port mapping (must match the Keycloak redirect URI) |
| `WALLET_API_PORT` | `5070` | host port mapping (must match the Keycloak redirect URI) |
| `ConnectionStrings__UsersDb` | — | **Tests and local (non-Docker) runs**; containers receive their own value |
| `ConnectionStrings__WalletDb` | — | **Tests and local (non-Docker) runs**; containers receive their own value |
| `SERVICE_BUS_CONNECTION_STRING` | — | **Local (non-Docker) runs**; containers receive their own value |

Inside Compose, container configuration is injected explicitly (see `x-connection-strings` in
`docker-compose.yml`), so service-to-service addresses are always Docker service names (`sqlserver`,
`keycloak`, `servicebus-emulator`) — never `localhost`.

### 5.2 Application settings

Each process reads standard .NET configuration, so any setting can be overridden with a
double-underscore environment variable (e.g. `ServiceBus__TopicName`).

| Setting | Used by | Default |
|---|---|---|
| `ConnectionStrings:UsersDb` | Users API, Users Worker | — (required) |
| `ConnectionStrings:WalletDb` | Wallet API, Wallet Worker | — (required) |
| `Authentication:Authority` | both APIs | `http://localhost:8080/realms/miniwallet` |
| `Authentication:Audience` | both APIs | `miniwallet-api` |
| `Authentication:RoleClaimType` | both APIs | `roles` |
| `ServiceBus:ConnectionString` | both workers | emulator connection string |
| `ServiceBus:TopicName` | both workers | `player-events` |
| `ServiceBus:SubscriptionName` | Wallet Worker | `wallet-provisioning` |
| `ServiceBus:MaxConcurrentCalls` | Wallet Worker | `1` |
| `ServiceBus:TransientRetryDelaySeconds` | Wallet Worker | `2` |
| `Outbox:BatchSize` | Users Worker | `20` |
| `Outbox:LeaseSeconds` | Users Worker | `60` |
| `Outbox:PollIntervalSeconds` | Users Worker | `5` |

### 5.3 Running without Docker (optional)

With SQL Server, Keycloak and the emulator reachable on their default local ports:

```bash
dotnet build MiniWalletPlatform.sln
dotnet run --project src/Users/Users.Api        # http://localhost:5176
dotnet run --project src/Wallet/Wallet.Api      # http://localhost:5070
dotnet run --project src/Users/Users.Worker
dotnet run --project src/Wallet/Wallet.Worker
```

Apply migrations once:

```bash
dotnet ef database update --project src/Users/Users.Infrastructure
dotnet ef database update --project src/Wallet/Wallet.Infrastructure
```

> The design-time factories require `ConnectionStrings__UsersDb` / `ConnectionStrings__WalletDb` to be set
> (environment variables or the repository `.env`), even for commands that never open a connection.

---

## 6. Authentication and authorization

### 6.1 Keycloak setup

The realm is imported from [deploy/keycloak/realm/miniwallet-realm.json](deploy/keycloak/realm/miniwallet-realm.json)
on first start.

| Item | Value |
|---|---|
| Realm | `miniwallet` |
| Client | `miniwallet-swagger` — **public**, Authorization Code + **PKCE (S256)**, no direct grants |
| Redirect URIs | `http://localhost:5176/swagger/oauth2-redirect.html`, `http://localhost:5070/swagger/oauth2-redirect.html` (+ HTTPS dev variants) |
| Realm roles | `player`, `admin` |
| Audience mapper | adds `miniwallet-api` to the access token `aud` |
| Token lifetime | **300 seconds** |

Seeded users (development only):

| Username | Password | Role |
|---|---|---|
| `player1` | `Player123!` | `player` |
| `admin1` | `Admin123!` | `admin` |

### 6.2 How a token is validated

Both APIs validate JWTs against the realm's discovery document (`Authentication:Authority`), requiring:

- `iss` = the realm issuer (`http://localhost:8080/realms/miniwallet`)
- `aud` contains `miniwallet-api`
- a valid signature (signing keys fetched from the realm JWKS endpoint)
- a non-expired `exp`

Claims used by the application:

| Claim | Use |
|---|---|
| `sub` | **The identity.** Resolves the player profile and the wallet (`SubjectId`). Never taken from the request body. |
| `roles` | Realm roles, mapped by the `RoleClaimType` setting; drive `PlayerOnly` / `AdminOnly` policies |

The APIs run with `MapInboundClaims = false`, so claim names are used exactly as Keycloak emits them.

### 6.3 Role matrix

| Endpoint | Policy |
|---|---|
| `POST /api/v1/players` | `player` |
| `GET /api/v1/players/me` | `player` |
| `PUT /api/v1/players/me` | `player` |
| `GET /api/v1/players/{playerId}` | `admin` |
| `PUT /api/v1/players/{playerId}` | `admin` |
| `POST /api/v1/wallets/transactions` with `type=BET` | `player` |
| `POST /api/v1/wallets/transactions` with `type=WIN` | `admin` |
| `GET /api/v1/wallets/me` | `player` |
| `GET /api/v1/wallets/me/transactions` | `player` |
| `GET /api/v1/wallets/{playerId}` | `admin` |
| `GET /api/v1/wallets/{playerId}/transactions` | `admin` |

A `POST /api/v1/wallets/transactions` request carries a single body, so the required role is decided **by the
transaction type** inside the action: `BET` requires `player`, `WIN` requires `admin`. A token without the
required role receives **403**, a missing/invalid token receives **401**.

### 6.4 Getting a token

**Through Swagger (recommended):**

1. Open <http://localhost:5176/swagger> (or <http://localhost:5070/swagger>).
2. Click **Authorize**, choose the OAuth2 flow, and sign in as `player1` or `admin1`.
3. Tokens last 5 minutes — re-authorize when calls start returning **401**.

**Through curl (password grant is disabled, so use the browser flow or a token from Swagger).**
If you need a token outside the browser, request one interactively against the realm's token endpoint using
the `miniwallet-swagger` client with PKCE — the same flow the Swagger UI performs.

---

## 7. API reference

Base URLs: **Users** `http://localhost:5176` · **Wallet** `http://localhost:5070`

All errors use `application/problem+json` with a stable `code` extension:

```json
{
  "type": "https://httpstatuses.io/409",
  "title": "Conflict",
  "status": 409,
  "detail": "A player profile already exists for this account.",
  "code": "player_profile_exists",
  "traceId": "0HN..."
}
```

### 7.1 Users API — `api/v1/players`

| Method | Route | Body / query | Success |
|---|---|---|---|
| `POST` | `/api/v1/players` | `{ "displayName", "email" }` | **201** + profile |
| `GET` | `/api/v1/players/me` | — | **200** + profile |
| `PUT` | `/api/v1/players/me` | `{ "displayName", "email" }` | **200** + profile |
| `GET` | `/api/v1/players/{playerId}` | — | **200** + profile |
| `PUT` | `/api/v1/players/{playerId}` | `{ "displayName", "email" }` | **200** + profile |

```json
{
  "id": "66e241e6-ecf5-4041-9b59-b262d438a880",
  "displayName": "Test Player",
  "email": "player1@miniwallet.local",
  "createdAt": "2026-12-02T18:33:47.7108862+00:00",
  "updatedAt": "2026-12-02T18:33:47.7108862+00:00"
}
```

Rules:

- `displayName` is required, max **100** chars; `email` is required, max **256** chars and must be a valid address
  (FluentValidation, plus the same rules enforced again by the `Player` domain entity).
- The subject always comes from the token, so a caller cannot create or update someone else's profile through
  the `/me` routes.
- `POST` returns **409 `player_profile_exists`** if the account already has a profile.
- Creating a profile also writes a `PlayerRegistered` outbox message **in the same transaction**.

### 7.2 Wallet API — `api/v1/wallets`

| Method | Route | Notes | Role |
|---|---|---|---|
| `POST` | `/api/v1/wallets/transactions` | `type=BET` | player |
| `POST` | `/api/v1/wallets/transactions` | `type=WIN` | admin |
| `GET` | `/api/v1/wallets/me` | balances for the caller | player |
| `GET` | `/api/v1/wallets/me/transactions?currency=&take=` | history, newest first | player |
| `GET` | `/api/v1/wallets/{playerId}` | balances for any player | admin |
| `GET` | `/api/v1/wallets/{playerId}/transactions?currency=&take=` | history for any player | admin |

`take` defaults to **50** and is capped at **200**. `currency` accepts `USD`, `EUR` or `BTC`.

**Balance response**

```json
{
  "id": "…",
  "playerId": "…",
  "currency": "USD",
  "balance": 110.00000000,
  "createdAt": "…",
  "updatedAt": "…"
}
```

**Transaction response** — `amount` is the **signed** ledger value:

```json
{
  "id": "…",
  "walletId": "…",
  "playerId": "…",
  "currency": "USD",
  "type": "BET",
  "amount": -10.00000000,
  "balanceBefore": 100.00000000,
  "balanceAfter": 90.00000000,
  "referenceId": "bet-10001",
  "createdAt": "…"
}
```

See [section 9](#9-wallet-ledger-bet-and-win) for the request contract and rules.

### 7.3 Error codes

**Users Service**

| Code | HTTP | Cause |
|---|---|---|
| `player_not_found` | 404 | No profile for the subject/player id |
| `player_profile_exists` | 409 | The account already has a profile |
| `domain_rule_violation` | 400 | A `DomainException` (e.g. malformed email) |

**Wallet Service**

| Code | HTTP | Cause |
|---|---|---|
| `wallets_not_found` | 404 | The player has no wallets |
| `wallet_not_found` | 404 | No wallet for the requested currency |
| `player_id_required` | 400 | `WIN` without `playerId` |
| `player_id_mismatch` | 403 | `BET` with a `playerId` that is not the caller's |
| `reference_id_required` | 400 | Missing/blank `referenceId` |
| `bet_reference_exists` | 409 | `BET` reference already recorded for this wallet |
| `bet_not_found` | 404 | `WIN` reference does not match any bet |
| `bet_not_owned` | 400 | `WIN` reference belongs to another player |
| `bet_currency_mismatch` | 400 | `WIN` reference exists but on a different currency wallet |
| `bet_already_settled` | 409 | The bet was already paid out |
| `domain_rule_violation` | 400 | Invalid currency/type, non-positive amount, > 8 decimal places, or insufficient balance |

Validation failures detected by FluentValidation produce the standard ASP.NET Core
`400` validation problem with an `errors` dictionary.

---

## 8. Asynchronous processing: Outbox and Inbox

### 8.1 Why

Writing the profile and publishing to the broker are two different systems. The **transactional outbox** removes
the dual-write problem: the profile row and the event row are committed by the *same* `SaveChanges`
(one database transaction), and a background worker publishes the event afterwards. If publishing fails, the
message stays in the outbox and is retried; if the process dies before publishing, the next pass picks it up.

### 8.2 Outbox (Users Service)

`OutboxMessages` columns: `Id`, `Type`, `Payload`, `OccurredAt`, `ProcessedAt`, `AttemptCount`, `NextAttemptAt`,
`LastError`, `LockedBy`, `LockedUntil`.

`Users.Worker` claims a batch with one atomic statement, so several replicas never publish the same row:

```sql
UPDATE TOP (@BatchSize) dbo.OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
SET LockedBy = @ClaimToken, LockedUntil = @LockedUntil
OUTPUT inserted.Id, inserted.Type, inserted.Payload, inserted.AttemptCount
WHERE ProcessedAt IS NULL
  AND (NextAttemptAt IS NULL OR NextAttemptAt <= @Now)
  AND (LockedUntil IS NULL OR LockedUntil <= @Now);
```

- `READPAST` skips rows another worker has locked; `UPDLOCK` + immediate commit makes the claim exclusive.
- The claim is a **lease**: `LeaseSeconds` (default 60). A crashed worker's rows become reclaimable when the lease expires.
- Completion is conditional on the claim token, so a worker that lost its lease cannot overwrite the new owner's state.
- Failures store `LastError`, increment `AttemptCount` and set `NextAttemptAt` using exponential backoff
  (`2^attempt` seconds, capped at 60 s).
- Configuration: `Outbox:BatchSize` (20), `Outbox:LeaseSeconds` (60), `Outbox:PollIntervalSeconds` (5).

### 8.3 Message contract

Topic `player-events`, message type `PlayerRegistered`, JSON with PascalCase property names:

```json
{
  "PlayerId": "4f6e42db-10ee-42c6-b420-28ea4cb790b2",
  "SubjectId": "subject-4f6e42db-…",
  "DisplayName": "Test Player",
  "Email": "player1@miniwallet.local",
  "RegisteredAt": "2026-12-02T10:00:00+00:00"
}
```

The publisher sets `MessageId`, `Subject = eventType`, `ContentType = application/json` and an
`eventType` application property.

### 8.4 Inbox (Wallet Service)

`Wallet.Worker` subscribes to `player-events` / `wallet-provisioning` with `PeekLock` and
`AutoCompleteMessages = false`, so messages are settled explicitly:

| Outcome | Action |
|---|---|
| Provisioned / duplicate | `CompleteMessage` (after the database commit) |
| Invalid payload (bad JSON, missing id/subject) | `DeadLetterMessage` |
| Transient failure (database/broker) | delay with exponential backoff, then `AbandonMessage` |

Provisioning itself:

1. If `InboxMessages` already contains the message id → duplicate, nothing to do.
2. If the player has a partial wallet set → `DomainException` (dead-lettered: retrying cannot fix it).
3. Otherwise create **USD, EUR and BTC** wallets and the inbox row in **one** `SaveChanges`.
4. A concurrent delivery that loses the race is rejected by the primary key and reported as a harmless duplicate.

This makes provisioning **idempotent and at-least-once safe**.

### 8.5 Service Bus topology

From [deploy/servicebus/Config.json](deploy/servicebus/Config.json):

| Entity | Used by application |
|---|---|
| Topic `player-events` → subscription `wallet-provisioning` | **Yes** — Users publishes, Wallet consumes |
| Queue `wallet-provisioning-requests` | No — declared for future work |
| Queue `wallet-reconciliation-requests` | No — declared for future work |
| Topic `wallet-events` → subscription `wallet-notifications` | No — declared for future work |

Subscription settings: `MaxDeliveryCount = 10`, `LockDuration = 1m`, TTL `1h`, dead-letter on expiration.

---

## 9. Wallet ledger: BET and WIN

### 9.1 Contract

`POST /api/v1/wallets/transactions`

```json
{
  "type": "BET",
  "currency": "USD",
  "amount": 10,
  "referenceId": "bet-10001"
}
```

```json
{
  "type": "WIN",
  "currency": "USD",
  "amount": 20,
  "referenceId": "bet-10001",
  "playerId": "player-guid"
}
```

Consumers always send a **positive magnitude**; the application derives the sign from the type. The supplied
sign can never override the type's direction, and zero, negative or over-precise amounts are rejected.

### 9.2 Sign convention

| Type | Stored `Amount` | Balance effect | Authorization |
|---|---|---|---|
| `BET` | **negative** | debit | `player` (own wallet only) |
| `WIN` | **positive** | credit | `admin` (any player) |

`DEPOSIT`, `WITHDRAWAL`, `REFUND`, `BONUS` and `JACKPOT` are **not implemented**; the type is stored as text so
adding them later requires no schema change.

### 9.3 BET

1. Resolve the wallet from the token's `sub` for the requested currency (a BET can never target another player).
2. If the body contains `playerId` and it differs from the resolved player → **403 `player_id_mismatch`**.
3. Open a transaction and select the wallet row `WITH (UPDLOCK, ROWLOCK)`.
4. Debit; the domain refuses to take the balance below zero (`Wallet balance cannot become negative`).
5. Record a ledger row with `Amount = -amount`, `BalanceBefore`, `BalanceAfter`.
6. Commit.

A repeated `(wallet, BET, referenceId)` is rejected by the unique index → **409 `bet_reference_exists`**.

### 9.4 WIN

1. Requires the `admin` role and a `playerId` (→ 400 `player_id_required` if absent).
2. Under the same row lock, verifies the referenced BET exists **on that wallet**, matches the currency,
   and is not already settled.
3. Credits the wallet and records a ledger row with `Amount = +amount`.

Because the settlement check runs inside the wallet lock, concurrent payouts of the same bet cannot both succeed;
the loser gets **409 `bet_already_settled`** (or the unique index rejects it).

### 9.5 Invariants

Every ledger entry must satisfy:

```
BalanceAfter = BalanceBefore + Amount
```

and the wallet must reconcile with its ledger:

```
CurrentBalance = OpeningBalance + SUM(SignedTransactionAmounts)
```

`Wallet.Balance` is still the authoritative current balance (not recomputed per request), and `BalanceBefore` /
`BalanceAfter` remain as audit data. Reconciliation SQL is provided in
[docs/architecture.md](docs/architecture.md#6-ledger-reconciliation).

---

## 10. Data model and concurrency

### 10.1 Databases

`deploy/sql/init-databases.sql` creates one empty database per service; EF Core migrations create the schema.
Each service has exactly **one** consolidated `InitialCreate` migration.

**`MiniWallet_Users`**

| Table | Key columns | Indexes |
|---|---|---|
| `Players` | `Id` (PK), `SubjectId`, `DisplayName`, `Email`, `CreatedAt`, `UpdatedAt` | unique `SubjectId` |
| `OutboxMessages` | `Id` (PK), `Type`, `Payload`, `OccurredAt`, `ProcessedAt`, `AttemptCount`, `NextAttemptAt`, `LastError`, `LockedBy`, `LockedUntil` | filtered `(NextAttemptAt, LockedUntil) WHERE ProcessedAt IS NULL` |

**`MiniWallet_Wallet`**

| Table | Key columns | Indexes |
|---|---|---|
| `Wallets` | `Id` (PK), `PlayerId`, `SubjectId`, `Currency`, `Balance`, `CreatedAt`, `UpdatedAt` | unique `(PlayerId, Currency)`; filtered unique `(SubjectId, Currency) WHERE SubjectId <> ''` |
| `WalletTransactions` | `Id` (PK), `WalletId` (FK), `PlayerId`, `Type`, `Amount`, `BalanceBefore`, `BalanceAfter`, `ReferenceId`, `CreatedAt` | unique `(WalletId, Type, ReferenceId)`; `(WalletId, CreatedAt)`; `(PlayerId, CreatedAt)` |
| `InboxMessages` | `MessageId` (PK), `EventType`, `ProcessedAt` | — |

- All money columns are `decimal(18,8)` — never floating point. Eight decimals cover BTC satoshis.
- `WalletTransactions` has no cascade delete: ledger rows are immutable history.
- `Wallet.PlayerId` references a player owned by another service, so it is a plain column with **no cross-database FK**.

### 10.2 Concurrency protection

| Concern | Mechanism |
|---|---|
| Lost updates / overdrafts on a wallet | Explicit transaction + `SELECT … WITH (UPDLOCK, ROWLOCK)` on the wallet row; balance change and ledger insert commit together |
| Duplicate bet or double payout | Unique index `(WalletId, Type, ReferenceId)` |
| Duplicate wallet provisioning | `InboxMessages` primary key + unique `(PlayerId, Currency)` / `(SubjectId, Currency)` |
| Duplicate outbox publishing | Atomic lease claim with `UPDLOCK, READPAST` and claim-token validation |
| Duplicate player profile | Unique `Players.SubjectId` + explicit pre-check |

Concurrency behaviour is covered by real SQL Server tests, not mocks.

---

## 11. Running the tests

### 11.1 Commands

```bash
# everything
dotnet test MiniWalletPlatform.sln

# one service at a time
dotnet test tests/Users.Tests/Users.Tests.csproj
dotnet test tests/Wallet.Tests/Wallet.Tests.csproj
```

Current result on a configured environment: **184 tests passing** (Users 38, Wallet 146).

### 11.2 What is covered

| Area | Examples |
|---|---|
| Domain | Wallet debit/credit and negative-balance refusal, currency/type parsing, money precision, transaction sign + `BalanceAfter` rule, inbox validation |
| Application | Profile create/update/conflict, outbox written with the profile, wallet provisioning outcomes, BET/WIN outcomes, duplicate references, error codes |
| API | Policy matrix (`player` vs `admin`), `player_id_mismatch`, `ProblemDetails`/`Result` mapping |
| Persistence | Model configuration: indexes, precision, no cascade delete |
| SQL-backed | Outbox claim/locking across concurrent workers, wallet concurrency, ledger reconciliation, provisioning idempotency |

### 11.3 SQL-backed tests

Tests marked `[SqlServerFact]` / `[SqlServerTheory]` need a real SQL Server; when none is reachable they
**skip with a reason** instead of failing. They read the connection string from
`ConnectionStrings__UsersDb` / `ConnectionStrings__WalletDb` (environment or the repository `.env`) and create
dedicated databases:

- `MiniWallet_Wallet_Tests` — created/migrated by the fixture (probed via `master`).
- `MiniWallet_Users_Tests` — the Users fixture connects **to the test database itself**, so the empty database
  must exist before the run, e.g.:

```sql
IF DB_ID(N'MiniWallet_Users_Tests') IS NULL CREATE DATABASE [MiniWallet_Users_Tests];
```

With the Docker stack running (`localhost:1433` exposed), the suite runs fully:

```bash
dotnet test MiniWalletPlatform.sln
```

> Concurrency and ledger tests are intentionally executed against SQL Server and are never replaced by mocks.

---

## 12. Assumptions, scope and intentional exclusions

### 12.1 Assumptions

- Keycloak is the identity provider; the OIDC `sub` claim is the stable subject used by both services.
- A player's profile must be created before wallets exist; wallets are provisioned by the Users → Wallet event flow.
- Each service owns its database and connection string. Locally both live on one SQL Server instance, but
  nothing in the code requires that.
- Transaction amounts are always entered as positive magnitudes; direction belongs to the transaction type.
- The Service Bus emulator provides at-least-once delivery, so consumers must be idempotent (they are).

### 12.2 Intentionally excluded

| Not implemented | Notes |
|---|---|
| `DEPOSIT`, `WITHDRAWAL`, `REFUND`, `BONUS`, `JACKPOT` | Only `BET` and `WIN` are supported, per the assessment scope |
| Payment gateway / funding endpoints | No external money movement |
| Wallet event publishing (`wallet-events`) and reconciliation worker | Topics/queues are declared in the emulator config but no code uses them |
| `GET /api/v1/wallets/transactions/{id}` | Transactions are read through history responses |
| Health-check endpoints on the APIs | Compose healthchecks use raw TCP; no `/health` route is exposed by the applications |
| Pagination beyond `take` | History is capped at 200 rows |
| Refresh tokens / token renewal | Swagger re-authorizes every 5 minutes |
| Production identity/transport hardening | `start-dev` Keycloak, SA credentials, HTTP inside the network, no TLS termination |
| Distributed transactions between services | Consistency is eventual, via the outbox |

### 12.3 Local-environment caveats

- The two migration images are ~2.15 GB each because they contain the .NET SDK and `dotnet-ef`.
- Swagger is only mapped when `ASPNETCORE_ENVIRONMENT=Development` (Compose sets this).
- The Service Bus emulator is distroless, so it has no container healthcheck; workers tolerate a slow broker and
  reconnect. Probe <http://localhost:5300/health> to see its real state.
- `docker compose down -v` is the supported way to reset; there is no seeded production data.

---

## 13. Troubleshooting

### 401 with `The issuer 'http://localhost:8080/realms/miniwallet' is invalid`

This was caused by a split-horizon Keycloak URL: the discovery document advertised `http://localhost:8080/...`
for the JWKS endpoint, which inside a container resolves to the API itself. `docker-compose.yml` sets

```yaml
KC_HOSTNAME: http://localhost:${KEYCLOAK_PORT:-8080}
KC_HOSTNAME_BACKCHANNEL_DYNAMIC: "true"
```

so the issuer stays public while backchannel URLs use `keycloak:8080`. If the APIs were started before the
Keycloak change, recreate them: `docker compose up -d --force-recreate users-api wallet-api`.

Verify (issuer identical, JWKS reachable internally):

```bash
curl -s http://localhost:8080/realms/miniwallet/.well-known/openid-configuration
docker exec $(docker compose ps -q users-api) \
  bash -c "exec 3<>/dev/tcp/keycloak/8080; printf 'GET /realms/miniwallet/protocol/openid-connect/certs HTTP/1.1\r\nHost: keycloak:8080\r\nConnection: close\r\n\r\n' >&3; head -1 <&3"
```

### 401 shortly after a successful login

Access tokens live 300 seconds. Re-authorize in Swagger and retry.

### 409 on `POST /api/v1/players`

The account already has a profile (`player_profile_exists`). Use `GET /api/v1/players/me` or
`PUT /api/v1/players/me` instead.

### `wallet-worker` logs `Connection refused` at cold start

The worker starts before the emulator finishes opening port 5672. The processor retries automatically; the
messages go through once the emulator is ready. Confirm with `curl http://localhost:5300/health`.

### Migrations container fails

```bash
docker compose logs users-migrations wallet-migrations
docker compose ps -a
```

Check that `sqlserver` is healthy and `sqlserver-init` exited `0` first. Re-running
`docker compose up -d` is safe: migrations are idempotent.

### Port already in use

Change `MSSQL_PORT`, `KEYCLOAK_PORT`, `USERS_API_PORT`, `WALLET_API_PORT`, `SERVICE_BUS_AMQP_PORT` or
`SERVICE_BUS_MANAGEMENT_PORT` in `.env`. The Keycloak client redirect URIs are fixed in
`deploy/keycloak/realm/miniwallet-realm.json`, so if you change the API ports you must update those URIs there
and re-import the realm (`docker compose down -v` removes the persisted Keycloak volume, forcing a re-import).

### Rebuilding after code changes

```bash
docker compose up -d --build
```

---

## 14. Further documentation

- [docs/architecture.md](docs/architecture.md) — sequence diagrams, ERD, outbox lifecycle, reconciliation SQL.
- [docs/api-examples.http](docs/api-examples.http) — copy/paste request collection for the REST Client.
- `deploy/keycloak/realm/miniwallet-realm.json` — realm, client, roles and seeded users.
- `deploy/servicebus/Config.json` — emulator entities.
