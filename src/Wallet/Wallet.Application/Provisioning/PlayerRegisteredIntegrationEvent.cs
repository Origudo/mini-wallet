using System.Text.Json;

namespace Wallet.Application.Provisioning;

/// <summary>
/// The <c>PlayerRegistered</c> integration event as published by the Users service.
/// The property names mirror that contract exactly (System.Text.Json default naming),
/// so the same message can be consumed without a second, incompatible definition.
/// </summary>
public sealed record PlayerRegisteredIntegrationEvent(
    Guid PlayerId,
    string SubjectId,
    string DisplayName,
    string Email,
    DateTimeOffset RegisteredAt)
{
    public const string EventType = "PlayerRegistered";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static bool TryParse(string? payload, out PlayerRegisteredIntegrationEvent? registered)
    {
        registered = null;

        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        try
        {
            registered = JsonSerializer.Deserialize<PlayerRegisteredIntegrationEvent>(payload, JsonOptions);
            return registered is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
