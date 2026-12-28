using System.Text.Json;
using App.Core.Authentication;
using App.Core.Boards;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class BoardService(
    AppDbContext dbContext,
    INotificationService? notificationService = null,
    IBoardCrdtRoomManager? roomManager = null,
    IYDotNetDiagramCodec? diagramCodec = null
) : IBoardService
{
    public async Task<IReadOnlyList<BoardSummaryDto>> GetBoardsAsync(
        Guid userId,
        bool includeAll = false,
        CancellationToken cancellationToken = default
    )
    {
        if (includeAll && !await IsInstanceAdminAsync(userId, cancellationToken))
        {
            throw new ForbiddenException(
                "Administrator privileges are required to list all instance boards."
            );
        }

        IQueryable<Board> query = dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Owner)
            .Include(b => b.Members);

        if (!includeAll)
        {
            query = query.Where(b => b.OwnerId == userId || b.Members.Any(m => m.UserId == userId));
        }

        var boards = await query
            .OrderByDescending(b => b.ModifiedAt)
            .ToListAsync(cancellationToken);

        var favoriteIds = await dbContext
            .BoardFavorites.AsNoTracking()
            .Where(f => f.UserId == userId)
            .Select(f => f.BoardId)
            .ToHashSetAsync(cancellationToken);

        return boards
            .Select(b =>
            {
                var userRole =
                    b.OwnerId == userId
                        ? BoardRole.Owner
                        : b.Members.FirstOrDefault(m => m.UserId == userId)?.Role
                            ?? BoardRole.Viewer;

                return new BoardSummaryDto(
                    Id: b.Id,
                    Name: b.Name,
                    Description: b.Description,
                    OwnerId: b.OwnerId,
                    OwnerUsername: b.Owner.Username,
                    UserRole: userRole,
                    BackgroundType: b.BackgroundType,
                    BackgroundColor: b.BackgroundColor,
                    BackgroundOpacity: b.BackgroundOpacity,
                    Mode: b.Mode,
                    MemberCount: b.Members.Count,
                    CreatedAt: b.CreatedAt,
                    ModifiedAt: b.ModifiedAt,
                    IsFavorite: favoriteIds.Contains(b.Id)
                );
            })
            .ToList();
    }

    public async Task<BoardDetailDto?> GetBoardByIdAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Owner)
            .Include(b => b.Members)
                .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return null;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (
            board.OwnerId != userId
            && member is null
            && !await IsInstanceAdminAsync(userId, cancellationToken)
        )
        {
            throw new ForbiddenException("You do not have permission to view this board.");
        }

        var userRole = board.OwnerId == userId ? BoardRole.Owner : member?.Role ?? BoardRole.Viewer;

        var memberDtos = board
            .Members.Select(m => new BoardMemberDto(
                Id: m.Id,
                BoardId: m.BoardId,
                UserId: m.UserId,
                Username: m.User.Username,
                Email: m.User.Email,
                Role: m.Role,
                CreatedAt: m.CreatedAt
            ))
            .ToList();

        var crdtState = board.CrdtState;
        var canvasDataJson = board.CanvasDataJson;
        if (roomManager is not null)
        {
            (crdtState, canvasDataJson) = await roomManager.GetLatestStateAsync(
                boardId,
                crdtState,
                canvasDataJson,
                cancellationToken
            );
        }

        return new BoardDetailDto(
            Id: board.Id,
            Name: board.Name,
            Description: board.Description,
            OwnerId: board.OwnerId,
            OwnerUsername: board.Owner.Username,
            UserRole: userRole,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: board.Mode,
            ThinkModeConfigJson: board.ThinkModeConfigJson,
            CanvasDataJson: canvasDataJson,
            CreatedAt: board.CreatedAt,
            ModifiedAt: board.ModifiedAt,
            Members: memberDtos,
            CrdtState: crdtState
        );
    }

    public async Task<BoardDetailDto> CreateBoardAsync(
        Guid userId,
        CreateBoardRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var user = await dbContext.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        if (
            string.Equals(
                user.Role,
                OpenDiagrammerRoleCatalog.GuestRole,
                StringComparison.OrdinalIgnoreCase
            ) && !user.IsAdmin
        )
        {
            throw new ForbiddenException("Guest users cannot create new boards.");
        }

        if (request.CanvasDataJson is { Length: > 5 * 1024 * 1024 })
        {
            throw new DomainValidationException("Canvas data exceeds maximum size of 5 MB.");
        }

        string? initialCanvasDataJson = null;
        byte[]? initialCrdtState = null;
        if (!string.IsNullOrWhiteSpace(request.CanvasDataJson))
        {
            initialCanvasDataJson = request.CanvasDataJson;
            if (LooksLikeDiagramJson(initialCanvasDataJson))
            {
                var codec = diagramCodec ?? new YDotNetDiagramCodec();
                var result = codec.ApplyDiagramTransform(
                    null,
                    initialCanvasDataJson,
                    (shapes, conns) => (shapes, conns)
                );
                initialCanvasDataJson = result.CanvasDataJson;
                initialCrdtState = result.FullCrdtState;
            }
        }

        var board = new Board
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            OwnerId = userId,
            BackgroundType = request.BackgroundType ?? BoardBackgroundType.GridLines,
            BackgroundColor = request.BackgroundColor,
            BackgroundOpacity = request.BackgroundOpacity ?? 1.0,
            Mode = BoardMode.Normal,
            CanvasDataJson = initialCanvasDataJson,
            CrdtState = initialCrdtState,
        };

        var ownerMember = new BoardMember
        {
            Id = Guid.NewGuid(),
            BoardId = board.Id,
            UserId = userId,
            Role = BoardRole.Owner,
        };

        board.Members.Add(ownerMember);

        dbContext.Boards.Add(board);
        await dbContext.SaveChangesAsync(cancellationToken);

        var memberDto = new BoardMemberDto(
            Id: ownerMember.Id,
            BoardId: board.Id,
            UserId: user.Id,
            Username: user.Username,
            Email: user.Email,
            Role: BoardRole.Owner,
            CreatedAt: ownerMember.CreatedAt
        );

        return new BoardDetailDto(
            Id: board.Id,
            Name: board.Name,
            Description: board.Description,
            OwnerId: board.OwnerId,
            OwnerUsername: user.Username,
            UserRole: BoardRole.Owner,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: board.Mode,
            ThinkModeConfigJson: board.ThinkModeConfigJson,
            CanvasDataJson: board.CanvasDataJson,
            CreatedAt: board.CreatedAt,
            ModifiedAt: board.ModifiedAt,
            Members: [memberDto],
            CrdtState: board.CrdtState
        );
    }

    public async Task<BoardDetailDto?> UpdateBoardAsync(
        Guid userId,
        Guid boardId,
        UpdateBoardRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.Include(b => b.Owner)
            .Include(b => b.Members)
                .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return null;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (board.OwnerId != userId && member is null)
        {
            throw new ForbiddenException("You are not a member of this board.");
        }

        var userRole = board.OwnerId == userId ? BoardRole.Owner : member!.Role;

        // Content edits require at least Editor role
        if (!userRole.CanEditBoard())
        {
            throw new ForbiddenException("You do not have permission to edit this board.");
        }

        // Mode & Think Mode config changes require at least Admin role per PRD
        var thinkConfigChanged = !string.Equals(
            board.ThinkModeConfigJson,
            request.ThinkModeConfigJson,
            StringComparison.Ordinal
        );
        if ((board.Mode != request.Mode || thinkConfigChanged) && !userRole.CanChangeBoardMode())
        {
            throw new ForbiddenException(
                "Only board owners and administrators can change the board mode."
            );
        }

        if (request.ThinkModeConfigJson is { Length: > 16_384 })
        {
            throw new DomainValidationException("Think Mode configuration is too large.");
        }

        if (request.CanvasDataJson is { Length: > 5 * 1024 * 1024 })
        {
            throw new DomainValidationException("Canvas data exceeds maximum size of 5 MB.");
        }

        board.Name = request.Name.Trim();
        board.Description = request.Description?.Trim();
        board.BackgroundType = request.BackgroundType;
        board.BackgroundColor = request.BackgroundColor;
        board.BackgroundOpacity = request.BackgroundOpacity;
        board.Mode = request.Mode;
        board.ThinkModeConfigJson = request.ThinkModeConfigJson;
        if (request.CanvasDataJson is not null)
        {
            board.CanvasDataJson = request.CanvasDataJson;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var memberDtos = board
            .Members.Select(m => new BoardMemberDto(
                Id: m.Id,
                BoardId: m.BoardId,
                UserId: m.UserId,
                Username: m.User.Username,
                Email: m.User.Email,
                Role: m.Role,
                CreatedAt: m.CreatedAt
            ))
            .ToList();

        var crdtState = board.CrdtState;
        var canvasDataJson = board.CanvasDataJson;
        if (roomManager is not null)
        {
            (crdtState, canvasDataJson) = await roomManager.GetLatestStateAsync(
                boardId,
                crdtState,
                canvasDataJson,
                cancellationToken
            );
        }

        return new BoardDetailDto(
            Id: board.Id,
            Name: board.Name,
            Description: board.Description,
            OwnerId: board.OwnerId,
            OwnerUsername: board.Owner.Username,
            UserRole: userRole,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: board.Mode,
            ThinkModeConfigJson: board.ThinkModeConfigJson,
            CanvasDataJson: canvasDataJson,
            CreatedAt: board.CreatedAt,
            ModifiedAt: board.ModifiedAt,
            Members: memberDtos,
            CrdtState: crdtState
        );
    }

    public async Task<BoardDetailDto?> UpdateCanvasDataAsync(
        Guid userId,
        Guid boardId,
        UpdateCanvasDataRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (roomManager is not null)
        {
            return await roomManager.UpdateCanvasDataAsync(
                userId,
                boardId,
                request.CanvasDataJson,
                cancellationToken
            );
        }

        var board = await dbContext
            .Boards.Include(b => b.Owner)
            .Include(b => b.Members)
                .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return null;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (board.OwnerId != userId && member is null)
        {
            throw new ForbiddenException("You are not a member of this board.");
        }

        var userRole = board.OwnerId == userId ? BoardRole.Owner : member!.Role;

        if (
            !userRole.CanEditBoard()
            && !(
                userRole == BoardRole.Viewer
                && board.Mode == BoardMode.ThinkMode
                && IsViewerParticipationEnabled(board.ThinkModeConfigJson)
            )
        )
        {
            throw new ForbiddenException("You do not have permission to edit this board.");
        }

        if (request.CanvasDataJson is { Length: > 5 * 1024 * 1024 })
        {
            throw new DomainValidationException("Canvas data exceeds maximum size of 5 MB.");
        }

        board.CanvasDataJson = request.CanvasDataJson;

        await dbContext.SaveChangesAsync(cancellationToken);

        var memberDtos = board
            .Members.Select(m => new BoardMemberDto(
                Id: m.Id,
                BoardId: m.BoardId,
                UserId: m.UserId,
                Username: m.User.Username,
                Email: m.User.Email,
                Role: m.Role,
                CreatedAt: m.CreatedAt
            ))
            .ToList();

        return new BoardDetailDto(
            Id: board.Id,
            Name: board.Name,
            Description: board.Description,
            OwnerId: board.OwnerId,
            OwnerUsername: board.Owner.Username,
            UserRole: userRole,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: board.Mode,
            ThinkModeConfigJson: board.ThinkModeConfigJson,
            CanvasDataJson: board.CanvasDataJson,
            CreatedAt: board.CreatedAt,
            ModifiedAt: board.ModifiedAt,
            Members: memberDtos,
            CrdtState: board.CrdtState
        );
    }

    public async Task<BoardDetailDto?> UpdateCrdtStateAsync(
        Guid userId,
        Guid boardId,
        UpdateCrdtStateRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.Include(b => b.Owner)
            .Include(b => b.Members)
                .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return null;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (board.OwnerId != userId && member is null)
        {
            throw new ForbiddenException("You are not a member of this board.");
        }

        var userRole = board.OwnerId == userId ? BoardRole.Owner : member!.Role;

        if (
            !userRole.CanEditBoard()
            && !(
                userRole == BoardRole.Viewer
                && board.Mode == BoardMode.ThinkMode
                && IsViewerParticipationEnabled(board.ThinkModeConfigJson)
            )
        )
        {
            throw new ForbiddenException("You do not have permission to edit this board.");
        }

        if (request.CrdtState is { Length: > 5 * 1024 * 1024 })
        {
            throw new DomainValidationException("CRDT state exceeds maximum size of 5 MB.");
        }

        board.CrdtState = request.CrdtState;

        await dbContext.SaveChangesAsync(cancellationToken);

        var memberDtos = board
            .Members.Select(m => new BoardMemberDto(
                Id: m.Id,
                BoardId: m.BoardId,
                UserId: m.UserId,
                Username: m.User.Username,
                Email: m.User.Email,
                Role: m.Role,
                CreatedAt: m.CreatedAt
            ))
            .ToList();

        return new BoardDetailDto(
            Id: board.Id,
            Name: board.Name,
            Description: board.Description,
            OwnerId: board.OwnerId,
            OwnerUsername: board.Owner.Username,
            UserRole: userRole,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: board.Mode,
            ThinkModeConfigJson: board.ThinkModeConfigJson,
            CanvasDataJson: board.CanvasDataJson,
            CreatedAt: board.CreatedAt,
            ModifiedAt: board.ModifiedAt,
            Members: memberDtos,
            CrdtState: board.CrdtState
        );
    }

    public async Task<byte[]?> GetCrdtStateAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return null;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (
            board.OwnerId != userId
            && member is null
            && !await IsInstanceAdminAsync(userId, cancellationToken)
        )
        {
            throw new ForbiddenException("You do not have permission to view this board.");
        }

        if (roomManager is not null)
        {
            var (latestCrdt, _) = await roomManager.GetLatestStateAsync(
                boardId,
                board.CrdtState,
                board.CanvasDataJson,
                cancellationToken
            );
            return latestCrdt;
        }

        return board.CrdtState;
    }

    public async Task<bool> DeleteBoardAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext.Boards.FirstOrDefaultAsync(
            b => b.Id == boardId,
            cancellationToken
        );

        if (board is null)
        {
            return false;
        }

        if (board.OwnerId != userId && !await IsInstanceAdminAsync(userId, cancellationToken))
        {
            throw new ForbiddenException(
                "Only the board owner or an administrator can delete this board."
            );
        }

        roomManager?.InvalidateBoard(boardId);
        dbContext.Boards.Remove(board);
        await dbContext.SaveChangesAsync(cancellationToken);

        return true;
    }

    public async Task<bool> TransferOwnershipAsync(
        Guid userId,
        Guid boardId,
        Guid newOwnerId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return false;
        }

        if (board.OwnerId != userId)
        {
            throw new ForbiddenException("Only the board owner can transfer ownership.");
        }

        if (newOwnerId == userId)
        {
            throw new ArgumentException("You are already the owner of this board.");
        }

        var newOwnerUser = await dbContext.Users.FirstOrDefaultAsync(
            u => u.Id == newOwnerId,
            cancellationToken
        );
        if (newOwnerUser is null)
        {
            throw new InvalidOperationException(
                "The target user for ownership transfer does not exist."
            );
        }

        // Update board owner
        board.OwnerId = newOwnerId;

        // Ensure old owner is member with Admin role
        var oldOwnerMember = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (oldOwnerMember != null)
        {
            oldOwnerMember.Role = BoardRole.Admin;
        }
        else
        {
            dbContext.BoardMembers.Add(
                new BoardMember
                {
                    Id = Guid.NewGuid(),
                    BoardId = board.Id,
                    UserId = userId,
                    Role = BoardRole.Admin,
                }
            );
        }

        // Ensure new owner is member with Owner role
        var newOwnerMember = board.Members.FirstOrDefault(m => m.UserId == newOwnerId);
        if (newOwnerMember != null)
        {
            newOwnerMember.Role = BoardRole.Owner;
        }
        else
        {
            dbContext.BoardMembers.Add(
                new BoardMember
                {
                    Id = Guid.NewGuid(),
                    BoardId = board.Id,
                    UserId = newOwnerId,
                    Role = BoardRole.Owner,
                }
            );
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (notificationService is not null)
        {
            try
            {
                await notificationService.NotifyAsync(
                    new CreateNotificationInput(
                        newOwnerId,
                        NotificationType.OwnershipTransferred,
                        "Board Ownership Transferred",
                        $"You are now the owner of \"{board.Name}\".",
                        ActionUrl: $"/board/{board.Id}",
                        DeduplicationKey: null,
                        BridgeToWebPush: true,
                        PushTag: $"opendiagrammer-board-owner-{board.Id}"
                    ),
                    cancellationToken
                );
            }
            catch
            {
                // Notification failures must not fail ownership transfer
            }
        }

        return true;
    }

    public async Task<IReadOnlyList<BoardRevisionSummaryDto>> GetBoardRevisionsAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new KeyNotFoundException($"Board with ID {boardId} was not found.");
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (board.OwnerId != userId && member is null)
        {
            throw new ForbiddenException(
                "You do not have permission to view revisions for this board."
            );
        }

        var revisions = await dbContext
            .BoardRevisions.AsNoTracking()
            .Include(r => r.CreatedBy)
            .Where(r => r.BoardId == boardId)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new BoardRevisionSummaryDto(
                r.Id,
                r.BoardId,
                r.Title,
                r.Description,
                r.CreatedById,
                r.CreatedBy.Username,
                r.CreatedAt
            ))
            .ToListAsync(cancellationToken);

        return revisions;
    }

    public async Task<BoardRevisionDto?> GetBoardRevisionByIdAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return null;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (board.OwnerId != userId && member is null)
        {
            throw new ForbiddenException("You do not have permission to view this revision.");
        }

        var revision = await dbContext
            .BoardRevisions.AsNoTracking()
            .Include(r => r.CreatedBy)
            .FirstOrDefaultAsync(
                r => r.Id == revisionId && r.BoardId == boardId,
                cancellationToken
            );

        if (revision is null)
        {
            return null;
        }

        return new BoardRevisionDto(
            revision.Id,
            revision.BoardId,
            revision.Title,
            revision.Description,
            revision.CreatedById,
            revision.CreatedBy.Username,
            revision.CanvasDataJson,
            revision.CrdtState,
            revision.CreatedAt
        );
    }

    public async Task<BoardRevisionDto> CreateBoardRevisionAsync(
        Guid userId,
        Guid boardId,
        CreateBoardRevisionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (roomManager is not null)
        {
            await roomManager.FlushBoardAsync(boardId, cancellationToken);
        }

        var board = await dbContext
            .Boards.Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new KeyNotFoundException($"Board with ID {boardId} was not found.");
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (board.OwnerId != userId && member is null)
        {
            throw new ForbiddenException(
                "You do not have permission to create revisions on this board."
            );
        }

        var userRole = board.OwnerId == userId ? BoardRole.Owner : member!.Role;
        if (!userRole.CanCreateRevision())
        {
            throw new ForbiddenException("Your role does not permit creating revisions.");
        }

        var user = await dbContext.Users.FindAsync([userId], cancellationToken);

        var revision = new BoardRevision
        {
            Id = Guid.NewGuid(),
            BoardId = board.Id,
            CreatedById = userId,
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            CanvasDataJson = board.CanvasDataJson,
            CrdtState = board.CrdtState,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        dbContext.BoardRevisions.Add(revision);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new BoardRevisionDto(
            revision.Id,
            revision.BoardId,
            revision.Title,
            revision.Description,
            revision.CreatedById,
            user?.Username ?? "Unknown",
            revision.CanvasDataJson,
            revision.CrdtState,
            revision.CreatedAt
        );
    }

    public async Task<BoardDetailDto?> RestoreBoardRevisionAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.Include(b => b.Owner)
            .Include(b => b.Members)
                .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return null;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (board.OwnerId != userId && member is null)
        {
            throw new ForbiddenException(
                "You do not have permission to restore revisions on this board."
            );
        }

        var userRole = board.OwnerId == userId ? BoardRole.Owner : member!.Role;
        if (!userRole.CanManageRevisions())
        {
            throw new ForbiddenException(
                "Only board owners and administrators can restore revisions."
            );
        }

        var revision = await dbContext
            .BoardRevisions.AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.Id == revisionId && r.BoardId == boardId,
                cancellationToken
            );

        if (revision is null)
        {
            throw new KeyNotFoundException($"Revision with ID {revisionId} was not found.");
        }

        var user = await dbContext.Users.FindAsync([userId], cancellationToken);
        var operatorUsername = user?.Username ?? "System";

        // Save current board state as a pre-restore backup revision first
        var backupRevision = new BoardRevision
        {
            Id = Guid.NewGuid(),
            BoardId = board.Id,
            CreatedById = userId,
            Title = $"Pre-restore Snapshot (Before '{revision.Title}')",
            Description = $"Automatic backup created before restoring revision '{revision.Title}'",
            CanvasDataJson = board.CanvasDataJson,
            CrdtState = board.CrdtState,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        dbContext.BoardRevisions.Add(backupRevision);

        // Apply revision state to board
        board.CanvasDataJson = revision.CanvasDataJson;
        board.CrdtState = revision.CrdtState;
        board.ModifiedAt = DateTimeOffset.UtcNow;
        board.ModifiedBy = operatorUsername;

        await dbContext.SaveChangesAsync(cancellationToken);

        var memberDtos = board
            .Members.Select(m => new BoardMemberDto(
                Id: m.Id,
                BoardId: m.BoardId,
                UserId: m.UserId,
                Username: m.User.Username,
                Email: m.User.Email,
                Role: m.Role,
                CreatedAt: m.CreatedAt
            ))
            .ToList();

        return new BoardDetailDto(
            Id: board.Id,
            Name: board.Name,
            Description: board.Description,
            OwnerId: board.OwnerId,
            OwnerUsername: board.Owner.Username,
            UserRole: userRole,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: board.Mode,
            ThinkModeConfigJson: board.ThinkModeConfigJson,
            CanvasDataJson: board.CanvasDataJson,
            CreatedAt: board.CreatedAt,
            ModifiedAt: board.ModifiedAt,
            Members: memberDtos,
            CrdtState: board.CrdtState
        );
    }

    public async Task<BoardDetailDto?> DuplicateBoardAsync(
        Guid userId,
        Guid boardId,
        DuplicateBoardRequest? request = null,
        CancellationToken cancellationToken = default
    )
    {
        var user = await dbContext.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        if (
            string.Equals(
                user.Role,
                OpenDiagrammerRoleCatalog.GuestRole,
                StringComparison.OrdinalIgnoreCase
            ) && !user.IsAdmin
        )
        {
            throw new ForbiddenException("Guest users cannot duplicate boards.");
        }

        var source = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (source is null)
        {
            return null;
        }

        var isMember = source.OwnerId == userId || source.Members.Any(m => m.UserId == userId);
        if (!isMember && !await IsInstanceAdminAsync(userId, cancellationToken))
        {
            throw new ForbiddenException("You do not have permission to duplicate this board.");
        }

        var crdtState = source.CrdtState;
        var canvasDataJson = source.CanvasDataJson;
        if (roomManager is not null)
        {
            (crdtState, canvasDataJson) = await roomManager.GetLatestStateAsync(
                boardId,
                crdtState,
                canvasDataJson,
                cancellationToken
            );
        }

        var duplicateName = string.IsNullOrWhiteSpace(request?.Name)
            ? $"{source.Name} (Copy)"
            : request.Name.Trim();
        if (duplicateName.Length > 200)
        {
            duplicateName = duplicateName[..200];
        }

        var copy = new Board
        {
            Id = Guid.NewGuid(),
            Name = duplicateName,
            Description = source.Description,
            OwnerId = userId,
            BackgroundType = source.BackgroundType,
            BackgroundColor = source.BackgroundColor,
            BackgroundOpacity = source.BackgroundOpacity,
            Mode = BoardMode.Normal,
            ThinkModeConfigJson = null,
            CanvasDataJson = canvasDataJson,
            CrdtState = crdtState?.ToArray(),
        };

        var ownerMember = new BoardMember
        {
            Id = Guid.NewGuid(),
            BoardId = copy.Id,
            UserId = userId,
            Role = BoardRole.Owner,
        };
        copy.Members.Add(ownerMember);

        dbContext.Boards.Add(copy);
        await dbContext.SaveChangesAsync(cancellationToken);

        var memberDto = new BoardMemberDto(
            Id: ownerMember.Id,
            BoardId: copy.Id,
            UserId: user.Id,
            Username: user.Username,
            Email: user.Email,
            Role: BoardRole.Owner,
            CreatedAt: ownerMember.CreatedAt
        );

        return new BoardDetailDto(
            Id: copy.Id,
            Name: copy.Name,
            Description: copy.Description,
            OwnerId: copy.OwnerId,
            OwnerUsername: user.Username,
            UserRole: BoardRole.Owner,
            BackgroundType: copy.BackgroundType,
            BackgroundColor: copy.BackgroundColor,
            BackgroundOpacity: copy.BackgroundOpacity,
            Mode: copy.Mode,
            ThinkModeConfigJson: copy.ThinkModeConfigJson,
            CanvasDataJson: copy.CanvasDataJson,
            CreatedAt: copy.CreatedAt,
            ModifiedAt: copy.ModifiedAt,
            Members: [memberDto],
            CrdtState: copy.CrdtState
        );
    }

    public async Task<bool> SetFavoriteAsync(
        Guid userId,
        Guid boardId,
        bool isFavorite,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            return false;
        }

        var isMember = board.OwnerId == userId || board.Members.Any(m => m.UserId == userId);
        if (!isMember && !await IsInstanceAdminAsync(userId, cancellationToken))
        {
            throw new ForbiddenException("You do not have permission to favorite this board.");
        }

        var existing = await dbContext.BoardFavorites.FirstOrDefaultAsync(
            f => f.UserId == userId && f.BoardId == boardId,
            cancellationToken
        );

        if (isFavorite && existing is null)
        {
            dbContext.BoardFavorites.Add(
                new BoardFavorite
                {
                    Id = Guid.NewGuid(),
                    BoardId = boardId,
                    UserId = userId,
                    CreatedAt = DateTimeOffset.UtcNow,
                }
            );
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        else if (!isFavorite && existing is not null)
        {
            dbContext.BoardFavorites.Remove(existing);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    public async Task<BoardDetailDto?> RestoreBoardRevisionAsNewBoardAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        string? newBoardName = null,
        CancellationToken cancellationToken = default
    )
    {
        var user = await dbContext.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        if (
            string.Equals(
                user.Role,
                OpenDiagrammerRoleCatalog.GuestRole,
                StringComparison.OrdinalIgnoreCase
            ) && !user.IsAdmin
        )
        {
            throw new ForbiddenException("Guest users cannot create boards from revisions.");
        }

        var source = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (source is null)
        {
            return null;
        }

        var isMember = source.OwnerId == userId || source.Members.Any(m => m.UserId == userId);
        if (!isMember && !await IsInstanceAdminAsync(userId, cancellationToken))
        {
            throw new ForbiddenException("You do not have permission to view this board.");
        }

        var revision = await dbContext
            .BoardRevisions.AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.Id == revisionId && r.BoardId == boardId,
                cancellationToken
            );

        if (revision is null)
        {
            throw new KeyNotFoundException($"Revision with ID {revisionId} was not found.");
        }

        var name = string.IsNullOrWhiteSpace(newBoardName)
            ? $"{source.Name} — {revision.Title}"
            : newBoardName.Trim();
        if (name.Length > 200)
        {
            name = name[..200];
        }

        var newBoard = new Board
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = source.Description,
            OwnerId = userId,
            BackgroundType = source.BackgroundType,
            BackgroundColor = source.BackgroundColor,
            BackgroundOpacity = source.BackgroundOpacity,
            Mode = BoardMode.Normal,
            ThinkModeConfigJson = null,
            CanvasDataJson = revision.CanvasDataJson,
            CrdtState = revision.CrdtState?.ToArray(),
        };

        var ownerMember = new BoardMember
        {
            Id = Guid.NewGuid(),
            BoardId = newBoard.Id,
            UserId = userId,
            Role = BoardRole.Owner,
        };
        newBoard.Members.Add(ownerMember);

        dbContext.Boards.Add(newBoard);
        await dbContext.SaveChangesAsync(cancellationToken);

        var memberDto = new BoardMemberDto(
            Id: ownerMember.Id,
            BoardId: newBoard.Id,
            UserId: user.Id,
            Username: user.Username,
            Email: user.Email,
            Role: BoardRole.Owner,
            CreatedAt: ownerMember.CreatedAt
        );

        return new BoardDetailDto(
            Id: newBoard.Id,
            Name: newBoard.Name,
            Description: newBoard.Description,
            OwnerId: newBoard.OwnerId,
            OwnerUsername: user.Username,
            UserRole: BoardRole.Owner,
            BackgroundType: newBoard.BackgroundType,
            BackgroundColor: newBoard.BackgroundColor,
            BackgroundOpacity: newBoard.BackgroundOpacity,
            Mode: newBoard.Mode,
            ThinkModeConfigJson: newBoard.ThinkModeConfigJson,
            CanvasDataJson: newBoard.CanvasDataJson,
            CreatedAt: newBoard.CreatedAt,
            ModifiedAt: newBoard.ModifiedAt,
            Members: [memberDto],
            CrdtState: newBoard.CrdtState
        );
    }

    private static bool LooksLikeDiagramJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && (
                    doc.RootElement.TryGetProperty("shapes", out _)
                    || doc.RootElement.TryGetProperty("connections", out _)
                );
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsViewerParticipationEnabled(string? thinkModeConfigJson)
    {
        if (string.IsNullOrWhiteSpace(thinkModeConfigJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(thinkModeConfigJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            return (
                    doc.RootElement.TryGetProperty("viewerParticipation", out var prop)
                    || doc.RootElement.TryGetProperty("ViewerParticipation", out prop)
                )
                && prop.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task<bool> IsInstanceAdminAsync(Guid userId, CancellationToken cancellationToken)
    {
        var caller = await dbContext
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsAdmin, u.Role })
            .FirstOrDefaultAsync(cancellationToken);

        return caller is not null
            && (
                caller.IsAdmin
                || string.Equals(caller.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
            );
    }
}
