# MiniWallet Platform — Architecture Reference

Companion to [SystemDocs.md](SystemDocs.md) and the [README](../README.md). Every diagram and query below
reflects the implementation in `src/`; the narrative design notes live in
[SystemDocs.md](SystemDocs.md).

- [1. System context](#1-system-context)
- [2. Component and dependency map](#2-component-and-dependency-map)
- [3. Player registration and wallet provisioning](#3-player-registration-and-wallet-provisioning)
- [4. BET sequence](#4-bet-sequence)
- [5. WIN sequence](#5-win-sequence)
- [6. Ledger reconciliation](#6-ledger-reconciliation)
- [7. Outbox lifecycle](#7-outbox-lifecycle)
- [8. Error and validation flow](#8-error-and-validation-flow)
- [9. Entity relationship model](#9-entity-relationship-model)

---

## 1. System context

```mermaid
flowchart TB
    actor_player([Player<br/>role: player])
    actor_admin([Administrator<br/>role: admin])

    subgraph platform["MiniWallet Platform (docker compose)"]
        usersApi["Users API<br/>:5176"]
        walletApi["Wallet API<br/>:5070"]
        usersWorker["Users Worker"]
        walletWorker["Wallet Worker"]
    end

    keycloak[("Keycloak<br/>realm miniwallet<br/>:8080")]
    sql[("SQL Server 2022<br/>MiniWallet_Users<br/>MiniWallet_Wallet")]
    broker[("Service Bus emulator<br/>topic player-events<br/>:5672")]

    actor_player -->|OIDC login| keycloak
    actor_admin -->|OIDC login| keycloak
    actor_player -->|Bearer JWT| usersApi
    actor_player -->|Bearer JWT| walletApi
    actor_admin -->|Bearer JWT| walletApi

    usersApi -->|JWKS / discovery| keycloak
    walletApi -->|JWKS / discovery| keycloak
    usersApi --> sql
    walletApi --> sql
    usersWorker --> sql
    walletWorker --> sql
    usersWorker -->|publish| broker
    broker -->|consume| walletWorker
```

**Boundaries**

- The two services share **no database table** and make **no synchronous HTTP calls** to each other.
- Keycloak is the only source of identity; both APIs validate tokens independently.
- The broker is the only integration channel, and delivery is at-least-once.

---

## 2. Component and dependency map

### 2.1 Users Service

```mermaid
flowchart LR
    subgraph API["Users.Api"]
        PC[PlayersController] --> PPS[PlayerProfileService]
        PC --> VAL[FluentValidation validators]
        PC --> RE[ResultExtensions → ProblemDetails]
        PC --> AE[AuthenticationExtensions<br/>PlayerOnly / AdminOnly]
        PC --> DEH[DomainExceptionHandler]
    end

    subgraph APP["Users.Application"]
        PPS --> IUC[IUsersDbContext]
        PPS --> OB[OutboxMessage.Create]
        PPS --> EV[PlayerRegisteredEvent]
    end

    subgraph DOM["Users.Domain"]
        PPS --> P[Player aggregate]
    end

    subgraph INF["Users.Infrastructure"]
        IUC -.implemented by.-> UDB[UsersDbContext]
        OPR[OutboxProcessor] --> UDB
        OPR --> IEP[IEventPublisher]
        SBP[ServiceBusEventPublisher] -.implements.-> IEP
    end

    subgraph WRK["Users.Worker"]
        OPW[OutboxPublisherWorker] --> OPR
    end
```

| Component | Responsibility |
|---|---|
| `PlayersController` | HTTP surface; takes the subject from the token, never from the body |
| `PlayerProfileService` | Create/get/update profile; writes profile **and** outbox row in one `SaveChanges` |
| `Player` | Validates subject, display name, email; owns profile updates |
| `UsersDbContext` | EF Core model, migrations, SQL Server |
| `OutboxPublisherWorker` | Polls every `PollIntervalSeconds`, one scope per pass |
| `OutboxProcessor` | Atomic lease claim, publish, conditional complete/fail |
| `ServiceBusEventPublisher` | Sends to the configured topic with `MessageId`/`Subject` metadata |

### 2.2 Wallet Service

```mermaid
flowchart LR
    subgraph API["Wallet.Api"]
        WC[WalletsController] --> WS[WalletService]
        WC --> POL[Authorization policies<br/>BET→player, WIN→admin]
        WC --> RE[ResultExtensions → ProblemDetails]
    end

    subgraph APP["Wallet.Application"]
        WS --> IWC[IWalletDbContext]
        WPS[WalletProvisioningService] --> IWC
        H[PlayerRegisteredMessageHandler] --> WPS
    end

    subgraph DOM["Wallet.Domain"]
        WS --> W[Wallet aggregate]
        WS --> WT[WalletTransaction]
        WPS --> INB[InboxMessage]
    end

    subgraph INF["Wallet.Infrastructure"]
        IWC -.implemented by.-> WDB[WalletDbContext<br/>ExecuteWithWalletLockAsync]
        PROC[ServiceBusProcessor<br/>PeekLock, no auto-complete]
    end

    subgraph WRK["Wallet.Worker"]
        PW[WalletProvisioningWorker] --> PROC
        PW --> H
    end
```

| Component | Responsibility |
|---|---|
| `WalletsController` | Transaction endpoint plus player/admin read routes; role decided by transaction type |
| `WalletService` | Signing, BET/WIN use cases, history queries, subject → player resolution |
| `WalletProvisioningService` | Idempotent creation of the USD/EUR/BTC wallet set + inbox row |
| `Wallet` | Balance mutation; refuses negative balances |
| `WalletTransaction` | Validates the type's direction and `BalanceAfter = BalanceBefore + Amount` |
| `WalletDbContext` | EF Core model plus the row-locking transaction helper |
| `WalletProvisioningWorker` | PeekLock receive loop; complete / abandon / dead-letter decisions |
| `PlayerRegisteredMessageHandler` | Payload validation and outcome mapping, free of Service Bus types |

---

## 3. Player registration and wallet provisioning

```mermaid
sequenceDiagram
    autonumber
    actor P as Player (JWT sub=S)
    participant UA as Users.Api
    participant UDB as MiniWallet_Users
    participant UW as Users.Worker
    participant SB as player-events
    participant WW as Wallet.Worker
    participant WDB as MiniWallet_Wallet

    P->>UA: POST /api/v1/players {displayName, email}
    UA->>UA: Authorize policy = player
    UA->>UA: FluentValidation (name/email)
    UA->>UDB: SELECT Players WHERE SubjectId = S
    alt profile exists
        UA-->>P: 409 player_profile_exists
    else new profile
        UA->>UA: Player.Create(S, …)
        UA->>UDB: BEGIN (implicit)
        UA->>UDB: INSERT Players
        UA->>UDB: INSERT OutboxMessages (PlayerRegistered)
        UA->>UDB: COMMIT
        UA-->>P: 201 Created
    end

    loop every Outbox:PollIntervalSeconds
        UW->>UDB: UPDATE TOP(n) … UPDLOCK, READPAST<br/>SET LockedBy/LockedUntil (claim)
        UW->>SB: Send MessageId, Subject=PlayerRegistered
        alt publish succeeded
            UW->>UDB: UPDATE … SET ProcessedAt=now<br/>WHERE LockedBy=claim
        else publish failed
            UW->>UDB: SET LastError, AttemptCount+1, NextAttemptAt
        end
    end

    SB->>WW: deliver (PeekLock, at-least-once)
    WW->>WDB: SELECT InboxMessages WHERE MessageId
    alt already processed
        WW->>WDB: (nothing)
        WW-->>SB: complete
    else new message
        WW->>WDB: BEGIN
        WW->>WDB: INSERT Wallets × USD/EUR/BTC
        WW->>WDB: INSERT InboxMessages
        WW->>WDB: COMMIT
        WW-->>SB: complete
    end
```

Key properties:

- The profile and its event are **atomic** — there is no window where a profile exists without an unprocessed event.
- Publishing is **retried** until `ProcessedAt` is set; the event survives process restarts.
- Provisioning is **idempotent**: the inbox primary key and unique wallet indexes absorb duplicate deliveries.

---

## 4. BET sequence

```mermaid
sequenceDiagram
    autonumber
    actor P as Player (JWT sub=S)
    participant WC as WalletsController
    participant WS as WalletService
    participant DB as MiniWallet_Wallet

    P->>WC: POST /api/v1/wallets/transactions<br/>{type:BET, currency, amount>0, referenceId}
    WC->>WC: WalletTransactionType.From("BET")
    WC->>WC: Authorize policy = player
    alt missing player role
        WC-->>P: 403
    end
    WC->>WS: PlaceBetAsync(S, request)
    WS->>DB: SELECT PlayerId FROM Wallets<br/>WHERE SubjectId=S AND Currency=…
    alt wallet not found
        WS-->>P: 404 wallet_not_found
    end
    opt request.playerId supplied
        WS->>WS: compare with resolved player id
        alt different player
            WS-->>P: 403 player_id_mismatch
        end
    end
    WS->>WS: Money.EnsurePositive(amount)<br/>signed = -amount (Debit)
    WS->>DB: BEGIN TRANSACTION
    WS->>DB: SELECT * FROM Wallets WITH (UPDLOCK, ROWLOCK)
    alt insufficient balance
        WS->>DB: ROLLBACK
        WS-->>P: 400 domain_rule_violation
    end
    WS->>WS: wallet.Debit(amount)
    WS->>DB: INSERT WalletTransactions<br/>(Amount=-amount, BalanceBefore, BalanceAfter)
    WS->>DB: COMMIT
    WS-->>WC: Result.Success
    WC-->>P: 201 Created (amount is negative)
```

Duplicate handling: a second BET with the same `(wallet, BET, referenceId)` violates the unique index; the
service maps that `DbUpdateException` to **409 `bet_reference_exists`**.

---

## 5. WIN sequence

```mermaid
sequenceDiagram
    autonumber
    actor A as Admin (JWT sub=S)
    participant WC as WalletsController
    participant WS as WalletService
    participant DB as MiniWallet_Wallet

    A->>WC: POST /api/v1/wallets/transactions<br/>{type:WIN, currency, amount>0, referenceId, playerId}
    WC->>WC: Authorize policy = admin
    alt missing admin role
        WC-->>A: 403
    end
    WC->>WS: RecordWinAsync(playerId, request)
    alt playerId missing
        WS-->>A: 400 player_id_required
    end
    WS->>DB: BEGIN TRANSACTION
    WS->>DB: SELECT * FROM Wallets WITH (UPDLOCK, ROWLOCK)
    alt wallet not found
        WS->>DB: ROLLBACK
        WS-->>A: 404 wallet_not_found
    end
    WS->>DB: lookup BET by (WalletId, referenceId)
    alt bet not on this wallet
        WS->>DB: check same player / other player
        WS-->>A: 404 bet_not_found / 400 bet_not_owned / 400 bet_currency_mismatch
    end
    alt already settled (WIN exists for reference)
        WS->>DB: ROLLBACK
        WS-->>A: 409 bet_already_settled
    end
    WS->>WS: wallet.Credit(amount)
    WS->>DB: INSERT WalletTransactions<br/>(Amount=+amount, BalanceBefore, BalanceAfter)
    WS->>DB: COMMIT
    WC-->>A: 201 Created (amount is positive)
```

The settlement check runs **inside** the wallet row lock, so two concurrent payouts of the same bet cannot both
pass; exactly one commits and the other gets a conflict.

---

## 6. Ledger reconciliation

Read-only audit queries (safe to run against `MiniWallet_Wallet`).

### 6.1 Per-transaction invariant

```sql
-- Must return 0
SELECT COUNT(*) AS Violations
FROM dbo.WalletTransactions
WHERE BalanceAfter <> BalanceBefore + Amount;
```

### 6.2 Continuity under the row lock

Each entry must start where the previous one ended.

```sql
WITH ordered AS (
    SELECT WalletId,
           BalanceBefore,
           BalanceAfter,
           LAG(BalanceAfter) OVER (PARTITION BY WalletId ORDER BY CreatedAt, Id) AS PreviousAfter
    FROM dbo.WalletTransactions
)
SELECT COUNT(*) AS BrokenChains
FROM ordered
WHERE PreviousAfter IS NOT NULL
  AND BalanceBefore <> PreviousAfter;
```

### 6.3 Balance against the ledger

`OpeningBalance` is the `BalanceBefore` of the earliest entry for the wallet (0 when the ledger is empty).

```sql
WITH first_entry AS (
    SELECT WalletId,
           BalanceBefore AS OpeningBalance,
           ROW_NUMBER() OVER (PARTITION BY WalletId ORDER BY CreatedAt, Id) AS Position
    FROM dbo.WalletTransactions
),
ledger AS (
    SELECT WalletId, SUM(Amount) AS SignedSum
    FROM dbo.WalletTransactions
    GROUP BY WalletId
)
SELECT w.PlayerId,
       w.Currency,
       w.Balance,
       ISNULL(f.OpeningBalance, 0)                               AS OpeningBalance,
       ISNULL(l.SignedSum, 0)                                    AS SignedSum,
       CASE WHEN w.Balance = ISNULL(f.OpeningBalance, 0) + ISNULL(l.SignedSum, 0)
            THEN 'OK' ELSE 'MISMATCH' END                        AS Reconciliation
FROM dbo.Wallets AS w
LEFT JOIN first_entry AS f ON f.WalletId = w.Id AND f.Position = 1
LEFT JOIN ledger       AS l ON l.WalletId = w.Id;
```

### 6.4 Example

| Operation | Stored `Amount` | `BalanceBefore` | `BalanceAfter` |
|---|---|---|---|
| Opening balance +100 | `+100` | `0` | `100` |
| BET −10 | `-10` | `100` | `90` |
| WIN +20 | `+20` | `90` | `110` |

`0 + 100 + (-10) + 20 = 110` → matches `Wallets.Balance`.

---

## 7. Outbox lifecycle

```mermaid
flowchart TD
    A[Profile committed<br/>with OutboxMessage] --> B{ProcessedAt is null<br/>and NextAttemptAt due<br/>and lease free?}
    B -- No --> Z[Left for a later pass]
    B -- Yes --> C[Claim:<br/>UPDLOCK + READPAST<br/>set LockedBy / LockedUntil]
    C --> D{Publish to topic}
    D -- Success --> E{Claim token still<br/>the owner?}
    E -- Yes --> F[Set ProcessedAt<br/>row is done]
    E -- No --> G[Leave untouched:<br/>lease was reclaimed]
    D -- Failure --> H{Claim token still<br/>the owner?}
    H -- Yes --> I[Set LastError,<br/>AttemptCount + 1,<br/>NextAttemptAt += backoff]
    H -- No --> G
    I --> B
    F --> Z
```

Backoff: `2^attempt` seconds capped at 60 s. Claim lease: `Outbox:LeaseSeconds` (default 60 s).
Because the claim is a single autocommitted statement, no transaction is held open while the broker call runs.

---

## 8. Error and validation flow

```mermaid
flowchart TD
    REQ[HTTP request] --> AUTH{Token valid?}
    AUTH -- No --> R401[401 Unauthorized]
    AUTH -- Yes --> ROLE{Required role?}
    ROLE -- No --> R403[403 Forbidden]
    ROLE -- Yes --> BIND{Model binding<br/>and FluentValidation<br/>Users API only}
    BIND -- Invalid --> R400V[400 validation problem<br/>errors dictionary]
    BIND -- Valid --> APP[Application service]
    APP --> DOM{Domain rule holds?}
    DOM -- No --> DEX[DomainException]
    DEX --> R400D[400 domain_rule_violation]
    DOM -- Yes --> SAVE{SaveChanges succeeds?}
    SAVE -- Unique violation --> MAP{Duplicate of what?}
    MAP -- "BET reference" --> C409A[409 bet_reference_exists]
    MAP -- "WIN settlement" --> C409B[409 bet_already_settled]
    MAP -- "player subject" --> C409C[409 player_profile_exists]
    SAVE -- Other DB error --> R500[500 unhandled]
    SAVE -- OK --> OK[200 / 201]
```

Where each check lives:

| Check | Layer | Outcome |
|---|---|---|
| Token signature, issuer, audience, lifetime | API (JwtBearer) | 401 |
| Role policy | API (`RequireRole`) | 403 |
| Request shape (display name, email) | Application (FluentValidation) | 400 validation problem |
| Identity ownership (`player_id_mismatch`) | Application (`WalletService`) | 403 with `code` |
| Business rules (amount, currency, type, balance, settlement) | Domain + Application | 400/404/409 with `code` |
| Uniqueness (references, subject, inbox) | Database indexes | mapped to 409 or treated as duplicate |

`DomainException` is converted by `DomainExceptionHandler` (`IExceptionHandler`) into a `ProblemDetails` body
with `code = domain_rule_violation`.

---

## 9. Entity relationship model

Two separate databases; `Wallet.PlayerId` is a logical reference to `Players.Id` with no cross-database FK.

```mermaid
erDiagram
    PLAYERS {
        uniqueidentifier Id PK
        nvarchar_128 SubjectId UK
        nvarchar_100 DisplayName
        nvarchar_256 Email
        datetimeoffset CreatedAt
        datetimeoffset UpdatedAt
    }

    OUTBOX_MESSAGES {
        uniqueidentifier Id PK
        nvarchar_200 Type
        nvarchar_max Payload
        datetimeoffset OccurredAt
        datetimeoffset ProcessedAt
        int AttemptCount
        datetimeoffset NextAttemptAt
        nvarchar_2000 LastError
        nvarchar_200 LockedBy
        datetimeoffset LockedUntil
    }

    WALLETS {
        uniqueidentifier Id PK
        uniqueidentifier PlayerId
        nvarchar_128 SubjectId
        nvarchar_3 Currency
        decimal_18_8 Balance
        datetimeoffset CreatedAt
        datetimeoffset UpdatedAt
    }

    WALLET_TRANSACTIONS {
        uniqueidentifier Id PK
        uniqueidentifier WalletId FK
        uniqueidentifier PlayerId
        nvarchar_16 Type
        decimal_18_8 Amount
        decimal_18_8 BalanceBefore
        decimal_18_8 BalanceAfter
        nvarchar_128 ReferenceId
        datetimeoffset CreatedAt
    }

    INBOX_MESSAGES {
        nvarchar_200 MessageId PK
        nvarchar_200 EventType
        datetimeoffset ProcessedAt
    }

    WALLETS ||--o{ WALLET_TRANSACTIONS : "has"
```

Index summary:

| Table | Index | Type |
|---|---|---|
| `Players` | `(SubjectId)` | unique |
| `OutboxMessages` | `(NextAttemptAt, LockedUntil) WHERE ProcessedAt IS NULL` | filtered |
| `Wallets` | `(PlayerId, Currency)` | unique |
| `Wallets` | `(SubjectId, Currency) WHERE SubjectId <> ''` | filtered unique |
| `WalletTransactions` | `(WalletId, Type, ReferenceId)` | unique |
| `WalletTransactions` | `(WalletId, CreatedAt)`, `(PlayerId, CreatedAt)` | non-unique |
