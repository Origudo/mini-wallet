using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
public sealed class WalletProvisioningService(
    IWalletDbContext db,
    TimeProvider timeProvider,
    ILogger<WalletProvisioningService>? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger<WalletProvisioningService>.Instance;

    public async Task<WalletProvisioningResult> ProvisionAsync(
        string messageId,
        PlayerRegisteredIntegrationEvent registered,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        _logger.LogInformation(
            "Wallet provisioning started for player {PlayerId} from message {MessageId}",
            registered.PlayerId,
            messageId);

        if (await db.InboxMessages.AnyAsync(message => message.MessageId == messageId, cancellationToken))
        {
            _logger.LogWarning(
                "Duplicate message {MessageId} detected: it is already in the wallet inbox for player {PlayerId}",
                messageId,
                registered.PlayerId);

            return WalletProvisioningResult.Duplicate;
        }

        var existingWallets = await db.Wallets.CountAsync(wallet => wallet.PlayerId == registered.PlayerId, cancellationToken);
        if (existingWallets != 0 && existingWallets != Currency.Supported.Count)
        {
            throw new DomainException(
                $"Player {registered.PlayerId} has {existingWallets} wallet(s) but a complete set has {Currency.Supported.Count}. Provisioning cannot continue.");
        }

        var created = new List<WalletAggregate>();
        if (existingWallets == 0)
        {
            foreach (var currency in Currency.Supported)
            {
                var wallet = WalletAggregate.Create(registered.PlayerId, registered.SubjectId, currency, now);
                db.Wallets.Add(wallet);
                created.Add(wallet);
            }
        }

        db.InboxMessages.Add(InboxMessage.Record(messageId, PlayerRegisteredIntegrationEvent.EventType, now));

        try
        {
            // Wallets and inbox record are committed by a single SaveChanges (one transaction).
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            // A concurrent delivery may have inserted the same message id first. If so the
            // unique key rejected this delivery and it is a harmless duplicate; otherwise
            // the failure is real and must be retried.
            if (await db.InboxMessages.AnyAsync(message => message.MessageId == messageId, cancellationToken))
            {
                _logger.LogWarning(
                    exception,
                    "Duplicate message {MessageId} detected while saving wallets for player {PlayerId}",
                    messageId,
                    registered.PlayerId);

                return WalletProvisioningResult.Duplicate;
            }

            _logger.LogError(
                exception,
                "Wallet provisioning failed for player {PlayerId} from message {MessageId}",
                registered.PlayerId,
                messageId);

            throw;
        }

        if (created.Count > 0)
        {
            _logger.LogInformation(
                "Provisioned {WalletCount} wallets for player {PlayerId}: {Currencies} ({WalletIds})",
                created.Count,
                registered.PlayerId,
                created.Select(wallet => wallet.Currency.Code).ToArray(),
                created.Select(wallet => wallet.Id).ToArray());
        }
        else
        {
            _logger.LogInformation(
                "Player {PlayerId} already has the complete wallet set; inbox record added for message {MessageId}",
                registered.PlayerId,
                messageId);
        }

        return existingWallets == 0 ? WalletProvisioningResult.Provisioned : WalletProvisioningResult.AlreadyProvisioned;
    }
}
