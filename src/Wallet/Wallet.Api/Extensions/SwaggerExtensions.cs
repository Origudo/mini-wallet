using Microsoft.OpenApi;

namespace Wallet.Api.Extensions;

public static class SwaggerExtensions
{
    private const string SecuritySchemeName = "oauth2";

    public static IServiceCollection AddApiSwagger(this IServiceCollection services, IConfiguration configuration)
    {
        var oauth = configuration.GetSection("Swagger:OAuth");
        var scopes = oauth.GetSection("Scopes").GetChildren()
            .ToDictionary(scope => scope.Key, scope => scope.Value ?? scope.Key);

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Wallet API",
                Version = "v1",
                Description =
                    "Amounts in requests are always positive; the transaction type decides the direction. " +
                    "Amounts in responses and transaction history are signed ledger values: negative for BET, positive for WIN. " +
                    "Every ledger entry satisfies BalanceAfter = BalanceBefore + Amount."
            });

            options.AddSecurityDefinition(SecuritySchemeName, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Description = "OpenID Connect Authorization Code flow with PKCE",
                Flows = new OpenApiOAuthFlows
                {
                    AuthorizationCode = new OpenApiOAuthFlow
                    {
                        AuthorizationUrl = new Uri(oauth["AuthorizationUrl"]!),
                        TokenUrl = new Uri(oauth["TokenUrl"]!),
                        Scopes = scopes
                    }
                }
            });

            options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(SecuritySchemeName, document)] = []
            });
        });

        return services;
    }

    public static WebApplication UseApiSwagger(this WebApplication app, IConfiguration configuration)
    {
        var oauth = configuration.GetSection("Swagger:OAuth");
        var scopes = oauth.GetSection("Scopes").GetChildren().Select(scope => scope.Key).ToArray();

        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Wallet API v1");
            options.OAuthClientId(oauth["ClientId"]);
            options.OAuthScopes(scopes);
            options.OAuthUsePkce();
        });

        return app;
    }
}
