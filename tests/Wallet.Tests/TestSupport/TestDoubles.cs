using Microsoft.EntityFrameworkCore;
using Wallet.Application.Abstractions;
using Wallet.Domain.Inbox;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Tests.TestSupport;

internal sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow() => UtcNow;
}

/// <summary>Simulates a database that cannot be reached (connection failures).</summary>
internal sealed class UnavailableWalletDbContext : IWalletDbContext
{
    private static InvalidOperationException Unavailable() => new("The database is unavailable.");

    public DbSet<WalletAggregate> Wallets => throw Unavailable();

    public DbSet<WalletTransaction> WalletTransactions => throw Unavailable();

    public DbSet<InboxMessage> InboxMessages => throw Unavailable();

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => throw Unavailable();

    public Task<TResult> ExecuteWithWalletLockAsync<TResult>(
        Guid playerId,
        string currency,
        Func<WalletAggregate?, Task<TResult>> operation,
        CancellationToken cancellationToken) => throw Unavailable();
}

/// <summary>Delegates to a real context but fails when changes are saved.</summary>
internal sealed class FailingSaveWalletDbContext(IWalletDbContext inner) : IWalletDbContext
{
    public DbSet<WalletAggregate> Wallets => inner.Wallets;

    public DbSet<WalletTransaction> WalletTransactions => inner.WalletTransactions;

    public DbSet<InboxMessage> InboxMessages => inner.InboxMessages;

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        throw new DbUpdateException("Simulated failure while saving wallets.");

    public Task<TResult> ExecuteWithWalletLockAsync<TResult>(
        Guid playerId,
        string currency,
        Func<WalletAggregate?, Task<TResult>> operation,
        CancellationToken cancellationToken) =>
        inner.ExecuteWithWalletLockAsync(playerId, currency, operation, cancellationToken);
}

/// <summary>
/// Delegates to a real context but runs a competing action immediately before saving,
/// which lets a test simulate another worker committing the same message first.
/// </summary>
internal sealed class RacingWalletDbContext(IWalletDbContext inner, Func<Task> beforeSave) : IWalletDbContext
{
    public DbSet<WalletAggregate> Wallets => inner.Wallets;

    public DbSet<WalletTransaction> WalletTransactions => inner.WalletTransactions;

    public DbSet<InboxMessage> InboxMessages => inner.InboxMessages;

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await beforeSave();
        return await inner.SaveChangesAsync(cancellationToken);
    }

    public Task<TResult> ExecuteWithWalletLockAsync<TResult>(
        Guid playerId,
        string currency,
        Func<WalletAggregate?, Task<TResult>> operation,
        CancellationToken cancellationToken) =>
        inner.ExecuteWithWalletLockAsync(playerId, currency, operation, cancellationToken);
}
