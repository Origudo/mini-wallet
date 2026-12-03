using FluentValidation;
using MiniWallet.Observability;
using Users.Api.Extensions;
using Users.Application.Players;
using Users.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddMiniWalletObservability("users-api");

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddRolePolicies();
builder.Services.AddApiSwagger(builder.Configuration);

builder.Services.AddUsersPersistence(builder.Configuration);
builder.Services.AddScoped<PlayerProfileService>();
builder.Services.AddScoped<IValidator<CreatePlayerProfileRequest>, CreatePlayerProfileRequestValidator>();
builder.Services.AddScoped<IValidator<UpdatePlayerProfileRequest>, UpdatePlayerProfileRequestValidator>();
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