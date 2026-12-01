namespace Users.Tests.TestSupport;

/// <summary>
/// Marks a fact that needs a real SQL Server instance because it verifies locking
/// behaviour. Skipped (instead of failed) when no server is reachable.
/// </summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public override string? Skip
    {
        get => TestDatabase.IsAvailable ? null : TestDatabase.SkipReason;
        set { }
    }
}
