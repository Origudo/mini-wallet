using Microsoft.Data.SqlClient;

namespace Wallet.Tests.TestSupport;

/// <summary>
/// Resolves the SQL Server connection for Wallet integration tests, pointing at a
/// dedicated database so application data is never touched. The connection string is
/// read from the environment or, failing that, from the repository's local .env file.
/// </summary>
internal static class WalletTestDatabase
{
    public const string DatabaseName = "MiniWallet_Wallet_Tests";

    private static readonly Lazy<string?> Resolved = new(Resolve);
    private static readonly Lazy<string?> ProbeResult = new(Probe);

    public static string ConnectionString =>
        Resolved.Value ?? throw new InvalidOperationException(SkipReason);

    public static bool IsAvailable => Resolved.Value is not null && ProbeResult.Value is null;

    public static string SkipReason =>
        ProbeResult.Value
        ?? "SQL Server is not configured for integration tests. Set ConnectionStrings__WalletDb or provide a .env file.";

    private static string? Probe()
    {
        var connectionString = Resolved.Value;
        if (connectionString is null)
        {
            return "ConnectionStrings__WalletDb is not configured (environment variable or repository .env).";
        }

        try
        {
            // Probe the server itself: the test database is created by the fixture's migration.
            var probe = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString;
            using var connection = new SqlConnection(probe);
            connection.Open();
            return null;
        }
        catch (Exception exception)
        {
            return $"SQL Server test database is unavailable: {exception.Message}";
        }
    }

    private static string? Resolve()
    {
        var configured = Environment.GetEnvironmentVariable("ConnectionStrings__WalletDb") ?? ReadFromDotEnv();
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        return new SqlConnectionStringBuilder(configured) { InitialCatalog = DatabaseName }.ConnectionString;
    }

    private static string? ReadFromDotEnv()
    {
        foreach (var directory in Ancestors(AppContext.BaseDirectory))
        {
            var envPath = Path.Combine(directory, ".env");
            if (!File.Exists(envPath))
            {
                continue;
            }

            foreach (var line in File.ReadAllLines(envPath))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("ConnectionStrings__WalletDb=", StringComparison.Ordinal))
                {
                    return trimmed["ConnectionStrings__WalletDb=".Length..].Trim();
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> Ancestors(string start)
    {
        var directory = new DirectoryInfo(start);
        while (directory is not null)
        {
            yield return directory.FullName;
            directory = directory.Parent;
        }
    }
}
