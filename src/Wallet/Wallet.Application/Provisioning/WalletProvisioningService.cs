using Microsoft.EntityFrameworkCore;
using Wallet.Application.Abstractions;
using Wallet.Domain.Common;
using Wallet.Domain.Inbox;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Application.Provisioning;

/// <summary>
/// Provisions a player's wallets from a <c>PlayerRegistered</c> event. The wallets and
/// the inbox record are persisted by a single <c>SaveChanges</c> call, which EF Core
/// wraps in one database transaction, so they are stored together or not at all.
/// </summary>
public sealed class WalletProvisioningService(IWalletDbContext db, TimeProvider timeProvider)
{
    public async Task<WalletProvisioningResult> ProvisionAsync(
        string messageId,
        PlayerRegisteredIntegrationEvent registered,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        if (await db.InboxMessages.AnyAsync(message => message.MessageId == messageId, cancellationToken))
        {
            return WalletProvisioningResult.Duplicate;
        }

        var existingWallets = await db.Wallets.CountAsync(wallet => wallet.PlayerId == registered.PlayerId, cancellationToken);
        if (existingWallets != 0 && existingWallets != Currency.Supported.Count)
        {
            throw new DomainException(
                $"Player {registered.PlayerId} has {existingWallets} wallet(s) but a complete set has {Currency.Supported.Count}. Provisioning cannot continue.");
        }

        if (existingWallets == 0)
        {
            foreach (var currency in Currency.Supported)
            {
                db.Wallets.Add(WalletAggregate.Create(registered.PlayerId, registered.SubjectId, currency, now));
            }
        }

        db.InboxMessages.Add(InboxMessage.Record(messageId, PlayerRegisteredIntegrationEvent.EventType, now));

        try
        {
            // Wallets and inbox record are committed by a single SaveChanges (one transaction).
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent delivery may have inserted the same message id first. If so the
            // unique key rejected this delivery and it is a harmless duplicate; otherwise
            // the failure is real and must be retried.
            if (await db.InboxMessages.AnyAsync(message => message.MessageId == messageId, cancellationToken))
            {
                return WalletProvisioningResult.Duplicate;
            }

            throw;
        }

        return existingWallets == 0 ? WalletProvisioningResult.Provisioned : WalletProvisioningResult.AlreadyProvisioned;
    }
}
