using System.Reflection;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Users.Application.Players;

namespace Users.Api.Extensions;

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
                Title = "Users API",
                Version = "v1",
                Description =
                    "Player profile management. The player identity is always taken from the validated access token's " +
                    "subject claim, never from the request body. Creating a profile writes the player and a PlayerRegistered " +
                    "outbox message in the same transaction; the outbox publisher then emits the event and the Wallet service " +
                    "provisions USD, EUR and BTC wallets asynchronously. Player self-service routes require the 'player' role; " +
                    "routes that address another player by id require the 'admin' role."
            });

            IncludeXmlComments(options, typeof(SwaggerExtensions).Assembly, includeControllerComments: true);
            IncludeXmlComments(options, typeof(PlayerProfileResponse).Assembly);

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
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Users API v1");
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
