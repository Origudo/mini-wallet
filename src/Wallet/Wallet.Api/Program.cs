using MiniWallet.Observability;
using Wallet.Api.Extensions;
using Wallet.Application.Wallets;
using Wallet.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddMiniWalletObservability("wallet-api");

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddRolePolicies();
builder.Services.AddApiSwagger(builder.Configuration);

builder.Services.AddWalletPersistence(builder.Configuration);
builder.Services.AddScoped<WalletService>();
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseApiSwagger(app.Configuration);
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

/// <summary>Exposed so integration tests can host the API with <c>WebApplicationFactory</c>.</summary>
public partial class Program;
