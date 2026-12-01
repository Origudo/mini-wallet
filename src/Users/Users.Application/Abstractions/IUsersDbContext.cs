using Microsoft.EntityFrameworkCore;
using Users.Application.Outbox;
using Users.Domain.Players;

namespace Users.Application.Abstractions;

/// <summary>
/// Unit of work for the Users database. A single <see cref="SaveChangesAsync"/>
/// call commits the profile change and its outbox event in one transaction.
/// </summary>
public interface IUsersDbContext
{
    DbSet<Player> Players { get; }

    DbSet<OutboxMessage> OutboxMessages { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
