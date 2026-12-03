using MiniWallet.Observability;
using Users.Infrastructure;
using Users.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.AddMiniWalletObservability("users-worker");

builder.Services.AddUsersPersistence(builder.Configuration);
builder.Services.AddUsersOutboxPublishing(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<OutboxPublisherWorker>();

var host = builder.Build();
host.Run();