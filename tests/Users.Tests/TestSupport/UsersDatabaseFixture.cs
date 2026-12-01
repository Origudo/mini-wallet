using Microsoft.EntityFrameworkCore;
using Users.Infrastructure.Persistence;

namespace Users.Tests.TestSupport;

/// <summary>
/// Owns the integration test database: applies migrations once, and exposes
/// fresh DbContext instances (one per simulated worker).
/// </summary>
public sealed class UsersDatabaseFixture : IAsyncLifetime
{
    public string ConnectionString => TestDatabase.ConnectionString;

    public UsersDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<UsersDbContext>()
            .UseSqlServer(ConnectionString)
            .Options);

    public async Task InitializeAsync()
    {
        if (!TestDatabase.IsAvailable)
        {
            return;
        }

        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public async Task ResetOutboxAsync()
    {
        await using var db = CreateContext();
        await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.OutboxMessages;");
    }
}

[CollectionDefinition(Name)]
public sealed class UsersDatabaseCollection : ICollectionFixture<UsersDatabaseFixture>
{
    public const string Name = "users-database";
}
