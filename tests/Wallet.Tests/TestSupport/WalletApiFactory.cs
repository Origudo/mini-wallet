using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Wallet.Tests.TestSupport;

/// <summary>
/// Hosts the real Wallet API against the integration test database, replacing the JWT bearer
/// scheme with <see cref="TestAuthHandler"/> so roles can be driven from request headers.
/// </summary>
internal sealed class WalletApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // The API resolves its connection string while registering services, which happens
        // before the test host can add configuration sources, so the test database is supplied
        // through the environment that WebApplication.CreateBuilder already reads.
        Environment.SetEnvironmentVariable("ConnectionStrings__WalletDb", connectionString);

        builder.ConfigureTestServices(services =>
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { }));
    }
}
