using Microsoft.EntityFrameworkCore;
using Wallet.Infrastructure.Persistence;

namespace Wallet.Tests.TestSupport;

/// <summary>
/// Owns the Wallet integration test database: applies migrations once and exposes
/// fresh DbContext instances (one per simulated worker).
/// </summary>
public sealed class WalletDatabaseFixture : IAsyncLifetime
{
    public string ConnectionString => WalletTestDatabase.ConnectionString;

    public WalletDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<WalletDbContext>()
            .UseSqlServer(ConnectionString)
            .Options);

    public async Task InitializeAsync()
    {
        if (!WalletTestDatabase.IsAvailable)
        {
            return;
        }

        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public async Task ResetAsync()
    {
        await using var db = CreateContext();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.WalletTransactions; DELETE FROM dbo.Wallets; DELETE FROM dbo.InboxMessages;");
    }
}

[CollectionDefinition(Name)]
public sealed class WalletDatabaseCollection : ICollectionFixture<WalletDatabaseFixture>
{
    public const string Name = "wallet-database";
}
