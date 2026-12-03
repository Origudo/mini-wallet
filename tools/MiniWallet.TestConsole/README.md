# MiniWallet Test Console (Phase A)

A small Windows Forms utility for manually exercising the MiniWallet Users and Wallet APIs: it shows a
player's balances and ledger, fires configurable batches of concurrent `BET`/`WIN` requests, and compares the
wallet balance the API reports after a run with the balance the accepted requests should have produced.

It is a **developer tool**, not part of the platform:

- it lives under `tools/`, is not referenced by any production project, and references none of them;
- it is not built or started by `docker-compose.yml`, and the Dockerfile still builds only the service projects;
- it talks to the running APIs exclusively over HTTP with a real Keycloak-issued access token, so authorization
  and every business rule are enforced by the services, not by the console.

Phase A deliberately contains no SignalR, live monitoring, centralized logging or automated test orchestration.

---

## 1. Prerequisites

| Requirement | Notes |
|---|---|
| Windows | Windows Forms UI (`net10.0-windows`). |
| .NET 10 SDK | Pinned by [`global.json`](../../global.json); `dotnet --version` must resolve to 10.x. |
| Running platform | `docker compose up -d` from the repository root; Users API on `http://localhost:5176`, Wallet API on `http://localhost:5070`, Keycloak on `http://localhost:8080`. |
| A Keycloak account | `player1` / `Player123!` (role `player`) and `admin1` / `Admin123!` (role `admin`) are seeded by the realm import. |
| A player profile + wallets | See step 2; wallets are provisioned asynchronously after the profile is created. |

---

## 2. Getting an access token

The console **does not run a login flow**. It accepts a Keycloak access token that you already obtained, keeps
it in memory only, and never logs or displays it.

This is intentional: the realm's public client (`miniwallet-swagger`) has `directAccessGrantsEnabled` disabled
and its valid redirect URIs are the two Swagger pages only, so there is no supported way for a desktop process to
complete the Authorization Code + PKCE flow without changing Keycloak configuration. Tokens are therefore taken
from an authenticated Swagger session — the same approach documented in
[`docs/api-examples.http`](../../docs/api-examples.http).

1. Open <http://localhost:5176/swagger> (Users API) or <http://localhost:5070/swagger> (Wallet API).
2. Click **Authorize**, sign in with `player1` or `admin1`, and close the dialog.
3. Execute any operation (for example `GET /api/v1/wallets/me`, or `POST /api/v1/players` the first time).
4. Open the browser developer tools (**F12**) → **Network**:
   - select the API request and copy the value after `Bearer ` in its `Authorization` request header, **or**
   - select the `token` request made by Swagger and copy `access_token` from its JSON response.
5. Paste it into **Authentication → token box** and press **Use token**. The box is cleared immediately; the
   status line then shows the user name, realm roles, subject and remaining lifetime.

Tokens issued by this realm are valid for **300 seconds**. The console counts the remaining time down and
disables writes once the token expires — paste a fresh token to continue.

If the player has no profile yet, create one once through the Users Swagger
(`POST /api/v1/players`, role `player`) and wait a few seconds for the Wallet worker to provision the USD, EUR
and BTC wallets. The console surfaces `404 player_not_found` / `wallets_not_found` when that has not happened.

---

## 3. Build and run

```powershell
# from the repository root
dotnet build "tools\MiniWallet.TestConsole\MiniWallet.TestConsole.csproj"

dotnet run --project "tools\MiniWallet.TestConsole"
```

The project is part of `MiniWalletPlatform.sln` (solution folder `tools`), so it can also be started from
Visual Studio. It is intentionally excluded from the Docker build.

---

## 4. Using the console

### API endpoints (header)

| Field | Default | Purpose |
|---|---|---|
| Users API | `http://localhost:5176` | Player profile lookup. |
| Wallet API | `http://localhost:5070` | Balances, ledger and transactions. |

Both must be absolute `http://` or `https://` URLs. They match the host ports published by
`docker-compose.yml` (`USERS_API_PORT`, `WALLET_API_PORT`).

### Authentication (header)

`Use token` parses the JWT payload (no signature validation — the APIs validate it), shows the user, roles,
subject and expiry, and enables the operations the role allows. `Sign out` discards the token and clears the
wallet data from the session. The token is never written to disk, logged or shown again.

### Player (header)

The **Player ID** is the player profile id owned by the Users service (it is also the `playerId` on every
wallet). For a `player` token the console resolves it automatically from `GET /api/v1/players/me` and from the
wallets response; the field is read-only. An `admin` token types or pastes any player id and **Resolve** shows
that player's display name and e-mail.

### Player & Wallet tab

- **Refresh balances / Refresh transactions** call `GET /api/v1/wallets/me` and
  `GET /api/v1/wallets/me/transactions` for a player, or the `{playerId}` variants for an admin.
- Balances are shown per currency (USD, EUR, BTC); history is newest first with the signed ledger amount and the
  balance before/after each entry.
- The currency filter is optional; `take` is capped by the API at 200.

### BET Simulator tab (player role)

| Control | Meaning |
|---|---|
| Currency / Amount | Wallet currency and the **positive** stake; the API derives the debit sign. |
| Concurrent requests | 1–500 requests started together with `Task.WhenAll`. |
| Unique referenceId per request | Each request gets `{prefix}-{guid}`, i.e. an independent bet. |
| Reuse one referenceId | Every request sends the same reference — the duplicate-request test. |
| Reference prefix / shared reference | Prefix for generated ids, or the exact id to reuse (**Generate** fills one). |

Start fires all requests together, streams each result into the grid (HTTP status, error code, message, elapsed
ms, balance after) and fills the aggregates: total, succeeded, rejected, cancelled/error and wall-clock time.

### WIN Simulator tab (admin role)

Requires an admin token and a target player id. Select the currency, paste the `referenceId` of an **existing**
BET of that player and currency, set the payout and the number of concurrent requests. Every request references
that same BET so the duplicate-settlement protection is exercised. The console never invents a WIN reference.

### Results tab

Shows the last run in detail, plus **Balance verification**:

| Field | Meaning |
|---|---|
| Starting balance | Balance of the run currency captured before the first request. |
| Ledger delta | Sum of the signed `amount` values returned by accepted (`201`) requests. |
| Expected balance | Starting balance + ledger delta. |
| Actual balance | Balance read back from `GET /api/v1/wallets/...` after the run. |
| Difference | Actual − expected; **Match** when it is exactly zero. |

`Refresh balance`, `Refresh transactions` and `Clear results` operate on the same tab. A run automatically
refreshes balances and history and switches to this tab.

---

## 5. Supported testing scenarios

| # | Scenario | How to run it in the console | Expected result |
|---|---|---|---|
| 1 | Concurrent BETs with different reference IDs | BET tab · **Unique referenceId** · amount within balance · concurrency 10 | One `201` per request; balance drops by `concurrency × amount`; verification shows **Match**. |
| 2 | Concurrent BETs with the same reference ID | BET tab · **Reuse one referenceId** · any concurrency > 1 | Exactly one `201`; the rest `409 bet_reference_exists`; balance drops by one stake. |
| 3 | Concurrent WINs for the same BET | WIN tab · admin token · target player · the BET reference · concurrency 5 | Exactly one `201` (+payout); the rest `409 bet_already_settled`. |
| 4 | BET exceeding the available balance | BET tab · **Unique** · amount larger than the balance · concurrency 1 | `400 domain_rule_violation` (“Wallet balance cannot become negative.”); balance unchanged. |
| 5 | Sequential BET then WIN | BET tab (concurrency 1) → copy the reference from the result grid → WIN tab with that reference | `201` for the BET, then `201` for the WIN; balance = start − stake + payout. |

Additional checks the UI makes easy:

- role boundaries — a player token cannot send `WIN` (`403`), an admin token cannot send `BET` (`403`);
- expired token — after 300 s every call returns `401` until a fresh token is pasted;
- missing BET — a WIN that references an unknown id returns `404 bet_not_found`;
- currency mismatch — a WIN whose reference belongs to another currency returns `400 bet_currency_mismatch`.

---

## 6. Implementation notes

- **One `HttpClient`** per application, created once with a `SocketsHttpHandler`; connection reuse is preserved
  across every request of every run. Requests are never created with `new HttpClient()`.
- **Fully asynchronous UI** — no blocking calls; results stream back through `IProgress<T>`.
- **Concurrency** — `Task.WhenAll` over one task per request, with the count configurable (1–500). A per-request
  timeout (60 s) is combined with the run's cancellation token.
- **Cancellation** — `Cancel` aborts the requests of the running batch; cancelled requests are reported as
  `Cancelled` and are never retried.
- **No retries** — a failed financial request is reported exactly as the API answered it.
- **Errors are surfaced verbatim** — `ProblemDetails.title`/`detail`, the `code` extension and
  `ValidationProblemDetails.errors` are shown in the message column.
- **Secrets** — the access token stays in memory, is never logged or displayed after it is accepted, and is not
  written to settings. Only its non-secret claims (user name, roles, subject, expiry) are shown.
- **No authorization bypass** — the tool only sends ordinary bearer-token requests; the APIs decide.

---

## 7. Limitations

- No interactive login, refresh token or token storage; the token is pasted (see §2) and expires after 300 s.
- Windows only, and not part of any container image.
- No SignalR/live monitoring, no centralized logging, no Phase B/C features.
- Every action hits the running environment: bets and payouts created here are real ledger entries in the local
  database. Use it against a development stack, not shared data.
