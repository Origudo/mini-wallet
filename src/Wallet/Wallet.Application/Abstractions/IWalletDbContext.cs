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
}
