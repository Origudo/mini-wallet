# MiniWallet Platform

A production-style, event-driven wallet platform built as a .NET take-home assessment. Two independently
deployable services — **Users** and **Wallet** — communicate over Azure Service Bus using the **Outbox/Inbox**
patterns, persist to SQL Server through EF Core, and authenticate/authorize every request with Keycloak-issued
OIDC tokens.

Everything runs locally with one command. This README is the evaluator guide: it takes you from a clean clone to
a working BET/WIN flow in about ten minutes.

```bash
# From the repository root. Identical in PowerShell, cmd.exe, Git Bash and Linux/macOS.
docker compose up -d --build
```

---

## Table of contents

1. [What the platform does](#1-what-the-platform-does)
2. [Prerequisites](#2-prerequisites)
3. [Configure the environment](#3-configure-the-environment)
4. [Start the platform](#4-start-the-platform)
5. [Demo accounts and sign-in](#5-demo-accounts-and-sign-in)
6. [Try the platform end-to-end](#6-try-the-platform-end-to-end)
7. [Run the automated tests](#7-run-the-automated-tests)
8. [Assumptions, limitations and omitted features](#8-assumptions-limitations-and-omitted-features)
9. [Detailed documentation](#9-detailed-documentation)

---

## 1. What the platform does

| Deliverable | How it is implemented |
|---|---|
| **Player registration** | `POST /api/v1/players` (role `player`) stores the profile and writes a `PlayerRegistered` event to the outbox **in the same transaction**. |
| **Automatic wallet provisioning** | The Users worker publishes the event; the Wallet worker consumes it and creates one wallet per currency (**USD, EUR, BTC**) plus an inbox record, idempotently. |
| **BET and WIN** | A single endpoint, `POST /api/v1/wallets/transactions`, records both. `BET` requires the `player` role, `WIN` requires `admin`. Requests send a **positive** amount; the application derives the sign. |
| **Transaction history** | Ledger entries keep the **signed** amount plus `BalanceBefore` / `BalanceAfter`, so history and balance reconcile. |
| **Correctness under concurrency** | Wallet rows are locked (`UPDLOCK, ROWLOCK`) for the duration of the transaction; unique indexes make bets and payouts idempotent. |
| **Security** | Keycloak realm roles `player` / `admin` drive the policies; the player identity always comes from the token's `sub` claim, never from the request body. |

Four application processes run as separate containers: **Users API**, **Users Worker**, **Wallet API**,
**Wallet Worker** — alongside SQL Server 2022, Keycloak 26.8 and the Azure Service Bus emulator.

---

## 2. Prerequisites

| Requirement | Notes |
|---|---|
| **Docker Desktop** (or Docker Engine + Compose v2) | Invoked as `docker compose` — the legacy `docker-compose` binary is not used |
| **~6 GB free disk** | Four application images (~470 MB each) and two migration images (~2.15 GB each, they carry the .NET SDK) |
| **.NET 10 SDK** *(optional)* | Only needed to run `dotnet test` locally ([§7](#7-run-the-automated-tests)). The `dotnet-ef` tool is only needed for the non-Docker workflow described in the [system documentation](docs/SystemDocs.md#53-running-without-docker-optional) |

**Working directory:** every command in this README is run from the repository root — the folder containing
`MiniWalletPlatform.sln`, `docker-compose.yml` and `.env`.

**Shells:** commands that differ between shells are shown in separate blocks below, labelled `bash` (Linux, macOS
or Git Bash), `powershell` or `bat` (`cmd.exe`). Commands that start with `docker`, `dotnet` or `git` behave
identically in all of them and are labelled *any shell*.

---

## 3. Configure the environment

Create your local environment file from the template:

```bash
# Linux / macOS / Git Bash
cp .env.example .env
```

```powershell
# Windows PowerShell
Copy-Item .env.example .env
```

```bat
:: Windows cmd.exe
copy .env.example .env
```

Open `.env` and replace the placeholders. **Only two values are mandatory**; everything else has a working
default:

| Variable | Required | Purpose |
|---|---|---|
| `MSSQL_SA_PASSWORD` | **Yes** | SQL Server `sa` password, also interpolated into the container connection strings. Must satisfy SQL Server policy: 8+ characters with upper case, lower case, digit and symbol |
| `KEYCLOAK_ADMIN_PASSWORD` | **Yes** | Keycloak bootstrap admin password (admin console only — not a MiniWallet user) |
| `USERS_API_PORT` / `WALLET_API_PORT` | No | Default `5176` / `5070`. They must stay in sync with the Keycloak redirect URIs |
| `KEYCLOAK_PORT`, `MSSQL_PORT`, `SERVICE_BUS_*_PORT` | No | Default `8080`, `1433`, `5672`, `5300` |
| `ConnectionStrings__*`, `SERVICE_BUS_CONNECTION_STRING` | No | Used **only** by the tests and non-Docker runs; containers get their own values from `docker-compose.yml` |

The full variable reference is in [SystemDocs §5](docs/SystemDocs.md#51-env-variables).

---

## 4. Start the platform

```bash
# Any shell, from the repository root.
docker compose up -d --build
```

The first run builds the six images and downloads the SQL Server, Keycloak and Service Bus emulator images.
Afterwards, `docker compose up -d` starts in seconds.

Check progress:

```bash
# Any shell, from the repository root.
docker compose ps -a
```

Expected state after ~2 minutes:

| Container | Expected |
|---|---|
| `miniwallet-sqlserver`, `miniwallet-keycloak` | running, **healthy** |
| `miniwallet-servicebus-emulator` | running |
| `sqlserver-init`, `users-migrations`, `wallet-migrations` | **Exited (0)** — one-shot jobs, this is correct |
| `users-api`, `wallet-api` | running, healthy |
| `users-worker`, `wallet-worker` | running |

Startup is gated: SQL Server becomes healthy → databases are created → migrations apply → APIs and workers
start (APIs also wait for a healthy Keycloak).

### Service URLs

| Service | URL | Notes |
|---|---|---|
| **Keycloak** | <http://localhost:8080> | Admin console at `/admin`; realm `miniwallet` |
| **Users Swagger** | <http://localhost:5176/swagger> | Player profile endpoints |
| **Wallet Swagger** | <http://localhost:5070/swagger> | Wallets, BET/WIN, transaction history |
| Service Bus emulator health | <http://localhost:5300/health> | Optional sanity check |

To stop, or to start over with empty databases:

```bash
# Any shell, from the repository root.
docker compose down          # stop, keep data
docker compose down -v       # stop and delete volumes: databases and re-imported realm are recreated next start
```

---

## 5. Demo accounts and sign-in

Two accounts are seeded by the Keycloak **realm import**
([deploy/keycloak/realm/miniwallet-realm.json](deploy/keycloak/realm/miniwallet-realm.json)) and were verified
against the running identity provider:

| Username | Password | Realm role | Can do |
|---|---|---|---|
| **`player1`** | **`Player123!`** | `player` | Create/read/update own profile, read own wallets and history, place `BET`s |
| **`admin1`** | **`Admin123!`** | `admin` | Read any player's profile, wallets and history, settle a bet with a `WIN` |

These are **local development credentials only**. The Keycloak username/password in `.env` is the separate admin
console bootstrap account (master realm) and cannot call the APIs.

### Sign in

Both Swagger UIs use the same public client (`miniwallet-swagger`) with **Authorization Code + PKCE**, so the
password grant is unavailable — you sign in through the browser, which is exactly what the Swagger UI does.

1. Open <http://localhost:5176/swagger>.
2. Click **Authorize** (top right).
3. In the `oauth2 (OAuth2, authorizationCode with PKCE)` section, leave the `openid` and `profile` scopes
   selected and click **Authorize**. A Keycloak login page opens in a popup.
4. Sign in with `player1` / `Player123!`.
5. The popup closes and the dialog reports the authorization. Close it — operations now show a padlock and
   requests carry a bearer token.

Repeat the same steps in <http://localhost:5070/swagger>, signing in as `player1` for player operations or
`admin1` for admin operations.

> Access tokens live **300 seconds**. When calls start returning **401**, click **Authorize** again. To switch
> account, use **Authorize → Logout** and sign in with the other user.

---

## 6. Try the platform end-to-end

The walkthrough below exercises every deliverable in order. All of it happens in the two Swagger UIs; no extra
tooling is required.

### Step 1 — Register the player profile (Users Swagger, as `player1`)

1. Open <http://localhost:5176/swagger> and authorize as `player1` ([§5](#5-demo-accounts-and-sign-in)).
2. Expand **`POST /api/v1/players`** → **Try it out**.
3. Send:

   ```json
   {
     "displayName": "Player One",
     "email": "player1@miniwallet.local"
   }
   ```

4. **Expected: `201 Created`** with the new profile. Copy the `id` — this is the `playerId` used later.

   On a re-run the profile already exists, so the response is `409` with code `player_profile_exists`; read it
   with **`GET /api/v1/players/me`** instead.

The profile row and a `PlayerRegistered` outbox message are committed in one transaction, which is what starts
the asynchronous provisioning in the next step.

### Step 2 — Watch the wallets appear (Wallet Swagger, as `player1`)

1. Open <http://localhost:5070/swagger> and authorize as `player1`.
2. Expand **`GET /api/v1/wallets/me`** → **Try it out** → **Execute**.
3. **Expected: `200 OK`** with three wallets — `USD`, `EUR` and `BTC` — each starting at balance `0`.

Provisioning is asynchronous and normally completes within a few seconds. If you call too early you get `404`
with code `wallets_not_found`; simply execute again. (Behind the scenes: the Users worker published the event
from the outbox, the Wallet worker consumed it and created the three wallets plus an inbox record in one
transaction.)

### Step 3 — Place a BET (Wallet Swagger, as `player1`)

1. Still in the Wallet Swagger, expand **`POST /api/v1/wallets/transactions`** → **Try it out**.
2. Send (note: the amount is **positive**):

   ```json
   {
     "type": "BET",
     "currency": "USD",
     "amount": 10,
     "referenceId": "bet-10001"
   }
   ```

3. **Expected: `201 Created`**, with `"type": "BET"`, **`"amount": -10`** and `balanceAfter = balanceBefore - 10`.

Notes:

- `referenceId` is your idempotency key. Repeating this exact call returns **`409`** with code
  `bet_reference_exists` instead of creating a second ledger entry.
- The wallet is always resolved from the token, so a BET can never touch another player's money. Supplying a
  `playerId` that is not yours returns **`403`** `player_id_mismatch`.

> A freshly provisioned wallet has a zero balance, so a BET of 10 will fail with **`400`**
> `domain_rule_violation` ("Wallet balance cannot become negative"). To see the credit path first, continue to
> step 4 and record a `WIN`, then return here. The automated tests in [§7](#7-run-the-automated-tests) cover a
> BET from a funded wallet.

### Step 4 — Settle it with a WIN (Wallet Swagger, as `admin1`)

1. In the Wallet Swagger click **Authorize → Logout**, then authorize as `admin1` / `Admin123!`.
2. Expand **`POST /api/v1/wallets/transactions`** → **Try it out** and send:

   ```json
   {
     "type": "WIN",
     "currency": "USD",
     "amount": 20,
     "referenceId": "bet-10001",
     "playerId": "<the playerId from step 1>"
   }
   ```

3. **Expected: `201 Created`**, with `"type": "WIN"` and **`"amount": 20`** (positive).

Rules enforced here:

- `WIN` requires the `admin` role; a player token gets **`403`**.
- `playerId` is mandatory for a WIN — omitting it returns **`400`** `player_id_required`.
- The `referenceId` must match an existing bet **on that wallet and currency**, otherwise `404` `bet_not_found`,
  `400` `bet_not_owned` / `400` `bet_currency_mismatch`.
- A bet can be settled **once**; a second WIN returns **`409`** `bet_already_settled`.

### Step 5 — Inspect the transaction history

**As the player** (authorize as `player1`) — `GET /api/v1/wallets/me/transactions`, optionally with
`?currency=USD|EUR|BTC` and `?take=` (default 50, capped at 200).

**As the admin** (authorize as `admin1`) — `GET /api/v1/wallets/{playerId}/transactions`.

**Expected: `200 OK`** with the entries newest first. Each entry carries the signed amount and the balance
before/after it was applied:

```json
{
  "walletId": "…",
  "playerId": "…",
  "currency": "USD",
  "type": "WIN",
  "amount": 20.00000000,
  "balanceBefore": 0.00000000,
  "balanceAfter": 20.00000000,
  "referenceId": "bet-10001",
  "createdAt": "…"
}
```

Because `BalanceAfter = BalanceBefore + Amount` holds for every entry, summing the signed amounts reproduces the
current wallet balance — the reconciliation rule described in [SystemDocs §9.5](docs/SystemDocs.md#95-invariants).

### Step 6 — Confirm the role boundaries (optional)

| Call | As `player1` | As `admin1` |
|---|---|---|
| `GET /api/v1/players/me` | **200** | **403** (no player profile) |
| `GET /api/v1/players/{playerId}` | **403** | **200** |
| `GET /api/v1/wallets/me` | **200** | **403** |
| `GET /api/v1/wallets/{playerId}` | **403** | **200** |
| `POST /transactions` `type=BET` | **201** | **403** |
| `POST /transactions` `type=WIN` | **403** | **201** |

---

## 7. Run the automated tests

The suite needs the **.NET 10 SDK** and a reachable SQL Server. With the stack from [§4](#4-start-the-platform)
running, `localhost:1433` is already exposed:

```bash
# Any shell, from the repository root.
dotnet test MiniWalletPlatform.sln
```

Expected: **184 tests passing** — Users 38, Wallet 146.

```bash
# Any shell, from the repository root — one project at a time.
dotnet test tests/Users.Tests/Users.Tests.csproj
dotnet test tests/Wallet.Tests/Wallet.Tests.csproj
```

The concurrency, locking and ledger-reconciliation tests run against **real SQL Server**, never mocks. They use
separate databases (`MiniWallet_Users_Tests`, `MiniWallet_Wallet_Tests`) and **skip with a reason** when no
server is reachable. The Wallet test database is created automatically; the Users one must exist beforehand:

```bash
# Any shell, from the repository root, with the stack running. Replace the password placeholder.
docker exec miniwallet-sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "<MSSQL_SA_PASSWORD>" -C -Q "IF DB_ID(N'MiniWallet_Users_Tests') IS NULL CREATE DATABASE [MiniWallet_Users_Tests];"
```

Full test breakdown and troubleshooting are in [SystemDocs §11](docs/SystemDocs.md#11-tests).

---

## 8. Assumptions, limitations and omitted features

### Assumptions

- Keycloak is the identity provider and the OIDC `sub` claim is the stable identity used by both services.
- A player profile exists before wallets do; wallets are provisioned by the async Users → Wallet event flow.
- Each service owns its database. Locally both live on one SQL Server instance, but nothing in the code requires
  that.
- Transaction amounts are always submitted as positive magnitudes; direction belongs to the transaction type.
- The Service Bus emulator delivers **at least once**, so consumers are idempotent (inbox + unique indexes).

### Intentionally omitted

| Not implemented | Why / scope |
|---|---|
| `DEPOSIT`, `WITHDRAWAL`, `REFUND`, `BONUS`, `JACKPOT` | The assessment requires only `BET` and `WIN`. The type is stored as text, so new kinds need no schema change |
| Payment gateway or funding endpoints | No external money movement in scope |
| Wallet event publishing / reconciliation worker | The emulator declares `wallet-events` and reconciliation entities, but no application code uses them |
| Refresh tokens, token renewal | Swagger re-authorizes every 300 s |
| Pagination beyond `take` | History is capped at 200 entries |
| `GET /transactions/{id}` | Transactions are read through the history endpoint |
| Health-check endpoints on the APIs | Container healthchecks use a raw TCP probe |
| Production hardening | Keycloak runs `start-dev`, SQL Server uses the `sa` account, and traffic inside the network is plain HTTP |

### Known behaviours that look like errors

- **Service Bus emulator logs.** The emulator prints `WRN "Enrich entity partially failed"`, `ERR "Gateway
  Management … NotImplementedException"` and `FTL "failed to report load to Winfab runtime"` on a fixed 30 s /
  3 min cadence, plus `IdleTimerExpired` warnings when AMQP links go idle. These come from the emulator's own
  management-plane stubs, not from this application, and they do not affect delivery. Real problems surface in
  the worker logs instead (`Failed to publish outbox message`, `Abandoning message`, `Dead-lettering`).
- **`wallet-worker` logs one `Connection refused` at cold start** if it starts before the emulator opens port
  5672. The processor retries and the message is delivered; it is not a data loss.
- **`409` on `POST /api/v1/players`** on a second run is expected — see step 1.

Troubleshooting for auth, migrations and ports is in [SystemDocs §13](docs/SystemDocs.md#13-troubleshooting).

---

## 9. Detailed documentation

| Document | Contents |
|---|---|
| [docs/SystemDocs.md](docs/SystemDocs.md) | **Main technical reference** — architecture, Clean Architecture layers, service responsibilities, Outbox/Inbox design, SQL Server locking and concurrency, ledger and reconciliation, Service Bus configuration, authentication/authorization details, deployment reference, full API and error-code tables |
| [docs/architecture.md](docs/architecture.md) | Sequence diagrams (registration → provisioning, BET, WIN, outbox lifecycle), ERD, reconciliation SQL |
| [docs/api-examples.http](docs/api-examples.http) | Copy/paste request collection for the VS Code / JetBrains REST Client, including negative cases |
| [tools/MiniWallet.TestConsole/README.md](tools/MiniWallet.TestConsole/README.md) | Optional Windows WinForms utility for manual and concurrent BET/WIN testing (developer tool, not deployed) |
| [deploy/](deploy) | Keycloak realm import, Service Bus emulator entities, SQL database initialisation |
