namespace Users.Application.Players;

/// <summary>Integration event published when a player profile is created.</summary>
/// <param name="PlayerId">Identifier of the new player profile.</param>
/// <param name="SubjectId">Identity provider subject that owns the profile.</param>
/// <param name="DisplayName">Display name chosen for the profile.</param>
/// <param name="Email">Email address of the player.</param>
/// <param name="RegisteredAt">When the profile was created (UTC).</param>
public sealed record PlayerRegisteredEvent(
    Guid PlayerId,
    string SubjectId,
    string DisplayName,
    string Email,
    DateTimeOffset RegisteredAt)
{
    public const string EventType = "PlayerRegistered";
}

/// <summary>A player profile.</summary>
/// <param name="Id">Unique identifier of the player (used by the Wallet service as <c>playerId</c>).</param>
/// <param name="DisplayName">Display name of the player.</param>
/// <param name="Email">Email address of the player.</param>
/// <param name="CreatedAt">When the profile was created (UTC).</param>
/// <param name="UpdatedAt">When the profile was last updated (UTC).</param>
public sealed record PlayerProfileResponse(
    Guid Id,
    string DisplayName,
    string Email,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>Payload used to create the authenticated player's profile.</summary>
/// <param name="DisplayName">Display name. Required, 1-100 characters.</param>
/// <param name="Email">Email address. Required, must be a valid address, maximum 256 characters.</param>
public sealed record CreatePlayerProfileRequest(string DisplayName, string Email);

/// <summary>Payload used to update a player profile.</summary>
/// <param name="DisplayName">Display name. Required, 1-100 characters.</param>
/// <param name="Email">Email address. Required, must be a valid address, maximum 256 characters.</param>
public sealed record UpdatePlayerProfileRequest(string DisplayName, string Email);
