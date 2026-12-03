using MiniWallet.Observability;
using Wallet.Application.Provisioning;
using Wallet.Infrastructure;
using Wallet.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.AddMiniWalletObservability("wallet-worker");

builder.Services.AddWalletPersistence(builder.Configuration);
builder.Services.AddWalletMessaging(builder.Configuration);
builder.Services.AddScoped<WalletProvisioningService>();
builder.Services.AddScoped<PlayerRegisteredMessageHandler>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<WalletProvisioningWorker>();

var host = builder.Build();
host.Run();
