using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace MiniWallet.TestConsole.Auth;

/// <summary>
/// Reads the claims this tool displays for a pasted Keycloak access token.
/// </summary>
/// <remarks>
/// The token is NOT validated here — the APIs validate signature, issuer, audience and lifetime. This type only
/// decodes the payload so the UI can show who is signed in, which realm role the token carries, and when it
/// expires. The raw token is kept in memory by the form and is never logged or written to disk.
/// </remarks>
public sealed class KeycloakAccessToken
{
    private KeycloakAccessToken(
        string subject,
        string? username,
        IReadOnlyList<string> roles,
        DateTimeOffset? expiresAt,
        string? issuer)
    {
        Subject = subject;
        Username = username;
        Roles = roles;
        ExpiresAt = expiresAt;
        Issuer = issuer;
    }

    public string Subject { get; }

    public string? Username { get; }

    public IReadOnlyList<string> Roles { get; }

    public DateTimeOffset? ExpiresAt { get; }

    public string? Issuer { get; }

    public string DisplayName => string.IsNullOrWhiteSpace(Username) ? Subject : Username!;

    public bool IsPlayer => Roles.Contains("player", StringComparer.OrdinalIgnoreCase);

    public bool IsAdmin => Roles.Contains("admin", StringComparer.OrdinalIgnoreCase);

    public bool IsExpired => ExpiresAt is { } expiresAt && expiresAt <= DateTimeOffset.UtcNow;

    public string RoleSummary => Roles.Count == 0 ? "none" : string.Join(", ", Roles);

    /// <summary>Parses a JWT (optionally prefixed with <c>Bearer </c>) without verifying its signature.</summary>
    public static bool TryParse(
        string? raw,
        [NotNullWhen(true)] out KeycloakAccessToken? token,
        out string error)
    {
        token = null;
        error = string.Empty;

        var value = Normalize(raw);
        if (value.Length == 0)
        {
            error = "Paste the access token issued by Keycloak (Swagger → Authorize).";
            return false;
        }

        var segments = value.Split('.');
        if (segments.Length != 3)
        {
            error = "The value is not a JWT access token: three dot-separated segments were expected.";
            return false;
        }

        JsonDocument document;
        try
        {
            var payload = DecodeBase64Url(segments[1]);
            document = JsonDocument.Parse(payload);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            error = "The token payload could not be decoded as JSON.";
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            var subject = ReadString(root, "sub");
            if (string.IsNullOrWhiteSpace(subject))
            {
                error = "The token has no 'sub' claim.";
                return false;
            }

            token = new KeycloakAccessToken(
                subject,
                ReadString(root, "preferred_username") ?? ReadString(root, "name"),
                ReadRoles(root),
                ReadExpiry(root),
                ReadString(root, "iss"));
            return true;
        }
    }

    /// <summary>Trims the value and removes an optional <c>Bearer </c> prefix.</summary>
    public static string Normalize(string? raw)
    {
        var value = raw?.Trim() ?? string.Empty;
        return value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? value["Bearer ".Length..].Trim()
            : value;
    }

    private static List<string> ReadRoles(JsonElement root)
    {
        var roles = new List<string>();
        AddRoles(root, "roles", roles);

        // Keycloak also emits the realm roles under realm_access.roles; accept either shape.
        if (root.TryGetProperty("realm_access", out var realmAccess) &&
            realmAccess.ValueKind == JsonValueKind.Object)
        {
            AddRoles(realmAccess, "roles", roles);
        }

        return roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void AddRoles(JsonElement element, string propertyName, List<string> roles)
    {
        if (!element.TryGetProperty(propertyName, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var entry in value.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } role)
            {
                roles.Add(role);
            }
        }
    }

    private static DateTimeOffset? ReadExpiry(JsonElement root)
    {
        if (!root.TryGetProperty("exp", out var value) || !value.TryGetInt64(out var seconds))
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static byte[] DecodeBase64Url(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized = normalized.PadRight(normalized.Length + ((4 - normalized.Length % 4) % 4), '=');
        return Convert.FromBase64String(normalized);
    }
}
