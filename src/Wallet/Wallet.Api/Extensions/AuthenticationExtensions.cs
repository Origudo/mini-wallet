using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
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
                // Authentication/authorization failures are expected events: log them at Warning with
                // the request path and policy names only. Tokens and headers are never logged.
                options.Events = new JwtBearerEvents
                {
                    OnAuthenticationFailed = LogAuthenticationFailed,
                    OnForbidden = LogForbidden
                };
            });

        return services;
    }

    private static Task LogAuthenticationFailed(AuthenticationFailedContext context)
    {
        Logger(context.HttpContext).LogWarning(
            "Access token rejected for {HttpMethod} {RequestPath}: {FailureType}",
            context.HttpContext.Request.Method,
            context.HttpContext.Request.Path.Value,
            context.Exception.GetType().Name);

        return Task.CompletedTask;
    }

    private static Task LogForbidden(ForbiddenContext context)
    {
        Logger(context.HttpContext).LogWarning(
            "Authorization denied for {HttpMethod} {RequestPath}: policies {Policies} not satisfied by subject {SubjectId}",
            context.HttpContext.Request.Method,
            context.HttpContext.Request.Path.Value,
            string.Join(",", context.HttpContext.GetEndpoint()?.Metadata.OfType<IAuthorizeData>()
                .Select(data => data.Policy)
                .Where(policy => !string.IsNullOrEmpty(policy)) ?? []),
            context.HttpContext.User.FindFirst("sub")?.Value);

        return Task.CompletedTask;
    }

    private static ILogger Logger(HttpContext httpContext) =>
        httpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("MiniWallet.Authentication");

    public static IServiceCollection AddRolePolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(AuthorizationPolicies.PlayerOnly, policy => policy.RequireRole("player"))
            .AddPolicy(AuthorizationPolicies.AdminOnly, policy => policy.RequireRole("admin"));

        return services;
    }
}
