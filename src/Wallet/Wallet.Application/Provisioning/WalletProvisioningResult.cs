namespace Wallet.Application.Provisioning;

public enum WalletProvisioningResult
{
    /// <summary>Wallets and inbox record were created by this call.</summary>
    Provisioned,

    /// <summary>The message id was already processed; nothing was created.</summary>
    Duplicate,

    /// <summary>The player already owns all wallets; only the inbox record was added.</summary>
    AlreadyProvisioned
}
