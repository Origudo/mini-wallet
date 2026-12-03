using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Wallet.Application.Abstractions;
using Wallet.Application.Common;
using Wallet.Domain.Common;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Application.Wallets;

/// <summary>
/// Wallet use cases: balance summary, transaction history and game transactions.
/// Balance changes run under a row lock, so concurrent requests cannot lose an update,
/// overdraw the wallet or break the balance/ledger relationship.
/// </summary>
/// <remarks>
/// Rejected transactions are logged at Warning with the business keys (<c>PlayerId</c>, <c>Currency</c>,
/// <c>ReferenceId</c>, <c>TransactionType</c>) so Seq can answer "why was this bet refused?" without
/// reading the database. Accepted transactions are logged by the controller, which also has the
/// created ledger entry id.
/// </remarks>
public sealed class WalletService(
    IWalletDbContext db,
    TimeProvider timeProvider,
    ILogger<WalletService>? logger = null)
{
    private const int DefaultHistoryLimit = 50;
    private const int MaxHistoryLimit = 200;

    private readonly ILogger _logger = logger ?? NullLogger<WalletService>.Instance;

    public async Task<Result<IReadOnlyList<WalletResponse>>> GetWalletsAsync(
        Guid playerId,
        CancellationToken cancellationToken)
    {
        var wallets = await db.Wallets
            .AsNoTracking()
            .Where(wallet => wallet.PlayerId == playerId)
            .ToListAsync(cancellationToken);

        if (wallets.Count == 0)
        {
            return Result<IReadOnlyList<WalletResponse>>.Failure(WalletErrors.WalletsNotFound);
        }

        var response = wallets
            .OrderBy(wallet => wallet.Currency.Code, StringComparer.Ordinal)
            .Select(Map)
            .ToList();

        return Result<IReadOnlyList<WalletResponse>>.Success(response);
    }

    /// <summary>Balances for the player that owns the access token.</summary>
    public async Task<Result<IReadOnlyList<WalletResponse>>> GetOwnWalletsAsync(
        string subjectId,
        CancellationToken cancellationToken)
    {
        var playerId = await PlayerIdAsync(subjectId, null, cancellationToken);

        return playerId is null
            ? Result<IReadOnlyList<WalletResponse>>.Failure(WalletErrors.WalletsNotFound)
            : await GetWalletsAsync(playerId.Value, cancellationToken);
    }

    public async Task<Result<IReadOnlyList<WalletTransactionResponse>>> GetTransactionsAsync(
        Guid playerId,
        string? currency,
        int? take,
        CancellationToken cancellationToken)
    {
        var wallets = await WalletsForPlayerAsync(playerId, currency, cancellationToken);
        if (wallets.Count == 0)
        {
            return Result<IReadOnlyList<WalletTransactionResponse>>.Failure(WalletErrors.WalletsNotFound);
        }

        var walletIds = wallets.Keys.ToList();
        var limit = take is > 0 ? Math.Min(take.Value, MaxHistoryLimit) : DefaultHistoryLimit;

        var transactions = await db.WalletTransactions
            .AsNoTracking()
            .Where(transaction => walletIds.Contains(transaction.WalletId))
            .OrderByDescending(transaction => transaction.CreatedAt)
            .ThenBy(transaction => transaction.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

        var response = transactions
            .Select(transaction => Map(transaction, wallets[transaction.WalletId]))
            .ToList();

        return Result<IReadOnlyList<WalletTransactionResponse>>.Success(response);
    }

    /// <summary>Transaction history for the player that owns the access token.</summary>
    public async Task<Result<IReadOnlyList<WalletTransactionResponse>>> GetOwnTransactionsAsync(
        string subjectId,
        string? currency,
        int? take,
        CancellationToken cancellationToken)
    {
        var playerId = await PlayerIdAsync(subjectId, null, cancellationToken);

        return playerId is null
            ? Result<IReadOnlyList<WalletTransactionResponse>>.Failure(WalletErrors.WalletsNotFound)
            : await GetTransactionsAsync(playerId.Value, currency, take, cancellationToken);
    }

    /// <summary>
    /// Places a bet: debits the wallet owned by the authenticated subject. The wallet is always
    /// resolved from the token, and a player id supplied in the request must match it, so a
    /// player can neither bet for someone else nor act on another player's wallet.
    /// </summary>
    public async Task<Result<WalletTransactionResponse>> PlaceBetAsync(
        string subjectId,
        WalletTransactionRequest request,
        CancellationToken cancellationToken)
    {
        var currency = Currency.From(request.Currency);
        var playerId = await PlayerIdAsync(subjectId, currency, cancellationToken);

        if (playerId is null)
        {
            return Result<WalletTransactionResponse>.Failure(WalletErrors.WalletNotFound);
        }

        if (request.PlayerId is { } claimedPlayerId && claimedPlayerId != playerId.Value)
        {
            return Result<WalletTransactionResponse>.Failure(WalletErrors.PlayerIdMismatch);
        }

        return await ApplyAsync(playerId.Value, WalletTransactionType.Bet, request, currency, validate: null, cancellationToken);
    }

    /// <summary>
    /// Records the payout for a bet: credits the wallet named by the administrator after
    /// verifying the bet exists, belongs to that player, matches the currency and is unsettled.
    /// </summary>
    public async Task<Result<WalletTransactionResponse>> RecordWinAsync(
        Guid playerId,
        WalletTransactionRequest request,
        CancellationToken cancellationToken)
    {
        if (playerId == Guid.Empty)
        {
            return Result<WalletTransactionResponse>.Failure(WalletErrors.PlayerIdRequired);
        }

        var currency = Currency.From(request.Currency);

        return await ApplyAsync(
            playerId,
            WalletTransactionType.Win,
            request,
            currency,
            (wallet, token) => ValidateSettlementAsync(wallet, request.ReferenceId, token),
            cancellationToken);
    }

    private async Task<Result<WalletTransactionResponse>> ApplyAsync(
        Guid playerId,
        WalletTransactionType type,
        WalletTransactionRequest request,
        Currency currency,
        Func<WalletAggregate, CancellationToken, Task<Error?>>? validate,
        CancellationToken cancellationToken)
    {
        var referenceId = request.ReferenceId?.Trim();
        if (string.IsNullOrEmpty(referenceId))
        {
            return Result<WalletTransactionResponse>.Failure(WalletErrors.ReferenceRequired);
        }

        // The request carries a positive magnitude; the transaction type owns the direction.
        var amount = Money.EnsurePositive(request.Amount);
        var direction = type.Direction;
        var signedAmount = direction == WalletTransactionDirection.Debit ? -amount : amount;

        var now = timeProvider.GetUtcNow();
        Guid? walletId = null;

        try
        {
            return await db.ExecuteWithWalletLockAsync(
                playerId,
                currency.Code,
                async wallet =>
                {
                    if (wallet is null)
                    {
                        return Result<WalletTransactionResponse>.Failure(WalletErrors.WalletNotFound);
                    }

                    walletId = wallet.Id;

                    if (validate is not null)
                    {
                        var error = await validate(wallet, cancellationToken);
                        if (error is not null)
                        {
                            return Result<WalletTransactionResponse>.Failure(error);
                        }
                    }

                    var balanceBefore = wallet.Balance;

                    if (direction == WalletTransactionDirection.Debit)
                    {
                        try
                        {
                            wallet.Debit(amount, now);
                        }
                        catch (DomainException)
                        {
                            // The only debit rule that can fail here is the non-negative balance rule.
                            _logger.LogWarning(
                                "{TransactionType} rejected for player {PlayerId}: insufficient balance in {Currency} wallet {WalletId} for amount {Amount} on reference {ReferenceId}",
                                type.Code,
                                wallet.PlayerId,
                                currency.Code,
                                wallet.Id,
                                amount,
                                referenceId);

                            throw;
                        }
                    }
                    else
                    {
                        wallet.Credit(amount, now);
                    }

                    var transaction = WalletTransaction.Record(
                        wallet.Id,
                        wallet.PlayerId,
                        type,
                        signedAmount,
                        balanceBefore,
                        wallet.Balance,
                        referenceId,
                        now);

                    db.WalletTransactions.Add(transaction);
                    await db.SaveChangesAsync(cancellationToken);

                    return Result<WalletTransactionResponse>.Success(Map(transaction, currency));
                },
                cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            // The (WalletId, Type, ReferenceId) unique index rejected a repeated reference:
            // a second bet with the same id, or a second settlement of the same bet.
            var duplicate = walletId is { } id && await db.WalletTransactions
                .AsNoTracking()
                .AnyAsync(
                    transaction => transaction.WalletId == id &&
                                   transaction.Type == type &&
                                   transaction.ReferenceId == referenceId,
                    cancellationToken);

            if (duplicate)
            {
                var error = type == WalletTransactionType.Bet
                    ? WalletErrors.DuplicateBetReference
                    : WalletErrors.BetAlreadySettled;

                _logger.LogWarning(
                    "{TransactionType} rejected for player {PlayerId}: reference {ReferenceId} already exists in {Currency} wallet {WalletId} ({ErrorCode})",
                    type.Code,
                    playerId,
                    referenceId,
                    currency.Code,
                    walletId,
                    error.Code);

                return Result<WalletTransactionResponse>.Failure(error);
            }

            _logger.LogError(
                exception,
                "Unexpected error recording {TransactionType} for player {PlayerId}: {Amount} {Currency} on reference {ReferenceId}",
                type.Code,
                playerId,
                amount,
                currency.Code,
                referenceId);

            throw;
        }
    }

    /// <summary>
    /// Validates that the payout reference settles a bet on this wallet. Runs while the wallet
    /// row is locked, so two concurrent settlements cannot both pass the check.
    /// </summary>
    private async Task<Error?> ValidateSettlementAsync(
        WalletAggregate wallet,
        string? referenceId,
        CancellationToken cancellationToken)
    {
        var reference = referenceId?.Trim();

        var bet = await db.WalletTransactions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                transaction => transaction.WalletId == wallet.Id &&
                               transaction.Type == WalletTransactionType.Bet &&
                               transaction.ReferenceId == reference,
                cancellationToken);

        if (bet is null)
        {
            var playedByPlayer = await db.WalletTransactions
                .AsNoTracking()
                .AnyAsync(
                    transaction => transaction.PlayerId == wallet.PlayerId &&
                                   transaction.Type == WalletTransactionType.Bet &&
                                   transaction.ReferenceId == reference,
                    cancellationToken);

            if (playedByPlayer)
            {
                return WalletErrors.BetCurrencyMismatch;
            }

            var existsElsewhere = await db.WalletTransactions
                .AsNoTracking()
                .AnyAsync(
                    transaction => transaction.Type == WalletTransactionType.Bet &&
                                   transaction.ReferenceId == reference,
                    cancellationToken);

            return existsElsewhere ? WalletErrors.BetNotOwned : WalletErrors.BetNotFound;
        }

        var settled = await db.WalletTransactions
            .AsNoTracking()
            .AnyAsync(
                transaction => transaction.WalletId == wallet.Id &&
                               transaction.Type == WalletTransactionType.Win &&
                               transaction.ReferenceId == reference,
                cancellationToken);

        return settled ? WalletErrors.BetAlreadySettled : null;
    }

    private async Task<Guid?> PlayerIdAsync(string subjectId, Currency? currency, CancellationToken cancellationToken)
    {
        var query = db.Wallets
            .AsNoTracking()
            .Where(wallet => wallet.SubjectId == subjectId);

        if (currency is not null)
        {
            query = query.Where(wallet => wallet.Currency == currency);
        }

        return await query
            .Select(wallet => (Guid?)wallet.PlayerId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<Dictionary<Guid, Currency>> WalletsForPlayerAsync(
        Guid playerId,
        string? currency,
        CancellationToken cancellationToken)
    {
        var query = db.Wallets
            .AsNoTracking()
            .Where(wallet => wallet.PlayerId == playerId);

        if (!string.IsNullOrWhiteSpace(currency))
        {
            var requested = Currency.From(currency);
            query = query.Where(wallet => wallet.Currency == requested);
        }

        return await query.ToDictionaryAsync(wallet => wallet.Id, wallet => wallet.Currency, cancellationToken);
    }

    private static WalletResponse Map(WalletAggregate wallet) =>
        new(wallet.Id, wallet.PlayerId, wallet.Currency.Code, wallet.Balance, wallet.CreatedAt, wallet.UpdatedAt);

    private static WalletTransactionResponse Map(WalletTransaction transaction, Currency currency) =>
        new(
            transaction.Id,
            transaction.WalletId,
            transaction.PlayerId,
            currency.Code,
            transaction.Type.Code,
            transaction.Amount,
            transaction.BalanceBefore,
            transaction.BalanceAfter,
            transaction.ReferenceId,
            transaction.CreatedAt);
}
