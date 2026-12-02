using Microsoft.EntityFrameworkCore;
using Wallet.Domain.Inbox;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Application.Abstractions;

/// <summary>
/// Unit of work for the Wallet database. EF Core wraps a single
/// <see cref="SaveChangesAsync"/> call in one database transaction, which commits the
/// wallets and their inbox record together.
/// </summary>
public interface IWalletDbContext
{
    DbSet<WalletAggregate> Wallets { get; }

    DbSet<WalletTransaction> WalletTransactions { get; }

    DbSet<InboxMessage> InboxMessages { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="operation"/> in one database transaction while holding an
    /// exclusive update lock on the player's wallet for <paramref name="currency"/>, so a
    /// balance read-modify-write cannot lose an update or overdraw the wallet. Passes
    /// <c>null</c> when the player has no wallet in that currency. Nothing is committed
    /// if the operation throws.
    /// </summary>
    Task<TResult> ExecuteWithWalletLockAsync<TResult>(
        Guid playerId,
        string currency,
        Func<WalletAggregate?, Task<TResult>> operation,
        CancellationToken cancellationToken);
}
