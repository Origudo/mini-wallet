namespace Wallet.Tests.TestSupport;

/// <summary>
/// Marks a fact that needs a real SQL Server instance because it verifies
/// transactional or concurrency behaviour. Skipped when no server is reachable.
/// </summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public override string? Skip
    {
        get => WalletTestDatabase.IsAvailable ? null : WalletTestDatabase.SkipReason;
        set { }
    }
}
