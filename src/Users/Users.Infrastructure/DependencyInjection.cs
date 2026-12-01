using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Users.Application.Abstractions;
using Users.Application.Outbox;
using Users.Infrastructure.Messaging;
using Users.Infrastructure.Outbox;
using Users.Infrastructure.Persistence;

namespace Users.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Database access. Required by the API and the Worker.</summary>
    public static IServiceCollection AddUsersPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("UsersDb")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:UsersDb is not configured. Set the ConnectionStrings__UsersDb environment variable (see .env).");

        services.AddDbContext<UsersDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IUsersDbContext>(provider => provider.GetRequiredService<UsersDbContext>());

        return services;
    }

    /// <summary>Outbox publishing to the message broker. Required by the Worker only.</summary>
    public static IServiceCollection AddUsersOutboxPublishing(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(ServiceBusOptions.SectionName);
        var options = new ServiceBusOptions
        {
            ConnectionString = section[nameof(ServiceBusOptions.ConnectionString)] ?? string.Empty,
            TopicName = section[nameof(ServiceBusOptions.TopicName)] ?? "player-events"
        };

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            throw new InvalidOperationException(
                "ServiceBus:ConnectionString is not configured. Set the ServiceBus__ConnectionString environment variable (see .env).");
        }

        services.AddSingleton(options);
        services.AddSingleton(_ => new ServiceBusClient(options.ConnectionString));
        services.AddSingleton<IEventPublisher, ServiceBusEventPublisher>();
        services.AddSingleton(CreateOutboxOptions(configuration));
        services.AddScoped<IOutboxProcessor, OutboxProcessor>();

        return services;
    }

    private static OutboxOptions CreateOutboxOptions(IConfiguration configuration)
    {
        var section = configuration.GetSection(OutboxOptions.SectionName);

        return new OutboxOptions
        {
            BatchSize = ReadPositive(section, nameof(OutboxOptions.BatchSize), 20),
            LeaseSeconds = ReadPositive(section, nameof(OutboxOptions.LeaseSeconds), 60),
            PollIntervalSeconds = ReadPositive(section, nameof(OutboxOptions.PollIntervalSeconds), 5),
            WorkerId = section[nameof(OutboxOptions.WorkerId)] is { Length: > 0 } workerId
                ? workerId
                : Environment.MachineName
        };
    }

    private static int ReadPositive(IConfigurationSection section, string key, int fallback) =>
        int.TryParse(section[key], out var value) && value > 0 ? value : fallback;
}