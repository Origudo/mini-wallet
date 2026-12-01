using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Users.Infrastructure.Persistence;

/// <summary>
/// Used only by the EF Core tooling (migrations). The connection string is read
/// from the ConnectionStrings__UsersDb environment variable so no credential is
/// committed to source control.
/// </summary>
public sealed class UsersDbContextDesignTimeFactory : IDesignTimeDbContextFactory<UsersDbContext>
{
    public UsersDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__UsersDb");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Set the ConnectionStrings__UsersDb environment variable before running EF Core commands. " +
                "The value is defined in the root .env file.");
        }

        var options = new DbContextOptionsBuilder<UsersDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new UsersDbContext(options);
    }
}
