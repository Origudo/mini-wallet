using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wallet.Application.Abstractions;
using Wallet.Infrastructure.Messaging;
using Wallet.Infrastructure.Persistence;

namespace Wallet.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Database access. Required by the Worker (and later by the API).</summary>
    public static IServiceCollection AddWalletPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("WalletDb")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:WalletDb is not configured. Set the ConnectionStrings__WalletDb environment variable (see .env).");

        services.AddDbContext<WalletDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IWalletDbContext>(provider => provider.GetRequiredService<WalletDbContext>());

        return services;
    }

    /// <summary>Service Bus consumer plumbing. Required by the Worker only.</summary>
    public static IServiceCollection AddWalletMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var options = ReadServiceBusOptions(configuration);
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            throw new InvalidOperationException(
                "ServiceBus:ConnectionString is not configured. Set the ServiceBus__ConnectionString environment variable (see .env).");
        }

        services.AddSingleton(options);
        services.AddSingleton(_ => new ServiceBusClient(options.ConnectionString));
        services.AddSingleton(provider => CreateProcessor(provider, options));

        return services;
    }

    /// <summary>
    /// Messages are settled explicitly by the worker: it completes them only after the
    /// database transaction commits, abandons transient failures and dead-letters
    /// payloads that can never succeed.
    /// </summary>
    private static ServiceBusProcessor CreateProcessor(IServiceProvider provider, ServiceBusOptions options)
    {
        var client = provider.GetRequiredService<ServiceBusClient>();

        return client.CreateProcessor(options.TopicName, options.SubscriptionName, new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCalls = Math.Max(1, options.MaxConcurrentCalls),
            MaxAutoLockRenewalDuration = TimeSpan.FromMinutes(5),
            ReceiveMode = ServiceBusReceiveMode.PeekLock
        });
    }

    private static ServiceBusOptions ReadServiceBusOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(ServiceBusOptions.SectionName);

        return new ServiceBusOptions
        {
            ConnectionString = section[nameof(ServiceBusOptions.ConnectionString)] ?? string.Empty,
            TopicName = section[nameof(ServiceBusOptions.TopicName)] is { Length: > 0 } topic ? topic : "player-events",
            SubscriptionName = section[nameof(ServiceBusOptions.SubscriptionName)] is { Length: > 0 } subscription
                ? subscription
                : "wallet-provisioning",
            MaxConcurrentCalls = int.TryParse(section[nameof(ServiceBusOptions.MaxConcurrentCalls)], out var maxCalls) && maxCalls > 0
                ? maxCalls
                : 1,
            TransientRetryDelaySeconds = int.TryParse(section[nameof(ServiceBusOptions.TransientRetryDelaySeconds)], out var retryDelay) && retryDelay > 0
                ? retryDelay
                : 2
        };
    }
}
