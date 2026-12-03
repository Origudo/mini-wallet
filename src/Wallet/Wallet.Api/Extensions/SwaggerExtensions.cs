using System.Reflection;
﻿using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Wallet.Application.Wallets;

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
                    "Wallets, balances and the transaction ledger. Amounts in requests are always positive; the transaction " +
                    "type decides the direction (BET debits, WIN credits). Amounts in responses and transaction history are " +
                    "signed ledger values: negative for BET, positive for WIN. Every ledger entry satisfies " +
                    "BalanceAfter = BalanceBefore + Amount, and a wallet balance can never become negative. " +
                    "Wallet balances are read from the current balance column, not recomputed per request."
            });

            IncludeXmlComments(options, typeof(SwaggerExtensions).Assembly, includeControllerComments: true);
            IncludeXmlComments(options, typeof(WalletResponse).Assembly);

            options.OperationFilter<SwaggerExamplesOperationFilter>();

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

    /// <summary>Includes the XML documentation of an assembly when the file was generated.</summary>
    private static void IncludeXmlComments(
        SwaggerGenOptions options,
        Assembly assembly,
        bool includeControllerComments = false)
    {
        var xmlPath = Path.ChangeExtension(assembly.Location, ".xml");

        if (File.Exists(xmlPath))
        {
            options.IncludeXmlComments(xmlPath, includeControllerComments);
        }
    }
}
