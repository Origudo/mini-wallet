using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wallet.Domain.Wallets;
using Wallet.Infrastructure.Persistence;
using Wallet.Tests.TestSupport;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.Api;

/// <summary>
/// Exercises the Wallet API over HTTP against a real SQL Server, covering the assessment's
/// access rules: anonymous callers, player self-service, admin-only reads, and the fact that a
/// player can neither settle a bet nor reach another player's wallet.
/// </summary>
[Collection(WalletDatabaseCollection.Name)]
public sealed class WalletApiAuthorizationTests(WalletDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [SqlServerFact]
    public async Task Anonymous_CannotUseTheWalletApi()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("api/v1/wallets/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"api/v1/wallets/{player.PlayerId}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("api/v1/wallets/transactions", Body("BET", 10m, "bet-anon"))).StatusCode);
    }

    [SqlServerFact]
    public async Task Player_CanReadOwnBalancesAndHistory()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var wallets = await SendAsync(client, HttpMethod.Get, "api/v1/wallets/me", null, player.SubjectId, "player");
        Assert.Equal(HttpStatusCode.OK, wallets.StatusCode);

        var history = await SendAsync(client, HttpMethod.Get, "api/v1/wallets/me/transactions", null, player.SubjectId, "player");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
    }

    [SqlServerFact]
    public async Task Player_CannotReadAnotherPlayersBalancesOrHistory()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);
        var other = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var balances = await SendAsync(client, HttpMethod.Get, $"api/v1/wallets/{other.PlayerId}", null, player.SubjectId, "player");
        Assert.Equal(HttpStatusCode.Forbidden, balances.StatusCode);

        var history = await SendAsync(client, HttpMethod.Get, $"api/v1/wallets/{other.PlayerId}/transactions", null, player.SubjectId, "player");
        Assert.Equal(HttpStatusCode.Forbidden, history.StatusCode);
    }

    [SqlServerFact]
    public async Task Admin_CanReadAnyPlayersBalancesAndHistory()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var balances = await SendAsync(client, HttpMethod.Get, $"api/v1/wallets/{player.PlayerId}", null, "admin-subject", "admin");
        Assert.Equal(HttpStatusCode.OK, balances.StatusCode);

        var history = await SendAsync(client, HttpMethod.Get, $"api/v1/wallets/{player.PlayerId}/transactions", null, "admin-subject", "admin");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
    }

    [SqlServerFact]
    public async Task Player_CannotSubmitWin()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var response = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("WIN", 50m, "bet-player-win", player.PlayerId),
            player.SubjectId,
            "player");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [SqlServerFact]
    public async Task Admin_CannotSubmitBet()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var response = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("BET", 10m, "bet-admin"),
            "admin-subject",
            "admin");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [SqlServerFact]
    public async Task Player_BetWithAnotherPlayersPlayerId_IsForbidden()
    {
        await fixture.ResetAsync();
        var owner = await SeedPlayerAsync(100m);
        var other = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var response = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("BET", 25m, "bet-http", other.PlayerId),
            owner.SubjectId,
            "player");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("player_id_mismatch", await ErrorCodeAsync(response));

        await using var db = fixture.CreateContext();
        Assert.Equal(100m, await UsdBalanceAsync(db, owner.PlayerId));
        Assert.Equal(100m, await UsdBalanceAsync(db, other.PlayerId));
    }

    [SqlServerFact]
    public async Task Player_BetWithOwnPlayerId_DebitsOwnWallet()
    {
        await fixture.ResetAsync();
        var owner = await SeedPlayerAsync(100m);
        var other = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var response = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("BET", 25m, "bet-http", owner.PlayerId),
            owner.SubjectId,
            "player");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(-25m, await AmountAsync(response));

        await using var db = fixture.CreateContext();
        Assert.Equal(75m, await UsdBalanceAsync(db, owner.PlayerId));
        Assert.Equal(100m, await UsdBalanceAsync(db, other.PlayerId));
    }

    [SqlServerFact]
    public async Task Admin_CanSettleAPlayerBet()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var bet = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("BET", 20m, "bet-http-win", null),
            player.SubjectId,
            "player");
        Assert.Equal(HttpStatusCode.Created, bet.StatusCode);

        var win = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("WIN", 50m, "bet-http-win", player.PlayerId),
            "admin-subject",
            "admin");
        Assert.Equal(HttpStatusCode.Created, win.StatusCode);
        Assert.Equal(50m, await AmountAsync(win));

        await using var db = fixture.CreateContext();
        Assert.Equal(130m, await UsdBalanceAsync(db, player.PlayerId));
    }

    [SqlServerFact]
    public async Task Win_ForAnotherPlayersBet_IsRejected()
    {
        await fixture.ResetAsync();
        var owner = await SeedPlayerAsync(100m);
        var other = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var bet = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("BET", 20m, "bet-owned-http", null),
            owner.SubjectId,
            "player");
        Assert.Equal(HttpStatusCode.Created, bet.StatusCode);

        var win = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("WIN", 50m, "bet-owned-http", other.PlayerId),
            "admin-subject",
            "admin");

        Assert.Equal(HttpStatusCode.BadRequest, win.StatusCode);
        Assert.Equal("bet_not_owned", await ErrorCodeAsync(win));

        await using var db = fixture.CreateContext();
        Assert.Equal(100m, await UsdBalanceAsync(db, other.PlayerId));
    }

    [SqlServerFact]
    public async Task Bet_WithInsufficientBalance_ReturnsDomainProblemDetails()
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(5m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var response = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("BET", 10m, "bet-broke"),
            player.SubjectId,
            "player");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("domain_rule_violation", await ErrorCodeAsync(response));
    }

    [SqlServerTheory]
    [InlineData(0)]
    [InlineData(-10)]
    public async Task Bet_WithNonPositiveAmount_IsRejected(int amount)
    {
        await fixture.ResetAsync();
        var player = await SeedPlayerAsync(100m);

        using var factory = new WalletApiFactory(fixture.ConnectionString);
        using var client = factory.CreateClient();

        var response = await SendAsync(
            client,
            HttpMethod.Post,
            "api/v1/wallets/transactions",
            Body("BET", amount, $"bet-sign-{amount}"),
            player.SubjectId,
            "player");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("domain_rule_violation", await ErrorCodeAsync(response));
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        object? body,
        string? subject,
        params string[] roles)
    {
        using var request = new HttpRequestMessage(method, url);

        if (subject is not null)
        {
            request.Headers.Add(TestAuthHandler.SubjectHeader, subject);
        }

        if (roles.Length > 0)
        {
            request.Headers.Add(TestAuthHandler.RolesHeader, string.Join(',', roles));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    private static object Body(string type, decimal amount, string referenceId, Guid? playerId = null) =>
        new { type, currency = Currency.Usd.Code, amount, referenceId, playerId };

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<decimal?> AmountAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        return document.RootElement.TryGetProperty("amount", out var amount) ? amount.GetDecimal() : null;
    }

    private async Task<SeededPlayer> SeedPlayerAsync(decimal usdBalance)
    {
        var playerId = Guid.NewGuid();
        var subjectId = $"subject-{playerId:N}";

        await using var db = fixture.CreateContext();
        foreach (var currency in Currency.Supported)
        {
            var wallet = WalletAggregate.Create(playerId, subjectId, currency, Now);

            if (currency == Currency.Usd && usdBalance > 0m)
            {
                wallet.Credit(usdBalance, Now);
            }

            db.Wallets.Add(wallet);
        }

        await db.SaveChangesAsync();
        return new SeededPlayer(playerId, subjectId);
    }

    private static async Task<decimal> UsdBalanceAsync(WalletDbContext db, Guid playerId)
    {
        var wallets = await db.Wallets.Where(wallet => wallet.PlayerId == playerId).ToListAsync();
        return wallets.Single(wallet => wallet.Currency == Currency.Usd).Balance;
    }

    private sealed record SeededPlayer(Guid PlayerId, string SubjectId);
}
