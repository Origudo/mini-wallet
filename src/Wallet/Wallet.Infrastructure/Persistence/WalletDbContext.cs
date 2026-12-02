using Microsoft.EntityFrameworkCore;
using Wallet.Application.Abstractions;
using Wallet.Domain.Inbox;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Infrastructure.Persistence;

/// <summary>
/// Wallet service database. Each service owns its own database, so identifiers such
/// as <see cref="WalletAggregate.PlayerId"/> are external values from the Users service
/// and are not enforced by a cross-database foreign key.
/// </summary>
public sealed class WalletDbContext(DbContextOptions<WalletDbContext> options) : DbContext(options), IWalletDbContext
{
    public DbSet<WalletAggregate> Wallets => Set<WalletAggregate>();

    public DbSet<WalletTransaction> WalletTransactions => Set<WalletTransaction>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    public async Task<TResult> ExecuteWithWalletLockAsync<TResult>(
        Guid playerId,
        string currency,
        Func<WalletAggregate?, Task<TResult>> operation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);

        // UPDLOCK serialises balance changes for this wallet until the transaction ends,
        // so concurrent requests cannot lose an update or overdraw the balance.
        var wallet = await Wallets
            .FromSqlInterpolated(
                $"SELECT * FROM dbo.Wallets WITH (UPDLOCK, ROWLOCK) WHERE PlayerId = {playerId} AND Currency = {currency}")
            .SingleOrDefaultAsync(cancellationToken);

        var result = await operation(wallet);

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(WalletDbContext).Assembly);
}