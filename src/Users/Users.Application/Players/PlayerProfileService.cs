using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Users.Application.Abstractions;
using Users.Application.Common;
using Users.Application.Outbox;
using Users.Domain.Players;

namespace Users.Application.Players;

/// <summary>
/// Player profile use cases. Subject-based operations always receive the subject
/// taken from the validated access token, never from the request body.
/// </summary>
public sealed class PlayerProfileService(IUsersDbContext db, TimeProvider timeProvider)
{
    public async Task<Result<PlayerProfileResponse>> CreateAsync(
        string subjectId,
        CreatePlayerProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (await db.Players.AnyAsync(player => player.SubjectId == subjectId, cancellationToken))
        {
            return Result<PlayerProfileResponse>.Failure(PlayerProfileErrors.AlreadyExists);
        }

        var now = timeProvider.GetUtcNow();
        var player = Player.Create(subjectId, request.DisplayName, request.Email, now);
        var registered = new PlayerRegisteredEvent(player.Id, player.SubjectId, player.DisplayName, player.Email, now);

        db.Players.Add(player);
        db.OutboxMessages.Add(OutboxMessage.Create(
            PlayerRegisteredEvent.EventType,
            JsonSerializer.Serialize(registered),
            now));

        try
        {
            // Profile and outbox event are committed by a single SaveChanges (one transaction).
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            if (await db.Players.AnyAsync(player => player.SubjectId == subjectId, cancellationToken))
            {
                return Result<PlayerProfileResponse>.Failure(PlayerProfileErrors.AlreadyExists);
            }

            throw;
        }

        return Result<PlayerProfileResponse>.Success(Map(player));
    }

    public async Task<Result<PlayerProfileResponse>> GetBySubjectAsync(string subjectId, CancellationToken cancellationToken)
    {
        var player = await db.Players
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.SubjectId == subjectId, cancellationToken);

        return ToResult(player);
    }

    public async Task<Result<PlayerProfileResponse>> GetByIdAsync(Guid playerId, CancellationToken cancellationToken)
    {
        var player = await db.Players
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == playerId, cancellationToken);

        return ToResult(player);
    }

    public async Task<Result<PlayerProfileResponse>> UpdateBySubjectAsync(
        string subjectId,
        UpdatePlayerProfileRequest request,
        CancellationToken cancellationToken)
    {
        var player = await db.Players
            .SingleOrDefaultAsync(candidate => candidate.SubjectId == subjectId, cancellationToken);

        return await UpdateAsync(player, request, cancellationToken);
    }

    public async Task<Result<PlayerProfileResponse>> UpdateByIdAsync(
        Guid playerId,
        UpdatePlayerProfileRequest request,
        CancellationToken cancellationToken)
    {
        var player = await db.Players
            .SingleOrDefaultAsync(candidate => candidate.Id == playerId, cancellationToken);

        return await UpdateAsync(player, request, cancellationToken);
    }

    private async Task<Result<PlayerProfileResponse>> UpdateAsync(
        Player? player,
        UpdatePlayerProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (player is null)
        {
            return Result<PlayerProfileResponse>.Failure(PlayerProfileErrors.NotFound);
        }

        player.UpdateProfile(request.DisplayName, request.Email, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        return Result<PlayerProfileResponse>.Success(Map(player));
    }

    private static Result<PlayerProfileResponse> ToResult(Player? player) =>
        player is null
            ? Result<PlayerProfileResponse>.Failure(PlayerProfileErrors.NotFound)
            : Result<PlayerProfileResponse>.Success(Map(player));

    private static PlayerProfileResponse Map(Player player) =>
        new(player.Id, player.DisplayName, player.Email, player.CreatedAt, player.UpdatedAt);
}
