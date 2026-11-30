using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Wallet.Api.Extensions;

/// <summary>Authorization policy names shared with controllers.</summary>
public static class AuthorizationPolicies
{
    public const string PlayerOnly = "PlayerOnly";
    public const string AdminOnly = "AdminOnly";
}

public static class AuthenticationExtensions
{
    private const string SectionName = "Authentication";

    /// <summary>
    /// Validates standard OIDC access tokens against the configured authority
    /// (issuer discovery + signing keys). No identity-provider specific logic.
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);
        var authority = section["Authority"]
            ?? throw new InvalidOperationException($"Configuration '{SectionName}:Authority' is required.");
        var audience = section["Audience"];

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authority;
                options.RequireHttpsMetadata = section.GetValue("RequireHttpsMetadata", true);
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = !string.IsNullOrWhiteSpace(audience),
                    ValidAudience = audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    RoleClaimType = section.GetValue("RoleClaimType", "roles"),
                    NameClaimType = section.GetValue("NameClaimType", "preferred_username")
                };
            });

        return services;
    }

    public static IServiceCollection AddRolePolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.PlayerOnly, policy => policy.RequireRole("player"))
            .AddPolicy(AuthorizationPolicies.AdminOnly, policy => policy.RequireRole("admin"));

        return services;
    }
}
