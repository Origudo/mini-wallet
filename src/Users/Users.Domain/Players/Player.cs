using Users.Domain.Common;

namespace Users.Domain.Players;

/// <summary>
/// Player profile owned by a Keycloak subject. The subject id always originates
/// from a validated access token, never from client supplied data.
/// </summary>
public sealed class Player
{
    public const int SubjectIdMaxLength = 128;
    public const int DisplayNameMaxLength = 100;
    public const int EmailMaxLength = 256;

    private Player()
    {
    }

    private Player(Guid id, string subjectId, string displayName, string email, DateTimeOffset createdAt)
    {
        Id = id;
        SubjectId = subjectId;
        DisplayName = displayName;
        Email = email;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string SubjectId { get; private set; } = null!;

    public string DisplayName { get; private set; } = null!;

    public string Email { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Player Create(string subjectId, string displayName, string email, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(subjectId))
        {
            throw new DomainException("Player subject id is required.");
        }

        if (subjectId.Trim().Length > SubjectIdMaxLength)
        {
            throw new DomainException($"Player subject id cannot exceed {SubjectIdMaxLength} characters.");
        }

        return new Player(
            Guid.NewGuid(),
            subjectId.Trim(),
            NormalizeDisplayName(displayName),
            NormalizeEmail(email),
            now);
    }

    public void UpdateProfile(string displayName, string email, DateTimeOffset now)
    {
        DisplayName = NormalizeDisplayName(displayName);
        Email = NormalizeEmail(email);
        UpdatedAt = now;
    }

    private static string NormalizeDisplayName(string displayName)
    {
        var value = displayName?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            throw new DomainException("Display name is required.");
        }

        if (value.Length > DisplayNameMaxLength)
        {
            throw new DomainException($"Display name cannot exceed {DisplayNameMaxLength} characters.");
        }

        return value;
    }

    private static string NormalizeEmail(string email)
    {
        var value = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(value))
        {
            throw new DomainException("Email is required.");
        }

        if (value.Length > EmailMaxLength)
        {
            throw new DomainException($"Email cannot exceed {EmailMaxLength} characters.");
        }

        if (!value.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainException("Email format is invalid.");
        }

        return value;
    }
}
