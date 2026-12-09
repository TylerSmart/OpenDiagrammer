using App.Core.Authentication;
using App.Core.Boards;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

/// <summary>
/// Reassigns restrict-deleted user references in OpenDiagrammer (boards and revisions)
/// to the acting administrator before deleting the user account.
/// </summary>
public sealed class OpenDiagrammerUserDeletionHandler(AppDbContext dbContext) : IUserDeletionHandler
{
    public async Task PrepareForUserDeletionAsync(
        Guid actorAdminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default
    )
    {
        var ownedBoards = await dbContext
            .Boards.Include(b => b.Members)
            .Where(b => b.OwnerId == targetUserId)
            .ToListAsync(cancellationToken);

        foreach (var board in ownedBoards)
        {
            board.OwnerId = actorAdminUserId;

            var existingActorMembership = board.Members.FirstOrDefault(m =>
                m.UserId == actorAdminUserId
            );
            if (existingActorMembership is not null)
            {
                existingActorMembership.Role = BoardRole.Owner;
            }
            else
            {
                dbContext.BoardMembers.Add(
                    new BoardMember
                    {
                        BoardId = board.Id,
                        UserId = actorAdminUserId,
                        Role = BoardRole.Owner,
                    }
                );
            }
        }

        var revisions = await dbContext
            .BoardRevisions.Where(r => r.CreatedById == targetUserId)
            .ToListAsync(cancellationToken);

        foreach (var revision in revisions)
        {
            revision.CreatedById = actorAdminUserId;
        }
    }
}
