namespace Users.Application.Players;

public sealed record PlayerRegisteredEvent(
    Guid PlayerId,
    string SubjectId,
    string DisplayName,
    string Email,
    DateTimeOffset RegisteredAt)
{
    public const string EventType = "PlayerRegistered";
}

public sealed record PlayerProfileResponse(
    Guid Id,
    string DisplayName,
    string Email,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreatePlayerProfileRequest(string DisplayName, string Email);

public sealed record UpdatePlayerProfileRequest(string DisplayName, string Email);
