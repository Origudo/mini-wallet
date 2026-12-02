using Wallet.Application.Common;

namespace Wallet.Application.Wallets;

public static class WalletErrors
{
    public static readonly Error WalletsNotFound =
        new("wallets_not_found", "No wallets were found for this player.", ErrorType.NotFound);

    public static readonly Error WalletNotFound =
        new("wallet_not_found", "No wallet was found for the requested currency.", ErrorType.NotFound);

    public static readonly Error PlayerIdRequired =
        new("player_id_required", "A WIN transaction must identify the player it pays out to.", ErrorType.Validation);

    public static readonly Error PlayerIdMismatch =
        new("player_id_mismatch", "The player id in the request does not belong to the authenticated player.", ErrorType.Forbidden);

    public static readonly Error ReferenceRequired =
        new("reference_id_required", "A transaction reference is required.", ErrorType.Validation);

    public static readonly Error DuplicateBetReference =
        new("bet_reference_exists", "A bet with this reference has already been recorded for this wallet.", ErrorType.Conflict);

    public static readonly Error BetNotFound =
        new("bet_not_found", "No bet with this reference was found.", ErrorType.NotFound);

    public static readonly Error BetNotOwned =
        new("bet_not_owned", "The referenced bet belongs to another player.", ErrorType.Validation);

    public static readonly Error BetCurrencyMismatch =
        new("bet_currency_mismatch", "The referenced bet was placed in a different currency.", ErrorType.Validation);

    public static readonly Error BetAlreadySettled =
        new("bet_already_settled", "The referenced bet has already been settled.", ErrorType.Conflict);
}
