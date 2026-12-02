using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Wallet.Infrastructure.Persistence;

/// <summary>
/// Used only by the EF Core tooling (migrations). The connection string is read from
/// the ConnectionStrings__WalletDb environment variable so no credential is committed
/// to source control.
/// </summary>
public sealed class WalletDbContextDesignTimeFactory : IDesignTimeDbContextFactory<WalletDbContext>
{
    public WalletDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__WalletDb");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Set the ConnectionStrings__WalletDb environment variable before running EF Core commands. " +
                "The value is defined in the root .env file.");
        }

        var options = new DbContextOptionsBuilder<WalletDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new WalletDbContext(options);
    }
}
