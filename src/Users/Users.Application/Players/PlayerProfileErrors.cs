using Users.Application.Common;

namespace Users.Application.Players;

public static class PlayerProfileErrors
{
    public static readonly Error NotFound =
        new("player_not_found", "Player profile was not found.", ErrorType.NotFound);

    public static readonly Error AlreadyExists =
        new("player_profile_exists", "A player profile already exists for this account.", ErrorType.Conflict);
}
