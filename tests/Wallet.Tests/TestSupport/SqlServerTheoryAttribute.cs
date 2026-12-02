namespace Wallet.Tests.TestSupport;

/// <summary>
/// Marks a theory that needs a real SQL Server instance because it verifies
/// transactional or persistence behaviour. Skipped when no server is reachable.
/// </summary>
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public override string? Skip
    {
        get => WalletTestDatabase.IsAvailable ? null : WalletTestDatabase.SkipReason;
        set { }
    }
}
